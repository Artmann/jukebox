import invariant from 'tiny-invariant'

// Counts the playback streams that are currently delivering media to a
// client, so the desktop launcher can hold an update back while someone is
// watching (GET /api/launcher/activity).
//
// What "active" means: a stream is active while at least one of its requests
// is in flight (a body is still being sent), or while its most recent request
// started or finished less than `activeWindowMs` (60 seconds) ago.
//
// Neither signal is enough on its own:
//
// - Direct play is one long Range request per buffer refill. While the player
//   reads, the request is in flight, which no time window could cover for a
//   whole film. Between refills nothing is in flight at all.
// - HLS transcodes are a series of short segment requests a few seconds apart,
//   so there is almost never a request in flight, but there is always a recent
//   one while the video plays.
//
// The window bridges the gaps between requests and is shorter than any
// sensible update delay. A paused player stops requesting, so it stops counting
// a minute later. The transcoder's own session map can't answer this: it keeps
// sessions for 30 minutes after their last request and knows nothing about
// direct play.
//
// Streams are keyed by viewer and file (see the callers), not by request, so a
// player that opens several Range requests for one file counts once.
//
// The state is in memory on purpose. It describes this process only, it is
// read every minute or so, and counting it must not touch the database.

export interface StreamActivityTracker {
  // Records that a request for `key` started streaming. Call the returned
  // function exactly once when the response body ends, however it ends.
  begin: (key: string) => () => void
  countActive: () => number
  // Records a request for `key` that finished without a long-lived body.
  touch: (key: string) => void
}

interface StreamEntry {
  inFlight: number
  lastActivityAt: number
}

export interface StreamActivityOptions {
  activeWindowMs?: number
  now?: () => number
}

export const defaultActiveWindowMs = 60 * 1000

export function createStreamActivityTracker({
  activeWindowMs = defaultActiveWindowMs,
  now = Date.now
}: StreamActivityOptions = {}): StreamActivityTracker {
  const entries = new Map<string, StreamEntry>()

  const entryFor = (key: string): StreamEntry => {
    const existing = entries.get(key)

    if (existing) {
      return existing
    }

    const created = { inFlight: 0, lastActivityAt: now() }

    entries.set(key, created)

    return created
  }

  const touch = (key: string): void => {
    entryFor(key).lastActivityAt = now()
  }

  const begin = (key: string): (() => void) => {
    const entry = entryFor(key)
    let isEnded = false

    entry.inFlight += 1
    entry.lastActivityAt = now()

    return () => {
      if (isEnded) {
        return
      }

      isEnded = true

      invariant(
        entry.inFlight > 0,
        `Stream ${key} ended more often than it began`
      )

      entry.inFlight -= 1
      entry.lastActivityAt = now()
    }
  }

  // Also forgets idle streams, so the map only ever holds recent viewers.
  const countActive = (): number => {
    const currentTime = now()
    let active = 0

    for (const [key, entry] of entries) {
      const isRecent = currentTime - entry.lastActivityAt < activeWindowMs

      if (entry.inFlight > 0 || isRecent) {
        active += 1

        continue
      }

      entries.delete(key)
    }

    return active
  }

  return { begin, countActive, touch }
}

// The one tracker the streaming routes record into and the launcher endpoint
// reads, shared the same way the transcoder shares its session map.
export const streamActivity = createStreamActivityTracker()
