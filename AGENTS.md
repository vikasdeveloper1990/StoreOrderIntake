# AGENTS.md: context for AI coding assistants

This file tells AI assistants (Claude Code, GitHub Copilot, and others) how this repository works.
`CLAUDE.md` and `.github/copilot-instructions.md` point here.

## What this is
A store **order intake service** (.NET 10, C#). It consumes OMS order messages (at-least-once delivery, possibly duplicated or out of order), makes the authoritative accept/reject decision against store capacity and carrier rules, persists the order, decision and committed load, and publishes `OrderAccepted` / `OrderRejected`. It also has a read API: `GET /stores/{storeId}/capacity/{date}`.

## Layout
- `src/StoreOrderIntake.Domain`: **pure** business rules. It has no I/O, no EF and no clock.
  - `Configuration/`: the capacity-config model and loader
  - `Capacity/CapacityResolver`: base schedule (latest `effectiveFrom` ≤ date) → override → shut-off
  - `Carriers/CarrierDeadlineCalculator`: cutoff and staging deadline in the store's local time, converted to UTC
  - `Decisions/OrderDecisionEngine`: returns **every** failing reason code
- `src/StoreOrderIntake.Infrastructure`: EF Core SQLite persistence, `IntakeProcessor` (idempotent transactional decision), partitioned intake queue, worker, outbox dispatcher, publishers
- `src/StoreOrderIntake.Api`: ASP.NET Core host (minimal APIs and hosted services)
- `tests/StoreOrderIntake.Tests`: xUnit unit, processor, concurrency, golden-file and API tests
- `data/`: the provided assessment inputs. **Do not edit them.**

## Rules that must not regress
1. Capacity is per store + ship date and shared across carriers. Limits are `maxOrders` and `maxItems` (sum of qty).
2. A shut-off wins over an override, and an override wins over the base schedule.
3. The cutoff is pickup start − `fulfillmentBufferMinutes` in the **store's local time zone** (DST-aware). Reject if `sentAt` > cutoff. Being exactly at the cutoff is allowed.
4. Use the message's `sentAt` as "now". Never use the wall clock for decisions.
5. Rejections list all failing codes, in a stable order.
6. A duplicate `messageId` must not change state. A message whose `version` ≤ the stored version is stale and ignored.
7. Capacity checks and load updates happen in **one transaction**.

## Conventions
- Keep domain logic pure and unit-tested. Infrastructure orchestrates.
- Every behaviour change needs a test. `GoldenFileTests` pins the outcome of every message in `data/order-messages.json`.
- Run `dotnet build` and `dotnet test` before committing. Warnings are errors.
- Record assumptions in `README.md` → *Assumptions*.
