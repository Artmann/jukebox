// @vitest-environment node
import { mkdtempSync, rmSync, writeFileSync } from 'fs'
import os from 'os'
import path from 'path'

import { afterEach, describe, expect, it, vi } from 'vitest'

import {
  _clearSessions,
  _listSessionKeys,
  type ConversionHandle,
  startTranscode,
  waitForPlaylistContent
} from './transcoder'

function pendingConversion(): ConversionHandle {
  return {
    cancel: vi.fn(async () => {}),
    promise: new Promise(() => {})
  }
}

afterEach(() => {
  _clearSessions()
})

describe('startTranscode', () => {
  it('starts a Mediabunny conversion for the requested file', () => {
    const runConversion = vi.fn(pendingConversion)

    const session = startTranscode({
      fileId: 'movie-1',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    expect(runConversion).toHaveBeenCalledTimes(1)
    expect(runConversion).toHaveBeenCalledWith({
      filePath: '/tmp/sample.mkv',
      startSeconds: 0,
      tempDir: session.tempDir
    })

    expect(session.tempDir.length).toBeGreaterThan(0)
    expect(session.playlistPath).toEqual(
      path.join(session.tempDir, 'index.m3u8')
    )
  })

  it('reuses the same session when called again with the same fileId + profileId', () => {
    const runConversion = vi.fn(pendingConversion)

    const first = startTranscode({
      fileId: 'movie-2',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    const second = startTranscode({
      fileId: 'movie-2',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    expect(second).toEqual(first)
    expect(runConversion).toHaveBeenCalledTimes(1)
    expect(_listSessionKeys()).toEqual(['movie-2:1'])
  })

  it('creates distinct sessions for different profiles on the same file', () => {
    const runConversion = vi.fn(pendingConversion)

    startTranscode({
      fileId: 'movie-3',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    startTranscode({
      fileId: 'movie-3',
      filePath: '/tmp/sample.mkv',
      profileId: 2,
      runConversion
    })

    expect(runConversion).toHaveBeenCalledTimes(2)
    expect(_listSessionKeys().sort()).toEqual(['movie-3:1', 'movie-3:2'])
  })

  it('rejects readyPromise with an actionable error when the conversion fails', async () => {
    const runConversion = vi.fn(() => ({
      cancel: vi.fn(async () => {}),
      promise: Promise.reject(new Error('no decodable audio track'))
    }))

    const session = startTranscode({
      fileId: 'movie-4',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    await expect(session.readyPromise).rejects.toThrow(/ffmpeg is installed/)
  })

  it('resolves readyPromise once the playlist file appears on disk', async () => {
    vi.useFakeTimers()

    try {
      const runConversion = vi.fn(pendingConversion)

      const session = startTranscode({
        fileId: 'movie-5',
        filePath: '/tmp/sample.mkv',
        profileId: 1,
        runConversion
      })

      // Simulate the conversion producing the master playlist.
      writeFileSync(session.playlistPath, '#EXTM3U\n')

      const ready = session.readyPromise

      await vi.advanceTimersByTimeAsync(200)

      await expect(ready).resolves.toBeUndefined()
    } finally {
      vi.useRealTimers()
    }
  })

  // Regression tests for seeking past the transcode head. A transcode only
  // ever produces output forward from where it started, so jumping ahead means
  // starting the conversion over at the seek position — see
  // usePlaybackTimeline for the client half.
  it('trims the conversion to the requested start position', () => {
    const runConversion = vi.fn(pendingConversion)

    const session = startTranscode({
      fileId: 'movie-7',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 90
    })

    expect(runConversion).toHaveBeenCalledTimes(1)
    expect(runConversion).toHaveBeenCalledWith({
      filePath: '/tmp/sample.mkv',
      startSeconds: 90,
      tempDir: session.tempDir
    })

    expect(session.startSeconds).toEqual(90)
  })

  it('gives each start position its own directory so stale segments are never reused', () => {
    const runConversion = vi.fn(pendingConversion)

    const fromStart = startTranscode({
      fileId: 'movie-8',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })
    const fromStartTempDir = fromStart.tempDir

    const afterSeek = startTranscode({
      fileId: 'movie-8',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 90
    })

    expect(afterSeek.tempDir).not.toEqual(fromStartTempDir)
  })

  it('cancels the running conversion when the same viewer seeks to a new position', () => {
    const cancels: Array<ReturnType<typeof vi.fn>> = []
    const runConversion = vi.fn(() => {
      const cancel = vi.fn(async () => {})

      cancels.push(cancel)

      return { cancel, promise: new Promise<void>(() => {}) }
    })

    startTranscode({
      fileId: 'movie-9',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    const afterSeek = startTranscode({
      fileId: 'movie-9',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 1800
    })

    expect(runConversion).toHaveBeenCalledTimes(2)
    expect(cancels[0]).toHaveBeenCalledTimes(1)
    expect(cancels[1]).not.toHaveBeenCalled()

    // One conversion per viewer and file, not one per seek.
    expect(_listSessionKeys()).toEqual(['movie-9:1'])
    expect(afterSeek.startSeconds).toEqual(1800)
  })

  it('reuses the session when called again with the same start position', () => {
    const runConversion = vi.fn(pendingConversion)

    const first = startTranscode({
      fileId: 'movie-10',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 90
    })

    const second = startTranscode({
      fileId: 'movie-10',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 90
    })

    expect(second).toEqual(first)
    expect(runConversion).toHaveBeenCalledTimes(1)
  })

  it('cancels the conversion when the session is stopped', () => {
    const cancel = vi.fn(async () => {})
    const runConversion = vi.fn(() => ({
      cancel,
      promise: new Promise<void>(() => {})
    }))

    startTranscode({
      fileId: 'movie-6',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion
    })

    _clearSessions()

    expect(cancel).toHaveBeenCalledTimes(1)
    expect(_listSessionKeys()).toEqual([])
  })
})

describe('session status', () => {
  it('starts out as starting', () => {
    const session = startTranscode({
      fileId: 'movie-20',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion: pendingConversion
    })

    expect(session.status).toEqual('starting')
  })

  it('becomes ready once the first playlist is on disk', async () => {
    const session = startTranscode({
      fileId: 'movie-21',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion: pendingConversion
    })

    writeFileSync(session.playlistPath, '#EXTM3U\n')

    await session.readyPromise
    await Promise.resolve()

    expect(session.status).toEqual('ready')
  })

  it('becomes complete when the conversion finishes', async () => {
    const session = startTranscode({
      fileId: 'movie-22',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion: () => ({
        cancel: vi.fn(async () => {}),
        promise: Promise.resolve()
      })
    })

    writeFileSync(session.playlistPath, '#EXTM3U\n')

    await session.readyPromise
    await Promise.resolve()

    // Finishing before the playlist poll noticed must not be undone by it.
    expect(session.status).toEqual('complete')
  })

  it('becomes failed when the conversion fails', async () => {
    const session = startTranscode({
      fileId: 'movie-23',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion: () => ({
        cancel: vi.fn(async () => {}),
        promise: Promise.reject(new Error('no decodable audio track'))
      })
    })

    await expect(session.readyPromise).rejects.toThrow()

    expect(session.status).toEqual('failed')
  })

  it('becomes failed when the conversion dies after the first playlist was written', async () => {
    let failConversion: (error: Error) => void = () => {}

    const session = startTranscode({
      fileId: 'movie-24',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion: () => ({
        cancel: vi.fn(async () => {}),
        promise: new Promise<void>((_resolve, reject) => {
          failConversion = reject
        })
      })
    })

    writeFileSync(session.playlistPath, '#EXTM3U\n')

    await session.readyPromise
    await Promise.resolve()

    failConversion(new Error('corrupt packet'))

    await new Promise((resolve) => setTimeout(resolve, 0))

    expect(session.status).toEqual('failed')
  })

  it('starts a fresh conversion when a failed session is requested again', async () => {
    const cancel = vi.fn(async () => {})
    const runConversion = vi
      .fn(pendingConversion)
      .mockImplementationOnce(() => ({
        cancel,
        promise: Promise.reject(new Error('no decodable audio track'))
      }))

    const failed = startTranscode({
      fileId: 'movie-25',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 600
    })

    await expect(failed.readyPromise).rejects.toThrow()

    const retried = startTranscode({
      fileId: 'movie-25',
      filePath: '/tmp/sample.mkv',
      profileId: 1,
      runConversion,
      startSeconds: 600
    })

    expect({
      conversions: runConversion.mock.calls.length,
      failedSessionCancels: cancel.mock.calls.length,
      isSameSession: retried === failed,
      status: retried.status
    }).toEqual({
      conversions: 2,
      failedSessionCancels: 1,
      isSameSession: false,
      status: 'starting'
    })
  })
})

describe('waitForPlaylistContent', () => {
  let workingDirectory: string

  afterEach(() => {
    rmSync(workingDirectory, { force: true, recursive: true })
  })

  it('resolves immediately when the file already holds valid playlist content', async () => {
    workingDirectory = mkdtempSync(
      path.join(os.tmpdir(), 'jukebox-playlist-test-')
    )

    const playlistPath = path.join(workingDirectory, 'media.m3u8')

    writeFileSync(playlistPath, '#EXTM3U\n#EXT-X-VERSION:3\n')

    const content = await waitForPlaylistContent(playlistPath, 1000, 50)

    expect(content).toEqual('#EXTM3U\n#EXT-X-VERSION:3\n')
  })

  // Regression test: Mediabunny's HLS muxer rewrites media.m3u8 by opening a
  // brand new truncate-mode file handle on every new segment, for the whole
  // lifetime of a live conversion. A reader that only checks the file's
  // existence (the old behavior) can land in that truncate-to-refill window
  // and read an empty file. waitForPlaylistContent must keep polling past an
  // empty/mid-rewrite read until the content is actually a valid playlist.
  it('waits past an empty truncate-then-rewrite window and resolves with the rewritten content', async () => {
    workingDirectory = mkdtempSync(
      path.join(os.tmpdir(), 'jukebox-playlist-test-')
    )

    const playlistPath = path.join(workingDirectory, 'media.m3u8')
    const finalContent = '#EXTM3U\n#EXT-X-VERSION:3\nsegment-1.ts\n'

    writeFileSync(playlistPath, '')

    setTimeout(() => {
      writeFileSync(playlistPath, finalContent)
    }, 150)

    const content = await waitForPlaylistContent(playlistPath, 2000, 50)

    expect(content).toEqual(finalContent)
  })

  it('resolves null after the timeout when the file never settles on valid content', async () => {
    workingDirectory = mkdtempSync(
      path.join(os.tmpdir(), 'jukebox-playlist-test-')
    )

    const playlistPath = path.join(workingDirectory, 'media.m3u8')

    writeFileSync(playlistPath, '')

    const content = await waitForPlaylistContent(playlistPath, 300, 50)

    expect(content).toBeNull()
  })

  it('resolves null after the timeout when the file never appears at all', async () => {
    workingDirectory = mkdtempSync(
      path.join(os.tmpdir(), 'jukebox-playlist-test-')
    )

    const playlistPath = path.join(workingDirectory, 'never-created.m3u8')

    const content = await waitForPlaylistContent(playlistPath, 300, 50)

    expect(content).toBeNull()
  })
})
