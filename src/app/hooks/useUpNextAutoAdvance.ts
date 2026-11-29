import { useEffect, useEffectEvent, useRef, type RefObject } from 'react'

// 9s fill + 1s hold = 10s total from the countdown starting to transition.
const holdMs = 1000

interface UpNextAutoAdvanceOptions {
  countdownSeconds: number
  // Freezes the countdown where it is, for as long as the viewer has the
  // episode paused.
  isPaused: boolean
  onAdvance: () => void
}

interface UpNextAutoAdvanceResult {
  /** Advances immediately (for the "Next episode" button), at most once. */
  advance: () => void
  /** Attach to the element that animates the countdown fill bar. */
  fillRef: RefObject<HTMLSpanElement | null>
}

/**
 * Runs the up-next countdown from mount: animates the fill bar and fires
 * `onAdvance` once when the countdown (plus a short hold) elapses. Pausing
 * freezes both the bar and the time left; unmounting cancels it. `onAdvance`
 * is read through an effect event so a new callback identity during the
 * countdown doesn't cancel the animation and auto-fire timeout — that bug made
 * the bar appear frozen and auto-advance never fire.
 */
export function useUpNextAutoAdvance({
  countdownSeconds,
  isPaused,
  onAdvance
}: UpNextAutoAdvanceOptions): UpNextAutoAdvanceResult {
  const animationRef = useRef<Animation | null>(null)
  const fillRef = useRef<HTMLSpanElement>(null)
  const firedRef = useRef(false)
  // How long is left once the countdown has been paused at least once.
  const remainingMsRef = useRef<number | null>(null)

  const fireAdvance = useEffectEvent(() => {
    if (firedRef.current) {
      return
    }

    firedRef.current = true
    onAdvance()
  })

  useEffect(() => {
    const fillElement = fillRef.current

    if (!fillElement) {
      return
    }

    const animation = fillElement.animate(
      [{ transform: 'scaleX(0)' }, { transform: 'scaleX(1)' }],
      {
        duration: countdownSeconds * 1000,
        easing: 'linear',
        fill: 'forwards'
      }
    )

    animationRef.current = animation
    remainingMsRef.current = null

    return () => {
      animation.cancel()
      animationRef.current = null
    }
  }, [countdownSeconds])

  useEffect(() => {
    const animation = animationRef.current
    // A finished bar is in its hold. Pausing or playing it again would
    // rewind it to empty.
    const isFilling = animation !== null && animation.playState !== 'finished'

    if (isPaused) {
      if (isFilling) {
        animation.pause()
      }

      return
    }

    if (isFilling) {
      animation.play()
    }

    const remainingMs =
      remainingMsRef.current ?? countdownSeconds * 1000 + holdMs
    const resumedAt = Date.now()

    const timeout = setTimeout(() => {
      fireAdvance()
    }, remainingMs)

    return () => {
      clearTimeout(timeout)
      remainingMsRef.current = Math.max(
        0,
        remainingMs - (Date.now() - resumedAt)
      )
    }
  }, [countdownSeconds, isPaused])

  const advance = () => {
    if (firedRef.current) {
      return
    }

    firedRef.current = true
    onAdvance()
  }

  return { advance, fillRef }
}
