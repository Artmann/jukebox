import { describe, expect, it } from 'vitest'

import type { ScanJobSummary } from '../hooks/useScanStatus'
import {
  displayedScanLibraries,
  initialScanProgressState,
  scanPhase,
  scanProgressReducer,
  type ScanProgressEvent,
  type ScanProgressState
} from './scan-progress'
import { makeInitialLibraryProgress } from './scan-types'

const shows = makeInitialLibraryProgress({
  id: 1,
  name: 'Shows',
  path: 'D:\\Media\\Shows',
  type: 'shows'
})

const movies = makeInitialLibraryProgress({
  id: 2,
  name: 'Movies',
  path: 'D:\\Media\\Movies',
  type: 'movies'
})

const runningJob: ScanJobSummary = {
  added: 4,
  endedAt: null,
  errorMessage: null,
  id: 9,
  libraries: [
    {
      added: 4,
      error: null,
      libraryId: 1,
      name: 'Shows',
      status: 'complete',
      total: 10,
      updated: 0
    }
  ],
  startedAt: '2026-11-29T12:00:00.000Z',
  status: 'running',
  total: 10,
  updated: 0
}

const finishedJob: ScanJobSummary = {
  ...runningJob,
  endedAt: '2026-11-29T12:05:00.000Z',
  status: 'done'
}

function run(
  events: ScanProgressEvent[],
  from: ScanProgressState = initialScanProgressState
): ScanProgressState {
  return events.reduce(scanProgressReducer, from)
}

const loaded: ScanProgressEvent = {
  type: 'libraries-loaded',
  libraries: [shows, movies]
}

function summarize(state: ScanProgressState) {
  return {
    phase: scanPhase(state),
    rows: displayedScanLibraries(state)?.map((library) => [
      library.id,
      library.status
    ]),
    source: state.source
  }
}

describe('scanProgressReducer', () => {
  it('keeps libraries the status already knows finished when events take over', () => {
    const state = run([
      loaded,
      {
        type: 'status-updated',
        isRunning: true,
        job: runningJob,
        updatedAt: 1
      },
      { type: 'library-start', libraryId: 2 }
    ])

    expect(summarize(state)).toEqual({
      phase: 'running',
      rows: [
        [1, 'complete'],
        [2, 'scanning']
      ],
      source: 'live'
    })
  })

  it('shows unfinished libraries as scanning while it only has the status', () => {
    const state = run([
      loaded,
      {
        type: 'status-updated',
        isRunning: true,
        job: runningJob,
        updatedAt: 1
      }
    ])

    expect(summarize(state)).toEqual({
      phase: 'running',
      rows: [
        [1, 'complete'],
        [2, 'scanning']
      ],
      source: 'status'
    })
  })

  it('marks a library as scanning when a file arrives before its start', () => {
    const state = run([
      loaded,
      { type: 'scan-started' },
      {
        type: 'file-scanned',
        libraryId: 1,
        progress: { added: 1, total: 1, updated: 0 }
      }
    ])

    expect(displayedScanLibraries(state)).toEqual([
      {
        ...shows,
        progress: { added: 1, total: 1, updated: 0 },
        status: 'scanning'
      },
      movies
    ])
  })

  it('finishes the visit when the scan completes', () => {
    const state = run([
      loaded,
      { type: 'scan-started' },
      { type: 'scan-complete' }
    ])

    expect(summarize(state)).toEqual({
      phase: 'complete',
      rows: [
        [1, 'pending'],
        [2, 'pending']
      ],
      source: 'live'
    })
  })

  it('replays events that arrived before the libraries loaded', () => {
    const state = run([
      { type: 'scan-started' },
      { type: 'library-start', libraryId: 1 },
      {
        type: 'library-complete',
        libraryId: 1,
        progress: { added: 3, total: 3, updated: 0 }
      },
      { type: 'scan-complete' },
      loaded
    ])

    expect({
      libraries: displayedScanLibraries(state),
      phase: scanPhase(state),
      queued: state.queuedRowEvents
    }).toEqual({
      libraries: [
        {
          ...shows,
          error: undefined,
          progress: { added: 3, total: 3, updated: 0 },
          status: 'complete'
        },
        { ...movies, error: undefined }
      ],
      phase: 'complete',
      queued: []
    })
  })

  it('ignores polls while the stream is connected', () => {
    const state = run([
      loaded,
      { type: 'scan-started' },
      { type: 'status-updated', isRunning: false, job: null, updatedAt: 5 }
    ])

    expect(summarize(state)).toEqual({
      phase: 'running',
      rows: [
        [1, 'pending'],
        [2, 'pending']
      ],
      source: 'live'
    })
  })

  describe('when the stream drops mid-scan', () => {
    const dropped = run([
      loaded,
      { type: 'scan-started' },
      { type: 'library-start', libraryId: 1 },
      { type: 'stream-lost', at: 100 }
    ])

    it('keeps showing the scan as running while it reconnects', () => {
      expect(summarize(dropped)).toEqual({
        phase: 'running',
        rows: [
          [1, 'scanning'],
          [2, 'scanning']
        ],
        source: 'reconnecting'
      })
    })

    it("doesn't trust a status fetched before the drop", () => {
      const state = run(
        [
          { type: 'status-updated', isRunning: false, job: null, updatedAt: 90 }
        ],
        dropped
      )

      expect(summarize(state)).toEqual({
        phase: 'running',
        rows: [
          [1, 'scanning'],
          [2, 'scanning']
        ],
        source: 'reconnecting'
      })
    })

    it('finishes from a status fetched after the drop, even though scan-complete was missed', () => {
      const state = run(
        [
          {
            type: 'status-updated',
            isRunning: false,
            job: finishedJob,
            updatedAt: 150
          }
        ],
        dropped
      )

      expect(summarize(state)).toEqual({
        phase: 'complete',
        rows: [
          [1, 'complete'],
          [2, 'pending']
        ],
        source: 'status'
      })
    })

    it('goes back to live when events resume', () => {
      const state = run([{ type: 'library-start', libraryId: 2 }], dropped)

      expect(summarize(state)).toEqual({
        phase: 'running',
        rows: [
          [1, 'scanning'],
          [2, 'scanning']
        ],
        source: 'live'
      })
    })
  })

  it('falls back to the status when the stream drops while idle', () => {
    const state = run([
      loaded,
      { type: 'scan-started' },
      { type: 'scan-complete' },
      { type: 'stream-lost', at: 100 }
    ])

    expect(summarize(state)).toEqual({
      phase: 'complete',
      rows: [
        [1, 'pending'],
        [2, 'pending']
      ],
      source: 'status'
    })
  })
})
