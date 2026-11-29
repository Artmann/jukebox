import { act, renderHook } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import type Player from 'video.js/dist/types/player'

const navigate = vi.hoisted(() => vi.fn())
const toastMock = vi.hoisted(() => vi.fn())

vi.mock('react-router-dom', () => ({ useNavigate: () => navigate }))
vi.mock('sonner', () => ({ toast: toastMock }))

import type { Episode, Show } from '../lib/media'
import type { PlaybackTimeline } from '../lib/playback-timeline'
import { useUpNextCountdown } from './useUpNextCountdown'

type EventHandler = () => void

function createFakePlayer() {
  const handlers = new Map<string, EventHandler[]>()
  const media = { ended: false, paused: false }

  const each = (events: string | string[], apply: (event: string) => void) => {
    for (const event of typeof events === 'string' ? [events] : events) {
      apply(event)
    }
  }

  return {
    emit: (event: string) => {
      for (const handler of handlers.get(event) ?? []) {
        handler()
      }
    },
    ended: () => media.ended,
    isDisposed: () => false,
    media,
    off: (events: string | string[], handler: EventHandler) => {
      each(events, (event) => {
        handlers.set(
          event,
          (handlers.get(event) ?? []).filter((existing) => existing !== handler)
        )
      })
    },
    on: (events: string | string[], handler: EventHandler) => {
      each(events, (event) => {
        handlers.set(event, [...(handlers.get(event) ?? []), handler])
      })
    },
    paused: () => media.paused
  }
}

const show = { id: 7 } as Show
const nextEpisode = { id: 2 } as Episode

function setup({
  duration = 2700,
  hasNextEpisode = true
}: { duration?: number; hasNextEpisode?: boolean } = {}) {
  const player = createFakePlayer()
  let position = 0

  const timeline = {
    currentTime: () => position,
    duration: () => duration
  } as PlaybackTimeline

  const hook = renderHook(
    ({ episodeId }: { episodeId: number }) =>
      useUpNextCountdown({
        episodeId,
        episodeShow: show,
        isEpisode: true,
        nextEpisode: hasNextEpisode ? nextEpisode : null,
        player: player as unknown as Player,
        timeline
      }),
    { initialProps: { episodeId: 1 } }
  )

  const playTo = (seconds: number) => {
    position = seconds

    act(() => {
      player.emit('timeupdate')
    })
  }

  return { hook, player, playTo }
}

describe('useUpNextCountdown', () => {
  it('counts down in the final stretch of the file, measured on the timeline', () => {
    const { hook, playTo } = setup()

    playTo(2600)

    const before = hook.result.current.isCountingDown

    playTo(2660)

    expect([before, hook.result.current.isCountingDown]).toEqual([false, true])
  })

  it('stops counting when the viewer seeks back', () => {
    const { hook, playTo } = setup()

    playTo(2660)
    playTo(1200)

    expect(hook.result.current.isCountingDown).toEqual(false)
  })

  it('stays dismissed until the viewer rewinds, then offers again', () => {
    const { hook, playTo } = setup()

    playTo(2660)

    act(() => {
      hook.result.current.dismiss()
    })

    playTo(2680)

    const dismissed = hook.result.current.isCountingDown

    playTo(1200)
    playTo(2660)

    expect([dismissed, hook.result.current.isCountingDown]).toEqual([
      false,
      true
    ])
  })

  it('starts the next episode with nothing showing', () => {
    const { hook, playTo } = setup()

    playTo(2660)
    hook.rerender({ episodeId: 2 })

    expect(hook.result.current.isCountingDown).toEqual(false)
  })

  it('counts down when the episode ends', () => {
    const { hook, player } = setup({ duration: 0 })

    act(() => {
      player.emit('ended')
    })

    expect(hook.result.current.isCountingDown).toEqual(true)
  })

  it('reports a pause by the viewer', () => {
    const { hook, player } = setup()

    act(() => {
      player.media.paused = true
      player.emit('pause')
    })

    const paused = hook.result.current.isPaused

    act(() => {
      player.media.paused = false
      player.emit('play')
    })

    expect([paused, hook.result.current.isPaused]).toEqual([true, false])
  })

  it("doesn't treat the pause at the end of the episode as the viewer's", () => {
    const { hook, player } = setup()

    act(() => {
      player.media.ended = true
      player.media.paused = true
      player.emit('pause')
      player.emit('ended')
    })

    expect({
      isCountingDown: hook.result.current.isCountingDown,
      isPaused: hook.result.current.isPaused
    }).toEqual({ isCountingDown: true, isPaused: false })
  })

  it('goes back to the show after the last episode', () => {
    const { hook, player } = setup({ hasNextEpisode: false })

    act(() => {
      player.emit('ended')
    })

    expect({
      isCountingDown: hook.result.current.isCountingDown,
      navigations: navigate.mock.calls,
      toasts: toastMock.mock.calls
    }).toEqual({
      isCountingDown: false,
      navigations: [['/shows/7']],
      toasts: [["You've finished all episodes."]]
    })
  })
})
