import { useQueryClient } from '@tanstack/react-query'
import { useEffect, type Dispatch } from 'react'

import { scanStatusQueryKey } from './useScanStatus'
import { buildTraceparent, generateSpanId, generateTraceId } from '../lib/trace'
import type { ScanProgressEvent } from '../pages/scan-progress'

interface LibraryPayload {
  libraryId: number
}

interface LibraryTotalsPayload extends LibraryPayload {
  added: number
  total: number
  updated: number
}

interface LibraryErrorPayload extends LibraryPayload {
  error: string
}

function parse<Payload>(event: Event): Payload {
  return JSON.parse((event as MessageEvent<string>).data) as Payload
}

/**
 * Feeds the scan page's progress state machine from /api/scan/stream, and
 * tells it when the stream drops so it can stop trusting events it may have
 * missed.
 */
export function useScanEventStream(dispatch: Dispatch<ScanProgressEvent>) {
  const queryClient = useQueryClient()

  useEffect(() => {
    const refreshStatus = () => {
      void queryClient.invalidateQueries({ queryKey: scanStatusQueryKey })
    }

    // EventSource can't set headers, so the trace context rides as a query
    // param that the backend request middleware reads as a fallback.
    const traceparent = buildTraceparent(generateTraceId(), generateSpanId())
    const eventSource = new EventSource(
      `/api/scan/stream?traceparent=${traceparent}`
    )

    eventSource.addEventListener('scan-started', () => {
      dispatch({ type: 'scan-started' })
    })

    eventSource.addEventListener('library-start', (event) => {
      const { libraryId } = parse<LibraryPayload>(event)

      dispatch({ type: 'library-start', libraryId })
    })

    eventSource.addEventListener('file-scanned', (event) => {
      const { added, libraryId, total, updated } =
        parse<LibraryTotalsPayload>(event)

      dispatch({
        type: 'file-scanned',
        libraryId,
        progress: { added, total, updated }
      })
    })

    eventSource.addEventListener('library-complete', (event) => {
      const { added, libraryId, total, updated } =
        parse<LibraryTotalsPayload>(event)

      dispatch({
        type: 'library-complete',
        libraryId,
        progress: { added, total, updated }
      })
    })

    eventSource.addEventListener('library-error', (event) => {
      const { error, libraryId } = parse<LibraryErrorPayload>(event)

      dispatch({ type: 'library-error', error, libraryId })
    })

    eventSource.addEventListener('scan-complete', () => {
      dispatch({ type: 'scan-complete' })
      // Refresh the summary line ("Scanned a few seconds ago · …") with the
      // finished job's totals.
      refreshStatus()
    })

    // The browser reconnects on its own, but whatever was sent in the gap is
    // gone. Ask the server where the scan stands instead.
    eventSource.addEventListener('error', () => {
      dispatch({ type: 'stream-lost', at: Date.now() })
      refreshStatus()
    })

    return () => {
      eventSource.close()
    }
  }, [dispatch, queryClient])
}
