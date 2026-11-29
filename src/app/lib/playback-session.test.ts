import { describe, expect, it } from 'vitest'

import {
  initialPlaybackSessionState,
  isPlaybackCovered,
  mediaFailedMessage,
  playbackFailureMessage,
  playbackSessionReducer,
  seekRestartFailedMessage,
  type PlaybackSessionEvent,
  type PlaybackSessionState
} from './playback-session'

function run(
  events: ReadonlyArray<PlaybackSessionEvent>,
  from: PlaybackSessionState = initialPlaybackSessionState
): PlaybackSessionState {
  return events.reduce(playbackSessionReducer, from)
}

const playingFirstEpisode: PlaybackSessionState = run([
  { type: 'media-changed', mediaKey: 'episode-1' },
  { type: 'player-playing' }
])

describe('the first source of the page', () => {
  it('loads without covering the player', () => {
    const state = run([{ type: 'media-changed', mediaKey: 'episode-1' }])

    expect({ isCovered: isPlaybackCovered(state), state }).toEqual({
      isCovered: false,
      state: {
        attempt: 0,
        mediaKey: 'episode-1',
        pendingSeekId: null,
        reason: 'media',
        startSeconds: 0,
        status: 'loading'
      }
    })
  })

  it('is playing once the player says so', () => {
    expect(playingFirstEpisode).toEqual({
      attempt: 0,
      mediaKey: 'episode-1',
      pendingSeekId: null,
      reason: 'media',
      startSeconds: 0,
      status: 'playing'
    })
  })

  it('fails with a message about the video when the player errors', () => {
    const state = run([
      { type: 'media-changed', mediaKey: 'episode-1' },
      { type: 'player-failed' }
    ])

    expect({ message: playbackFailureMessage(state), state }).toEqual({
      message: mediaFailedMessage,
      state: {
        attempt: 0,
        mediaKey: 'episode-1',
        pendingSeekId: null,
        reason: 'media',
        startSeconds: 0,
        status: 'failed'
      }
    })
  })
})

describe('seeking past the transcode head', () => {
  it('covers the player while the keyframe is looked up', () => {
    const state = run([{ type: 'seek-requested', seekId: 1 }], playingFirstEpisode)

    expect({ isCovered: isPlaybackCovered(state), state }).toEqual({
      isCovered: true,
      state: {
        attempt: 0,
        mediaKey: 'episode-1',
        pendingSeekId: 1,
        reason: 'seek',
        startSeconds: 0,
        status: 'preparing'
      }
    })
  })

  it('starts a new session at the located position', () => {
    const state = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'seek-located', seekId: 1, startSeconds: 1794 }
      ],
      playingFirstEpisode
    )

    expect({ isCovered: isPlaybackCovered(state), state }).toEqual({
      isCovered: true,
      state: {
        attempt: 1,
        mediaKey: 'episode-1',
        pendingSeekId: null,
        reason: 'seek',
        startSeconds: 1794,
        status: 'starting'
      }
    })
  })

  it('uncovers the player once the new session plays', () => {
    const state = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'seek-located', seekId: 1, startSeconds: 1794 },
        { type: 'player-playing' }
      ],
      playingFirstEpisode
    )

    expect({ isCovered: isPlaybackCovered(state), status: state.status }).toEqual({
      isCovered: false,
      status: 'playing'
    })
  })

  it('stays covered when the previous source reports playing during the lookup', () => {
    const state = run(
      [{ type: 'seek-requested', seekId: 1 }, { type: 'player-playing' }],
      playingFirstEpisode
    )

    expect({ isCovered: isPlaybackCovered(state), status: state.status }).toEqual({
      isCovered: true,
      status: 'preparing'
    })
  })

  it('ignores the answer to a lookup a newer seek superseded', () => {
    const state = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'seek-requested', seekId: 2 },
        { type: 'seek-located', seekId: 1, startSeconds: 600 }
      ],
      playingFirstEpisode
    )

    expect(state).toEqual({
      attempt: 0,
      mediaKey: 'episode-1',
      pendingSeekId: 2,
      reason: 'seek',
      startSeconds: 0,
      status: 'preparing'
    })
  })

  it('ignores the answer to a lookup made for the previous episode', () => {
    const state = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'media-changed', mediaKey: 'episode-2' },
        { type: 'seek-located', seekId: 1, startSeconds: 600 }
      ],
      playingFirstEpisode
    )

    expect(state).toEqual({
      attempt: 0,
      mediaKey: 'episode-2',
      pendingSeekId: null,
      reason: 'media',
      startSeconds: 0,
      status: 'starting'
    })
  })

  it('uncovers the player and explains the seek when the new session fails', () => {
    const state = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'seek-located', seekId: 1, startSeconds: 1794 },
        { type: 'player-failed' }
      ],
      playingFirstEpisode
    )

    expect({
      isCovered: isPlaybackCovered(state),
      message: playbackFailureMessage(state),
      status: state.status
    }).toEqual({
      isCovered: false,
      message: seekRestartFailedMessage,
      status: 'failed'
    })
  })

  it('makes seeking to the position that just failed a new attempt', () => {
    const failed = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'seek-located', seekId: 1, startSeconds: 1794 },
        { type: 'player-failed' }
      ],
      playingFirstEpisode
    )

    const state = run(
      [
        { type: 'seek-requested', seekId: 2 },
        { type: 'seek-located', seekId: 2, startSeconds: 1794 }
      ],
      failed
    )

    expect(state).toEqual({
      attempt: 2,
      mediaKey: 'episode-1',
      pendingSeekId: null,
      reason: 'seek',
      startSeconds: 1794,
      status: 'starting'
    })
  })

  it('drops a lookup that answers after the seek was given up on', () => {
    const state = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'player-failed' },
        { type: 'seek-located', seekId: 1, startSeconds: 1794 }
      ],
      playingFirstEpisode
    )

    expect(state).toEqual({
      attempt: 0,
      mediaKey: 'episode-1',
      pendingSeekId: null,
      reason: 'seek',
      startSeconds: 0,
      status: 'failed'
    })
  })
})

