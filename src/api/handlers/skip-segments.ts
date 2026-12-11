import { HttpApiBuilder } from '@effect/platform'
import { eq } from 'drizzle-orm'
import { Effect, Layer } from 'effect'

import { Database } from '../../database/layer'
import * as schema from '../../database/schema'
import {
  episodeTarget,
  movieTarget,
  SkipSegments
} from '../../services/skip-segments'
import { jukeboxApi } from '../contract'
import { NotFound } from '../contract/errors'

import { internalTryPromise, withHandlerSpan } from './support'

export const skipSegmentsHandlersLive = HttpApiBuilder.group(
  jukeboxApi,
  'skipSegments',
  (handlers) =>
    handlers
      .handle('getEpisodeSkipSegments', ({ path }) =>
        withHandlerSpan(
          'getEpisodeSkipSegments',
          Effect.gen(function* () {
            const db = yield* Database
            const skipSegments = yield* SkipSegments

            const [row] = yield* internalTryPromise(() =>
              db
                .select({ episode: schema.episodes, show: schema.shows })
                .from(schema.episodes)
                .innerJoin(
                  schema.shows,
                  eq(schema.episodes.showId, schema.shows.id)
                )
                .where(eq(schema.episodes.id, path.id))
                .limit(1)
            )

            if (!row) {
              return yield* Effect.fail(
                new NotFound({ message: 'Episode not found' })
              )
            }

            const target = episodeTarget(row.episode, row.show)

            if (!target) {
              return { segments: [] }
            }

            const segments = yield* skipSegments.lookup(db, target)

            return { segments }
          })
        )
      )
      .handle('getMovieSkipSegments', ({ path }) =>
        withHandlerSpan(
          'getMovieSkipSegments',
          Effect.gen(function* () {
            const db = yield* Database
            const skipSegments = yield* SkipSegments

            const [movie] = yield* internalTryPromise(() =>
              db
                .select()
                .from(schema.movies)
                .where(eq(schema.movies.id, path.id))
                .limit(1)
            )

            if (!movie) {
              return yield* Effect.fail(
                new NotFound({ message: 'Movie not found' })
              )
            }

            const target = movieTarget(movie)

            if (!target) {
              return { segments: [] }
            }

            const segments = yield* skipSegments.lookup(db, target)

            return { segments }
          })
        )
      )
).pipe(Layer.provide(SkipSegments.Default))
