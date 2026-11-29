import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { useControlsAutoHide } from './useControlsAutoHide'

function setup(isPlaying = true) {
  return renderHook(
    ({ playing }: { playing: boolean }) => useControlsAutoHide(playing),
    { initialProps: { playing: isPlaying } }
  )
}

function wait(milliseconds: number) {
  act(() => {
    vi.advanceTimersByTime(milliseconds)
  })
}

describe('useControlsAutoHide', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('hides the controls after a few idle seconds of playback', () => {
    const hook = setup()

    wait(2999)

    const before = hook.result.current.controlsVisible

    wait(1)

    expect([before, hook.result.current.controlsVisible]).toEqual([true, false])
  })

  it('brings them back on activity and restarts the delay', () => {
    const hook = setup()

    wait(3000)

    act(() => {
      hook.result.current.showControls()
    })

    const shown = hook.result.current.controlsVisible

    wait(2000)

    act(() => {
      hook.result.current.showControls()
    })

    wait(2000)

    const stillShown = hook.result.current.controlsVisible

    wait(1000)

    expect([shown, stillShown, hook.result.current.controlsVisible]).toEqual([
      true,
      true,
      false
    ])
  })

  it('keeps them up while paused', () => {
    const hook = setup(false)

    wait(10_000)

    expect(hook.result.current.controlsVisible).toEqual(true)
  })

  it('shows them for the usual delay after playback resumes', () => {
    const hook = setup()

    wait(3000)
    hook.rerender({ playing: false })
    hook.rerender({ playing: true })

    const resumed = hook.result.current.controlsVisible

    wait(3000)

    expect([resumed, hook.result.current.controlsVisible]).toEqual([
      true,
      false
    ])
  })

  it('keeps them up while the pointer rests on them, even without moving', () => {
    const hook = setup()

    act(() => {
      hook.result.current.onPointerOverControlsChange(true)
      hook.result.current.showControls()
    })

    wait(10_000)

    const whileOver = hook.result.current.controlsVisible

    act(() => {
      hook.result.current.onPointerOverControlsChange(false)
    })

    const justLeft = hook.result.current.controlsVisible

    wait(3000)

    expect([whileOver, justLeft, hook.result.current.controlsVisible]).toEqual([
      true,
      true,
      false
    ])
  })

  it('keeps them up while a menu is open', () => {
    const hook = setup()

    act(() => {
      hook.result.current.onMenuOpenChange(true)
    })

    wait(10_000)

    expect(hook.result.current.controlsVisible).toEqual(true)
  })

  it('hides them at once when the pointer leaves the player', () => {
    const hook = setup()

    act(() => {
      hook.result.current.onPointerLeavePlayer()
    })

    expect(hook.result.current.controlsVisible).toEqual(false)
  })

  it('keeps them up when the pointer leaves a paused player', () => {
    const hook = setup(false)

    act(() => {
      hook.result.current.onPointerLeavePlayer()
    })

    expect(hook.result.current.controlsVisible).toEqual(true)
  })
})
