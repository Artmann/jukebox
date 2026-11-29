// Whether the player controls are on screen.
//
//   shown ── idle for a few seconds, or pointer leaves the player ──► hidden
//     ▲                                                                 │
//     └──────────────────── any activity ───────────────────────────────┘
//
// While the controls are held (the video is paused, the pointer is over the
// controls, or one of their menus is open) they stay on screen and never go
// idle. Letting go counts as activity, so they linger for the usual delay
// instead of vanishing the moment the pointer leaves or a menu closes.

export interface ControlsHolds {
  isMenuOpen: boolean
  isPaused: boolean
  isPointerOverControls: boolean
}

export interface ControlsVisibilityState {
  isHeld: boolean
  isShown: boolean
}

export type ControlsVisibilityEvent =
  | { type: 'activity' }
  | { type: 'held-changed'; isHeld: boolean }
  | { type: 'idle' }
  | { type: 'pointer-left' }

export const controlsHideDelayMs = 3000

export const initialControlsVisibilityState: ControlsVisibilityState = {
  isHeld: true,
  isShown: true
}

export function areControlsHeld(holds: ControlsHolds): boolean {
  return holds.isMenuOpen || holds.isPaused || holds.isPointerOverControls
}

export function areControlsVisible(state: ControlsVisibilityState): boolean {
  return state.isHeld || state.isShown
}

export function controlsVisibilityReducer(
  state: ControlsVisibilityState,
  event: ControlsVisibilityEvent
): ControlsVisibilityState {
  switch (event.type) {
    case 'activity': {
      // Returning the same state lets React skip the re-render, which matters
      // because every mouse move is activity.
      return state.isShown ? state : { ...state, isShown: true }
    }

    case 'held-changed': {
      if (event.isHeld === state.isHeld) {
        return state
      }

      return { isHeld: event.isHeld, isShown: true }
    }

    case 'idle':
    case 'pointer-left': {
      if (state.isHeld || !state.isShown) {
        return state
      }

      return { ...state, isShown: false }
    }
  }
}
