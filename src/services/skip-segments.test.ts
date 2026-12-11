// @vitest-environment node
import { HttpClient, HttpClientResponse } from '@effect/platform'
import dayjs from 'dayjs'
import { Effect, Layer } from 'effect'
import { beforeEach, describe, expect, it } from 'vitest'

import { createTestDatabase } from '../database/test-database'
import {
  episodeTarget,
  mapApiSegments,
  movieTarget,
  SkipSegments,
  sourceKeyFor,
  type SkipSegmentTarget
} from './skip-segments'

const { db, schema } = createTestDatabase()

interface StubResponse {
  body: unknown
  status?: number
}

// Answers every request with the next queued response and records the URLs
// asked for, so tests can tell a cache hit from a fresh fetch.
function stubClient(responses: StubResponse[]) {
  const requestedUrls: string[] = []

  const client = HttpClient.make((request) => {
    requestedUrls.push(request.url)

    const next = responses.shift() ?? { body: {}, status: 500 }

    return Effect.succeed(
      HttpClientResponse.fromWeb(
        request,
        new Response(JSON.stringify(next.body), { status: next.status ?? 200 })
      )
    )
  })

  return {
    layer: Layer.succeed(HttpClient.HttpClient, client),
    requestedUrls
  }
}

function lookup(
  target: SkipSegmentTarget,
  layer: Layer.Layer<HttpClient.HttpClient>
) {
  return Effect.runPromise(
    Effect.gen(function* () {
      const skipSegments = yield* SkipSegments

      return yield* skipSegments.lookup(db, target)
    }).pipe(
      Effect.provide(SkipSegments.DefaultWithoutDependencies),
      Effect.provide(layer)
    )
  )
}

const movieTargetFixture: SkipSegmentTarget = {
  kind: 'movie',
  movieId: 1,
  tmdbId: '27205'
}

const episodeTargetFixture: SkipSegmentTarget = {
  episodeId: 1,
  episodeNumber: 2,
  kind: 'episode',
  seasonNumber: 1,
  showTmdbId: '1396'
}

beforeEach(async () => {
  delete process.env.JUKEBOX_INTRODB_API_URL

  await db.delete(schema.skipSegments)
  await db.delete(schema.episodes)
  await db.delete(schema.seasons)
  await db.delete(schema.shows)
  await db.delete(schema.movies)

  const now = new Date()

  await db.insert(schema.movies).values({
    createdAt: now,
    externalId: '27205',
    fileName: 'Inception.mkv',
    filePath: '/movies/Inception.mkv',
    id: 1,
    title: 'Inception',
    updatedAt: now
  })

  await db.insert(schema.shows).values({
    createdAt: now,
    externalId: '1396',
    folderPath: '/shows/Breaking Bad',
    id: 1,
    title: 'Breaking Bad',
    updatedAt: now
  })

  await db.insert(schema.seasons).values({ id: 1, seasonNumber: 1, showId: 1 })

  await db.insert(schema.episodes).values({
    createdAt: now,
    episodeNumber: 2,
    fileName: 'S01E02.mkv',
    filePath: '/shows/Breaking Bad/S01E02.mkv',
    id: 1,
    seasonId: 1,
    seasonNumber: 1,
    showId: 1,
    title: "Cat's in the Bag...",
    updatedAt: now
  })
})

describe('mapApiSegments', () => {
  it('converts milliseconds to seconds and sorts by start', () => {
    const segments = mapApiSegments({
      credits: [{ end_ms: null, start_ms: 3433024 }],
      intro: [{ end_ms: 246511, start_ms: 228664 }],
      recap: [{ end_ms: 60000, start_ms: null }]
    })

    expect(segments).toEqual([
      { endSeconds: 60, startSeconds: 0, type: 'recap' },
      { endSeconds: 246.511, startSeconds: 228.664, type: 'intro' },
      { endSeconds: null, startSeconds: 3433.024, type: 'credits' }
    ])
  })

  it('drops intros without an end and segments that end before they start', () => {
    const segments = mapApiSegments({
      intro: [{ end_ms: null, start_ms: 1000 }],
      preview: [{ end_ms: 5000, start_ms: 9000 }],
      recap: [{ end_ms: null, start_ms: 0 }]
    })

    expect(segments).toEqual([])
  })
})

describe('sourceKeyFor', () => {
  it('keys movies by TMDB id and episodes by show, season and episode', () => {
    expect(sourceKeyFor(movieTargetFixture)).toEqual('tmdb:27205')
    expect(sourceKeyFor(episodeTargetFixture)).toEqual('tmdb:1396:s1e2')
  })
})

