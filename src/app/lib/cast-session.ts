// The cast button's state machine.
//
//   idle ── click ──► connecting ── media loaded ──► casting
//    ▲                    │                            │
//    └── picker closed, ──┘                            │
//    │   or load failed                                │
//    └──────────── receiver disconnected ──────────────┘
//
// `connecting` covers the device picker and loading the video onto the
// receiver. While it lasts the button ignores clicks, so a second click can't
// open a second picker (which the Cast SDK rejects as an error). A receiver
// that reconnects on its own (Chrome rejoins a session from earlier) goes
// straight to `casting`.

export type CastPhase = 'casting' | 'connecting' | 'idle'

export type CastEvent =
  | { type: 'connect-failed' }
  | { type: 'connect-requested' }
  | { type: 'media-loaded' }
  | { type: 'receiver-changed'; isConnected: boolean }

export function castReducer(phase: CastPhase, event: CastEvent): CastPhase {
  switch (event.type) {
    case 'connect-failed': {
      return phase === 'connecting' ? 'idle' : phase
    }

    case 'connect-requested': {
      return phase === 'idle' ? 'connecting' : phase
    }

    case 'media-loaded': {
      return phase === 'connecting' ? 'casting' : phase
    }

    case 'receiver-changed': {
      if (!event.isConnected) {
        return 'idle'
      }

      // The receiver connects before the video is loaded onto it, so a
      // connection mid-connect isn't casting yet.
      return phase === 'connecting' ? phase : 'casting'
    }
  }
}

// The Cast SDK rejects requestSession with this code when the viewer closes
// the device picker without choosing anything.
export const castCancelledErrorCode = 'cancel'
