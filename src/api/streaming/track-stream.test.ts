import { Chunk, Effect, Fiber, Stream } from 'effect'
import { describe, expect, it } from 'vitest'

import { createStreamActivityTracker } from '../../services/stream-activity'

import { trackStream } from './track-stream'

function createTracker() {
  let current = 0

  const tracker = createStreamActivityTracker({
    activeWindowMs: 60_000,
    now: () => current
  })

  return {
    advancePastWindow: () => {
      current += 60_000
    },
    tracker
  }
}

describe('trackStream', () => {
  it('counts the stream while it is sent and releases it when it ends', async () => {
    const { advancePastWindow, tracker } = createTracker()
    const activeWhileSending: number[] = []

    const body = Stream.make(1, 2).pipe(
      Stream.tap(() =>
        Effect.sync(() => {
          advancePastWindow()
          activeWhileSending.push(tracker.countActive())
        })
      )
    )

    const sent = await Effect.runPromise(
      Stream.runCollect(trackStream('direct:movie-1:viewer', body, tracker))
    )

    advancePastWindow()

    expect({
      activeAfterEnd: tracker.countActive(),
      activeWhileSending,
      sent: Chunk.toArray(sent)
    }).toEqual({ activeAfterEnd: 0, activeWhileSending: [1, 1], sent: [1, 2] })
  })

  it('releases the stream when the client goes away mid-body', async () => {
    const { advancePastWindow, tracker } = createTracker()

    const activeBeforeInterrupt = await Effect.runPromise(
      Effect.gen(function* () {
        const fiber = yield* Effect.fork(
          Stream.runDrain(
            trackStream('direct:movie-1:viewer', Stream.never, tracker)
          )
        )

        yield* Effect.yieldNow()
        advancePastWindow()

        const active = tracker.countActive()

        yield* Fiber.interrupt(fiber)

        return active
      })
    )

    advancePastWindow()

    expect({
      activeAfterInterrupt: tracker.countActive(),
      activeBeforeInterrupt
    }).toEqual({ activeAfterInterrupt: 0, activeBeforeInterrupt: 1 })
  })
})
