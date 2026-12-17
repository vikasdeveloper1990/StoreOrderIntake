# Store Order Intake Service

The store-side service that makes the **final accept/reject decision** for orders routed by OMS. It
consumes OMS messages (at-least-once, possibly duplicated or out of order, processed concurrently),
enforces store capacity and carrier rules, persists each order with its decision and the committed
load per store and date, and publishes `OrderAccepted` / `OrderRejected` so OMS can re-route quickly.

.NET 10 · ASP.NET Core minimal APIs · hosted `BackgroundService`s · EF Core + SQLite · xUnit

## Run it

Prerequisite: the **.NET 10 SDK**. Nothing else is needed: no Docker, no Azure and no database server.

```powershell
dotnet run --project src/StoreOrderIntake.Api
```

On startup the app recreates its SQLite database, replays `data/order-messages.json` through the
consumer, and serves on **http://localhost:5199**:

| Endpoint | Purpose |
|---|---|
| `GET /stores/{storeId}/capacity/{date}` | Resolved capacity and its **source** (`Base` / `Override` / `ShutOff` / `None`), committed load, remaining capacity, and each carrier's pickup window, **order cutoff** and **staging deadline** in local time (with offset) and UTC |
| `POST /messages` | Send one OMS message, or an array, into the intake queue (simulates OMS) |
| `GET /orders/{orderId}` | Latest version of an order and its decision |
| `GET /intake/log` | The outcome of every delivery, duplicates and stale messages included |
| `GET /decisions` | Published decision events (in-memory bus). They are also appended to `src/StoreOrderIntake.Api/out/decisions.jsonl` |
| `GET /openapi/v1.json` | OpenAPI document |

```powershell
curl http://localhost:5199/stores/101/capacity/2026-11-23
```

[`StoreOrderIntake.Api.http`](src/StoreOrderIntake.Api/StoreOrderIntake.Api.http) has ready-made requests.
Settings are in `appsettings.json` → `Intake` (partitions, seed file, DB path, reset on startup).

## Run the tests

```powershell
dotnet test
```

There are 57 tests:
- **Domain unit tests:** capacity precedence and effective dating, DST and time zones, cutoff boundary, multi-code rejections, validation.
- **Processor tests on a real SQLite file:** duplicates, stale versions, update-before-create, update deltas, moving an order to another date, concurrent contention for the last slot, concurrent redelivery.
- **Golden tests:** replay all 16 provided messages through the processor *and* through the running host.
- **API tests** using `WebApplicationFactory`.

## Outcome of every message in `order-messages.json`

The golden tests produce and assert this table
([`GoldenExpectations.cs`](tests/StoreOrderIntake.Tests/Golden/GoldenExpectations.cs)), and `GET /intake/log` shows the same results.

| # | Message | Order (v) | Store · carrier · ship date | Outcome | Reason codes | Why |
|---|---|---|---|---|---|---|
| 1 | m-001 | O-1001 (1) | 101 · PARCEL · Mon 11-23 | **Accepted** | | 4 items. Day load becomes 1 / 4 of 3 / 12 |
| 2 | m-001 | O-1001 (1) | same | **Duplicate** | | Same messageId redelivered. Ignored, so load is counted once |
| 3 | m-003 | O-1003 (2) | 101 · PARCEL · 11-23 | **Accepted** | | An update arrived before its create. Applied as the current snapshot (5 items). Load 2 / 9 |
| 4 | m-004 | O-1003 (1) | 101 · PARCEL · 11-23 | **Stale** | | v1 arrived after v2. Ignored |
| 5 | m-005 | O-1004 (1) | 101 · PARCEL · 11-23 | **Accepted** | | Takes the last order slot. Load 3 / 10 |
| 6 | m-006 | O-1005 (1) | 101 · PARCEL · 11-23 | **Rejected** | `NO_ORDER_CAPACITY` | A 4th order. Items (11 ≤ 12) would still fit |
| 7 | m-007 | O-1006 (1) | 101 · PARCEL · Tue 11-24 | **Rejected** | `PAST_CUTOFF` | Sent 16:30Z = 11:30 EST. The cutoff is 12:00 − 60 min = 11:00 EST |
| 8 | m-008 | O-2001 (1) | 245 · PARCEL · Tue 11-24 | **Rejected** | `STORE_SHUT_OFF` | The "Ice storm" shut-off beats the "Promo surge" override on the same date |
| 9 | m-009 | O-2002 (1) | 245 · PARCEL · Wed 11-25 | **Accepted** | | 16:30Z = **10:30 CST** (Chicago), so it is before the 11:00 cutoff |
| 10 | m-010 | O-1007 (1) | 101 · PARCEL · Thu 11-26 | **Rejected** | `CARRIER_UNAVAILABLE` | PARCEL blackout date (Thanksgiving) |
| 11 | m-011 | O-0901 (1) | 101 · PARCEL · Fri 10-30 | **Rejected** | `PAST_CUTOFF` | Before DST ends, so **EDT (UTC−4)**: 15:30Z = 11:30 local |
| 12 | m-012 | O-0902 (1) | 101 · PARCEL · Mon 11-02 | **Accepted** | | After DST ends, so **EST (UTC−5)**: the same 15:30Z = 10:30 local |
| 13 | m-013 | O-2003 (1) | 245 · PARCEL · Mon 11-30 | **Rejected** | `NO_ITEM_CAPACITY` | The new base schedule effective 11-30 (4 / 10) applies: 12 > 10 items |
| 14 | m-014 | O-1008 (1) | 101 · PARCEL · Fri 11-27 | **Accepted** | | Black Friday override 5 / 20: 15 items fit (the base Friday limit of 12 would not) |
| 15 | m-015 | O-9999 (1) | **999** · PARCEL · 11-23 | **Rejected** | `UNKNOWN_STORE`, `INVALID_ORDER` | Store not configured, and qty 0. Both codes are extensions, see assumptions |
| 16 | m-016 | O-1009 (1) | 101 · **LASTMILE** · 11-23 | **Rejected** | `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY` | Capacity is shared across carriers: 4 > 3 orders **and** 14 > 12 items. The cutoff (14:00 EST) is fine |

