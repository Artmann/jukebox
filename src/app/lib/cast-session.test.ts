import { describe, expect, it } from 'vitest'

import { castReducer, type CastEvent, type CastPhase } from './cast-session'

function run(events: CastEvent[], from: CastPhase = 'idle'): CastPhase {
  return events.reduce(castReducer, from)
}

describe('castReducer', () => {
  it('casts once the media is loaded', () => {
    expect(
      run([
        { type: 'connect-requested' },
        { type: 'receiver-changed', isConnected: true },
        { type: 'media-loaded' }
      ])
    ).toEqual('casting')
  })

  it("isn't casting while the receiver connects but has no media yet", () => {
    expect(
      run([
        { type: 'connect-requested' },
        { type: 'receiver-changed', isConnected: true }
      ])
    ).toEqual('connecting')
  })

  it('goes back to idle when the picker is closed or loading fails', () => {
    expect(
      run([{ type: 'connect-requested' }, { type: 'connect-failed' }])
    ).toEqual('idle')
  })

  it('ignores a second connect while one is in progress', () => {
    expect(
      run([{ type: 'connect-requested' }, { type: 'connect-requested' }])
    ).toEqual('connecting')
  })

  it('goes back to idle when the receiver disconnects', () => {
    expect(
      run([{ type: 'receiver-changed', isConnected: false }], 'casting')
    ).toEqual('idle')
  })

  it('casts when Chrome rejoins an earlier session on its own', () => {
    expect(run([{ type: 'receiver-changed', isConnected: true }])).toEqual(
      'casting'
    )
  })
})
