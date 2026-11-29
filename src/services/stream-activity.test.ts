import { describe, expect, it } from 'vitest'

import { createStreamActivityTracker } from './stream-activity'

function createClock(start = 1_000_000) {
  let current = start

  return {
    advance: (milliseconds: number) => {
      current += milliseconds
    },
    now: () => current
  }
}

describe('createStreamActivityTracker', () => {
  it('counts nothing before any stream is recorded', () => {
    const tracker = createStreamActivityTracker()

    expect({ activeStreams: tracker.countActive() }).toEqual({
      activeStreams: 0
    })
  })

  it('counts a touched stream until the activity window passes', () => {
    const clock = createClock()
    const tracker = createStreamActivityTracker({
      activeWindowMs: 60_000,
      now: clock.now
    })

    tracker.touch('transcode:movie-1:1')
    clock.advance(59_999)

    const withinWindow = tracker.countActive()

    clock.advance(1)

    expect({ afterWindow: tracker.countActive(), withinWindow }).toEqual({
      afterWindow: 0,
      withinWindow: 1
    })
  })

  it('keeps counting an in-flight stream however long it runs', () => {
    const clock = createClock()
    const tracker = createStreamActivityTracker({
      activeWindowMs: 60_000,
      now: clock.now
    })

    const end = tracker.begin('direct:movie-1:127.0.0.1:1')

    clock.advance(2 * 60 * 60 * 1000)

    const whileInFlight = tracker.countActive()

    end()
    clock.advance(59_999)

    const justAfterEnd = tracker.countActive()

    clock.advance(1)

    expect({
      afterWindow: tracker.countActive(),
      justAfterEnd,
      whileInFlight
    }).toEqual({ afterWindow: 0, justAfterEnd: 1, whileInFlight: 1 })
  })

  it('counts several requests for one stream key as one stream', () => {
    const tracker = createStreamActivityTracker()

    tracker.begin('direct:movie-1:127.0.0.1:1')
    tracker.begin('direct:movie-1:127.0.0.1:1')
    tracker.touch('direct:movie-1:127.0.0.1:1')
    tracker.touch('transcode:episode-4:2')

    expect({ activeStreams: tracker.countActive() }).toEqual({
      activeStreams: 2
    })
  })

  it('keeps a stream in flight until its last request ends', () => {
    const clock = createClock()
    const tracker = createStreamActivityTracker({
      activeWindowMs: 60_000,
      now: clock.now
    })

    const endFirst = tracker.begin('direct:movie-1:127.0.0.1:1')
    const endSecond = tracker.begin('direct:movie-1:127.0.0.1:1')

    endFirst()
    endFirst()
    clock.advance(10 * 60_000)

    const oneStillInFlight = tracker.countActive()

    endSecond()
    clock.advance(60_000)

    expect({
      afterBothEnded: tracker.countActive(),
      oneStillInFlight
    }).toEqual({ afterBothEnded: 0, oneStillInFlight: 1 })
  })
})
