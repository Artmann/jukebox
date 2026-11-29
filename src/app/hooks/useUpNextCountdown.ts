import {
  useCallback,
  useEffect,
  useEffectEvent,
  useReducer,
  useSyncExternalStore
} from 'react'
import { useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import type Player from 'video.js/dist/types/player'

import type { Episode, Show } from '../lib/media'
import type { PlaybackTimeline } from '../lib/playback-timeline'
import {
  initialUpNextState,
  upNextPositionEvent,
  upNextReducer,
  upNextStatusFor
} from '../lib/up-next'

interface UpNextCountdownOptions {
  episodeId: number | undefined
  episodeShow: Show | undefined
  isEpisode: boolean
  nextEpisode: Episode | null
  player: Player | null
  timeline: PlaybackTimeline
}

interface UpNextCountdownResult {
  dismiss: () => void
  isCountingDown: boolean
  // The viewer paused, as opposed to the episode having played to the end
  // (which also leaves the player paused).
  isPaused: boolean
}

/**
 * Runs the "Up next" state machine for the episode on screen: counts down
 * once the playhead reaches the final stretch or the episode ends, and stops
 * when the viewer seeks back out of it. When the show is out of episodes,
 * `ended` navigates back to the show page instead.
 *
 * Positions come from the timeline rather than the player, because a
 * transcoded episode's player only knows the part of the file the running
 * session has produced.
 */
export function useUpNextCountdown({
  episodeId,
  episodeShow,
  isEpisode,
  nextEpisode,
  player,
  timeline
}: UpNextCountdownOptions): UpNextCountdownResult {
  const navigate = useNavigate()
  const [state, dispatch] = useReducer(upNextReducer, initialUpNextState)

  const handleTimeUpdate = useEffectEvent(() => {
    if (episodeId === undefined || !nextEpisode) {
      return
    }

    const type = upNextPositionEvent(
      timeline.currentTime(),
      timeline.duration()
    )

    if (!type) {
      return
    }

    dispatch({ type, episodeId })
  })

  const handleEnded = useEffectEvent(() => {
    if (!nextEpisode) {
      toast("You've finished all episodes.")

      if (episodeShow) {
        void navigate(`/shows/${episodeShow.id}`)
      }

      return
    }

    if (episodeId === undefined) {
      return
    }

    dispatch({ type: 'ended', episodeId })
  })

  useEffect(() => {
    if (!player || player.isDisposed() || !isEpisode) {
      return
    }

    const onTimeUpdate = () => handleTimeUpdate()
    const onEnded = () => handleEnded()

    player.on('timeupdate', onTimeUpdate)
    player.on('ended', onEnded)

    return () => {
      if (player.isDisposed()) {
        return
      }

      player.off('timeupdate', onTimeUpdate)
      player.off('ended', onEnded)
    }
  }, [player, isEpisode])

  const subscribeToPause = useCallback(
    (onStoreChange: () => void) => {
      if (!player || player.isDisposed()) {
        return () => {}
      }

      player.on(['ended', 'pause', 'play'], onStoreChange)

      return () => {
        if (player.isDisposed()) {
          return
        }

        player.off(['ended', 'pause', 'play'], onStoreChange)
      }
    },
    [player]
  )

  const isPaused = useSyncExternalStore(subscribeToPause, () => {
    if (!player || player.isDisposed()) {
      return false
    }

    return player.paused() && !player.ended()
  })

  const dismiss = () => {
    if (episodeId === undefined) {
      return
    }

    dispatch({ type: 'dismissed', episodeId })
  }

  return {
    dismiss,
    isCountingDown:
      nextEpisode !== null && upNextStatusFor(state, episodeId) === 'counting',
    isPaused
  }
}