describe('switching episodes', () => {
  it('covers the player from the request until the next episode plays', () => {
    const requested = run([{ type: 'switch-requested' }], playingFirstEpisode)
    const adopted = run(
      [{ type: 'media-changed', mediaKey: 'episode-2' }],
      requested
    )
    const playing = run([{ type: 'player-playing' }], adopted)

    expect([requested, adopted, playing].map(isPlaybackCovered)).toEqual([
      true,
      true,
      false
    ])
  })

  it('starts the next episode at the beginning of its file', () => {
    const seeked = run(
      [
        { type: 'seek-requested', seekId: 1 },
        { type: 'seek-located', seekId: 1, startSeconds: 1794 },
        { type: 'player-playing' }
      ],
      playingFirstEpisode
    )

    const state = run(
      [
        { type: 'switch-requested' },
        { type: 'media-changed', mediaKey: 'episode-2' }
      ],
      seeked
    )

    expect(state).toEqual({
      attempt: 1,
      mediaKey: 'episode-2',
      pendingSeekId: null,
      reason: 'media',
      startSeconds: 0,
      status: 'starting'
    })
  })

  it('uncovers the player and explains the video when the next episode fails', () => {
    const state = run(
      [
        { type: 'switch-requested' },
        { type: 'media-changed', mediaKey: 'episode-2' },
        { type: 'player-failed' }
      ],
      playingFirstEpisode
    )

    expect({
      isCovered: isPlaybackCovered(state),
      message: playbackFailureMessage(state),
      status: state.status
    }).toEqual({
      isCovered: false,
      message: mediaFailedMessage,
      status: 'failed'
    })
  })
})

describe('retrying', () => {
  const failed = run(
    [
      { type: 'seek-requested', seekId: 1 },
      { type: 'seek-located', seekId: 1, startSeconds: 1794 },
      { type: 'player-failed' }
    ],
    playingFirstEpisode
  )

  it('starts the same session again as a new attempt', () => {
    expect(run([{ type: 'retry-requested' }], failed)).toEqual({
      attempt: 2,
      mediaKey: 'episode-1',
      pendingSeekId: null,
      reason: 'seek',
      startSeconds: 1794,
      status: 'starting'
    })
  })

  it('does nothing unless the session failed', () => {
    expect(run([{ type: 'retry-requested' }], playingFirstEpisode)).toEqual(
      playingFirstEpisode
    )
  })

  it('counts as playing when a session given up on starts after all', () => {
    expect(run([{ type: 'player-playing' }], failed).status).toEqual('playing')
  })
})

describe('errors during playback', () => {
  it('leaves a playing session alone', () => {
    expect(run([{ type: 'player-failed' }], playingFirstEpisode)).toEqual(
      playingFirstEpisode
    )
  })
})
