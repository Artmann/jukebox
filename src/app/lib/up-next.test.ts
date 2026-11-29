import { describe, expect, it } from 'vitest'

import {
  initialUpNextState,
  upNextPositionEvent,
  upNextReducer,
  upNextStatusFor,
  type UpNextEvent,
  type UpNextState
} from './up-next'

function run(
  events: ReadonlyArray<UpNextEvent>,
  from: UpNextState = initialUpNextState
): UpNextState {
  return events.reduce(upNextReducer, from)
}

describe('upNextReducer', () => {
  it('counts down once the episode reaches its final stretch', () => {
    expect(run([{ type: 'near-end', episodeId: 1 }])).toEqual({
      episodeId: 1,
      status: 'counting'
    })
  })

  it('counts down when the episode ends before the final stretch was seen', () => {
    expect(run([{ type: 'ended', episodeId: 1 }])).toEqual({
      episodeId: 1,
      status: 'counting'
    })
  })

  it('stops counting when the viewer seeks back out of the final stretch', () => {
    expect(
      run([
        { type: 'near-end', episodeId: 1 },
        { type: 'rewound', episodeId: 1 }
      ])
    ).toEqual({ episodeId: 1, status: 'idle' })
  })

  it('stays dismissed for the rest of the final stretch', () => {
    expect(
      run([
        { type: 'near-end', episodeId: 1 },
        { type: 'dismissed', episodeId: 1 },
        { type: 'near-end', episodeId: 1 },
        { type: 'ended', episodeId: 1 }
      ])
    ).toEqual({ episodeId: 1, status: 'dismissed' })
  })

  it('offers the next episode again after a dismissal and a rewind', () => {
    expect(
      run([
        { type: 'near-end', episodeId: 1 },
        { type: 'dismissed', episodeId: 1 },
        { type: 'rewound', episodeId: 1 },
        { type: 'near-end', episodeId: 1 }
      ])
    ).toEqual({ episodeId: 1, status: 'counting' })
  })

  it('ignores a dismissal when nothing is counting', () => {
    expect(run([{ type: 'dismissed', episodeId: 1 }])).toEqual(
      initialUpNextState
    )
  })

  it('starts a new episode from idle, whatever the previous one was doing', () => {
    const dismissed = run([
      { type: 'near-end', episodeId: 1 },
      { type: 'dismissed', episodeId: 1 }
    ])

    expect({
      afterNearEnd: run([{ type: 'near-end', episodeId: 2 }], dismissed),
      status: upNextStatusFor(dismissed, 2)
    }).toEqual({
      afterNearEnd: { episodeId: 2, status: 'counting' },
      status: 'idle'
    })
  })
})

describe('upNextPositionEvent', () => {
  it('reports each side of the threshold, and nothing for an unknown length', () => {
    expect([
      upNextPositionEvent(2655, 2700),
      upNextPositionEvent(2654, 2700),
      upNextPositionEvent(10, 0),
      upNextPositionEvent(10, Number.POSITIVE_INFINITY)
    ]).toEqual(['near-end', 'rewound', null, null])
  })
})
