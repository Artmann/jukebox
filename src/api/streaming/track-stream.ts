import { HttpServerRequest } from '@effect/platform'
import { Effect, Option, Stream } from 'effect'

import {
  streamActivity,
  type StreamActivityTracker
} from '../../services/stream-activity'
import { profileCookieName } from '../middleware/profile-effect'

// Counts `body` as an in-flight stream for `key` from the moment the server
// starts sending it until it ends, fails, or the client goes away (which
// interrupts the stream). A body that is never pulled is never counted as in
// flight, so the caller also touches the key when it answers the request.
export const trackStream = <A, E, R>(
  key: string,
  body: Stream.Stream<A, E, R>,
  tracker: StreamActivityTracker = streamActivity
): Stream.Stream<A, E, R> =>
  Stream.unwrapScoped(
    Effect.acquireRelease(
      Effect.sync(() => tracker.begin(key)),
      (end) => Effect.sync(end)
    ).pipe(Effect.as(body))
  )

// Who is watching, for keying direct-play streams: the client's address plus
// its profile cookie, so two profiles on one TV count as two viewers.
export const viewerIdentity = Effect.gen(function* () {
  const request = yield* HttpServerRequest.HttpServerRequest
  const address = Option.getOrElse(request.remoteAddress, () => 'unknown')
  const profile = request.cookies[profileCookieName] ?? 'none'

  return `${address}:${profile}`
})
