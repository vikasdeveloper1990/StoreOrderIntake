# Store Order Intake Service

The store-side service that makes the **final accept/reject decision** for orders routed by OMS. It
consumes OMS messages (at-least-once, possibly duplicated or out of order, processed concurrently),
enforces store capacity and carrier rules, persists each order with its decision and the committed
load per store and date, and publishes `OrderAccepted` / `OrderRejected` so OMS can re-route quickly.

.NET 10 · ASP.NET Core Web API (controllers) · `BackgroundService` · EF Core + SQLite · xUnit

## Run it

Prerequisite: the **.NET 10 SDK**. Nothing else is needed: no Docker, no Azure and no database server.

```powershell
dotnet run --project src/StoreOrderIntake
```

On startup the app recreates its SQLite database (`src/StoreOrderIntake/intake.db`) and clears the decisions file, queues the messages in
`data/order-messages.json`, processes them, and serves the read API on **http://localhost:5199**.
The file stands in for the OMS queue.

`GET /stores/{storeId}/capacity/{date}` returns the resolved capacity and where it came from (`Base` / `Override` / `ShutOff` / `None`),
the committed load, the remaining capacity, and each carrier's **order cutoff** and **staging deadline** in local time (with offset) and UTC.
An unknown store returns 404, and a bad date returns 400.

Swagger UI is at **http://localhost:5199/swagger**, and the OpenAPI document is at `/openapi/v1.json`.

Published decisions (`OrderAccepted` / `OrderRejected`) are appended to `src/StoreOrderIntake/out/decisions.jsonl`.
[`StoreOrderIntake.http`](src/StoreOrderIntake/StoreOrderIntake.http) has ready-made requests. Settings are in `appsettings.json`.

```powershell
curl http://localhost:5199/stores/101/capacity/2026-11-23
```

## Run the tests

```powershell
dotnet test
```

There are 66 tests:
- **Rules:** capacity precedence and effective dating, DST and time zones, the cutoff boundary, every reason code, multiple codes together, and invalid orders.
- **Processor, on a real SQLite file:** duplicates, stale versions, an update before its create, updates that grow, move or no longer fit, a rejected order accepted by a later update, unusable messages, the decision events, and parallel contention.
- **Provided messages:** all 16 messages replayed in order, plus the final committed load. Replaying the feed a second time changes nothing.
- **Worker:** partitions really run at the same time, and messages for one store and date keep their arrival order.
- **API:** the whole app via `WebApplicationFactory`, including the capacity response, the 400 and 404 responses, and the OpenAPI document.

## Outcome of every message in `order-messages.json`

[`ProvidedMessagesTests`](tests/StoreOrderIntake.Tests/ProvidedMessagesTests.cs) replays the file in arrival order
and asserts every row of this table. The running app logs the same outcomes.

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
| **Invalid messages** (m-015) | If the envelope is usable, the order is **rejected** with the new codes `UNKNOWN_STORE` / `INVALID_ORDER` (qty ≤ 0, no items, missing carrier, bad date), so OMS can re-route it. If the envelope is unusable (no id, version, sentAt, or an unknown type), the message is **logged and dropped** with no state change. In Azure it would go to the dead-letter queue. | Can we add codes to the contract? Should invalid orders go to a DLQ instead? |
| **Duplicate delivery** | No state change and no new event. The outbox already guarantees the original event goes out | — |
| **Config changes** | Config is loaded once at startup. A shut-off added after orders were accepted doesn't revoke them. The API then shows committed load above capacity, with remaining capacity 0 | Should a late shut-off reject already-accepted orders? |
| **Cancellations** | Not in the feed, so not modelled. It would be a new message type that releases load | — |

### Key design decisions and trade-offs

- **One project, layered by folder.** The controller only calls `ICapacityService`. The services own the data access and the workflow, `Rules/` holds the business rules, and `Models/` holds plain data types (one per file). Each service sits behind an interface and is injected, so it can be replaced or faked. EF Core's `DbContext` is used directly inside the services rather than through a repository layer, since it already acts as a unit of work. I kept it to one project because the service is small; the rules have no database or clock dependency, so they could move to their own library later.
- **The rules are plain functions.** `OrderEvaluator.Evaluate(order, sentAt, committedOrders, committedItems)` reads no clock and touches no database. That makes it easy to unit test and to change in a live session. It checks every rule and returns every failing code.
- **Time zones:** cutoffs are worked out as wall-clock time in the store's IANA time zone on the ship date (`TimeZoneInfo`), so daylight saving is handled. `sentAt` is the only "now".
- **One transaction per message.** `OrderIntakeService` checks the messageId (duplicates), checks the version (stale), gives back the capacity held by the order's previous version, decides, and then saves the order, the committed load, the processed messageId and the decision event together. On SQLite the transaction starts with `BEGIN IMMEDIATE`, so writes are applied one at a time and two orders can never both take the last slot. A test races 30 parallel orders for 3 slots.
- **Parallel, but ordered where it matters.** `IntakeWorker` sends each message to one of N partitions by **store + ship date**. Each partition's consumer is started with `Task.Run`, so partitions run in parallel even though SQLite's async calls complete synchronously, and each partition handles its messages in arrival order, which is how Service Bus sessions behave. Trade-off: a single busy store and date (Black Friday) gets one consumer, but those orders compete for the same slots and can't be decided in parallel anyway.
- **Outbox for decisions.** Each decision event is saved in the same transaction as the decision, and `OutboxWorker` publishes pending events through `IDecisionPublisher`. Today that is `FileDecisionPublisher`, which writes a JSON-lines file. Moving to Service Bus means adding one new implementation and registering it. A decision is never published without being saved, and never lost after it is saved. Delivery is at-least-once, so OMS should dedupe on `(orderId, version)`.
- **SQLite with EF Core:** no setup, but real transactions and keys. Trade-offs: one writer at a time, and `EnsureCreated` instead of migrations. Both change in production (see Azure).
- **Left out on purpose** (time-boxed): Blazor UI, authentication, config reload, cancellations, and metrics beyond logs.

### Azure target architecture

```
OMS ──► Service Bus queue "order-intake" (sessions = storeId|shipDate, duplicate detection, DLQ)
          │
          ▼
   Azure Functions (isolated worker, .NET 10)  ──►  Azure SQL (orders, committed_load, inbox, outbox)
   - session trigger: 1 session = 1 bucket          │
   - same OrderIntakeService + rules                ▼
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
src/StoreOrderIntake/
  Controllers/     CapacityController: GET /stores/{storeId}/capacity/{date}, calls ICapacityService
  Services/        CapacityService, OrderIntakeService (one transaction per message), FileDecisionPublisher, each behind an interface
  Rules/           CapacityResolver, CarrierDeadlineCalculator, OrderEvaluator (business rules, no I/O)
  Workers/         IntakeWorker (reads OMS messages, partitioned consumers), OutboxWorker (publishes decision events)
  Models/          Api (responses), Config (capacity-config.json), Domain, Entities (EF tables), Messages (OMS contract)
  Data/            EF Core DbContext
  Program.cs       dependency injection and startup
tests/StoreOrderIntake.Tests/   rules, intake service, provided-messages and API tests
data/            provided assessment inputs (unchanged)
docs/ai/         AI usage notes and key prompts
AGENTS.md        context file for AI assistants (CLAUDE.md and .github/copilot-instructions.md point to it)
```

## AI artifacts

See [`docs/ai/`](docs/ai/README.md): where AI helped, where it was wrong, how its output was verified, and the key prompts.
The context file is [`AGENTS.md`](AGENTS.md).
