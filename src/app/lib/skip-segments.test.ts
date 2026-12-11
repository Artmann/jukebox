import { describe, expect, it } from 'vitest'

import {
  activeSkipSegment,
  skipAction,
  skipSegmentEnd,
  type SkipSegment
} from './skip-segments'

const recap: SkipSegment = { endSeconds: 60, startSeconds: 0, type: 'recap' }
const intro: SkipSegment = { endSeconds: 120, startSeconds: 60, type: 'intro' }
const credits: SkipSegment = {
  endSeconds: null,
  startSeconds: 2500,
  type: 'credits'
}

const segments = [recap, intro, credits]

describe('skipSegmentEnd', () => {
  it('uses the end when there is one and the duration otherwise', () => {
    expect(skipSegmentEnd(intro, 2600)).toEqual(120)
    expect(skipSegmentEnd(credits, 2600)).toEqual(2600)
    expect(skipSegmentEnd(credits, 0)).toEqual(Number.POSITIVE_INFINITY)
  })
})

describe('activeSkipSegment', () => {
  it('finds the segment the playhead is in', () => {
    expect(activeSkipSegment(segments, 10, 2600)).toEqual(recap)
    expect(activeSkipSegment(segments, 60, 2600)).toEqual(intro)
    expect(activeSkipSegment(segments, 2550, 2600)).toEqual(credits)
  })

  it('returns null between segments and in the last second of one', () => {
    expect(activeSkipSegment(segments, 500, 2600)).toEqual(null)
    expect(activeSkipSegment(segments, 119.5, 2600)).toEqual(null)
    expect(activeSkipSegment([], 10, 2600)).toEqual(null)
  })

  it('prefers the segment that started last when they overlap', () => {
    const preview: SkipSegment = {
      endSeconds: null,
      startSeconds: 2550,
      type: 'preview'
    }

    expect(activeSkipSegment([credits, preview], 2560, 2600)).toEqual(preview)
  })
})

describe('skipAction', () => {
  it('seeks to the end of intros and recaps', () => {
    expect(skipAction(intro, 2600, true)).toEqual({
      type: 'seek',
      seconds: 120
    })
    expect(skipAction(recap, 2600, true)).toEqual({ type: 'seek', seconds: 60 })
  })

  it('starts the next episode when the credits run to the end', () => {
    expect(skipAction(credits, 2600, true)).toEqual({ type: 'next-episode' })
  })

  it('seeks to the end when there is no next episode', () => {
    expect(skipAction(credits, 2600, false)).toEqual({
      type: 'seek',
      seconds: 2600
    })
  })

  it('seeks past credits with an end, in case a scene follows them', () => {
    const midCredits: SkipSegment = {
      endSeconds: 2550,
      startSeconds: 2500,
      type: 'credits'
    }

    expect(skipAction(midCredits, 2600, true)).toEqual({
      type: 'seek',
      seconds: 2550
    })
  })
})
