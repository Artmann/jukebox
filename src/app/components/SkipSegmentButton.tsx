import { ChevronsRight } from 'lucide-react'

import { skipSegmentLabels, type SkipSegment } from '../lib/skip-segments'

interface SkipSegmentButtonProps {
  onSkip: (segment: SkipSegment) => void
  segment: SkipSegment
}

/**
 * "Skip Intro", "Skip Recap" and friends. Stays on screen for as long as the
 * playhead is inside the segment, even while the rest of the controls are
 * hidden, so it can be found without moving the mouse.
 */
export function SkipSegmentButton({ onSkip, segment }: SkipSegmentButtonProps) {
  return (
    <button
      className="absolute bottom-32 right-8 z-30 flex items-center gap-2 rounded-md border border-white/40 bg-black/60 px-5 py-3 text-base font-semibold text-white backdrop-blur-sm transition-colors hover:bg-white hover:text-black focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
      onClick={(event) => {
        // Keep the click (and a later Space press) from reaching the player.
        event.currentTarget.blur()
        onSkip(segment)
      }}
      type="button"
    >
      {skipSegmentLabels[segment.type]}
      <ChevronsRight className="size-5" />
    </button>
  )
}