Committed load afterwards: **101 / 11-23: 3 orders, 10 items** · 101 / 11-02: 1 / 1 · 101 / 11-27: 1 / 15 · 245 / 11-25: 1 / 1.
There are 14 decision events. The duplicate and the stale message publish nothing.

---

## Design notes

### Assumptions and open questions for the product owner

| Situation | What I did | Question for the PO |
|---|---|---|
| **Message content** | Every `OrderCreated` / `OrderUpdated` carries the **full order snapshot**, and the highest `version` wins | Confirm that updates are full snapshots and not deltas |
| **Update for an order not seen yet** (m-003) | Applied as the current snapshot. A lower version arriving later is `Stale` and ignored | Or should it be held until the create arrives? Can a create ever be missing for good? |
| **Same version, new messageId** | `Stale`. A version is only applied once | Is that a valid OMS re-send, or does it mean a bug upstream? |
| **Update to an accepted order** | The old version's load is released, then the new version is decided against what remains (a delta). Changing the store or date moves the load | — |
| **Update that no longer fits** | The **order is rejected and its capacity released**, so OMS re-routes the order as it now stands | Or keep the previously accepted version and reject only the change? |
| **Partial acceptance** (m-013) | None. The whole order is accepted or rejected | Does OMS want split shipments? |
| **What "late" means** | Late means `sentAt` **after** the cutoff. Exactly at the cutoff is on time. A ship date already in the past is always late (`PAST_CUTOFF`). The staging deadline is reported but not enforced | Is the cutoff inclusive? Should processing delay count, for example a message that arrives hours after `sentAt`? |
| **Shut-off reason codes** | A shut-off reports `STORE_SHUT_OFF` instead of the two capacity codes it causes. Other failures, such as cutoff or carrier, are still listed | Does OMS want the derived capacity codes as well? |
| **Zero capacity (Sunday, no schedule)** | Reported as capacity codes, not `STORE_SHUT_OFF` | — |
| **Invalid messages** (m-015) | If the envelope is usable, the order is **rejected** with the new codes `UNKNOWN_STORE` / `INVALID_ORDER` (qty ≤ 0, no items, missing carrier, bad date), so OMS can re-route it. If the envelope is unusable (no id, version, sentAt, or an unknown type), the message is **dead-lettered** with no state change | Can we add codes to the contract? Should invalid orders go to a DLQ instead? |
| **Duplicate delivery** | No state change and no new event. The outbox already guarantees the original event goes out | — |
| **Config changes** | Config is a startup snapshot. A shut-off added after orders were accepted makes the API report `overCommitted: true`. Nothing is revoked automatically | Should a late shut-off reject already-accepted orders? |
| **Cancellations** | Not in the feed, so not modelled. It would be a new message type that releases load | — |

### Key design decisions and trade-offs

