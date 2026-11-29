// @vitest-environment node
import { mkdtempSync, rmSync, writeFileSync } from 'fs'
import { tmpdir } from 'os'
import path from 'path'

import { HttpApiBuilder, HttpServerRequest } from '@effect/platform'
import { NodeHttpServer } from '@effect/platform-node'
import { Effect, Layer } from 'effect'
import { afterAll, describe, expect, it, vi } from 'vitest'

import { createTestDatabase } from '../../database/test-database'

const testDatabase = createTestDatabase()
const { db, schema } = testDatabase

vi.mock('../../database', () => ({
  db: testDatabase.db,
  schema: testDatabase.schema
}))

const { databaseTestLayer } = await import('../../database/layer')
const { apiLive, decodeErrorRemapLive, rawRoutesLive, scanServicesLive } =
  await import('../../http/app')
const { telemetryTestLayer } = await import('../../telemetry/test-layer')
const { forbiddenMessage } = await import('./launcher')
const { _clearSessions, startTranscode } =
  await import('../../services/transcoder')

// A web handler has no socket, so its requests carry no remote address. This
// test-only header stands in for the socket address the Bun and Node servers
// fill in.
const remoteAddressHeader = 'x-test-remote-address'

const remoteAddressFromHeaderLive = HttpApiBuilder.middleware((httpApp) =>
  Effect.gen(function* () {
    const request = yield* HttpServerRequest.HttpServerRequest
    const remoteAddress = request.headers[remoteAddressHeader]

    if (remoteAddress === undefined) {
      return yield* httpApp
    }

    return yield* httpApp.pipe(
      Effect.provideService(
        HttpServerRequest.HttpServerRequest,
        request.modify({ remoteAddress })
      )
    )
  })
)

const { dispose, handler } = HttpApiBuilder.toWebHandler(
  Layer.mergeAll(
    apiLive,
    rawRoutesLive,
    decodeErrorRemapLive,
    remoteAddressFromHeaderLive,
    NodeHttpServer.layerContext
  ).pipe(
    Layer.provide(
      scanServicesLive.pipe(Layer.provide(databaseTestLayer(testDatabase.db)))
    ),
    Layer.provide(telemetryTestLayer),
    Layer.provide(databaseTestLayer(testDatabase.db))
  )
)

const fixtureDirectory = mkdtempSync(path.join(tmpdir(), 'jukebox-launcher-'))
const moviePath = path.join(fixtureDirectory, 'movie.mp4')

writeFileSync(moviePath, Buffer.alloc(4096, 1))

afterAll(async () => {
  _clearSessions()
  await dispose()
  rmSync(fixtureDirectory, { force: true, recursive: true })
})

async function getActivity(remoteAddress?: string) {
  const headers: Record<string, string> =
    remoteAddress === undefined ? {} : { [remoteAddressHeader]: remoteAddress }
  const response = await handler(
    new Request('http://localhost/api/launcher/activity', { headers })
  )

  return { body: (await response.json()) as unknown, status: response.status }
}

describe('GET /api/launcher/activity', () => {
  it.each(['127.0.0.1', '::1', '::ffff:127.0.0.1'])(
    'answers a loopback request from %s with no active streams',
    async (remoteAddress) => {
      expect(await getActivity(remoteAddress)).toEqual({
        body: { activeStreams: 0 },
        status: 200
      })
    }
  )

  it.each(['192.168.1.20', '10.0.0.5', '::ffff:192.168.1.20', '127.0.0.2'])(
    'refuses a request from %s with an actionable 403',
    async (remoteAddress) => {
      expect(await getActivity(remoteAddress)).toEqual({
        body: { error: { message: forbiddenMessage } },
        status: 403
      })
    }
  )

  it('refuses a request whose remote address is unknown', async () => {
    expect(await getActivity()).toEqual({
      body: { error: { message: forbiddenMessage } },
      status: 403
    })
  })

  it('ignores a forwarded-for header claiming a loopback address', async () => {
    const response = await handler(
      new Request('http://localhost/api/launcher/activity', {
        headers: {
          [remoteAddressHeader]: '192.168.1.20',
          'x-forwarded-for': '127.0.0.1'
        }
      })
    )

    expect({
      body: (await response.json()) as unknown,
      status: response.status
    }).toEqual({ body: { error: { message: forbiddenMessage } }, status: 403 })
  })

  it('counts a direct stream once, however many requests it makes', async () => {
    await db.insert(schema.movies).values({
      createdAt: new Date(0),
      fileName: 'movie.mp4',
      filePath: moviePath,
      id: 10,
      title: 'Inception',
      updatedAt: new Date(0)
    })

    const streamHeaders = { [remoteAddressHeader]: '192.168.1.30' }
    const fullResponse = await handler(
      new Request('http://localhost/api/stream/10', { headers: streamHeaders })
    )
    const rangeResponse = await handler(
      new Request('http://localhost/api/stream/10', {
        headers: { ...streamHeaders, range: 'bytes=0-99' }
      })
    )

    await fullResponse.arrayBuffer()
    await rangeResponse.arrayBuffer()

    expect({
      activity: await getActivity('127.0.0.1'),
      statuses: [fullResponse.status, rangeResponse.status]
    }).toEqual({
      activity: { body: { activeStreams: 1 }, status: 200 },
      statuses: [200, 206]
    })
  })

  it('counts a transcode as its own stream across its segment requests', async () => {
    const session = startTranscode({
      fileId: 'movie-11',
      filePath: moviePath,
      profileId: 3,
      runConversion: () => ({
        cancel: async () => {},
        promise: new Promise<void>(() => {})
      })
    })

    writeFileSync(path.join(session.tempDir, 'segment-0.ts'), 'segment zero')
    writeFileSync(path.join(session.tempDir, 'segment-1.ts'), 'segment one')

    const segmentResponses = await Promise.all(
      ['segment-0.ts', 'segment-1.ts'].map((segment) =>
        handler(
          new Request(`http://localhost/api/transcode/movie-11/${segment}`, {
            headers: { 'x-jukebox-profile-id': '3' }
          })
        )
      )
    )
    const segmentBodies = await Promise.all(
      segmentResponses.map((response) => response.text())
    )

    // The direct stream from the previous test is still inside its window.
    expect({
      activity: await getActivity('::1'),
      segmentBodies
    }).toEqual({
      activity: { body: { activeStreams: 2 }, status: 200 },
      segmentBodies: ['segment zero', 'segment one']
    })
  })
})
