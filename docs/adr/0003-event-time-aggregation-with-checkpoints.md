# ADR-0003: Event-time in-memory aggregation with transactional checkpoints

**Status:** Accepted

## Context
Computing candles with `time_bucket` queries over raw ticks costs a lot at read time and puts pressure on the database's write path. Aggregating in memory is cheap, but state is lost on a crash.

## Decision
- Keep one accumulator per symbol per window, in memory, per partition (O(1) per tick).
- Use event-time windows with a watermark (2 s allowed lateness, idle extrapolation).
- Persist `closed_through` **in the same transaction** as the candles. Commit Kafka offsets no further than the earliest open window.
- Never emit partial windows. On revoke or shutdown, discard them; the next owner replays.

## Consequences
Output is effectively-once with no distributed transactions. Ticks arriving more than about 2 s late are counted (`marketintel.ticks.late`) and dropped. If that becomes material, emit corrections (upserts are already idempotent) instead of dropping.
