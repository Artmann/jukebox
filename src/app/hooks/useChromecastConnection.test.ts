import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

const toastError = vi.hoisted(() => vi.fn())

vi.mock('sonner', () => ({ toast: { error: toastError } }))

import type { ChromeCastWindow } from '../lib/chromecast'
import { useChromecastConnection } from './useChromecastConnection'

type Handler = () => void

function installFakeCast() {
  const handlers = new Map<string, Handler[]>()
  const remote = { currentTime: 0, duration: 0, isConnected: false }

  const deferred = () => {
    let resolve: () => void = () => {}
    let reject: (error: unknown) => void = () => {}

    const promise = new Promise<void>((onResolve, onReject) => {
      resolve = onResolve
      reject = onReject
    })

    return { promise, reject, resolve }
  }

  const pendingSession = deferred()
  const pendingLoad = deferred()

  const session = {
    loadMedia: vi.fn(() => pendingLoad.promise)
  }

  const context = {
    endCurrentSession: vi.fn(),
    getCurrentSession: () => session,
    requestSession: vi.fn(() => pendingSession.promise)
  }

  const emit = (event: string) => {
    for (const handler of handlers.get(event) ?? []) {
      handler()
    }
  }

  const wnd = window as unknown as ChromeCastWindow

  wnd.cast = {
    framework: {
      CastContext: { getInstance: () => context },
      CastContextEventType: { CAST_STATE_CHANGED: 'caststatechanged' },
      RemotePlayer: class {
        currentTime = remote.currentTime
        duration = remote.duration
        isConnected = remote.isConnected

        constructor() {
          return remote
        }
      },
      RemotePlayerController: class {
        addEventListener(event: string, handler: Handler) {
          handlers.set(event, [...(handlers.get(event) ?? []), handler])
        }

        removeEventListener(event: string, handler: Handler) {
          handlers.set(
            event,
            (handlers.get(event) ?? []).filter(
              (existing) => existing !== handler
            )
          )
        }
      },
      RemotePlayerEventType: {
        CURRENT_TIME_CHANGED: 'currentTimeChanged',
        IS_CONNECTED_CHANGED: 'isConnectedChanged'
      }
    }
  }

  wnd.chrome = {
    cast: {
      AutoJoinPolicy: { ORIGIN_SCOPED: 'origin_scoped' },
      media: {
        LoadRequest: class {
          currentTime?: number

          constructor(public mediaInfo: unknown) {}
        },
        MediaInfo: class {
          constructor(
            public contentId: string,
            public contentType: string
          ) {}
        }
      }
    }
  }

  const setConnected = (isConnected: boolean, currentTime = 0) => {
    remote.isConnected = isConnected
    remote.currentTime = currentTime
    emit('isConnectedChanged')
  }

  return {
    context,
    pendingLoad,
    pendingSession,
    setConnected
  }
}

const media = () => ({
  currentTime: 600,
  streamUrl: 'http://localhost/api/stream/1',
  title: 'Movie'
})

function setup() {
  const cast = installFakeCast()
  const onRemoteDisconnected = vi.fn()

  const hook = renderHook(() =>
    useChromecastConnection({
      onRemoteDisconnected,
      onRemoteTimeChanged: () => {}
    })
  )

  return { cast, hook, onRemoteDisconnected }
}

describe('useChromecastConnection', () => {
  beforeEach(() => {
    toastError.mockClear()
  })

  afterEach(() => {
    const wnd = window as unknown as ChromeCastWindow

    delete wnd.cast
    delete wnd.chrome
  })

  it('casts once the device is chosen and the video is loaded', async () => {
    const { cast, hook } = setup()

    let started: Promise<boolean> = Promise.resolve(false)

    act(() => {
      started = hook.result.current.startCasting(media)
    })

    const whilePicking = hook.result.current.phase

    await act(async () => {
      cast.pendingSession.resolve()
      cast.setConnected(true)
      cast.pendingLoad.resolve()
      await started
    })

    expect({
      phase: hook.result.current.phase,
      started: await started,
      whilePicking
    }).toEqual({ phase: 'casting', started: true, whilePicking: 'connecting' })
  })

  it('opens only one picker for a double click', async () => {
    const { cast, hook } = setup()

    let second: Promise<boolean> = Promise.resolve(true)

    act(() => {
      void hook.result.current.startCasting(media)
    })

    act(() => {
      second = hook.result.current.startCasting(media)
    })

    expect({
      requests: cast.context.requestSession.mock.calls.length,
      second: await second
    }).toEqual({ requests: 1, second: false })
  })

  it('says nothing when the viewer closes the picker', async () => {
    const { cast, hook } = setup()

    await act(async () => {
      const started = hook.result.current.startCasting(media)

      cast.pendingSession.reject('cancel')
      await started
    })

    expect({
      phase: hook.result.current.phase,
      toasts: toastError.mock.calls
    }).toEqual({ phase: 'idle', toasts: [] })
  })

  it("explains when the device can't be reached", async () => {
    const { cast, hook } = setup()

    vi.spyOn(console, 'warn').mockImplementation(() => {})

    await act(async () => {
      const started = hook.result.current.startCasting(media)

      cast.pendingSession.reject('receiver_unavailable')
      await started
    })

    expect({
      phase: hook.result.current.phase,
      toasts: toastError.mock.calls
    }).toEqual({
      phase: 'idle',
      toasts: [
        [
          "Chromecast couldn't reach Jukebox. Make sure your device is on the same network."
        ]
      ]
    })
  })

  it('ends the session when the video fails to load on the device', async () => {
    const { cast, hook } = setup()

    vi.spyOn(console, 'warn').mockImplementation(() => {})

    await act(async () => {
      const started = hook.result.current.startCasting(media)

      cast.pendingSession.resolve()
      cast.setConnected(true)
      cast.pendingLoad.reject(new Error('LOAD_FAILED'))
      await started
    })

    expect({
      ended: cast.context.endCurrentSession.mock.calls,
      phase: hook.result.current.phase,
      toasts: toastError.mock.calls
    }).toEqual({
      ended: [[true]],
      phase: 'idle',
      toasts: [
        [
          "The Chromecast couldn't play this video. Try casting again, or keep watching here."
        ]
      ]
    })
  })

  it('stops casting and resumes here from where the device was', () => {
    const { cast, hook, onRemoteDisconnected } = setup()

    act(() => {
      cast.setConnected(true)
    })

    act(() => {
      hook.result.current.stopCasting()
    })

    act(() => {
      cast.setConnected(false, 1234)
    })

    expect({
      ended: cast.context.endCurrentSession.mock.calls,
      phase: hook.result.current.phase,
      resumedAt: onRemoteDisconnected.mock.calls
    }).toEqual({ ended: [[true]], phase: 'idle', resumedAt: [[1234]] })
  })
})
