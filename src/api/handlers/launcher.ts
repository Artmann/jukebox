import { HttpApiBuilder, HttpServerRequest } from '@effect/platform'
import { Effect, Option } from 'effect'

import { streamActivity } from '../../services/stream-activity'
import { jukeboxApi } from '../contract'
import { Forbidden } from '../contract/errors'

const loopbackAddresses = new Set(['127.0.0.1', '::1', '::ffff:127.0.0.1'])

export const forbiddenMessage =
  'This endpoint is only available from the machine running Jukebox. Send the request to 127.0.0.1 or localhost on that machine.'

// Only the socket's own address counts. Forwarding headers are ignored on
// purpose: any client can set them, and the launcher always connects
// directly. A request whose address is unknown is refused.
export function isLoopbackAddress(address: Option.Option<string>): boolean {
  return Option.match(address, {
    onNone: () => false,
    onSome: (value) => loopbackAddresses.has(value)
  })
}

// Polled about once a minute, so it stays off the tracing path (see
// tracingMiddleware in src/http/app.ts) and only reads the in-memory tracker.
export const launcherHandlersLive = HttpApiBuilder.group(
  jukeboxApi,
  'launcher',
  (handlers) =>
    handlers.handle('getActivity', () =>
      Effect.gen(function* () {
        const request = yield* HttpServerRequest.HttpServerRequest

        if (!isLoopbackAddress(request.remoteAddress)) {
          return yield* Effect.fail(
            new Forbidden({ message: forbiddenMessage })
          )
        }

        return { activeStreams: streamActivity.countActive() }
      })
    )
)
