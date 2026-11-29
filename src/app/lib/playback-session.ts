// A playback session is one source handed to the player: one media item,
// started at one position in the file. This module is the state machine for
// getting from one session to the next.
//
//   loading ──────────────► playing ◄──────────┐
//      │                    │     ▲            │
//      │      seek / switch │     │ playing    │ playing
//      │                    ▼     │            │
//      │                preparing ──► starting │
//      │                    │            │     │
//      └────────────────────┴────────────┴──► failed ──► starting (retry)
//
// `loading` is the first source of the page. `preparing` is waiting to learn
// what the next session is (the keyframe a seek lands on, or the next
// episode's data), while the previous source may still be playing underneath.
// `starting` has handed the new source to the player and is waiting for it to
// play. The player is covered during `preparing` and `starting`, so a swap
// reads as a seek rather than a reload — and because the cover is derived from
// the status, it can never outlive a failure.

export type PlaybackSessionReason = 'media' | 'seek'

export type PlaybackSessionStatus =
  | 'failed'
  | 'loading'
  | 'playing'
  | 'preparing'
  | 'starting'

export interface PlaybackSessionState {
  // Bumped whenever a source has to be handed to the player again, so
  // restarting at the very position that just failed is still a new session.
  attempt: number
  mediaKey: string | null
  // The keyframe lookup whose answer is still wanted. An answer for any other
  // lookup belongs to a seek or an episode the viewer has already moved on
  // from.
  pendingSeekId: number | null
  // What the session in flight is for. Decides what the viewer is told when it
  // fails.
  reason: PlaybackSessionReason
  // Where the session starts in the file. Non-zero only after a seek past a
  // running transcode, which restarts the conversion there.
  startSeconds: number
  status: PlaybackSessionStatus
}

export type PlaybackSessionEvent =
  | { type: 'media-changed'; mediaKey: string }
  | { type: 'player-failed' }
  | { type: 'player-playing' }
  | { type: 'retry-requested' }
  | { type: 'seek-located'; seekId: number; startSeconds: number }
  | { type: 'seek-requested'; seekId: number }
  | { type: 'switch-requested' }

export const initialPlaybackSessionState: PlaybackSessionState = {
  attempt: 0,
  mediaKey: null,
  pendingSeekId: null,
  reason: 'media',
  startSeconds: 0,
  status: 'loading'
}

export const mediaFailedMessage =
  "Couldn't play this video. Check that the file is still on the server, then try again."

export const seekRestartFailedMessage =
  "Couldn't jump to that position. The video is still being prepared — try again in a moment."

/**
 * Whether the player is hidden behind the fade while the next session spins
 * up.
 */
export function isPlaybackCovered(state: PlaybackSessionState): boolean {
  return state.status === 'preparing' || state.status === 'starting'
}

/**
 * Whether the session is still on its way to playing, and can therefore fail
 * to get there.
 */
export function isPlaybackPending(state: PlaybackSessionState): boolean {
  return (
    state.status === 'loading' ||
    state.status === 'preparing' ||
    state.status === 'starting'
  )
}

export function playbackFailureMessage(state: PlaybackSessionState): string {
  return state.reason === 'seek' ? seekRestartFailedMessage : mediaFailedMessage
}

export function playbackSessionReducer(
  state: PlaybackSessionState,
  event: PlaybackSessionEvent
): PlaybackSessionState {
  switch (event.type) {
    case 'media-changed': {
      if (event.mediaKey === state.mediaKey) {
        return state
      }

      return {
        ...state,
        mediaKey: event.mediaKey,
        pendingSeekId: null,
        reason: 'media',
        // A new item always plays from the start of its file. Resetting here,
        // in the same step that adopts the item, is what keeps the player
        // from ever getting a new episode with the previous one's offset.
        startSeconds: 0,
        status: state.mediaKey === null ? 'loading' : 'starting'
      }
    }

    case 'player-failed': {
      if (!isPlaybackPending(state)) {
        return state
      }

      return { ...state, pendingSeekId: null, status: 'failed' }
    }

    case 'player-playing': {
      // While preparing, the source underneath is still the previous one, so
      // it playing says nothing about the session being waited for.
      if (state.status === 'playing' || state.status === 'preparing') {
        return state
      }

      return { ...state, status: 'playing' }
    }

    case 'retry-requested': {
      if (state.status !== 'failed') {
        return state
      }

      return { ...state, attempt: state.attempt + 1, status: 'starting' }
    }

    case 'seek-located': {
      if (state.pendingSeekId !== event.seekId) {
        return state
      }

      return {
        ...state,
        attempt: state.attempt + 1,
        pendingSeekId: null,
        startSeconds: event.startSeconds,
        status: 'starting'
      }
    }

    case 'seek-requested': {
      if (state.mediaKey === null) {
        return state
      }

      return {
        ...state,
        pendingSeekId: event.seekId,
        reason: 'seek',
        status: 'preparing'
      }
    }

    case 'switch-requested': {
      if (state.mediaKey === null) {
        return state
      }

      return {
        ...state,
        pendingSeekId: null,
        reason: 'media',
        status: 'preparing'
      }
    }
  }
}
