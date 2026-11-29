import { PassThrough } from 'stream'

import { Effect, Exit, Fiber } from 'effect'
import { describe, expect, it } from 'vitest'

import { shouldExitOnStdinClose, waitForStreamClose } from './parent-shutdown'

describe('shouldExitOnStdinClose', () => {
  it('is enabled only when the variable is 1', () => {
    expect([
      shouldExitOnStdinClose({ JUKEBOX_EXIT_ON_STDIN_CLOSE: '1' }),
      shouldExitOnStdinClose({ JUKEBOX_EXIT_ON_STDIN_CLOSE: '0' }),
      shouldExitOnStdinClose({})
    ]).toEqual([true, false, false])
  })
})

describe('waitForStreamClose', () => {
  it('completes when the stream ends', async () => {
    const stream = new PassThrough()
    const fiber = Effect.runFork(waitForStreamClose(stream))

    stream.end()

    const exit = await Effect.runPromise(Fiber.await(fiber))

    expect(exit).toEqual(Exit.void)
  })

  it('keeps waiting while the stream is open', async () => {
    const stream = new PassThrough()
    const fiber = Effect.runFork(waitForStreamClose(stream))

    stream.write('ignored')

    const result = await Effect.runPromise(
      Fiber.await(fiber).pipe(Effect.timeout('50 millis'), Effect.option)
    )

    expect(result._tag).toEqual('None')

    await Effect.runPromise(Fiber.interrupt(fiber))

    expect(stream.listenerCount('end')).toEqual(0)
  })
})
