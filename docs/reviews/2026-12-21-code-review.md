# Code review, 2026-12-21

Five independent reviewers (fresh agents with no memory of the work) went through the code after the autonomous experiment (decisions 0016-0023). Each tried to break its area with probes, and looked for code that could be smaller. Nothing here has been fixed yet: the confirmed bugs have repro tests marked `[Fact(Skip = "BUG: ...")]` (remove the `Skip` to see them fail), and the rest are candidates for the backlog.

Every confirmed bug below was found with a failing repro. The three simulator bugs (S1-S3) were reproduced again on current `main`. The simulator reviewer worked on the older base before the experiment, so its line numbers may have moved.

## Confirmed bugs

**All fixed since** (decisions [0024](../decisions/0024-vehicle-order-and-merging.md)-[0027](../decisions/0027-input-and-snapshot-limits.md)), and the repro tests are no longer skipped. The rest of this section describes the code as reviewed.

### Vehicles (`AgentTechnique`), repros in `AgentReviewProbeTests.cs`

| # | Bug | Severity |
| --- | --- | --- |
| A1 | A convoy with a legal gap is slowed at every segment boundary: a follower about to cross a node is processed before a leader already on the next segment, so it sees the leader's old position. In the repro (10 m gap, 14 m/s) the follower runs at 3.5 m/s and is flagged blocked. The same gap inside one lane flows freely. Cause: the sort order and `RoomAhead`, `AgentTechnique.cs:254-258` and `:326-329`. | Medium: platoons stutter at junctions |
| A2 | A vehicle merging from another feeder can land closer than the minimum spacing (even closer than a vehicle length) in front of a slow vehicle waiting at the node, because lookahead only follows the merging vehicle's own route. Contradicts 0021's claim that vehicles in one lane keep their spacing. | Medium |
| A3 | `IsBlocked` is wrong when the next segment has a different speed: it compares room with the first segment's budget but `Walk` rescales it. False positive (fast to slow) and false negative (slow to fast). Nothing reads `IsBlocked` yet. | Low |

### Roads, land and buildings, repros in `ReviewProbeRoadTests.cs`

| # | Bug | Severity |
| --- | --- | --- |
| R1 | A meeting node is placed halfway between the two roads' heights (`RoadNetwork.cs:470`), so both roads' end heights move by up to 0.5 m. A bridge's end piece can drop to ground level over water, after which every later `SetCornerElevation` or `SetLand` is refused ("road would run at ground level through water"). The same shift can bring a bridge down through a building, and can turn a pass-over into a same-height crossing that nothing joins. `World.AddRoad` only checks the new road's own polyline. | Medium-high |
| R2 | A road that starts on another road and later passes through its own start gets two unjoined nodes at the same place (0016 says it should use one). Cause: `RoadNetwork.cs:142` and `:437-454`; `InnerCuts` drops the start-node cut. The end-node mirror case probably does the same. | Medium |
| R3 | Overlap detection has a cliff: a road within the 1 cm snap distance along another is refused only if exactly parallel (`PlanContact.cs:249-251`, sin(angle) <= 1e-12). At 1e-9 or 0.009 m it is accepted, never joined, and a later crossing can split the pair into parallel segments with identical ends. | Low-medium |
| R4 | Cost grows with a road's length, not the grid size (`RoadProfile.Samples`, `AddGridCrossings`): a 1e7 m road takes 4 s, 1e8 m about 52 s. The renderer's `MapView.DrawLine` has the same problem. | Low |

### Routing and commuters, repros in `ReviewProbeRoutingDemandTests.cs`

| # | Bug | Severity |
| --- | --- | --- |
| C1 | An idle or arrived agent whose node was removed can never be sent again: `AgentTechnique.cs:111-118` trusts the stale `agent.Node`. | Low |
| C2 | `CommuterOptions.AgentSpeed = 0` is accepted, and those commuters stay on the road for ever (`Stuck` never fires). `Validate` should require a speed above 0. | Low |
| C3 | A terrain change that removes a building's access node doesn't trigger a replan (`PlanFingerprint` ignores heights), so the statistics are stale until midnight. | Low |
| C4 | Sending a commuter's agent elsewhere with `send` makes the commuter appear at work when the agent arrives anywhere (`CommuterSystem.Travel`). | Low |

### Simulator, snapshot and renderer, repros in `ReviewProbeTests.cs`

| # | Bug | Severity |
| --- | --- | --- |
| S1 | A non-finite number from a command crashes the simulator: `hill 0 0 100 1e308`, or `height 0 0 1e308` plus `height 1 0 -1e308` then `node 5 0`. `SetHeight` and `RaiseHill` catch only `InvalidOperationException`, but Core throws `ArgumentException`. `Program.cs` has no catch, so the process dies. Also, a `road` whose second end throws leaves the first end's new node behind. | Medium |
| S2 | A legal big map can never be shown: `new 3000 3000` plus a hill makes a 146 MiB snapshot, the receiver rejects frames over 64 MiB (`SnapshotFraming.cs:16`), disconnects, and the publisher resends the same frame in a loop. The `new` cap is 4000 x 4000. | Medium-low |
| S3 | A road with a far off-map point costs time and memory proportional to its length (see R4). | Low |
| S4 | The renderer leaves the cursor hidden after exit (`Program.cs`, `CursorVisible = false` never restored). | Low |
| S5 | A `#` in a `load` path truncates it (comments are stripped before parsing). | Low |
| S6 | `new 5 5 1e-320` succeeds ("cells of 0 m"); no minimum cell size. | Low |

## Suspected, not confirmed

