import { useEffect, useEffectEvent, useRef } from 'react'
import { toast } from 'sonner'
import type Player from 'video.js/dist/types/player'

import type { PlaybackTimeline } from '../lib/playback-timeline'
import {
  activeSkipSegment,
  skipSegmentEnd,
  type SkipSegment
} from '../lib/skip-segments'

interface AutoSkipIntroOptions {
  enabled: boolean
  mediaKey: string | null
  player: Player | null
  segments: ReadonlyArray<SkipSegment>
  timeline: PlaybackTimeline
}

/**
 * Jumps past the intro as soon as playback enters it. Each intro is skipped
 * at most once per visit, so a viewer who seeks back into it (or presses
 * "Watch intro" on the toast) gets to watch it.
 */
export function useAutoSkipIntro({
  enabled,
  mediaKey,
  player,
  segments,
  timeline
}: AutoSkipIntroOptions): void {
  const skippedRef = useRef(new Set<string>())

  const handleTimeUpdate = useEffectEvent(() => {
    if (!enabled || mediaKey === null) {
      return
    }

    const duration = timeline.duration()
    const segment = activeSkipSegment(
      segments,
      timeline.currentTime(),
      duration
    )

    if (segment?.type !== 'intro') {
      return
    }

    const skipKey = `${mediaKey}:${segment.startSeconds}`

    if (skippedRef.current.has(skipKey)) {
      return
    }

    skippedRef.current.add(skipKey)
    timeline.seek(skipSegmentEnd(segment, duration))
    toast('Skipped the intro.', {
      action: {
        label: 'Watch intro',
        onClick: () => timeline.seek(segment.startSeconds)
      }
    })
  })

  useEffect(() => {
    if (!player || player.isDisposed()) {
      return
    }

    const onTimeUpdate = () => handleTimeUpdate()

    player.on('timeupdate', onTimeUpdate)

    return () => {
      if (player.isDisposed()) {
        return
      }

      player.off('timeupdate', onTimeUpdate)
    }
  }, [player])
}
