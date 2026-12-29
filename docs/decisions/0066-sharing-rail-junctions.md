# 0066. Trains that don't cross share a junction, and waiting trains keep their turn

- **Status:** Accepted
- **Date:** 2026-12-29

Decided without the owner. It replaces the "a junction is taken by one train at a time" point of [0051](0051-rail.md).

## Context

With short headways trains queued for minutes at flat junctions, and in one run eight stood 600 s and were taken off. Only one train could hold a junction, even two going opposite ways on their own tracks. A waiting train also lost its turn whenever the line beyond was briefly taken.

## Options considered

- **Finer resources**: block signalling along every track. Much more state for the same rule where it matters.
- **Ways through a junction**, as road junctions have ([0031](0031-junction-rules.md)): share it where the ways don't conflict.
- **A lower speed limit at junctions**: shorter claims, but slower trains everywhere.

## Decision

- Each arm has a point where trains leave by it and one where they arrive, round the node. Two ways conflict if they start or end on the same track or their ends alternate. Trains whose ways don't conflict hold a junction together.
- A train that has had to wait goes before later ones that would get in its way, whatever kept it waiting. The turn holds for 90 s and lapses for 30 s, so no circle of waiting trains can last.

## Consequences

On the triangle of junctions used in the tests, over 4,000 s:

| Every | Trains finished | Mean time stood | Longest | Taken off |
|---|---|---|---|---|
| 20 s | 347 → 505 | 95 → 105 s | 600 → 143 s | 8 → 0 |
| 30 s | 425 → 510 | 116 → 89 s | 178 → 128 s | 0 → 0 |
| 45 s | 470 → 696 | 66 → 1 s | 342 → 24 s | 0 → 0 |
| 90 s | 352 → 352 | 1 → 0 s | 6 → 3 s | 0 → 0 |

A sweep from every 12 s to every 75 s over 15,000 s took no train off. Below about 40 s this layout is still past what it can take, and trains queue for up to 2.5 minutes.
