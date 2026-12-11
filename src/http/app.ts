import {
  HttpApiBuilder,
  HttpApiError,
  HttpApp,
  HttpMiddleware,
  HttpServerError,
  HttpServerRequest,
  HttpServerResponse
} from '@effect/platform'
import { Cause, Effect, Layer, Option, Tracer } from 'effect'

import { parseTraceparent } from '../telemetry/traceparent'

import { jukeboxApi } from '../api/contract'
import { authHandlersLive } from '../api/handlers/auth'
import { episodeProgressHandlersLive } from '../api/handlers/episode-progress'
import { favoritesHandlersLive } from '../api/handlers/favorites'
import { filesystemHandlersLive } from '../api/handlers/filesystem'
import { helloHandlersLive } from '../api/handlers/hello'
import { launcherHandlersLive } from '../api/handlers/launcher'
import { libraryHandlersLive } from '../api/handlers/library'
import { profilesHandlersLive } from '../api/handlers/profiles'
import { progressHandlersLive } from '../api/handlers/progress'
import { scanHandlersLive } from '../api/handlers/scan'
import { searchHandlersLive } from '../api/handlers/search'
import { settingsHandlersLive } from '../api/handlers/settings'
import { setupHandlersLive } from '../api/handlers/setup'
import { showsHandlersLive } from '../api/handlers/shows'
import { skipSegmentsHandlersLive } from '../api/handlers/skip-segments'
import { telemetryHandlersLive } from '../api/handlers/telemetry'
import { upNextHandlersLive } from '../api/handlers/up-next'
import { AuthMiddlewareLive } from '../api/middleware/auth-effect'
import { ProfileMiddlewareLive } from '../api/middleware/profile-effect'
import { scanStreamRouteLive } from '../api/streaming/scan-stream'
import { subtitleStreamRouteLive } from '../api/streaming/subtitle-stream'
import { transcodeStreamRoutesLive } from '../api/streaming/transcode-stream'
import { videoStreamRoutesLive } from '../api/streaming/video-stream'
import { ScanManager } from '../services/scan-manager'
import { Scheduler } from '../services/scheduler'

// A schema decode failure carries per-issue details (field path + issue
// kind). Turn each into a plain-words sentence naming the offending
// field/param — the raw TreeFormatter summary is developer jargon, and every
// user-facing 400 message must be actionable.
type DecodeIssue = HttpApiError.HttpApiDecodeError['issues'][number]

const describeIssue = (issue: DecodeIssue): string => {
  const name = issue.path.map(String).join('.')
  const subject = name.length > 0 ? `\`${name}\`` : 'The request'

  if (issue._tag === 'Missing') {
    return `${subject} is required but missing`
  }

  if (issue._tag === 'Unexpected') {
    return `${subject} is not a recognized field`
  }

  const detail = issue.message
    .replace(/^Expected\s+/, 'expected ')
    .replace(/,\s*actual\s+/, ', received ')

  return `${subject} is invalid: ${detail}`
}

const humanizeDecodeError = (error: HttpApiError.HttpApiDecodeError): string => {
  if (error.issues.length === 0) {
    return 'The request could not be understood. Check the request data and try again.'
  }

  // An optional field decodes against a union with undefined, which yields
  // one issue per union member on the same path. Keep only the first issue
  // per field — it names the type the caller actually meant to send.
  const details: string[] = []
  const seenPaths = new Set<string>()

  for (const issue of error.issues) {
    const key = issue.path.map(String).join('.')

    if (seenPaths.has(key)) {
      continue
    }

    seenPaths.add(key)
    details.push(describeIssue(issue))
  }

  return `${details.join('; ')}. Correct the request and try again.`
}

// Malformed requests must answer with today's `{ error: { message } }` 400
// wire shape instead of @effect/platform's default HttpApiDecodeError body.
// This api-level middleware sees route failures before the builder encodes
// them, so it can intercept the two malformed-input shapes:
//
// - HttpApiDecodeError (typed failure): the request reached the endpoint but a
//   path param, query param, or body field failed schema decoding. Answered
//   with a human-friendly summary of the schema issues (see describeIssue).
// - RequestError with reason 'Decode' (defect): the request body was not valid
//   JSON at all — `HttpApiBuilder` dies with the underlying RequestError
//   before schema decoding. Hono's routes answered these with 400
//   'Invalid request body.'.
//
// Everything else is refailed untouched so the catalog errors keep their
// schema-driven encoding.
export const decodeErrorRemapLive = HttpApiBuilder.middleware((httpApp) =>
  Effect.catchAllCause(httpApp, (cause) => {
    const failure = Cause.failureOption(cause)

    if (Option.isSome(failure)) {
      const error: unknown = failure.value

      if (error instanceof HttpApiError.HttpApiDecodeError) {
        return HttpServerResponse.json(
          { error: { message: humanizeDecodeError(error) } },
          { status: 400 }
        ).pipe(Effect.orDie)
      }
    }

    const defect = Cause.dieOption(cause)

    if (
      Option.isSome(defect) &&
      defect.value instanceof HttpServerError.RequestError &&
      defect.value.reason === 'Decode'
    ) {
      return HttpServerResponse.json(
        { error: { message: 'Invalid request body.' } },
        { status: 400 }
      ).pipe(Effect.orDie)
    }

    return Effect.failCause(cause)
  })
)

