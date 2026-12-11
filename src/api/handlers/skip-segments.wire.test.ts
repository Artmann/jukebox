// @vitest-environment node

// Wire tests for the skip-segments group. Lookups that reach TheIntroDB are
// covered in src/services/skip-segments.test.ts with a stubbed HTTP client;
// these cover the routing, the 404s, and titles that were never matched to
// TMDB (which must answer without touching the network).
import { HttpApiBuilder } from '@effect/platform'
import { NodeHttpServer } from '@effect/platform-node'
import { eq } from 'drizzle-orm'
import { Layer } from 'effect'
import { afterAll, beforeEach, describe, expect, it, vi } from 'vitest'

import { createTestDatabase } from '../../database/test-database'

const testDatabase = createTestDatabase()

vi.mock('../../database', () => ({
  db: testDatabase.db,
  schema: testDatabase.schema
}))

const { databaseTestLayer } = await import('../../database/layer')
const { apiLive, decodeErrorRemapLive, rawRoutesLive, scanServicesLive } =
  await import('../../http/app')
const { telemetryTestLayer } = await import('../../telemetry/test-layer')

const { dispose, handler } = HttpApiBuilder.toWebHandler(
  Layer.mergeAll(
    apiLive,
    rawRoutesLive,
    decodeErrorRemapLive,
    NodeHttpServer.layerContext
  ).pipe(
    Layer.provide(
      scanServicesLive.pipe(Layer.provide(databaseTestLayer(testDatabase.db)))
    ),
    Layer.provide(telemetryTestLayer),
    Layer.provide(databaseTestLayer(testDatabase.db))
  )
)

const { db, schema } = testDatabase

function get(requestPath: string) {
  return handler(
    new Request(`http://localhost/api/skip-segments${requestPath}`, {
      headers: { cookie: 'jukebox_profile_id=1' }
    })
  )
}

afterAll(async () => {
  await dispose()
})

beforeEach(async () => {
  await db.delete(schema.skipSegments)
  await db.delete(schema.episodes)
  await db.delete(schema.seasons)
  await db.delete(schema.shows)
  await db.delete(schema.movies)
  await db.delete(schema.profiles)

  const now = new Date()

  await db
    .insert(schema.profiles)
    .values({ createdAt: new Date(0), emoji: '🍿', id: 1, name: 'Default' })

  await db.insert(schema.movies).values({
    createdAt: now,
    fileName: 'Home Video.mkv',
    filePath: '/movies/Home Video.mkv',
    id: 1,
    title: 'Home Video',
    updatedAt: now
  })

  await db.insert(schema.shows).values({
    createdAt: now,
    folderPath: '/shows/Home Show',
    id: 1,
    title: 'Home Show',
    updatedAt: now
  })

  await db.insert(schema.seasons).values({ id: 1, seasonNumber: 1, showId: 1 })

  await db.insert(schema.episodes).values({
    createdAt: now,
    episodeNumber: 1,
    fileName: 'S01E01.mkv',
    filePath: '/shows/Home Show/S01E01.mkv',
    id: 1,
    seasonId: 1,
    seasonNumber: 1,
    showId: 1,
    title: 'Pilot',
    updatedAt: now
  })
})

describe('GET /skip-segments/movie/:id', () => {
  it('answers with no segments when the movie has no TMDB match', async () => {
    const response = await get('/movie/1')

    expect(response.status).toEqual(200)
    expect(await response.json()).toEqual({ segments: [] })
  })

  it('answers 404 for a movie that does not exist', async () => {
    const response = await get('/movie/999')

    expect(response.status).toEqual(404)
    expect(await response.json()).toEqual({
      error: { message: 'Movie not found' }
    })
  })

  it('serves cached segments without asking TheIntroDB', async () => {
    await db
      .update(schema.movies)
      .set({ externalId: '27205' })
      .where(eq(schema.movies.id, 1))

    await db.insert(schema.skipSegments).values({
      fetchedAt: new Date(),
      movieId: 1,
      segments: JSON.stringify([
        { endSeconds: null, startSeconds: 8455.321, type: 'credits' }
      ]),
      sourceKey: 'tmdb:27205'
    })

    const response = await get('/movie/1')

    expect(await response.json()).toEqual({
      segments: [{ endSeconds: null, startSeconds: 8455.321, type: 'credits' }]
    })
  })
})

describe('GET /skip-segments/episode/:id', () => {
  it('answers with no segments when the show has no TMDB match', async () => {
    const response = await get('/episode/1')

    expect(response.status).toEqual(200)
    expect(await response.json()).toEqual({ segments: [] })
  })

  it('answers 404 for an episode that does not exist', async () => {
    const response = await get('/episode/999')

    expect(response.status).toEqual(404)
    expect(await response.json()).toEqual({
      error: { message: 'Episode not found' }
    })
  })
})
