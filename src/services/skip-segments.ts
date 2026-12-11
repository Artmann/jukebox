import { FetchHttpClient, HttpClient } from '@effect/platform'
import dayjs from 'dayjs'
import { eq } from 'drizzle-orm'
import { Data, Effect, Schema } from 'effect'
import invariant from 'tiny-invariant'

import type { DrizzleDatabase } from '../database/layer'
import * as schema from '../database/schema'

export type SkipSegmentType = 'credits' | 'intro' | 'preview' | 'recap'

export interface SkipSegment {
  // Null when the segment runs to the end of the file.
  endSeconds: number | null
  startSeconds: number
  type: SkipSegmentType
}

// What to look up. TheIntroDB keys everything by TMDB id, which is what the
// metadata API stores in `externalId`. Episodes are addressed through their
// show's id plus season and episode numbers.
export type SkipSegmentTarget =
  | {
      episodeId: number
      episodeNumber: number
      kind: 'episode'
      seasonNumber: number
      showTmdbId: string
    }
  | { kind: 'movie'; movieId: number; tmdbId: string }

const defaultApiBaseUrl = 'https://api.theintrodb.org/v4'

// How long a cached answer is trusted. Segments rarely change once they're
// in, but a miss is worth asking about again sooner because the community
// keeps adding new shows.
const foundCacheDays = 30
const missingCacheDays = 7

const segmentTypes: readonly SkipSegmentType[] = [
  'credits',
  'intro',
  'preview',
  'recap'
]

const ApiSegment = Schema.Struct({
  end_ms: Schema.NullOr(Schema.Number),
  start_ms: Schema.NullOr(Schema.Number)
})

const ApiMedia = Schema.Struct({
  credits: Schema.optional(Schema.Array(ApiSegment)),
  intro: Schema.optional(Schema.Array(ApiSegment)),
  preview: Schema.optional(Schema.Array(ApiSegment)),
  recap: Schema.optional(Schema.Array(ApiSegment))
})

type ApiMedia = typeof ApiMedia.Type

const decodeApiMedia = Schema.decodeUnknown(ApiMedia)

const StoredSegments = Schema.parseJson(
  Schema.Array(
    Schema.Struct({
      endSeconds: Schema.NullOr(Schema.Number),
      startSeconds: Schema.Number,
      type: Schema.Literal('credits', 'intro', 'preview', 'recap')
    })
  )
)

const decodeStoredSegments = Schema.decodeUnknownOption(StoredSegments)

class SkipSegmentsNotFound extends Data.TaggedError('SkipSegmentsNotFound') {}

class SkipSegmentsRequestFailed extends Data.TaggedError(
  'SkipSegmentsRequestFailed'
)<{
  message: string
}> {}

function getApiBaseUrl(): string {
  const fromEnv = process.env.JUKEBOX_INTRODB_API_URL?.trim()

  if (fromEnv !== undefined && fromEnv.length > 0) {
    return fromEnv.replace(/\/+$/, '')
  }

  return defaultApiBaseUrl
}

function describeTarget(target: SkipSegmentTarget): string {
  if (target.kind === 'movie') {
    return `movie ${target.movieId} (TMDB ${target.tmdbId})`
  }

  return `episode ${target.episodeId} (TMDB ${target.showTmdbId} S${target.seasonNumber}E${target.episodeNumber})`
}

function isFresh(
  lookup: schema.SkipSegmentLookup,
  hasSegments: boolean
): boolean {
  const days = hasSegments ? foundCacheDays : missingCacheDays

  return dayjs().isBefore(dayjs(lookup.fetchedAt).add(days, 'day'))
}

/**
 * Turns TheIntroDB's response into the segments the player can act on.
 *
 * A null start means "from the beginning". A null end means "to the end of
 * the file", which only makes sense for credits and previews: an intro or
 * recap without an end has nowhere to skip to, so those are dropped, as are
 * segments that end before they start.
 */
export function mapApiSegments(media: ApiMedia): SkipSegment[] {
  const segments: SkipSegment[] = []

  for (const type of segmentTypes) {
    for (const apiSegment of media[type] ?? []) {
      const startSeconds = (apiSegment.start_ms ?? 0) / 1000
      const endSeconds =
        apiSegment.end_ms === null ? null : apiSegment.end_ms / 1000

      if (endSeconds === null && (type === 'intro' || type === 'recap')) {
        continue
      }

      if (endSeconds !== null && endSeconds <= startSeconds) {
        continue
      }

      segments.push({ endSeconds, startSeconds, type })
    }
  }

  return segments.sort((left, right) => left.startSeconds - right.startSeconds)
}

/**
 * The cache key for a lookup. When a show or movie is re-matched to another
 * TMDB id, the key changes and the old answer is ignored.
 */
export function sourceKeyFor(target: SkipSegmentTarget): string {
  if (target.kind === 'movie') {
    return `tmdb:${target.tmdbId}`
  }

  return `tmdb:${target.showTmdbId}:s${target.seasonNumber}e${target.episodeNumber}`
}

