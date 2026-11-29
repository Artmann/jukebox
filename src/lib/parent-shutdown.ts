import { Effect } from 'effect'

// The desktop launcher sets this when it spawns the server. It keeps the
// server's stdin open for as long as it wants the server alive, and closes it
// to ask for a graceful shutdown. That works the same on every platform,
// unlike signals, which Windows can't deliver to a child process.
//
// It is opt-in because a server started by hand with stdin attached to
// /dev/null (nohup, systemd, Docker) would see end-of-file immediately and
// exit.
export const exitOnStdinCloseVariable = 'JUKEBOX_EXIT_ON_STDIN_CLOSE'

export function shouldExitOnStdinClose(
  environment: NodeJS.ProcessEnv = process.env
): boolean {
  return environment[exitOnStdinCloseVariable] === '1'
}

// Completes once the stream ends or closes. Racing the server's main effect
// against it interrupts the server, which runs every finalizer (database,
// scanners, telemetry flush) before the process exits.
export function waitForStreamClose(
  stream: NodeJS.ReadableStream = process.stdin
): Effect.Effect<void> {
  return Effect.async<void>((resume) => {
    const onClose = () => {
      resume(Effect.void)
    }

    stream.once('end', onClose)
    stream.once('close', onClose)

    // A paused stream never emits 'end', so drain it. The launcher never
    // writes anything, so there is nothing to lose.
    stream.resume()

    return Effect.sync(() => {
      stream.off('end', onClose)
      stream.off('close', onClose)
      stream.pause()
    })
  })
}
