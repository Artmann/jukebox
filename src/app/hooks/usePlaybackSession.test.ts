import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type Player from 'video.js/dist/types/player'

const toastError = vi.hoisted(() => vi.fn())
const fetchSeekStart = vi.hoisted(() => vi.fn())

vi.mock('sonner', () => ({ toast: { error: toastError } }))
vi.mock('../lib/seek-start', () => ({ fetchSeekStart }))

import {
  mediaFailedMessage,
  seekRestartFailedMessage
} from '../lib/playback-session'
import { usePlaybackSession } from './usePlaybackSession'

type EventHandler = () => void

function createFakePlayer() {
  const handlers = new Map<string, EventHandler[]>()

  const on = (event: string, handler: EventHandler) => {
    handlers.set(event, [...(handlers.get(event) ?? []), handler])
  }

  return {
    emit: (event: string) => {
      for (const handler of handlers.get(event) ?? []) {
        handler()
      }
    },
    isDisposed: () => false,
    off: (event: string, handler: EventHandler) => {
      handlers.set(
        event,
        (handlers.get(event) ?? []).filter((existing) => existing !== handler)
      )
    },
    on,
    one: on,
    pause: vi.fn(),
    play: vi.fn(() => Promise.resolve())
  }
}

function setup() {
  const player = createFakePlayer()

  const hook = renderHook(
    ({ mediaKey }: { mediaKey: string }) =>
      usePlaybackSession({
        fileId: 'file-1',
        mediaKey,
        player: player as unknown as Player
      }),
    { initialProps: { mediaKey: 'episode-1' } }
  )

  const snapshot = () => ({
    attempt: hook.result.current.attempt,
    isCovered: hook.result.current.isCovered,
    startSeconds: hook.result.current.startSeconds
  })

  return { hook, player, snapshot }
}

async function restartAt(
  hook: ReturnType<typeof setup>['hook'],
  seconds: number
) {
  await act(async () => {
    hook.result.current.restartAt(seconds)

    await Promise.resolve()
  })
}

function failureMessages(): unknown[] {
  return toastError.mock.calls.map((call: unknown[]) => call[0])
}

function retryFromLastToast() {
  const options = toastError.mock.calls.at(-1)?.[1] as {
    action: { label: string; onClick: () => void }
  }

  act(() => {
    options.action.onClick()
  })
}

beforeEach(() => {
  vi.useFakeTimers()

  fetchSeekStart.mockImplementation((_fileId: string, seconds: number) =>
    Promise.resolve(seconds - 6)
  )
})

afterEach(() => {
  vi.useRealTimers()
  toastError.mockReset()
  fetchSeekStart.mockReset()
})

describe('usePlaybackSession', () => {
  it('shows the first source without a cover', () => {
    const { snapshot } = setup()

    expect(snapshot()).toEqual({ attempt: 0, isCovered: false, startSeconds: 0 })
  })

  it('covers the player from a seek restart until the new session plays', async () => {
    const { hook, player, snapshot } = setup()

    act(() => {
      player.emit('playing')
    })

    await restartAt(hook, 1800)

    const whileStarting = snapshot()

    act(() => {
      player.emit('playing')
    })

    expect([whileStarting, snapshot()]).toEqual([
      { attempt: 1, isCovered: true, startSeconds: 1794 },
      { attempt: 1, isCovered: false, startSeconds: 1794 }
    ])
  })

  it('lifts the cover and offers a retry when the restarted session errors', async () => {
    const { hook, player, snapshot } = setup()

    await restartAt(hook, 1800)

    act(() => {
      player.emit('error')
    })

    expect({
      messages: failureMessages(),
      pauses: player.pause.mock.calls.length,
      session: snapshot()
    }).toEqual({
      messages: [seekRestartFailedMessage],
      pauses: 1,
      session: { attempt: 1, isCovered: false, startSeconds: 1794 }
    })
  })

  it('gives up on a restarted session that never starts playing', async () => {
    const { hook, snapshot } = setup()

    await restartAt(hook, 1800)

    act(() => {
      vi.advanceTimersByTime(19999)
    })

    const justBefore = { ...snapshot(), toasts: toastError.mock.calls.length }

    act(() => {
      vi.advanceTimersByTime(1)
    })

    expect([
      justBefore,
      { ...snapshot(), toasts: toastError.mock.calls.length }
    ]).toEqual([
      { attempt: 1, isCovered: true, startSeconds: 1794, toasts: 0 },
      { attempt: 1, isCovered: false, startSeconds: 1794, toasts: 1 }
    ])
  })

  it('does not time a session that started playing', async () => {
    const { hook, player } = setup()

    await restartAt(hook, 1800)

    act(() => {
      player.emit('playing')
    })

    act(() => {
      vi.advanceTimersByTime(60000)
    })

    expect(toastError.mock.calls).toEqual([])
  })

  it('retries the same position as a new attempt that plays', async () => {
    const { hook, player, snapshot } = setup()

    await restartAt(hook, 1800)

    act(() => {
      player.emit('error')
    })

    retryFromLastToast()

    const retrying = snapshot()

    act(() => {
      player.emit('loadedmetadata')
    })

    expect({ plays: player.play.mock.calls.length, retrying }).toEqual({
      plays: 1,
      retrying: { attempt: 2, isCovered: true, startSeconds: 1794 }
    })
  })

  it('times the retry afresh', async () => {
    const { hook, player } = setup()

    await restartAt(hook, 1800)

    act(() => {
      player.emit('error')
    })

    retryFromLastToast()

    act(() => {
      vi.advanceTimersByTime(20000)
    })

    expect(toastError.mock.calls.length).toEqual(2)
  })

  it('starts the next episode at the beginning, covered, and explains a failure', async () => {
    const { hook, player, snapshot } = setup()

    await restartAt(hook, 1800)

    act(() => {
      player.emit('playing')
    })

    act(() => {
      hook.result.current.beginSwitch()
    })

    const switching = snapshot()

    hook.rerender({ mediaKey: 'episode-2' })

    const adopted = snapshot()

    act(() => {
      player.emit('error')
    })

    expect({
      adopted,
      failed: snapshot(),
      messages: failureMessages(),
      switching
    }).toEqual({
      adopted: { attempt: 1, isCovered: true, startSeconds: 0 },
      failed: { attempt: 1, isCovered: false, startSeconds: 0 },
      messages: [mediaFailedMessage],
      switching: { attempt: 1, isCovered: true, startSeconds: 1794 }
    })
  })

  it('ignores a keyframe lookup that answers after the episode changed', async () => {
    const { hook, snapshot } = setup()
    let answer: (seconds: number) => void = () => {}

    fetchSeekStart.mockImplementation(
      () =>
        new Promise<number>((resolve) => {
          answer = resolve
        })
    )

    act(() => {
      hook.result.current.restartAt(1800)
    })

    hook.rerender({ mediaKey: 'episode-2' })

    await act(async () => {
      answer(1794)

      await Promise.resolve()
    })

    expect(snapshot()).toEqual({ attempt: 0, isCovered: true, startSeconds: 0 })
  })

  it('says nothing about an error once the session is playing', () => {
    const { player } = setup()

    act(() => {
      player.emit('playing')
    })

    act(() => {
      player.emit('error')
    })

    expect(toastError.mock.calls).toEqual([])
  })
})