export class SkipSegments extends Effect.Service<SkipSegments>()(
  'jukebox/SkipSegments',
  {
    dependencies: [FetchHttpClient.layer],
    effect: Effect.gen(function* () {
      const client = yield* HttpClient.HttpClient

      const fetchFromApi = (
        target: SkipSegmentTarget
      ): Effect.Effect<
        SkipSegment[],
        SkipSegmentsNotFound | SkipSegmentsRequestFailed
      > =>
        Effect.gen(function* () {
          const search =
            target.kind === 'movie'
              ? new URLSearchParams({ tmdb_id: target.tmdbId })
              : new URLSearchParams({
                  episode: target.episodeNumber.toString(),
                  season: target.seasonNumber.toString(),
                  tmdb_id: target.showTmdbId
                })

          const response = yield* client.get(
            `${getApiBaseUrl()}/media?${search.toString()}`
          )

          if (response.status === 404) {
            return yield* new SkipSegmentsNotFound()
          }

          if (response.status === 429) {
            return yield* new SkipSegmentsRequestFailed({
              message:
                'TheIntroDB rate limit reached (5,000 lookups a day per IP address)'
            })
          }

          if (response.status < 200 || response.status >= 300) {
            return yield* new SkipSegmentsRequestFailed({
              message: `TheIntroDB answered with status ${response.status}`
            })
          }

          const body = yield* response.json
          const media = yield* decodeApiMedia(body)

          return mapApiSegments(media)
        }).pipe(
          Effect.scoped,
          Effect.catchTags({
            ParseError: () =>
              new SkipSegmentsRequestFailed({
                message: "TheIntroDB sent a response Jukebox couldn't read"
              }),
            RequestError: (error) =>
              new SkipSegmentsRequestFailed({
                message: `Couldn't reach TheIntroDB: ${error.message}`
              }),
            ResponseError: (error) =>
              new SkipSegmentsRequestFailed({
                message: `TheIntroDB response failed: ${error.message}`
              })
          })
        )

      const readCache = (
        database: DrizzleDatabase,
        target: SkipSegmentTarget
      ): Effect.Effect<schema.SkipSegmentLookup | undefined> =>
        Effect.sync(() => {
          const condition =
            target.kind === 'movie'
              ? eq(schema.skipSegments.movieId, target.movieId)
              : eq(schema.skipSegments.episodeId, target.episodeId)

          const [row] = database
            .select()
            .from(schema.skipSegments)
            .where(condition)
            .limit(1)
            .all()

          return row
        })

      const writeCache = (
        database: DrizzleDatabase,
        target: SkipSegmentTarget,
        segments: SkipSegment[]
      ): Effect.Effect<void> =>
        Effect.sync(() => {
          const values = {
            episodeId: target.kind === 'episode' ? target.episodeId : null,
            fetchedAt: new Date(),
            movieId: target.kind === 'movie' ? target.movieId : null,
            segments: JSON.stringify(segments),
            sourceKey: sourceKeyFor(target)
          }

          database
            .insert(schema.skipSegments)
            .values(values)
            .onConflictDoUpdate({
              set: {
                fetchedAt: values.fetchedAt,
                segments: values.segments,
                sourceKey: values.sourceKey
              },
              target:
                target.kind === 'movie'
                  ? schema.skipSegments.movieId
                  : schema.skipSegments.episodeId
            })
            .run()
        })

      /**
       * Skip segments for a movie or episode, from the cache when it's fresh
       * and from TheIntroDB otherwise.
       *
       * Never fails: skip buttons are a nicety, so when TheIntroDB can't be
       * reached this logs why and answers with no segments. Failures aren't
       * cached, so the next play asks again.
       */
      const lookup = (
        database: DrizzleDatabase,
        target: SkipSegmentTarget
      ): Effect.Effect<SkipSegment[]> =>
        Effect.gen(function* () {
          const cached = yield* readCache(database, target).pipe(
            Effect.catchAllDefect(() => Effect.succeed(undefined))
          )

          if (cached && cached.sourceKey === sourceKeyFor(target)) {
            const stored = decodeStoredSegments(cached.segments)

            if (
              stored._tag === 'Some' &&
              isFresh(cached, stored.value.length > 0)
            ) {
              return [...stored.value]
            }
          }

          const fetched = yield* fetchFromApi(target).pipe(
            Effect.map((segments) => ({ ok: true as const, segments })),
            Effect.catchTag('SkipSegmentsNotFound', () =>
              Effect.succeed({ ok: true as const, segments: [] })
            ),
            Effect.catchTag('SkipSegmentsRequestFailed', (error) =>
              Effect.logWarning(
                `Couldn't load skip times for ${describeTarget(target)}: ${error.message}. Skip buttons are hidden for now; Jukebox will try again the next time it plays.`
              ).pipe(Effect.as({ ok: false as const, segments: [] }))
            )
          )

          if (!fetched.ok) {
            return fetched.segments
          }

          yield* writeCache(database, target, fetched.segments).pipe(
            Effect.catchAllDefect((defect) =>
              Effect.logWarning(
                `Couldn't cache skip times for ${describeTarget(target)}; they'll be fetched again next time.`,
                defect
              )
            )
          )

          return fetched.segments
        })

      return { lookup }
    })
  }
) {}

/**
 * Builds the lookup target for an episode, or null when its show was never
 * matched to TMDB (there is nothing to look up by).
 */
export function episodeTarget(
  episode: schema.Episode,
  show: schema.Show
): SkipSegmentTarget | null {
  invariant(
    episode.showId === show.id,
    `Episode ${episode.id} belongs to show ${episode.showId}, not ${show.id}.`
  )

  if (show.externalId === null || show.externalId.length === 0) {
    return null
  }

  return {
    episodeId: episode.id,
    episodeNumber: episode.episodeNumber,
    kind: 'episode',
    seasonNumber: episode.seasonNumber,
    showTmdbId: show.externalId
  }
}

/**
 * Builds the lookup target for a movie, or null when it was never matched to
 * TMDB.
 */
export function movieTarget(movie: schema.Movie): SkipSegmentTarget | null {
  if (movie.externalId === null || movie.externalId.length === 0) {
    return null
  }

  return { kind: 'movie', movieId: movie.id, tmdbId: movie.externalId }
}
