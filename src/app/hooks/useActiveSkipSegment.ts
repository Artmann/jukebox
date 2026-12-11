import { useCallback, useSyncExternalStore } from 'react'
import type Player from 'video.js/dist/types/player'

import type { PlaybackTimeline } from '../lib/playback-timeline'
import { activeSkipSegment, type SkipSegment } from '../lib/skip-segments'

const positionEvents = ['durationchange', 'seeked', 'timeupdate']

/**
 * The skip segment the playhead is inside right now, or null. Positions come
 * from the timeline, so they're absolute file seconds even mid-transcode. The
 * snapshot is one of the `segments` objects, which keeps it stable between
 * time updates and only re-renders when the active segment changes.
 */
export function useActiveSkipSegment(
  player: Player | null,
  timeline: PlaybackTimeline,
  segments: ReadonlyArray<SkipSegment>
): SkipSegment | null {
  const subscribe = useCallback(
    (onStoreChange: () => void) => {
      if (!player || player.isDisposed()) {
        return () => {}
      }

      player.on(positionEvents, onStoreChange)

      return () => {
        if (player.isDisposed()) {
          return
        }

        player.off(positionEvents, onStoreChange)
      }
    },
    [player]
  )

  const getSnapshot = () => {
    if (!player || player.isDisposed() || segments.length === 0) {
      return null
    }

    return activeSkipSegment(
      segments,
      timeline.currentTime(),
      timeline.duration()
    )
  }

  return useSyncExternalStore(subscribe, getSnapshot)
}
