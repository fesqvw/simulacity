# 0076. One simulator per render pipe

- **Status:** Accepted
- **Date:** 2026-12-31

## Context

Every simulator uses the same pipe name ([0005](0005-render-channel.md)). A review found that a second one silently took over the renderers: on Linux and macOS a pipe is a socket file, which a new server deletes and replaces, and on Windows several processes can each add instances of one pipe. A pipe that couldn't be created wasn't noticed until the simulator exited, when it crashed. The user decided that a second simulator refuses to start, and that both are reported at startup.

## Options considered

- **Try to connect to the pipe first**: two simulators starting at the same moment can both find nothing there, and connecting to a running one makes it send a snapshot.
- **A named mutex**: it must be released by the thread that took it, and on Linux and macOS it ignores `TMPDIR`, which the scripts set so that separate checkouts don't clash.
- **A file holding the process ID**: a killed simulator leaves it behind, and telling whether it's stale is guesswork.
- **A locked file beside the pipe**: the system takes the lock atomically and drops it when the process ends, however it ends.

## Decision

- A publisher holds `CoreFxPipe_<name>.lock` in the temporary folder, open with no sharing, for as long as it lives. A second one for the same name fails, and the simulator says why and exits with status 1.
- On Windows the first pipe instance is also created with `FirstPipeInstance`, because the temporary folder is per user there and pipe names aren't.
- The publisher creates its first pipe instance in its constructor, so a failure reaches the caller as an `IOException` with a message for the user.
- The simulator has no option to choose the pipe name, and none is added.

## Consequences

- The lock file stays behind. Deleting it would let two simulators each lock a different file of that name.
- On Linux and macOS, simulators with different `TMPDIR`s have different pipes, and both run, as before. A renderer only sees the one that shares its `TMPDIR`.
- A simulator built before this takes no lock, and still takes over the pipe.
- Tried on Linux only. Windows and macOS are untested.
