# AGENTS.md: context for AI coding assistants

`CLAUDE.md` and `.github/copilot-instructions.md` point here.

## What this is
A store order intake service (.NET 10, C#). It reads OMS order messages, which can be duplicated, out of
order and processed in parallel. It accepts or rejects each order against store capacity and carrier rules,
saves the order, the decision and the committed load, and publishes `OrderAccepted` / `OrderRejected`.
It also serves `GET /stores/{storeId}/capacity/{date}`.

## Layout
- `src/StoreOrderIntake/Controllers`: `CapacityController`, the only endpoint (`GET /stores/{storeId}/capacity/{date}`). It calls `ICapacityService` only.
- `src/StoreOrderIntake/Services`: `CapacityService`, `OrderIntakeService` (one transaction per message), `FileDecisionPublisher`. Each has an interface and is registered in `Program.cs`.
- `src/StoreOrderIntake/Rules`: business rules (`CapacityResolver`, `CarrierDeadlineCalculator`, `OrderEvaluator`). No database or clock access.
- `src/StoreOrderIntake/Workers`: `IntakeWorker` (reads the OMS messages, partitioned consumers), `OutboxWorker` (publishes decision events)
- `src/StoreOrderIntake/Models`: plain data types, one per file: `Api`, `Config`, `Domain`, `Entities`, `Messages`
- `src/StoreOrderIntake/Data`: EF Core `DbContext`
- `tests/StoreOrderIntake.Tests`: xUnit tests. `ProvidedMessagesTests` pins the outcome of every message in `data/order-messages.json`.
- `data/`: the provided inputs. **Do not edit them.**

## Rules that must not break
1. Capacity is per store and ship date, shared by all carriers. The limits are `maxOrders` and `maxItems` (the sum of quantities).
2. A shut-off beats an override, and an override beats the base schedule (the latest `effectiveFrom` on or before the date).
3. The cutoff is pickup start − `fulfillmentBufferMinutes`, in the store's local time. Reject if `sentAt` > cutoff.
4. `sentAt` is "now". Never use the system clock for decisions.
5. A rejection lists every failing reason code.
6. A duplicate `messageId` or an older or equal `version` changes nothing.
7. Check capacity and update the load in the same transaction.

## Style
- Write simple, readable code. Don't add abstractions that aren't needed.
- Controllers call services, never the `DbContext`. Models hold data, not logic.
- Every behaviour change needs a test. Run `dotnet test` before committing.
- Record new assumptions in `README.md` → Assumptions.
