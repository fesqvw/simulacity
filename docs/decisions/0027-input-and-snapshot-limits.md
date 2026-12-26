# 0027. Limits on command input and snapshot size

- **Status:** Accepted
- **Date:** 2026-12-26

## Context

The [code review of 2026-12-21](../reviews/2026-12-21-code-review.md) found that typed input could end the simulator (a number so large that heights or interpolation between them overflowed), and that `new` allowed maps whose snapshot ([0010](0010-snapshot-contents.md)) was bigger than the 64 MiB a renderer accepts, so the renderer reconnected and was sent the same frame for ever. Sizes of a few thousand cells each way are also far more than a full snapshot after every change can carry.

## Options considered

- **Compact the snapshot, or send changes only**: allows bigger maps, but changes the format and reverses 0010 for maps nobody needs yet.
- **Raise the reader's limit**: moves the failure to a bigger map, or to the send timeout.
- **Limit what the commands accept**: small, and the failure is a message at the time of the command.

## Decision

- Numbers in commands are at most 10,000,000 either way, and `hill` can't pile the ground up past that.
- `new` allows up to 4000 cells each way and 1,000,000 cells in all. Cells are 1 to 1000 m. Such a map's snapshot is under half the frame limit, which leaves room for roads, buildings and agents.
- Speed limits are 0.1 to 500 km/h ([0022](0022-speed-limits.md)).
- In commands and map scripts, `#` starts a comment only at the start of a line or after a space (refining [0013](0013-map-scripts.md)), so paths can contain it.
- The publisher doesn't send a snapshot that is over the frame limit or can't be written as JSON. It keeps renderers connected and reports it, and the simulator prints the reason.
- An unexpected exception fails the command instead of ending the simulator.

The snapshot format is unchanged.

## Consequences

- Maps bigger than 1,000,000 cells need a different snapshot design first.
- The limits are enforced by the simulator's commands, not by `Simulacity.Core`, so another front end must apply its own.
