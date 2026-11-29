import type { ScanJobSummary } from '../hooks/useScanStatus'
import {
  mergeLibrariesWithJob,
  type LibraryProgress,
  type ScanPhase
} from './scan-types'

// The scan page's live-progress state machine. Two things report on a scan:
// the event stream, which is exact while it's connected, and the status query,
// which is persisted but polled. `source` says which one the page believes.
//
//   status ── any live event ──► live ── stream lost mid-scan ──► reconnecting
//     ▲                           │                                    │
//     └─── stream lost, idle ─────┘          status fetched after ─────┘
//     ◄──────────────────────────────────────── the loss arrives
//
// `reconnecting` exists because events sent while the stream was down are gone
// for good. Without it a missed `scan-complete` would leave the page
// "Scanning" forever. Instead the page holds its last belief until a status
// fetched after the loss says what actually happened.

export type ScanProgressSource = 'live' | 'reconnecting' | 'status'

export interface ScanProgressState {
  // Flips once a scan finishes while the viewer is on the page, switching the
  // bottom action from "Start scan" to "Go to Library". Never set on a fresh
  // load, even when an older finished job exists.
  hasCompletedThisVisit: boolean
  isRunning: boolean
  // The rows as live events left them. Null until the libraries load.
  libraries: LibraryProgress[] | null
  // When the stream was lost, while reconnecting.
  lostAt: number | null
  // Live row updates that arrived before the libraries loaded.
  queuedRowEvents: RowEvent[]
  source: ScanProgressSource
  // The current or last job from the most recent status result.
  statusJob: ScanJobSummary | null
  statusUpdatedAt: number
}

interface ScanTotals {
  added: number
  total: number
  updated: number
}

export type ScanProgressEvent =
  | { type: 'libraries-loaded'; libraries: LibraryProgress[] }
  | { type: 'file-scanned'; libraryId: number; progress: ScanTotals }
  | { type: 'library-complete'; libraryId: number; progress: ScanTotals }
  | { type: 'library-error'; error: string; libraryId: number }
  | { type: 'library-start'; libraryId: number }
  | { type: 'scan-complete' }
  | { type: 'scan-started' }
  | {
      type: 'status-updated'
      isRunning: boolean
      job: ScanJobSummary | null
      updatedAt: number
    }
  | { type: 'stream-lost'; at: number }

export const initialScanProgressState: ScanProgressState = {
  hasCompletedThisVisit: false,
  isRunning: false,
  libraries: null,
  lostAt: null,
  queuedRowEvents: [],
  source: 'status',
  statusJob: null,
  statusUpdatedAt: 0
}

/**
 * The rows to show. Until live events take over they come from the
 * persisted per-library results of the current or last job, so a page opened
 * after (or during) a scan shows real outcomes instead of "Waiting".
 */
export function displayedScanLibraries(
  state: ScanProgressState
): LibraryProgress[] | null {
  if (state.libraries === null) {
    return null
  }

  if (state.source === 'live') {
    return state.libraries
  }

  const merged = mergeLibrariesWithJob(state.libraries, state.statusJob)

  if (!state.isRunning) {
    return merged
  }

  // A scan is running but its events were missed, so show the libraries it
  // hasn't finished as scanning rather than waiting.
  return merged.map((library) =>
    library.status === 'pending'
      ? { ...library, status: 'scanning' as const }
      : library
  )
}

export function scanPhase(state: ScanProgressState): ScanPhase {
  if (state.isRunning) {
    return 'running'
  }

  return state.hasCompletedThisVisit ? 'complete' : 'idle'
}

type RowEvent = Extract<
  ScanProgressEvent,
  {
    type:
      | 'file-scanned'
      | 'library-complete'
      | 'library-error'
      | 'library-start'
      | 'scan-started'
  }
>

function updateLibrary(
  libraries: LibraryProgress[],
  libraryId: number,
  update: (library: LibraryProgress) => LibraryProgress
): LibraryProgress[] {
  return libraries.map((library) =>
    library.id === libraryId ? update(library) : library
  )
}

