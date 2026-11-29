import { useQuery } from '@tanstack/react-query'
import { useMemo, useReducer } from 'react'

import { api } from '../lib/api-client'
import {
  displayedScanLibraries,
  initialScanProgressState,
  scanPhase,
  scanProgressReducer
} from '../pages/scan-progress'
import {
  makeInitialLibraryProgress,
  summarizeTotals,
  type LibraryProgress,
  type ScanPhase
} from '../pages/scan-types'
import { useScanEventStream } from './useScanEventStream'
import { useScanStatus, type ScanStatus } from './useScanStatus'

interface ScanProgressResult {
  displayedLibraries: LibraryProgress[] | null
  isRunning: boolean
  phase: ScanPhase
  status: ScanStatus | undefined
  totals: { added: number; found: number; updated: number }
}

/**
 * Runs the scan page's live-progress state machine (see scan-progress.ts),
 * fed by the library list, the persisted scan status, and the live event
 * stream.
 */
export function useScanProgress(): ScanProgressResult {
  const { data: status, dataUpdatedAt } = useScanStatus()
  const { data: fetchedLibraries } = useQuery({
    queryFn: () => api((client) => client.scan.listLibraries()),
    queryKey: ['scan', 'libraries'],
    staleTime: Number.POSITIVE_INFINITY
  })
  const [state, dispatch] = useReducer(
    scanProgressReducer,
    initialScanProgressState
  )

  // Both inputs are folded in during render rather than in effects, so the
  // page never renders a frame that disagrees with the data it already has.
  if (fetchedLibraries && state.libraries === null) {
    dispatch({
      type: 'libraries-loaded',
      libraries: fetchedLibraries.map(makeInitialLibraryProgress)
    })
  }

  if (status && dataUpdatedAt !== state.statusUpdatedAt) {
    dispatch({
      type: 'status-updated',
      isRunning: status.isRunning,
      job: status.currentJob ?? status.lastJob,
      updatedAt: dataUpdatedAt
    })
  }

  useScanEventStream(dispatch)

  const displayedLibraries = useMemo(
    () => displayedScanLibraries(state),
    [state]
  )

  const totals = useMemo(() => {
    if (!displayedLibraries) {
      return { added: 0, found: 0, updated: 0 }
    }

    return summarizeTotals(displayedLibraries)
  }, [displayedLibraries])

  return {
    displayedLibraries,
    isRunning: state.isRunning,
    phase: scanPhase(state),
    status,
    totals
  }
}