// Every group layer plus the middleware implementations. The only unresolved
// requirement is Database, so tests can swap in an in-memory instance while
// src/index.ts provides the real one.
export const apiLive = HttpApiBuilder.api(jukeboxApi).pipe(
  Layer.provide([
    authHandlersLive,
    episodeProgressHandlersLive,
    favoritesHandlersLive,
    filesystemHandlersLive,
    helloHandlersLive,
    launcherHandlersLive,
    libraryHandlersLive,
    profilesHandlersLive,
    progressHandlersLive,
    scanHandlersLive,
    searchHandlersLive,
    settingsHandlersLive,
    setupHandlersLive,
    showsHandlersLive,
    skipSegmentsHandlersLive,
    telemetryHandlersLive,
    upNextHandlersLive
  ]),
  Layer.provide([AuthMiddlewareLive, ProfileMiddlewareLive])
)

// Streaming endpoints sit outside the HttpApi contract (SSE, and later Range
// video / HLS / subtitles) but register on the same router so they share the
// server and the serve middleware.
export const rawRoutesLive = Layer.mergeAll(
  scanStreamRouteLive,
  subtitleStreamRouteLive,
  transcodeStreamRoutesLive,
  videoStreamRoutesLive
)

// The stateful scan services, built once and shared. Scheduler.Default pulls
// in ScanManager.Default as its dependency, and the standalone ScanManager
// entry is the same layer reference, so Effect memoizes them into ONE
// ScanManager instance — the scan handler, the SSE stream, and the scheduler
// all see the same PubSub and running-job state. The scoped factories run
// crash recovery (ScanManager) and arm the scheduler timer, replacing the old
// scanBootLayer boot work; their finalizers stop the scheduler fiber and shut
// the PubSub down. Requires Database, provided by the caller.
export const scanServicesLive = Layer.mergeAll(
  ScanManager.Default,
  Scheduler.Default
)

// The outermost request span. This wraps the whole served app — contract
// routes, raw streaming routes, and the frontend — so it is the one seam that
// sees every /api request. It continues the frontend's trace by reading the
// W3C `traceparent` header (or, for EventSource/SSE which cannot set headers, a
// `?traceparent=` query param), making the browser's client span the parent of
// this server span.
//
// The whole /api/telemetry surface is skipped: tracing the ingest and dashboard
// endpoints would record spans about recording spans. /api/launcher is skipped
// too: the desktop launcher polls it every minute, which would fill the
// telemetry store with one span a minute. Non-/api requests (static assets, the
// SPA) are not traced either.
//
// HttpApi encodes a handler's typed failure into an HTTP response before it
// reaches this middleware, so the request effect succeeds even for a 500 — the
// error status lives on the per-handler span (see withHandlerSpan). Here we only
// annotate the response status code.
const tracingMiddleware = <E, R>(
  httpApp: HttpApp.Default<E, R>
): HttpApp.Default<E, R> =>
  Effect.gen(function* () {
    const request = yield* HttpServerRequest.HttpServerRequest
    const url = new URL(request.url, 'http://localhost')
    const path = url.pathname

    const isUntraced =
      !path.startsWith('/api') ||
      path.startsWith('/api/launcher') ||
      path.startsWith('/api/telemetry')

    if (isUntraced) {
      return yield* httpApp
    }

    const traceparent =
      request.headers['traceparent'] ??
      url.searchParams.get('traceparent') ??
      undefined
    const parent = parseTraceparent(traceparent)

    const traced = httpApp.pipe(
      Effect.tap((response) =>
        Effect.annotateCurrentSpan('http.status_code', response.status)
      ),
      Effect.withSpan(`${request.method} ${path}`, {
        attributes: { 'http.method': request.method, 'http.route': path },
        kind: 'server'
      })
    )

    if (Option.isSome(parent)) {
      return yield* traced.pipe(
        Effect.withParentSpan(
          Tracer.externalSpan({
            sampled: parent.value.sampled,
            spanId: parent.value.spanId,
            traceId: parent.value.traceId
          })
        )
      )
    }

    return yield* traced
  })

// The served app: tracingMiddleware wraps HttpMiddleware.logger (which replaces
// hono/logger). The frontend layer is either static file serving (production)
// or the Vite dev proxy — src/index.ts decides from NODE_ENV, keeping vite out
// of this module. The scan services are provided once at this root so both the
// api groups and the raw routes share the single ScanManager instance.
//
// The platform's built-in `http.server` span is disabled for every request
// (withTracerDisabledWhen `() => true`): tracingMiddleware already records one
// clean span per /api request with the right name and W3C parent, and — unlike
// the platform span — it honours the /api/telemetry skip so the dashboard and
// ingest endpoints don't trace themselves. Leaving both on would double every
// span and split each request across two traces.
export const makeHttpAppLive = <E, R>(frontend: Layer.Layer<never, E, R>) =>
  HttpMiddleware.withTracerDisabledWhen(
    HttpApiBuilder.serve((httpApp) =>
      tracingMiddleware(HttpMiddleware.logger(httpApp))
    ).pipe(
      Layer.provide(frontend),
      Layer.provide(decodeErrorRemapLive),
      Layer.provide(rawRoutesLive),
      Layer.provide(apiLive),
      Layer.provide(scanServicesLive)
    ),
    () => true
  )
