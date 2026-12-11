import { useQuery } from '@tanstack/react-query'

import type { SkipSegment } from '../../api/contract'
import { api } from '../lib/api-client'

const noSegments: ReadonlyArray<SkipSegment> = []

export interface SkipSegmentsTarget {
  id: number
  kind: 'episode' | 'movie'
}

/**
 * The skip times (intro, recap, credits, preview) for what's playing. A
 * failed lookup just means no skip buttons, so errors resolve to an empty
 * list instead of surfacing.
 */
export function useSkipSegments(
  target: SkipSegmentsTarget | null
): ReadonlyArray<SkipSegment> {
  const { data } = useQuery({
    enabled: target !== null,
    queryFn: async () => {
      if (!target) {
        return noSegments
      }

      const response = await api((client) =>
        target.kind === 'episode'
          ? client.skipSegments.getEpisodeSkipSegments({
              path: { id: target.id }
            })
          : client.skipSegments.getMovieSkipSegments({
              path: { id: target.id }
            })
      )

      return response.segments
    },
    queryKey: ['skip-segments', target?.kind, target?.id],
    retry: false,
    staleTime: Number.POSITIVE_INFINITY
  })

  return data ?? noSegments
}
