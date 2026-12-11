import type { SkipSegment, SkipSegmentType } from '../../api/contract'

export type { SkipSegment, SkipSegmentType } from '../../api/contract'

export const skipSegmentLabels: Record<SkipSegmentType, string> = {
  credits: 'Skip Credits',
  intro: 'Skip Intro',
  preview: 'Skip Preview',
  recap: 'Skip Recap'
}

// The button goes away this close to a segment's end. A seek to the end can
// land a hair short (keyframes, transcode restarts), and the button shouldn't
// linger for that last fraction of a second.
const endToleranceSeconds = 1

/**
 * Where a segment ends, in absolute seconds. Segments without an end run to
 * the end of the file. While the duration is still unknown (0) they run
 * forever.
 */
export function skipSegmentEnd(segment: SkipSegment, duration: number): number {
  if (segment.endSeconds !== null) {
    return segment.endSeconds
  }

  return duration > 0 ? duration : Number.POSITIVE_INFINITY
}

/**
 * The segment the playhead is inside, or null. When segments overlap, the one
 * that started last wins, since it's the one the viewer just walked into.
 */
export function activeSkipSegment(
  segments: ReadonlyArray<SkipSegment>,
  currentTime: number,
  duration: number
): SkipSegment | null {
  let active: SkipSegment | null = null

  for (const segment of segments) {
    const end = skipSegmentEnd(segment, duration) - endToleranceSeconds

    if (currentTime < segment.startSeconds || currentTime >= end) {
      continue
    }

    if (!active || segment.startSeconds >= active.startSeconds) {
      active = segment
    }
  }

  return active
}

/**
 * What a skip should do: jump to a position, or move on to the next episode.
 * Credits that run to the very end of an episode have nothing after them, so
 * skipping them starts the next episode right away. Credits with a known end
 * might be followed by a post-credits scene, so those just jump.
 */
export function skipAction(
  segment: SkipSegment,
  duration: number,
  hasNextEpisode: boolean
): { type: 'next-episode' } | { type: 'seek'; seconds: number } {
  const runsToEnd = segment.endSeconds === null

  if (runsToEnd && hasNextEpisode && segment.type !== 'intro') {
    return { type: 'next-episode' }
  }

  return { type: 'seek', seconds: skipSegmentEnd(segment, duration) }
}
