import { Cast } from 'lucide-react'
import type Player from 'video.js/dist/types/player'

import { useChromecastConnection } from '../hooks/useChromecastConnection'
import { useSaveProgress } from '../hooks/useSaveProgress'
import type { PlaybackTimeline } from '../lib/playback-timeline'

interface CastButtonProps {
  episodeId?: number
  movieId?: number
  player: Player | null
  streamUrl: string
  timeline: PlaybackTimeline
  title: string
}

function absoluteUrl(pathOrUrl: string): string {
  if (/^https?:\/\//i.test(pathOrUrl)) {
    return pathOrUrl
  }

  return `${window.location.origin}${pathOrUrl}`
}

// AirPlay support is a browser capability (Safari only), so it can be
// detected once at module load instead of being synced into state.
function detectAirplaySupport(): boolean {
  if (typeof HTMLVideoElement === 'undefined') {
    return false
  }

  return 'webkitShowPlaybackTargetPicker' in HTMLVideoElement.prototype
}

const airplayAvailable = detectAirplaySupport()

function showAirplayPicker(): void {
  const video = document.querySelector('video') as
    | (HTMLVideoElement & {
        webkitShowPlaybackTargetPicker?: () => void
      })
    | null

  if (video?.webkitShowPlaybackTargetPicker) {
    video.webkitShowPlaybackTargetPicker()
  }
}

export function CastButton({
  episodeId,
  movieId,
  player,
  streamUrl,
  timeline,
  title
}: CastButtonProps) {
  const { mutate: saveProgress } = useSaveProgress()

  const { chromecastAvailable, phase, startCasting, stopCasting } =
    useChromecastConnection({
      onRemoteDisconnected: (remoteCurrentTime) => {
        if (!player) {
          return
        }

        // Resume locally from the remote position. The cast device plays the
        // whole file, so its position is an absolute one — going through the
        // timeline is what restarts a transcode when it lands past the head.
        timeline.seek(remoteCurrentTime)
        void player.play()
      },
      onRemoteTimeChanged: (currentTime, duration) => {
        const progressUrl = episodeId
          ? `/api/progress/episode/${episodeId}`
          : movieId
            ? `/api/progress/${movieId}`
            : null

        if (!progressUrl) {
          return
        }

        // Best-effort progress save; failures stay in the mutation state.
        saveProgress({ currentTime, duration, progressUrl })
      }
    })

  const handleChromecast = async () => {
    // Casting always sends the whole file, so it starts from the viewer's
    // absolute position, not the current transcode session's.
    const isCasting = await startCasting(() => ({
      currentTime: timeline.currentTime(),
      streamUrl: absoluteUrl(streamUrl),
      title
    }))

    if (isCasting) {
      player?.pause()
    }
  }

  const handleClick = () => {
    if (phase === 'casting') {
      stopCasting()

      return
    }

    if (chromecastAvailable) {
      // When both are available, prefer the Chromecast picker; Safari will
      // still show its own AirPlay glyph natively inside the <video> element.
      void handleChromecast()

      return
    }

    if (airplayAvailable) {
      showAirplayPicker()
    }
  }

  if (!airplayAvailable && !chromecastAvailable) {
    return null
  }

  const label =
    phase === 'casting'
      ? 'Stop casting'
      : phase === 'connecting'
        ? 'Connecting to Chromecast'
        : 'Cast'

  return (
    <button
      aria-busy={phase === 'connecting'}
      aria-label={label}
      className="p-2 flex justify-center items-center cursor-pointer disabled:cursor-wait"
      disabled={phase === 'connecting'}
      onClick={handleClick}
      type="button"
    >
      <Cast
        className={`size-7 hover:scale-125 ${phase === 'casting' ? 'text-blue-400' : 'text-white'} ${phase === 'connecting' ? 'animate-pulse' : ''}`}
      />
    </button>
  )
}
