import { HttpApiEndpoint, HttpApiGroup } from '@effect/platform'
import { Schema } from 'effect'

import { ForbiddenWire } from '../errors'

export const LauncherActivityResponse = Schema.Struct({
  activeStreams: Schema.Int.pipe(Schema.nonNegative())
})

export type LauncherActivityResponse = typeof LauncherActivityResponse.Type

// Polled by the desktop launcher (a separate tray app on the same machine)
// before it applies an update, so it never restarts the server while someone
// is watching. There is no login: the launcher has no session. Instead the
// handler only answers loopback requests, and everyone else gets 403.
export const launcherGroup = HttpApiGroup.make('launcher').add(
  HttpApiEndpoint.get('getActivity', '/launcher/activity')
    .addSuccess(LauncherActivityResponse)
    .addError(ForbiddenWire)
)
