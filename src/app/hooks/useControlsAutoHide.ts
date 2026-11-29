import { useEffect, useReducer, useRef, useState } from 'react'

import {
  areControlsHeld,
  areControlsVisible,
  controlsHideDelayMs,
  controlsVisibilityReducer,
  initialControlsVisibilityState
} from '../lib/controls-visibility'

interface ControlsAutoHideResult {
  controlsVisible: boolean
  /** Attach to the controls' menus, which hold the controls while open. */
  onMenuOpenChange: (isOpen: boolean) => void
  /** Attach to the controls bar's pointer enter and leave. */
  onPointerOverControlsChange: (isOver: boolean) => void
  /** Attach to the player's pointer leave, which hides the controls at once. */
  onPointerLeavePlayer: () => void
  /** Wire to mouse movement and hotkeys so any interaction reveals them. */
  showControls: () => void
}

/**
 * Runs the controls' visibility state machine (see controls-visibility.ts).
 * The controls hide after a few seconds without activity during playback,
 * and stay up while the video is paused, the pointer is over them, or one of
 * their menus is open.
 */
export function useControlsAutoHide(
  isPlaying: boolean
): ControlsAutoHideResult {
  const [isMenuOpen, setIsMenuOpen] = useState(false)
  const [isPointerOverControls, setIsPointerOverControls] = useState(false)
  const [state, dispatch] = useReducer(
    controlsVisibilityReducer,
    initialControlsVisibilityState
  )
  const hideTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null)

  const isHeld = areControlsHeld({
    isMenuOpen,
    isPaused: !isPlaying,
    isPointerOverControls
  })

  // The holds come from props and state, so they're folded in during render
  // rather than in an effect that would paint one stale frame first.
  if (isHeld !== state.isHeld) {
    dispatch({ type: 'held-changed', isHeld })
  }

  const clearHideTimer = () => {
    if (hideTimerRef.current !== null) {
      clearTimeout(hideTimerRef.current)
      hideTimerRef.current = null
    }
  }

  const armHideTimer = () => {
    clearHideTimer()

    hideTimerRef.current = setTimeout(() => {
      hideTimerRef.current = null
      dispatch({ type: 'idle' })
    }, controlsHideDelayMs)
  }

  // Letting go of a hold starts the idle countdown; taking one stops it.
  useEffect(() => {
    if (isHeld) {
      return
    }

    hideTimerRef.current = setTimeout(() => {
      hideTimerRef.current = null
      dispatch({ type: 'idle' })
    }, controlsHideDelayMs)

    return () => {
      if (hideTimerRef.current !== null) {
        clearTimeout(hideTimerRef.current)
        hideTimerRef.current = null
      }
    }
  }, [isHeld])

  const showControls = () => {
    dispatch({ type: 'activity' })

    if (!isHeld) {
      armHideTimer()
    }
  }

  const onPointerLeavePlayer = () => {
    clearHideTimer()
    dispatch({ type: 'pointer-left' })
  }

  return {
    controlsVisible: areControlsVisible(state),
    onMenuOpenChange: setIsMenuOpen,
    onPointerLeavePlayer,
    onPointerOverControlsChange: setIsPointerOverControls,
    showControls
  }
}
