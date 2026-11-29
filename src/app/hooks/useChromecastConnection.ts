import { useEffect, useEffectEvent, useReducer, useRef, useState } from 'react'
import { toast } from 'sonner'

import {
  castCancelledErrorCode,
  castReducer,
  type CastPhase
} from '../lib/cast-session'
import {
  castWindow,
  readInitialCastingState,
  type RemotePlayerControllerLike,
  type RemotePlayerLike
} from '../lib/chromecast'

interface CastMedia {
  // Where to start, in seconds into the whole file.
  currentTime: number
  // An absolute URL, since the receiver fetches it itself.
  streamUrl: string
  title: string
}

interface ChromecastConnectionOptions {
  onRemoteDisconnected: (remoteCurrentTime: number) => void
  onRemoteTimeChanged: (currentTime: number, duration: number) => void
}

interface ChromecastConnectionResult {
  chromecastAvailable: boolean
  phase: CastPhase
  /**
   * Opens the device picker and loads the media, read once a device is
   * chosen so it starts where playback is by then. Resolves true once casting.
   */
  startCasting: (readMedia: () => CastMedia) => Promise<boolean>
  stopCasting: () => void
}

/**
 * Waits for the Chromecast SDK, wires up the remote player listeners, and
 * runs the cast button's state machine (see cast-session.ts).
 * `onRemoteDisconnected` fires when a cast session ends with the remote
 * position to resume from; `onRemoteTimeChanged` reports the remote position
 * while casting.
 */
export function useChromecastConnection({
  onRemoteDisconnected,
  onRemoteTimeChanged
}: ChromecastConnectionOptions): ChromecastConnectionResult {
  // If the Cast SDK is already on the page the button can render right away;
  // otherwise the SDK's ready callback flips this on once it loads.
  const [chromecastAvailable, setChromecastAvailable] = useState(() => {
    const wnd = castWindow()

    return Boolean(wnd.cast?.framework && wnd.chrome?.cast)
  })
  const [phase, dispatch] = useReducer(
    castReducer,
    null,
    (): CastPhase => (readInitialCastingState() ? 'casting' : 'idle')
  )
  const controllerRef = useRef<RemotePlayerControllerLike | null>(null)
  const remoteRef = useRef<RemotePlayerLike | null>(null)

  const handleConnectedChange = useEffectEvent((remote: RemotePlayerLike) => {
    dispatch({ type: 'receiver-changed', isConnected: remote.isConnected })

    if (!remote.isConnected && remote.currentTime > 0) {
      onRemoteDisconnected(remote.currentTime)
    }
  })

  const handleRemoteTimeChange = useEffectEvent((remote: RemotePlayerLike) => {
    if (!remote.isConnected) {
      return
    }

    onRemoteTimeChanged(remote.currentTime, remote.duration)
  })

  // Detect Chromecast availability by waiting for the SDK. Runs once per
  // mount — the SDK, remote player, and controller are all app-global.
  useEffect(() => {
    let cancelled = false
    let removeListeners: (() => void) | null = null

    const initialise = () => {
      if (cancelled) {
        return
      }

      const wnd = castWindow()
      const framework = wnd.cast?.framework

      if (!framework || !wnd.chrome?.cast) {
        return
      }

      try {
        const context = framework.CastContext.getInstance()
        const remote = remoteRef.current ?? new framework.RemotePlayer()
        const controller =
          controllerRef.current ?? new framework.RemotePlayerController(remote)

        remoteRef.current = remote
        controllerRef.current = controller

        const onConnectedChange = () => handleConnectedChange(remote)
        const onTimeChange = () => handleRemoteTimeChange(remote)

        controller.addEventListener(
          framework.RemotePlayerEventType.IS_CONNECTED_CHANGED,
          onConnectedChange
        )
        controller.addEventListener(
          framework.RemotePlayerEventType.CURRENT_TIME_CHANGED,
          onTimeChange
        )

        removeListeners = () => {
          controller.removeEventListener(
            framework.RemotePlayerEventType.IS_CONNECTED_CHANGED,
            onConnectedChange
          )
          controller.removeEventListener(
            framework.RemotePlayerEventType.CURRENT_TIME_CHANGED,
            onTimeChange
          )
        }

        // Best-effort availability. If the user has a Chromecast on LAN,
        // requestSession will show the picker; if not, it will error cleanly.
        void context
      } catch (error) {
        console.warn('Cast framework initialisation failed:', error)
      }
    }

    // The Cast SDK calls __onGCastApiAvailable when ready.
    const wnd = castWindow()
    const existing = wnd.__onGCastApiAvailable

    const onCastApiAvailable = (isAvailable: boolean) => {
      existing?.(isAvailable)

      if (isAvailable) {
        initialise()
        setChromecastAvailable(true)
      }
    }

    wnd.__onGCastApiAvailable = onCastApiAvailable

    // If SDK already loaded, initialise immediately.
    if (wnd.cast?.framework && wnd.chrome?.cast) {
      initialise()
    }

    return () => {
      cancelled = true
      removeListeners?.()

      if (wnd.__onGCastApiAvailable === onCastApiAvailable) {
        wnd.__onGCastApiAvailable = existing
      }
    }
  }, [])

  const startCasting = async (readMedia: () => CastMedia): Promise<boolean> => {
    if (phase !== 'idle') {
      return false
    }

    const wnd = castWindow()
    const framework = wnd.cast?.framework
    const chrome = wnd.chrome

    if (!framework || !chrome?.cast) {
      toast.error(
        "Cast isn't available. Make sure you're using Chrome with a Chromecast on the same network."
      )

      return false
    }

    dispatch({ type: 'connect-requested' })

    const context = framework.CastContext.getInstance()

    try {
      await context.requestSession()
    } catch (error) {
      dispatch({ type: 'connect-failed' })

      // Closing the picker is a choice, not a failure.
      if (error !== castCancelledErrorCode) {
        console.warn('Cast session failed:', error)
        toast.error(
          "Chromecast couldn't reach Jukebox. Make sure your device is on the same network."
        )
      }

      return false
    }

    const session = context.getCurrentSession()

    if (!session) {
      dispatch({ type: 'connect-failed' })

      return false
    }

    const media = readMedia()
    const mediaInfo = new chrome.cast.media.MediaInfo(
      media.streamUrl,
      'video/mp4'
    ) as { metadata?: { title: string } }

    mediaInfo.metadata = { title: media.title }

    const request = new chrome.cast.media.LoadRequest(mediaInfo)

    request.currentTime = media.currentTime

    try {
      await session.loadMedia(request)
    } catch (error) {
      console.warn('Cast media load failed:', error)
      dispatch({ type: 'connect-failed' })
      // Leave nothing half-connected: a session without the video on it
      // would show as casting while the TV shows nothing.
      context.endCurrentSession(true)
      toast.error(
        "The Chromecast couldn't play this video. Try casting again, or keep watching here."
      )

      return false
    }

    dispatch({ type: 'media-loaded' })

    return true
  }

  const stopCasting = () => {
    const framework = castWindow().cast?.framework

    if (phase !== 'casting' || !framework) {
      return
    }

    // The receiver's disconnect event moves the machine back to idle and
    // resumes playback here.
    framework.CastContext.getInstance().endCurrentSession(true)
  }

  return { chromecastAvailable, phase, startCasting, stopCasting }
}
