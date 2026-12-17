# AI usage

**Tool:** Claude Code (Claude Opus 5.5) in the Claude desktop app. It read the assessment, planned the work, wrote the
code and tests, and ran `dotnet build` / `dotnet test` / the app locally. I reviewed each step and made the product decisions.

**Context file:** [`AGENTS.md`](../../AGENTS.md), with `CLAUDE.md` and `.github/copilot-instructions.md` pointing to it. It holds
the non-negotiable rules (precedence, local-time cutoffs, `sentAt` as now, all reason codes, idempotency, single
transaction), so any assistant changing the code later keeps them.

**Key prompts:** see [prompts.md](prompts.md).

## Where AI helped
- **Spec analysis before any code.** It worked out the expected outcome of all 16 messages and named the trap each
  one tests: DST (m-011 vs m-012), store time zone (m-009), effective-dated schedule (m-013), override (m-014),
  shut-off over override (m-008), capacity shared across carriers with multiple codes (m-016). That table became the
  golden test.
- **Listing the ambiguities.** It drafted the assumptions and product-owner questions (update-before-create, partial
  acceptance, inclusive cutoff, invalid messages, shut-off codes). I chose each policy.
- **Scaffolding and boilerplate:** EF model, hosted services, minimal API endpoints, `WebApplicationFactory` tests.
- **Concurrency design:** inbox + version check + outbox in one transaction, partitioned lanes as a stand-in for
  Service Bus sessions, and tests that race 30 orders for 3 slots.

## Where it was wrong or needed correcting
- **Package versions.** `dotnet add package` with no version pulled EF Core / Mvc.Testing **11.0.1**, which target
  .NET 11 only, so restore failed (NU1202). Fixed by pinning to the newest **10.0.x** (10.0.16).
- **Duplicate policy changed during design.** The first plan said to *re-publish* the stored decision on a duplicate.
  Once the transactional outbox was in place, that would only add noise, so duplicates now produce no event.
- **Over-clever code that I simplified:**
  - A one-line LINQ sort for reason codes was hard to read, so it became an explicit rank lookup.
  - The "update arrived before create" note was first computed from EF change-tracker state, which was fragile. It
    now uses a plain `firstSeen` flag.
  - An unused `DefaultTimeout` line was removed.
- **Visibility.** A test called an `internal` helper before `InternalsVisibleTo` was added. The compiler caught it.
- **Its own output was mixed into the repo.** When the session moved into this folder, the app copied the planning
  notes into the repo root. They were removed, because a hand-written "answer key" next to the code isn't evidence the
  code works. The README table comes from the golden test instead.

## How the output was verified
1. **Facts checked independently.** The weekdays of every ship date and the Detroit/Chicago UTC offsets around the
   2026-11-01 DST change were checked with .NET `TimeZoneInfo` before the expected table was trusted.
2. **Golden test.** `GoldenFileTests` replays `data/order-messages.json` through the real processor and asserts all 16
   outcomes and the final committed loads. `ApiTests` does the same through the running host with 4 parallel lanes.
3. **Concurrency tests were run repeatedly** (5 runs in a row) to make sure they were not flaky. They cover 30-way
   contention for 3 slots, 20 concurrent redeliveries, and 10 concurrent versions of one order.
4. **Manual run.** `dotnet run`, then checking `GET /intake/log`, `GET /stores/101/capacity/2026-11-23` (cutoff
   `11:00-05:00` / `16:00Z`), and `out/decisions.jsonl` (14 events).
5. **Warnings are errors** (`Directory.Build.props`), so nothing compiles with nullable or other warnings.
