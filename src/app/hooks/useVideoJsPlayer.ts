import { useEffect, useEffectEvent, useRef, type RefObject } from 'react'
import videojs from 'video.js'
import type Player from 'video.js/dist/types/player'

import { Logger } from '../lib/logger'
import {
  resolveSource,
  sourceForStart,
  type ResolvedSource
} from '../lib/resolve-source'

interface VideoJsPlayerOptions {
  // Bumped by the playback session when the same source at the same position
  // has to be handed to the player again, which is how a failed start is
  // retried.
  attempt: number
  onReady?: (player: Player) => void
  onSourceResolved?: (source: ResolvedSource) => void
  poster?: string
  src: string
  startSeconds: number
}

interface VideoJsPlayerResult {
  playerRef: RefObject<Player | null>
  videoRef: RefObject<HTMLDivElement | null>
}

const logger = new Logger('video-player')

let playerInstanceCounter = 0

/**
 * Owns the video.js player lifecycle: one instance is created on mount and
 * disposed on unmount, while source, start-position, and poster changes are
 * applied to that same instance so consumers never see a disposed player.
 * Render the player into the returned `videoRef` container.
 */
export function useVideoJsPlayer({
  attempt,
  onReady,
  onSourceResolved,
  poster,
  src,
  startSeconds
}: VideoJsPlayerOptions): VideoJsPlayerResult {
  const videoRef = useRef<HTMLDivElement>(null)
  const playerRef = useRef<Player | null>(null)
  const initialPosterRef = useRef(poster)
  const durationOverrideRef = useRef<number | null>(null)
  // Probing is a network round-trip, so the result is kept per source prop and
  // reused for every restart of that source.
  const resolvedRef = useRef<{
    promise: Promise<ResolvedSource>
    src: string
  } | null>(null)
  const reportedSrcRef = useRef<string | null>(null)
  const appliedSrcRef = useRef<string | null>(null)

  const notifyReady = useEffectEvent((player: Player) => {
    onReady?.(player)
  })

  const notifySourceResolved = useEffectEvent((resolved: ResolvedSource) => {
    onSourceResolved?.(resolved)
  })

  // Create the player once on mount and dispose on unmount. Source/poster
  // changes are handled by the effects below so the same player instance
  // survives episode transitions — consumers (Watch, VideoControls,
  // VolumeControl) keep the same reference and never see a disposed player.
  useEffect(() => {
    if (!videoRef.current) {
      return
    }

    const videoElement = document.createElement('video-js')

    videoElement.classList.add('vjs-big-play-centered')

    // Enable AirPlay on Safari/iOS.
    videoElement.setAttribute('x-webkit-airplay', 'allow')
    videoElement.setAttribute('airplay', 'allow')
    videoElement.setAttribute('playsinline', '')

    videoRef.current.appendChild(videoElement)

    const instanceId = ++playerInstanceCounter

    logger.info('instance', instanceId, 'created')

    // vhs.overrideNative is deliberately left at VHS's own default
    // (`!Safari && !iOS`). Chrome now claims native HLS support, so forcing
    // it off handed the transcode playlists to Chrome's native HLS engine,
    // which never re-reads the still-growing "live" playlist a running
    // transcode serves — playback stalled after the first segments, or died
    // with MEDIA_ERR_SRC_NOT_SUPPORTED. VHS polls the playlist properly.
    // Safari/iOS still get native playback, which is what exposes AirPlay.
    const player = videojs(
      videoElement,
      {
        controls: false,
        autoplay: true,
        fill: true,
        poster: initialPosterRef.current
      },
      () => {
        // StrictMode can dispose this instance before the ready callback
        // fires. Don't hand a disposed player to the parent.
        if (player.isDisposed()) return
        notifyReady(player)
      }
    )

    playerRef.current = player

    player.on('error', () => {
      logger.error(
        'instance',
        instanceId,
        'error',
        player.error(),
        'disposed=',
        player.isDisposed()
      )
    })

    // Live-HLS transcode playlists never hint their total duration (see
    // resolveSource), so VHS derives it from segments written so far and it
    // grows wrong until playback ends. Re-assert the real, probed duration
    // every time the tech reports one. player.duration(seconds) only fires
    // this event when the value actually changes, so this settles instead
    // of looping.
    player.on('durationchange', () => {
      const override = durationOverrideRef.current

      if (override !== null && player.duration() !== override) {
        player.duration(override)
      }
    })

    return () => {
      logger.info('instance', instanceId, 'disposing')
      player.dispose()
      playerRef.current = null
      appliedSrcRef.current = null
      reportedSrcRef.current = null
    }
  }, [])

  // Sets the source, both on mount and whenever the stream or the position the
  // session starts at changes. A changed `startSeconds` with an unchanged
  // `src` is a seek out of reach of the running transcode: the conversion
  // restarts at that position, and the player's own timeline starts over at 0
  // there (see PlaybackTimeline). A changed `attempt` with nothing else changed
  // is a retry of a session that failed to start. Whether a session starts
  // playing at all is the playback session's concern, not this effect's.
  useEffect(() => {
    const maybePlayer = playerRef.current

    if (!maybePlayer) {
      return
    }

    // Narrowing doesn't flow into the promise callback below, so it closes
    // over this already-narrowed binding instead.
    const player = maybePlayer
    const isRestart = appliedSrcRef.current === src

    let cancelled = false

    const resolve = () => {
      const cached = resolvedRef.current

      if (cached && cached.src === src) {
        return cached.promise
      }

      const promise = resolveSource(src)

      resolvedRef.current = { promise, src }

      return promise
    }

    void resolve().then((resolved) => {
      if (cancelled || player.isDisposed()) {
        logger.warn('source resolved after dispose or cancel, skipping', src)

        return
      }

      if (reportedSrcRef.current !== src) {
        reportedSrcRef.current = src

        notifySourceResolved(resolved)
      }

      // The override is the length of this session's own timeline, not the
      // file's, so video.js still reaches the end of the stream exactly when
      // the file ends.
      durationOverrideRef.current =
        resolved.duration === null
          ? null
          : Math.max(0, resolved.duration - startSeconds)

      const wasPlaying = isRestart && !player.paused()
      const source = sourceForStart(resolved, startSeconds)

      logger.info('src ->', source, 'startSeconds', startSeconds)

      appliedSrcRef.current = src

      player.src(source)

      if (wasPlaying) {
        player.one('loadedmetadata', () => {
          void player.play()
        })
      }
    })

    return () => {
      cancelled = true
    }
  }, [attempt, src, startSeconds])

  useEffect(() => {
    const player = playerRef.current

    if (!player || poster === undefined) {
      return
    }

    if (poster === initialPosterRef.current) {
      return
    }

    player.poster(poster)
  }, [poster])

  return { playerRef, videoRef }
}
