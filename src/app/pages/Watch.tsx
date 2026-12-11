import { useCallback, useState } from 'react'
import {
  Link,
  useLocation,
  useNavigate,
  useParams,
  useSearchParams
} from 'react-router-dom'
import { ArrowLeft, Loader2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { EpisodeOverlay } from '../components/EpisodeOverlay'
import { SkipSegmentButton } from '../components/SkipSegmentButton'
import { UpNextOverlay } from '../components/UpNextOverlay'
import { VideoControls } from '../components/VideoControls'
import { VideoPlayer } from '../components/VideoPlayer'
import type { ResolvedSource } from '../lib/resolve-source'
import { VolumeIndicator } from '../components/VolumeIndicator'
import { useActiveSkipSegment } from '../hooks/useActiveSkipSegment'
import { useAutoSkipIntro } from '../hooks/useAutoSkipIntro'
import { useControlsAutoHide } from '../hooks/useControlsAutoHide'
import { useIsPlaying } from '../hooks/useIsPlaying'
import { usePlaybackSession } from '../hooks/usePlaybackSession'
import { usePlaybackTimeline } from '../hooks/usePlaybackTimeline'
import { usePlayerHotkeys } from '../hooks/usePlayerHotkeys'
import { useRestoreProgress } from '../hooks/useRestoreProgress'
import { useSaveProgress } from '../hooks/useSaveProgress'
import { usePlaybackSettings } from '../hooks/useSettings'
import { useSkipSegments } from '../hooks/useSkipSegments'
import { useUpNextCountdown } from '../hooks/useUpNextCountdown'
import { useVolumeIndicator } from '../hooks/useVolumeIndicator'
import { useWatchData } from '../hooks/useWatchData'
import type { Episode } from '../lib/media'
import { skipAction, type SkipSegment } from '../lib/skip-segments'
import type Player from 'video.js/dist/types/player'

interface SeasonSelection {
  // The episode the viewer picked a season for. When the watched episode
  // changes, a selection for the old episode is ignored and the panel falls
  // back to the new episode's season — no reset effect needed.
  forEpisodeId: number
  season: number
}

function LoadingScreen() {
  return (
    <div className="min-h-screen bg-black flex items-center justify-center">
      <Loader2 className="h-8 w-8 animate-spin text-white" />
    </div>
  )
}

function NotFoundScreen({ isEpisode }: { isEpisode: boolean }) {
  return (
    <div className="min-h-screen bg-black flex flex-col items-center justify-center gap-4">
      <p className="text-white">
        {isEpisode ? 'Episode not found' : 'Movie not found'}
      </p>
      <Button
        asChild
        variant="outline"
      >
        <Link to="/">Back to Library</Link>
      </Button>
    </div>
  )
}

export function WatchPage() {
  const { id } = useParams<{ id: string }>()
  const location = useLocation()
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const isEpisode = location.pathname.startsWith('/watch/episode/')
  // Set by the landing pages' Restart button: ignore the saved position.
  const startFromBeginning = searchParams.get('start') === 'beginning'

  const [player, setPlayer] = useState<Player | null>(null)
  const [episodeOverlayOpen, setEpisodeOverlayOpen] = useState(false)
  // A state ref rather than useRef, because the episode overlay portals into
  // this element and needs it during render.
  const [wrapperElement, setWrapperElement] = useState<HTMLDivElement | null>(
    null
  )
  const [seasonSelection, setSeasonSelection] =
    useState<SeasonSelection | null>(null)
  // What the player decided about the current stream: whether it's transcoded,
  // and the file's real duration. Tagged with the media it belongs to so the
  // page never treats the previous episode's answer as this one's.
  const [resolvedSource, setResolvedSource] = useState<{
    mediaKey: string
    source: ResolvedSource
  } | null>(null)

  const {
    episode,
    episodeProgressMap,
    episodeShow,
    error,
    isLoading,
    movie,
    nextEpisode,
    nextEpisodeShow,
    savedProgress,
    show,
    subtitles
  } = useWatchData(id, isEpisode)

  const isPlaying = useIsPlaying(player)
  const {
    controlsVisible,
    onMenuOpenChange,
    onPointerLeavePlayer,
    onPointerOverControlsChange,
    showControls
  } = useControlsAutoHide(isPlaying)
  const volumeIndicator = useVolumeIndicator(player)
  const { mutate: saveProgress } = useSaveProgress()

  const mediaKey = isEpisode
    ? episode
      ? `episode-${episode.id}`
      : null
    : movie
      ? `movie-${movie.id}`
      : null

  const isSourceReady =
    mediaKey !== null && resolvedSource?.mediaKey === mediaKey

  const { attempt, beginSwitch, isCovered, restartAt, startSeconds } =
    usePlaybackSession({
      fileId: resolvedSource?.source.fileId ?? null,
      mediaKey,
      player
    })

  const handleSourceResolved = useCallback(
    (source: ResolvedSource) => {
      if (mediaKey === null) {
        return
      }

      setResolvedSource({ mediaKey, source })
    },
    [mediaKey]
  )

  const timeline = usePlaybackTimeline({
    duration: isSourceReady ? (resolvedSource?.source.duration ?? null) : null,
    isTranscoded: isSourceReady
      ? (resolvedSource?.source.isTranscoded ?? false)
      : false,
    onRestart: restartAt,
    player,
    startSeconds
  })

  useRestoreProgress({
    isSourceReady,
    mediaKey,
    savedProgress: startFromBeginning ? undefined : savedProgress,
    timeline
  })

  const {
    dismiss: dismissUpNext,
    isCountingDown,
    isPaused: isUpNextPaused
  } = useUpNextCountdown({
    episodeId: episode?.id,
    episodeShow,
    isEpisode,
    nextEpisode,
    player,
    timeline
  })

  const skipSegments = useSkipSegments(
    isEpisode
      ? episode
        ? { id: episode.id, kind: 'episode' }
        : null
      : movie
        ? { id: movie.id, kind: 'movie' }
        : null
  )
  const activeSegment = useActiveSkipSegment(player, timeline, skipSegments)
  const { data: playbackSettings } = usePlaybackSettings()

  useAutoSkipIntro({
    enabled: isSourceReady && (playbackSettings?.autoSkipIntros ?? false),
    mediaKey,
    player,
    segments: skipSegments,
    timeline
  })

  const handleFullscreen = useCallback(() => {
    if (document.fullscreenElement) {
      void document.exitFullscreen()
    } else {
      void wrapperElement?.requestFullscreen()
    }
  }, [wrapperElement])

  usePlayerHotkeys(player, timeline, {
    enabled: !episodeOverlayOpen,
    onActivity: showControls
  })

  const goToNextEpisode = useCallback(() => {
    if (!nextEpisode) {
      return
    }

    beginSwitch()
    void navigate(`/watch/episode/${nextEpisode.id}`)
  }, [nextEpisode, navigate, beginSwitch])

  const handleSkipSegment = (segment: SkipSegment) => {
    const action = skipAction(
      segment,
      timeline.duration(),
      isEpisode && nextEpisode !== null
    )

    if (action.type === 'next-episode') {
      goToNextEpisode()

      return
    }

    timeline.seek(action.seconds)
  }

  const handleSelectEpisode = useCallback(
    (selectedEpisode: Episode) => {
      if (selectedEpisode.id === episode?.id) {
        return
      }

      if (player && episode) {
        saveProgress({
          currentTime: timeline.currentTime(),
          duration: timeline.duration(),
          progressUrl: `/api/progress/episode/${episode.id}`
        })
      }

      beginSwitch()
      void navigate(`/watch/episode/${selectedEpisode.id}`)
    },
    [episode, navigate, player, saveProgress, beginSwitch, timeline]
  )

  const selectedSeason =
    seasonSelection && seasonSelection.forEpisodeId === episode?.id
      ? seasonSelection.season
      : (episode?.seasonNumber ?? 1)

  const handleSelectSeason = (season: number) => {
    if (!episode) {
      return
    }

    setSeasonSelection({ forEpisodeId: episode.id, season })
  }

  if (isLoading) {
    return <LoadingScreen />
  }

  if (error || (isEpisode ? !episode : !movie)) {
    return <NotFoundScreen isEpisode={isEpisode} />
  }

  const streamUrl = isEpisode
    ? `/api/stream/episode/${episode?.id}`
    : `/api/stream/${movie?.id}`

  const title =
    isEpisode && episode && episodeShow
      ? `${episodeShow.title} — S${episode.seasonNumber} E${episode.episodeNumber} · ${episode.title}`
      : (movie?.title ?? '')

  const backLink =
    isEpisode && episodeShow
      ? { label: episodeShow.title, to: `/shows/${episodeShow.id}` }
      : movie
        ? { label: movie.title, to: `/movies/${movie.id}` }
        : { label: 'home', to: '/' }

  return (
    <div
      ref={setWrapperElement}
      className={`bg-black w-full h-screen relative ${controlsVisible ? '' : 'cursor-none'}`}
      onMouseMove={showControls}
      onPointerLeave={onPointerLeavePlayer}
    >
      <div className="absolute inset-0">
        <VideoPlayer
          attempt={attempt}
          onReady={setPlayer}
          onSourceResolved={handleSourceResolved}
          src={streamUrl}
          startSeconds={startSeconds}
          subtitles={subtitles}
        />
      </div>

      <div
        aria-hidden="true"
        className={`absolute inset-0 z-40 bg-black pointer-events-none transition-opacity duration-300 ${isCovered ? 'opacity-100' : 'opacity-0'}`}
      />

      <VolumeIndicator
        muted={volumeIndicator?.muted ?? false}
        visible={volumeIndicator !== null}
        volume={volumeIndicator?.volume ?? 0}
      />

      {isEpisode && isCountingDown && nextEpisode && (
        <video
          aria-hidden="true"
          className="hidden"
          muted
          preload="auto"
          src={`/api/stream/episode/${nextEpisode.id}`}
          tabIndex={-1}
        />
      )}

      {isEpisode && isCountingDown && nextEpisode && nextEpisodeShow && (
        <UpNextOverlay
          isPaused={isUpNextPaused}
          nextEpisode={nextEpisode}
          onCancel={dismissUpNext}
          onPlayNow={goToNextEpisode}
          show={nextEpisodeShow}
        />
      )}

      {activeSegment && !isCountingDown && !episodeOverlayOpen && (
        <SkipSegmentButton
          onSkip={handleSkipSegment}
          segment={activeSegment}
        />
      )}

      {isEpisode && show && episode && (
        <EpisodeOverlay
          container={wrapperElement}
          currentEpisodeId={episode.id}
          fallbackImageUrl={show.backdropUrl}
          onOpenChange={setEpisodeOverlayOpen}
          onSelectEpisode={handleSelectEpisode}
          onSelectSeason={handleSelectSeason}
          open={episodeOverlayOpen}
          progressMap={episodeProgressMap}
          seasons={show.seasons}
          selectedSeason={selectedSeason}
          showTitle={show.title}
        />
      )}

      <Link
        aria-label={`Back to ${backLink.label}`}
        className={`absolute top-4 left-4 z-30 flex items-center justify-center size-11 text-white/90 hover:text-white transition-opacity duration-300 ${controlsVisible ? 'opacity-100' : 'opacity-0 pointer-events-none'}`}
        to={backLink.to}
      >
        <ArrowLeft className="size-7" />
      </Link>

      <div
        className={`absolute bottom-0 left-0 right-0 z-30 bg-gradient-to-t from-black/80 to-transparent pt-16 transition-opacity duration-300 ${controlsVisible ? 'opacity-100' : 'opacity-0 pointer-events-none'}`}
        onPointerEnter={() => onPointerOverControlsChange(true)}
        onPointerLeave={() => onPointerOverControlsChange(false)}
      >
        <VideoControls
          title={title}
          player={player}
          movieId={isEpisode ? undefined : movie?.id}
          episodeId={isEpisode ? episode?.id : undefined}
          showEpisodesButton={isEpisode}
          streamUrl={streamUrl}
          subtitles={subtitles}
          timeline={timeline}
          onFullscreen={handleFullscreen}
          onMenuOpenChange={onMenuOpenChange}
          onNextEpisode={isEpisode && nextEpisode ? goToNextEpisode : undefined}
          onToggleEpisodes={() => setEpisodeOverlayOpen((open) => !open)}
        />
      </div>
    </div>
  )
}
