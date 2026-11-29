import {
  useCallback,
  useEffect,
  useEffectEvent,
  useReducer,
  useRef
} from 'react'
import { toast } from 'sonner'
import type Player from 'video.js/dist/types/player'

import { Logger } from '../lib/logger'
import {
  initialPlaybackSessionState,
  isPlaybackCovered,
  isPlaybackPending,
  playbackFailureMessage,
  playbackSessionReducer
} from '../lib/playback-session'
import { fetchSeekStart } from '../lib/seek-start'

interface PlaybackSessionOptions {
  // Set only for transcoded sources: what the keyframe lookup is made against.
  fileId: string | null
  mediaKey: string | null
  player: Player | null
}

interface PlaybackSessionResult {
  // Changes whenever the source has to be handed to the player again.
  attempt: number
  // Call right before navigating to another episode, so the player is covered
  // while that episode's data and stream spin up.
  beginSwitch: () => void
  isCovered: boolean
  // Restarts playback at an absolute position in the file. For seeks the
  // running session can't reach.
  restartAt: (seconds: number) => void
  startSeconds: number
}

const logger = new Logger('playback-session')

// How long a new session is given to produce playback before the viewer is
// told it didn't take. A restart has to spin up a fresh conversion and write
// its first segments, so it is much slower than a native seek.
const startTimeoutMs = 20000

/**
 * Runs the playback session state machine for the watch page: which media
 * item is playing from which position, whether the player is covered while
 * the next session spins up, and what the viewer is told when one fails.
 */
export function usePlaybackSession({
  fileId,
  mediaKey,
  player
}: PlaybackSessionOptions): PlaybackSessionResult {
  const [state, dispatch] = useReducer(
    playbackSessionReducer,
    initialPlaybackSessionState
  )
  const seekIdRef = useRef(0)

  // Adopt a new media item during render rather than in an effect, so the
  // player is never handed a new episode together with the previous one's
  // seek position.
  if (mediaKey !== null && mediaKey !== state.mediaKey) {
    dispatch({ type: 'media-changed', mediaKey })
  }

  const beginSwitch = useCallback(() => {
    dispatch({ type: 'switch-requested' })
  }, [])

  const restartAt = useCallback(
    (seconds: number) => {
      const seekId = ++seekIdRef.current

      dispatch({ type: 'seek-requested', seekId })

      void (async () => {
        // Stream-copied video can only begin at a keyframe, so ask the server
        // where this seek actually starts and use that as the session offset
        // — otherwise absolute time would drift by up to one GOP after every
        // seek. fetchSeekStart falls back to the raw target if the lookup
        // fails.
        const startSeconds = fileId
          ? await fetchSeekStart(fileId, seconds)
          : seconds

        dispatch({ type: 'seek-located', seekId, startSeconds })
      })()
    },
    [fileId]
  )

  const retry = () => {
    if (player && !player.isDisposed()) {
      // The failure paused the player, so the retried source has to be told
      // to play rather than left to pick up where a paused player was.
      player.one('loadedmetadata', () => {
        void player.play()
      })
    }

    dispatch({ type: 'retry-requested' })
  }

  const handleFailed = useEffectEvent((cause: string) => {
    if (!isPlaybackPending(state)) {
      return
    }

    logger.error(
      'session failed:',
      cause,
      'status=',
      state.status,
      'startSeconds=',
      state.startSeconds
    )

    dispatch({ type: 'player-failed' })

    if (player && !player.isDisposed()) {
      player.pause()
    }

    toast.error(playbackFailureMessage(state), {
      action: { label: 'Try again', onClick: retry }
    })
  })

  useEffect(() => {
    if (!player || player.isDisposed()) {
      return
    }

    const onError = () => handleFailed('the player reported an error')
    const onPlaying = () => dispatch({ type: 'player-playing' })

    player.on('error', onError)
    player.on('playing', onPlaying)

    return () => {
      if (player.isDisposed()) {
        return
      }

      player.off('error', onError)
      player.off('playing', onPlaying)
    }
  }, [player])

  const isCovered = isPlaybackCovered(state)

  // A session that never starts playing would otherwise leave the viewer
  // looking at a black frame forever. The clock restarts with every attempt
  // and stops as soon as the session plays or fails. The page's first source
  // isn't timed: a browser that blocks autoplay leaves it paused, not broken.
  useEffect(() => {
    if (!isCovered) {
      return
    }

    const timer = setTimeout(() => {
      handleFailed('playback never started')
    }, startTimeoutMs)

    return () => {
      clearTimeout(timer)
    }
  }, [isCovered, state.attempt, state.mediaKey])

  return {
    attempt: state.attempt,
    beginSwitch,
    isCovered,
    restartAt,
    startSeconds: state.startSeconds
  }
}
