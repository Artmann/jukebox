// The "Up next" overlay for one episode.
//
//   idle ──── near-end / ended ───► counting ─── dismissed ───► dismissed
//    ▲                                 │                            │
//    └──────────── rewound ────────────┴────────── rewound ─────────┘
//
// `counting` shows the overlay and runs the auto-advance countdown. Seeking
// back out of the final stretch puts the overlay away again, so it can't
// advance while the viewer is rewatching a scene. A dismissal holds until the
// viewer rewinds, and the next time they reach the end it is offered again.
//
// State always belongs to one episode. Events for another episode start that
// episode from `idle`, so moving between episodes needs no reset.

export type UpNextStatus = 'counting' | 'dismissed' | 'idle'

export interface UpNextState {
  episodeId: number | null
  status: UpNextStatus
}

export type UpNextEvent =
  | { type: 'dismissed'; episodeId: number }
  | { type: 'ended'; episodeId: number }
  | { type: 'near-end'; episodeId: number }
  | { type: 'rewound'; episodeId: number }

export const initialUpNextState: UpNextState = {
  episodeId: null,
  status: 'idle'
}

// How close to the end the overlay appears, in seconds.
export const upNextThresholdSeconds = 45

const transitions: Record<
  UpNextStatus,
  Partial<Record<UpNextEvent['type'], UpNextStatus>>
> = {
  counting: { dismissed: 'dismissed', rewound: 'idle' },
  dismissed: { rewound: 'idle' },
  idle: { ended: 'counting', 'near-end': 'counting' }
}

/**
 * The status for `episodeId`, ignoring anything left over from an episode the
 * viewer has moved on from.
 */
export function upNextStatusFor(
  state: UpNextState,
  episodeId: number | undefined
): UpNextStatus {
  if (episodeId === undefined || state.episodeId !== episodeId) {
    return 'idle'
  }

  return state.status
}

/**
 * Which position event the playhead is reporting: inside the final stretch, or
 * outside it. Null while the length isn't known yet.
 */
export function upNextPositionEvent(
  currentTime: number,
  duration: number
): 'near-end' | 'rewound' | null {
  if (!Number.isFinite(duration) || duration <= 0) {
    return null
  }

  return duration - currentTime <= upNextThresholdSeconds
    ? 'near-end'
    : 'rewound'
}

export function upNextReducer(
  state: UpNextState,
  event: UpNextEvent
): UpNextState {
  const status = upNextStatusFor(state, event.episodeId)
  const next = transitions[status][event.type]

  if (!next) {
    return state
  }

  return { episodeId: event.episodeId, status: next }
}
