import { readFileSync } from 'fs'

import { HttpServer } from '@effect/platform'
import { Effect, Layer } from 'effect'

import { DatabaseLive } from './database/layer'
import { makeHttpAppLive } from './http/app'
import { getHttpPort, HttpServerLive } from './http/server'
import { staticFilesLive } from './http/static'
import { viteDevLive } from './http/vite-proxy'
import {
  shouldExitOnStdinClose,
  waitForStreamClose
} from './lib/parent-shutdown'
import { getPackageJsonPath, isCompiledExecutable } from './runtime-paths'
import { TelemetryDatabaseLive } from './telemetry/layer'
import { TelemetryRetention } from './telemetry/retention'
import { TelemetrySettings } from './telemetry/settings'
import { makeSqliteTracer } from './telemetry/tracer'
import { TelemetryWriter } from './telemetry/writer'

// Declared like `src/database/index.ts` so the Node build (vitest, tsc) never
// depends on Bun's ambient global types.
declare const Bun: unknown

// A compiled `bun build --compile` executable has no notion of a dev mode —
// vite and its plugins are not bundled — so default NODE_ENV to production
// before any check reads it. This mirrors the `bin/jukebox-media-server.js`
// launcher used by the npm distribution.
if (isCompiledExecutable()) {
  process.env.NODE_ENV = process.env.NODE_ENV ?? 'production'
}

const port = getHttpPort()

// `JUKEBOX_BUILD_VERSION` is replaced at build time by
// `scripts/build-executable.ts` via `bun build --define` so compiled binaries
// don't need to read package.json off disk at runtime.
declare const JUKEBOX_BUILD_VERSION: string | undefined

function readPackageVersion(): string {
  if (
    typeof JUKEBOX_BUILD_VERSION === 'string' &&
    JUKEBOX_BUILD_VERSION.length > 0
  ) {
    return JUKEBOX_BUILD_VERSION
  }

  try {
    const content = JSON.parse(readFileSync(getPackageJsonPath(), 'utf-8')) as {
      name?: string
      version?: string
    }

    if (content.name === 'jukebox-media-server' && content.version) {
      return content.version
    }
  } catch {
    // fall through to 'unknown'
  }

  return 'unknown'
}

const version = readPackageVersion()

function printWelcome(boundPort: number) {
  const url = `http://localhost:${boundPort}`
  const bold = '\x1b[1m'
  const cyan = '\x1b[36m'
  const dim = '\x1b[2m'
  const reset = '\x1b[0m'

  const lines = [
    '',
    `  ${bold}Jukebox${reset} ${dim}v${version}${reset}`,
    '',
    `  ${cyan}➜${reset}  Open ${cyan}${url}${reset} in your browser`,
    `  ${dim}Press Ctrl+C to stop${reset}`,
    ''
  ]

  console.log(lines.join('\n'))
}

// Print the welcome banner only after the HTTP server layer is running, so the
// advertised URL is actually accepting connections.
const welcomeLayer = Layer.effectDiscard(
  Effect.flatMap(HttpServer.HttpServer, () =>
    Effect.sync(() => printWelcome(port))
  )
)

// Dev mode proxies non-/api requests to a Vite server it owns; production
// serves the built client assets with an index.html SPA fallback.
const isDevelopment = process.env.NODE_ENV !== 'production'

const frontendLayer = isDevelopment ? viteDevLive : staticFilesLive

// Installs the local SQLite tracer for the whole runtime. Built from the shared
// TelemetryWriter so every span this app records — and every frontend span the
// ingest endpoint receives — lands in the same batched buffer.
const telemetryTracerLive = Layer.unwrapEffect(
  Effect.map(TelemetryWriter, (writer) =>
    Layer.setTracer(makeSqliteTracer(writer.enqueue))
  )
)

// The assembled HttpApi (all 14 groups), the raw streaming routes, and the
// frontend served on the dual-runtime server layer. The scan services inside
// makeHttpAppLive run crash recovery and arm the scheduler as part of their
// scoped build, and stop cleanly on shutdown — this is the boot work the old
// Hono server did explicitly.
//
// The telemetry layers are provided below the app so the tracer is installed for
// every request, the writer's flush fiber and retention purge run for the app's
// lifetime, and TelemetryWriter.Default is memoized into the single instance the
// tracer and the ingest endpoint both share.
const mainLayer = Layer.mergeAll(
  makeHttpAppLive(frontendLayer),
  welcomeLayer,
  TelemetryRetention.Default
).pipe(
  Layer.provide(telemetryTracerLive),
  Layer.provide(TelemetryWriter.Default),
  Layer.provide(TelemetrySettings.Default),
  Layer.provide(TelemetryDatabaseLive),
  Layer.provide(DatabaseLive),
  Layer.provide(HttpServerLive)
)

// When the desktop launcher owns this process, closing stdin is its request
// to shut down. Racing against it interrupts the app exactly like SIGTERM.
const program = shouldExitOnStdinClose()
  ? Effect.raceFirst(Layer.launch(mainLayer), waitForStreamClose())
  : Layer.launch(mainLayer)

// `runMain` installs SIGINT/SIGTERM handling and interrupts the layer's
// finalizers on shutdown, so no manual `process.on` handlers are needed. The
// runtime is picked with the same literal-import pattern as the platform layer
// so `bun build --compile` can discover both modules.
if (typeof Bun !== 'undefined') {
  const { BunRuntime } = await import('@effect/platform-bun')

  BunRuntime.runMain(program)
} else {
  const { NodeRuntime } = await import('@effect/platform-node')

  NodeRuntime.runMain(program)
}