// What a live event does to the rows, apart from what it says about the scan
// as a whole.
function applyRowEvent(
  libraries: LibraryProgress[],
  event: RowEvent
): LibraryProgress[] {
  switch (event.type) {
    case 'file-scanned': {
      // Seeing a file means its library is being scanned, even if its
      // library-start was missed.
      return updateLibrary(libraries, event.libraryId, (library) => ({
        ...library,
        progress: event.progress,
        status: library.status === 'pending' ? 'scanning' : library.status
      }))
    }

    case 'library-complete': {
      return updateLibrary(libraries, event.libraryId, (library) => ({
        ...library,
        progress: event.progress,
        status: 'complete'
      }))
    }

    case 'library-error': {
      return updateLibrary(libraries, event.libraryId, (library) => ({
        ...library,
        error: event.error,
        status: 'error'
      }))
    }

    case 'library-start': {
      return updateLibrary(libraries, event.libraryId, (library) => ({
        ...library,
        status: 'scanning'
      }))
    }

    case 'scan-started': {
      // Resetting rows on the server's scan-started event (instead of after
      // the start request resolves) keeps resets strictly ordered with the
      // library events on the same stream.
      return libraries.map((library) => ({
        ...library,
        error: undefined,
        progress: { added: 0, total: 0, updated: 0 },
        status: 'pending' as const
      }))
    }
  }
}

// A live event means the stream is the freshest source again. Libraries that
// finished before the page attached (or while it was disconnected) keep the
// outcome the status query knows, rather than resetting to "Waiting".
function goLive(state: ScanProgressState): ScanProgressState {
  if (state.source === 'live') {
    return { ...state, isRunning: true }
  }

  return {
    ...state,
    isRunning: true,
    libraries:
      state.libraries === null
        ? null
        : mergeLibrariesWithJob(state.libraries, state.statusJob),
    lostAt: null,
    source: 'live'
  }
}

// Events can arrive before the library list does. They're held and replayed
// onto the rows once it loads, so a fast scan isn't lost to a slow request.
function applyLiveRowEvent(
  state: ScanProgressState,
  event: RowEvent
): ScanProgressState {
  const live = goLive(state)

  if (live.libraries === null) {
    return { ...live, queuedRowEvents: [...live.queuedRowEvents, event] }
  }

  return { ...live, libraries: applyRowEvent(live.libraries, event) }
}

function applyStatus(
  state: ScanProgressState,
  isRunning: boolean
): ScanProgressState {
  return {
    ...state,
    hasCompletedThisVisit:
      state.hasCompletedThisVisit || (state.isRunning && !isRunning),
    isRunning,
    lostAt: null,
    source: 'status'
  }
}

export function scanProgressReducer(
  state: ScanProgressState,
  event: ScanProgressEvent
): ScanProgressState {
  switch (event.type) {
    case 'file-scanned':
    case 'library-complete':
    case 'library-error':
    case 'library-start':
    case 'scan-started': {
      return applyLiveRowEvent(state, event)
    }

    case 'libraries-loaded': {
      // Rows held for live events start from what the status query knew when
      // the stream took over, the same as if they had been loaded already.
      const base =
        state.source === 'status'
          ? event.libraries
          : mergeLibrariesWithJob(event.libraries, state.statusJob)

      return {
        ...state,
        libraries: state.queuedRowEvents.reduce(applyRowEvent, base),
        queuedRowEvents: []
      }
    }

    case 'scan-complete': {
      return {
        ...goLive(state),
        hasCompletedThisVisit: true,
        isRunning: false
      }
    }

    case 'status-updated': {
      const recorded = {
        ...state,
        statusJob: event.job,
        statusUpdatedAt: event.updatedAt
      }

      // While the stream is connected it is exact, and a poll can only be
      // older news.
      if (state.source === 'live') {
        return recorded
      }

      // A status fetched before the stream dropped can't know how the scan
      // ended.
      if (
        state.source === 'reconnecting' &&
        event.updatedAt <= (state.lostAt ?? 0)
      ) {
        return recorded
      }

      return applyStatus(recorded, event.isRunning)
    }

    case 'stream-lost': {
      if (state.source !== 'live') {
        return state
      }

      if (!state.isRunning) {
        return { ...state, source: 'status' }
      }

      return { ...state, lostAt: event.at, source: 'reconnecting' }
    }
  }
}