describe('episodeTarget and movieTarget', () => {
  it('returns null when the show or movie has no TMDB id', async () => {
    const [movie] = await db.select().from(schema.movies)
    const [show] = await db.select().from(schema.shows)
    const [episode] = await db.select().from(schema.episodes)

    expect(movie).toBeDefined()
    expect(show).toBeDefined()
    expect(episode).toBeDefined()

    if (!movie || !show || !episode) {
      return
    }

    expect(movieTarget(movie)).toEqual(movieTargetFixture)
    expect(episodeTarget(episode, show)).toEqual(episodeTargetFixture)
    expect(movieTarget({ ...movie, externalId: null })).toEqual(null)
    expect(episodeTarget(episode, { ...show, externalId: null })).toEqual(null)
  })
})

describe('SkipSegments.lookup', () => {
  it('asks TheIntroDB for the episode and caches the answer', async () => {
    const stub = stubClient([
      {
        body: {
          intro: [{ end_ms: 246511, start_ms: 228664 }],
          tvdb_id: 81189,
          type: 'tv'
        }
      }
    ])

    const first = await lookup(episodeTargetFixture, stub.layer)
    const second = await lookup(episodeTargetFixture, stub.layer)

    expect(first).toEqual([
      { endSeconds: 246.511, startSeconds: 228.664, type: 'intro' }
    ])
    expect(second).toEqual(first)
    expect(stub.requestedUrls).toEqual([
      'https://api.theintrodb.org/v4/media?episode=2&season=1&tmdb_id=1396'
    ])
  })

  it('looks movies up by TMDB id alone', async () => {
    const stub = stubClient([
      { body: { credits: [{ end_ms: null, start_ms: 8455321 }] } }
    ])

    const segments = await lookup(movieTargetFixture, stub.layer)

    expect(segments).toEqual([
      { endSeconds: null, startSeconds: 8455.321, type: 'credits' }
    ])
    expect(stub.requestedUrls).toEqual([
      'https://api.theintrodb.org/v4/media?tmdb_id=27205'
    ])
  })

  it('caches a 404 as no segments', async () => {
    const stub = stubClient([
      { body: { code: 'episode_not_found' }, status: 404 }
    ])

    expect(await lookup(episodeTargetFixture, stub.layer)).toEqual([])
    expect(await lookup(episodeTargetFixture, stub.layer)).toEqual([])
    expect(stub.requestedUrls.length).toEqual(1)
  })

  it("doesn't cache failures, so the next play tries again", async () => {
    const stub = stubClient([
      { body: {}, status: 503 },
      { body: { intro: [{ end_ms: 90000, start_ms: 30000 }] } }
    ])

    expect(await lookup(episodeTargetFixture, stub.layer)).toEqual([])
    expect(await lookup(episodeTargetFixture, stub.layer)).toEqual([
      { endSeconds: 90, startSeconds: 30, type: 'intro' }
    ])

    const rows = await db.select().from(schema.skipSegments)

    expect(rows.length).toEqual(1)
  })

  it('treats a rate limit or an unreadable body as a failure', async () => {
    const stub = stubClient([
      { body: {}, status: 429 },
      { body: { intro: 'not a list' } }
    ])

    expect(await lookup(movieTargetFixture, stub.layer)).toEqual([])
    expect(await lookup(movieTargetFixture, stub.layer)).toEqual([])

    const rows = await db.select().from(schema.skipSegments)

    expect(rows).toEqual([])
  })

  it('fetches again when the cached miss is older than a week', async () => {
    await db.insert(schema.skipSegments).values({
      episodeId: 1,
      fetchedAt: dayjs().subtract(8, 'day').toDate(),
      segments: '[]',
      sourceKey: 'tmdb:1396:s1e2'
    })

    const stub = stubClient([
      { body: { recap: [{ end_ms: 45000, start_ms: 0 }] } }
    ])

    expect(await lookup(episodeTargetFixture, stub.layer)).toEqual([
      { endSeconds: 45, startSeconds: 0, type: 'recap' }
    ])
  })

  it('fetches again when the show was matched to a different TMDB id', async () => {
    await db.insert(schema.skipSegments).values({
      episodeId: 1,
      fetchedAt: new Date(),
      segments: JSON.stringify([
        { endSeconds: 10, startSeconds: 5, type: 'intro' }
      ]),
      sourceKey: 'tmdb:9999:s1e2'
    })

    const stub = stubClient([
      { body: { intro: [{ end_ms: 90000, start_ms: 30000 }] } }
    ])

    expect(await lookup(episodeTargetFixture, stub.layer)).toEqual([
      { endSeconds: 90, startSeconds: 30, type: 'intro' }
    ])

    const rows = await db
      .select({ sourceKey: schema.skipSegments.sourceKey })
      .from(schema.skipSegments)

    expect(rows).toEqual([{ sourceKey: 'tmdb:1396:s1e2' }])
  })

  it('deletes the cached segments along with the episode', async () => {
    const stub = stubClient([
      { body: { intro: [{ end_ms: 90000, start_ms: 30000 }] } }
    ])

    await lookup(episodeTargetFixture, stub.layer)
    await db.delete(schema.episodes)

    expect(await db.select().from(schema.skipSegments)).toEqual([])
  })
})