- Splitting a road under moving vehicles snaps them to the nearer end, so they teleport and can overlap (the documented 0017 rule, but a poor one). A speed-0 travelling vehicle blocks its lane for ever.
- `RouteStep.Seconds` and `Route.TravelSeconds` go stale after a re-send or a limit change; nothing reads them.
- The 1 s pipe `SendTimeout` can drop a renderer that is slow but reading, on a big map. `AcceptRenderersAsync` is not guarded against a failing `NamedPipeServerStream`. Two simulators share the pipe name `simulacity`.
- Contact and snap tolerances use different metrics, so near-touching roads that miss by a little over 1 cm stay unjoined.
- `Nodes`, `Segments` and `SegmentsAt` return live collections. `SetCornerElevations` re-scans every segment per call (quadratic for scripts). `LandType` values are not validated. `land ground,water` parses as water.
- Vehicles are routed by travel time but commuters are assigned by road length.
- Per-tick cost on a large city: the commuter `PlanFingerprint` scans everything each tick, and `BuildingRules.NearestAccessNode` sorts all nodes per call.
- `Simulation` casts its technique to `AgentTechnique` (`AddAgent`, `SendAgent`), so the interface leaks (decision 0008).

## Other findings

- The GitHub Packages warning on the test project comes from a user-level `%APPDATA%\NuGet\NuGet.Config`, not from the repo. A clean clone builds with no warnings. That file contains a cleartext token: move it to a credential provider or an environment variable, and rotate it if it was shared.
- Test gaps, most important first: the renderer's `Screen` (key handling, resize, `H`, `Q`); both `Program.cs` files (argument parsing, exit codes, Ctrl+C in `run`); pipe timeouts and bad frames; a test that every interpreter command appears in `HelpText`; intersection behaviour (not built yet); `DisableCommuters` combined with a failed `SetCornerElevations`.
- `VehicleQueueTests.Thousands_of_vehicles_step_quickly...` has a 10 s limit, only about 3x its debug runtime, so it could be flaky on a slow machine. `BuildingTests.A_bridge_over_a_cell_and_a_tunnel_under_it_do_not_block_it` only asserts that nothing throws. `StarterMapTests` hard-codes coordinates, agent id 2 and `step 600`.
- The docs reviewer already fixed documentation drift (stale README status, CLAUDE.md layout, "since then" pointers in older decisions, two lines of `help`, `.claude/worktrees/` in `.gitignore`); those fixes are merged.

## Simplification candidates

The reviewers were asked to find code that could simply be smaller. Nothing was applied. Roughly in order of lines saved; each is a judgement call for the owner.

| Candidate | Saves | Risk and notes |
| --- | --- | --- |
| Replace the spatial index (`SpatialIndex.cs`, 205 lines, plus `RoadIndexTests`) with a bounding-box prefilter in a linear scan; at least drop `NodeGrid` (54 lines) | 250-400 lines with tests | Medium: reverses 0016's performance goal, needs a new decision record |
| Trim decision records 0016-0023 (435 lines, 62 KB), which restate code and defaults | 150-200 lines | Low, but they are accepted records, so only with the owner's OK |
| Share test helpers: `Node(...)` is copied in 8 test classes, `Segment`/`Through`/`Snapshot` 3-5 times, the interpreter plus `RecordingPublisher` setup in 7; grid builders repeat in `VehicleQueueTests` | 150-250 lines | Low |
| `CommandInterpreter.cs` (1047 lines): one catch for `ArgumentException`/`InvalidOperationException`, one rectangle/try-catch helper for `land`/`height`/`hill`, validate before creating nodes in `road`, fold `Outcome`/`CommandResult`/`ScriptResult` | 100-150 lines | Medium: tests assert exact output. Fixing S1 is part of this |
| `CommuterSystem`/`CommuterOptions`: drop unused options (`AgentKind`, `AgentSpeed`, day and departure hours), the stuck-agent machinery, the `_gone` set, `AgentsActive`, `UnconnectedJobs`; replace `PlanFingerprint` with a world change counter (which also fixes C3) | 100-150 lines | Low to medium: changes 0020 behaviour. Removing `AgentSpeed` fixes C2 |
| Overlapping tests in `CommuterSystemTests` (735 lines), `AgentTests`, `RouterTests`, `VehicleQueueTests` (790 lines) | 60-100 lines | Low; check coverage first |
| `Lane` class in `AgentTechnique` to a pair of references; drop `AgentOptions` (a constant is enough); drop `CurrentSpeed`/`IsBlocked` until something reads them (fixes A3); shorten doc comments that repeat 0021 | 100-130 lines | Medium: touches the collision logic. 0021 mentions the stats as future uses |
| `RouteCost` struct (62 lines) to an optional `double? freeFlowSpeed`; remove `RouteStep.Seconds`/`TravelSeconds`; `FindNearestNode`'s `maxDistance`; duplicate Dijkstra in `CommuterAssignment.RoadDistances` | 100 lines | Low to medium: public API changes |
| `FindMeetings`/`FindSelfMeetings` share a helper; one `Point3.Lerp` instead of three; split path in `RoadNetwork.AddRoad` | 50 lines | Low to medium: core of crossing detection |
| Merge `AgentColours`/`BuildingColours`; drop `MapView.Draw` overloads used only by tests; `IStateReceiver` has one implementation | 60 lines | Low. Keep the interfaces if Godot needs the seams |
| README paragraphs that repeat `help` (116 lines); finished "Now" and "Next" sections of `TODO.md` | 45 lines | None |
| `SegmentShape` with a single `PolylineShape`, kept for splines | 20-25 lines | High: touches 35 call sites; the owner may want to keep it |
