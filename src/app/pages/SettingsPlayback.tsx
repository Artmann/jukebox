import { type ReactElement } from 'react'
import { toast } from 'sonner'

import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import {
  usePlaybackSettings,
  useSavePlaybackSettings
} from '../hooks/useSettings'
import { SettingsLayout } from './Settings'

export function SettingsPlaybackPage(): ReactElement {
  const { data, error, isLoading } = usePlaybackSettings()
  const save = useSavePlaybackSettings()

  // Show the value being saved while the request is in flight, so the switch
  // doesn't flick back until the server answers.
  const autoSkipIntros =
    save.isPending && save.variables
      ? save.variables.autoSkipIntros
      : (data?.autoSkipIntros ?? true)

  async function handleAutoSkipChange(checked: boolean) {
    try {
      await save.mutateAsync({ autoSkipIntros: checked })
      toast.success(checked ? 'Intros will be skipped.' : 'Intros will play.')
    } catch (caughtError) {
      toast.error(
        caughtError instanceof Error
          ? caughtError.message
          : "Couldn't save the auto-skip setting. Check that the server is running and try again."
      )
    }
  }

  if (isLoading) {
    return (
      <SettingsLayout>
        <p className="text-sm text-muted-foreground">Loading…</p>
      </SettingsLayout>
    )
  }

  if (error) {
    return (
      <SettingsLayout>
        <p className="text-sm text-destructive">
          Couldn't load playback settings: {error.message} Reload the page to
          try again.
        </p>
      </SettingsLayout>
    )
  }

  return (
    <SettingsLayout>
      <div>
        <h2 className="text-xl font-semibold">Playback</h2>
        <p className="text-sm text-muted-foreground">
          How movies and episodes behave while they play.
        </p>
      </div>

      <div className="mt-6 flex max-w-md items-start justify-between gap-6">
        <div className="grid gap-1.5">
          <Label htmlFor="auto-skip-intros">Skip intros automatically</Label>
          <p className="text-xs text-muted-foreground">
            Jump past the opening titles without pressing Skip Intro. Recaps,
            credits and previews always wait for you to press a button. Skip
            times come from TheIntroDB, a community database, so not every title
            has them.
          </p>
        </div>

        <Switch
          checked={autoSkipIntros}
          disabled={save.isPending}
          id="auto-skip-intros"
          onCheckedChange={(checked) => void handleAutoSkipChange(checked)}
        />
      </div>
    </SettingsLayout>
  )
}