- **The rules are a pure domain function.** `OrderDecisionEngine.Decide(order, sentAt, committedLoad)` has no I/O and no clock. It is deterministic, fast to unit test, and easy to change in a live session. It collects **every** failing dimension, and the codes come out in a stable order.
- **Time zones:** cutoffs are computed as wall-clock time in the store's IANA zone (`TimeZoneInfo`, which uses ICU on Windows too) and then converted to UTC, so DST is handled. `sentAt` is the only "now".
- **Correctness under concurrency comes from one transaction per message.** It checks the inbox (messageId), checks the version, releases the old load, decides, reserves, and writes order + load + inbox + audit + **outbox** together. On SQLite the transaction is `BEGIN IMMEDIATE`, so writers are serialized. `CommittedLoad` also has a concurrency token, so the same code stays safe on a server database, and conflicts retry. The test that races 30 parallel orders for 3 slots always accepts exactly 3.
- **Ordering comes from partitioning.** The in-process `IntakeQueue` hashes **store + ship date** to N lanes. Lanes run in parallel, and each lane is processed in order. Contention for a capacity bucket is therefore decided in arrival order, and different buckets scale out. This mirrors Service Bus sessions. Trade-off: one hot bucket (Black Friday at one store) is limited to one consumer, which is fine because it can't be decided in parallel anyway.
- **Transactional outbox** instead of publishing from the handler. A decision is never published without being committed, and never lost after commit. Delivery is at-least-once, so OMS should dedupe on `(orderId, version)`. The publishers are an in-memory bus plus a JSON-lines file.
- **Persistence is SQLite with EF Core.** It needs no setup and still gives real transactions, unique keys for idempotency, and a file you can inspect. Trade-offs: it allows one writer at a time, and the schema uses `EnsureCreated` rather than migrations. Both would change for production (see Azure).
- **An audit log** (`/intake/log`) records every delivery, including duplicates and stale messages. It is how the outcome table above is produced and checked.
- **Left out on purpose** (time-boxed): Blazor UI, authentication, config hot-reload, cancellations, and metrics beyond structured logs.

### Azure target architecture

```
OMS ──► Service Bus queue "order-intake" (sessions = storeId|shipDate, duplicate detection, DLQ)
          │
          ▼
   Azure Functions (isolated worker, .NET 10)  ──►  Azure SQL (orders, committed_load, inbox, outbox)
   - session trigger: 1 session = 1 bucket          │
   - same IntakeProcessor + domain                  ▼
                                    Outbox relay ──► Service Bus topic "order-decisions" ──► OMS subscription
   Container App / App Service: read API (GET /stores/.../capacity/...) ──► Azure SQL read replica
   App Configuration: capacity config (shut-offs pushed without deploys) · Key Vault · Managed Identity · App Insights (OpenTelemetry)
```

| Concern | Choice and why it fits | Rejected alternative |
|---|---|---|
| **Messaging** | **Azure Service Bus with sessions** keyed by store + ship date. It gives ordered, exclusive processing per capacity bucket, built-in duplicate detection, a dead-letter queue and retry counts, which matches at-least-once and out-of-order delivery | **Event Grid / Storage Queues**: no sessions or ordering, so every message would rely on optimistic-concurrency retries. **Event Hubs** is built for streaming, and has awkward per-message settle and DLQ handling |
| **Data store** | **Azure SQL**. Capacity is a strongly consistent counter. Row-level transactions, unique keys (inbox) and `rowversion` express "never overbook" directly, and it is relational data the team can report on | **Cosmos DB**: possible with a `storeId\|shipDate` partition and transactional batch, but the order, the load and the outbox would all have to share one partition key, and the RU cost under hot-bucket contention is hard to predict |
| **Compute** | **Azure Functions (isolated worker)** with a Service Bus session trigger. It scales on queue depth, and session handling and lock renewal come free, so the same processor code runs unchanged | **AKS**: too much platform to operate for one consumer. A self-hosted `BackgroundService` on App Service doesn't scale on queue depth |
| **Publishing decisions** | **Transactional outbox → Service Bus topic `order-decisions`**, drained by a relay (a timer Function or a CDC-based relay). It is atomic with the decision, and OMS and other systems subscribe independently | **Sending from the handler** after commit: a dual write, so a crash in between loses or duplicates the decision with no way to reconcile |

Running it in production would also need:
- Managed Identity everywhere, and Key Vault for anything that remains a secret.
- Capacity config in App Configuration, or owned by a store-ops service, with a change event, so shut-offs apply in seconds.
- OpenTelemetry to App Insights, with alerts on DLQ depth, decision latency against the cutoff, and the rejection rate per store.
- EF migrations run in the deployment pipeline.
- The read API scaled separately from the consumer.

---

## Repository layout

```
src/StoreOrderIntake.Domain          pure rules: config model, CapacityResolver, CarrierDeadlineCalculator, OrderDecisionEngine
src/StoreOrderIntake.Infrastructure  EF Core SQLite, IntakeProcessor, IntakeQueue, hosted services, outbox, publishers, queries
src/StoreOrderIntake.Api             ASP.NET Core host and endpoints
tests/StoreOrderIntake.Tests         domain, processor/concurrency, golden and API tests
data/                                provided assessment inputs (unchanged)
docs/ai/                             AI usage notes and key prompts
AGENTS.md                            context file for AI assistants (CLAUDE.md and .github/copilot-instructions.md point to it)
```

## AI artifacts

See [`docs/ai/`](docs/ai/README.md): where AI helped, where it was wrong, how its output was verified, and the key prompts.
The context file is [`AGENTS.md`](AGENTS.md).
