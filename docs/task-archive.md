# Lyntai (灵台) — Completed Task Archive

> **This is the ARCHIVE of finished work — the historical implementation plan + closed backlog, kept for
> the record. The ACTIVE backlog lives in [`../TASKS.md`](../TASKS.md) (open tasks only).** Per the
> task-lifecycle rule (`.claude/rules/task-lifecycle.md`), an entry is moved here from `TASKS.md` once it is
> fully done (committed + verified). `CHANGELOG.md` stays the release-facing log; this file is the
> task-level record (why/how, per-task).
>
> **Everything in this file is COMPLETE, by definition** — an entry arrives here only after it is committed
> and verified, so there is no open work below and no "current" state to summarize. Phases 0–7 built the
> library; the numbered Parts that follow are review/adoption hardening, consumer-driven generic gaps, the
> generation platform, the package restructure and the provider-lifetime seam.
>
> **This banner deliberately carries no counts.** It used to name a Part number and a test total, and both
> rotted — it read "Parts 0–12 · 866 tests" while the archive had reached Part 39 and the suite 1573, which
> is exactly the false "everything below is complete" summary the task-lifecycle rule warns about. For what
> is current: open work is [`../TASKS.md`](../TASKS.md), releases are `../CHANGELOG.md`, and the test/gate
> totals are whatever `node devtools/dev.mjs verify` prints today.
>
> _(Original header preserved below for the record.)_

---

> **Status: phases 0–7 + roadmap v0.3–v0.29 implemented** (agentic tool-calling, durable jobs, guards,
> secrets, semantic memory, three storage backends, governance decorators, storage feature toggles,
> actor/mailbox jobs, …). See `CHANGELOG.md` for per-release detail and `docs/ROADMAP.md` for the forward
> sequence.

> **For agentic workers:** REQUIRED SUB-SKILL: use `superpowers:subagent-driven-development` (recommended)
> or `superpowers:executing-plans` to implement this plan task-by-task. Steps use checkbox syntax.
>
> **Read `docs/2026-07-17-lyntai-design.md` first** — it pins every interface, the fork decisions, the
> fallback/CLI semantics, and what's out of scope. This file is the *sequence*; the spec is the *contract*.

**Goal:** a NuGet-packable, DI-first .NET 10 library giving a new app an LLM provider abstraction
(routing + fallback across CLI / API / MEAI-bridged providers) and pluggable SQLite storage plus the
LLM-ops layer (prompt registry, scoring, traces, task-scoped memory) — `AddLyntai(...)` and go.

**Architecture:** `Lyntai.Core` (interfaces + router/fallback + cortex + DI, no heavy deps) with adapter
packages that depend only on Core: `Lyntai.Storage.Sqlite`, `Lyntai.Providers.ClaudeCli`,
`Lyntai.Providers.OpenAiCompatible`, `Lyntai.Providers.ExtensionsAi`. Composed via DI; no adapter
references another. Verified by `tests/Lyntai.Tests` and the `samples/Lyntai.Playground` smoke.

**Tech stack:** net10.0 · C# 13 · Dapper · FluentMigrator · Microsoft.Data.Sqlite · FTS5 (trigram) ·
Microsoft.Extensions.{DependencyInjection,Http,AI} · xUnit · Node-based devtools (`dev.mjs`).

**Conventions (mirror the family — see `.claude/rules/dev-conventions.md`):** _[2026-08-05: that rule file
was retired in the canonical-rule sync; its content now lives in `.claude/rules/dotnet-package-layout.md`
(boundaries, naming, variation points) and `.claude/rules/repo-mechanics.md` (this repo's bindings). The
original wording is kept below because an archive is a record.]_ modules = interface in Core
+ impl in adapter; async Dapper + `snake_case` columns + `CAST(x AS REAL)` for doubles; FluentMigrator
numbered `YYYYMMDDNNNN` (never reuse); variation points are DI collections, never if/else; BOM-less UTF-8
sources; TDD (failing test first); commit per task. **Never commit without the user's approval.**

---

## Phase 0 — Solution & build scaffolding

Goal: `node devtools/dev.mjs build` and `node devtools/dev.mjs test` both green with an empty-but-real
solution. (devtools, `.gitignore`, `Directory.Build.props`, `.claude/`, `CLAUDE.md` are pre-seeded by the
planning session — verify, don't recreate.)

- [x] **0.1** `git init` (Lyntai gets its own repo, sibling to the others). Then `node devtools/dev.mjs install-hooks`.
- [x] **0.2** Create `Lyntai.slnx` referencing the projects created below.
- [x] **0.3** Create `src/Directory.Packages.props` (central package management) — pin: Dapper, FluentMigrator.Runner.SQLite, Microsoft.Data.Sqlite, Microsoft.Extensions.DependencyInjection.Abstractions, Microsoft.Extensions.Http, Microsoft.Extensions.AI (+ .Abstractions), Microsoft.Extensions.Logging.Abstractions, xUnit, xunit.runner.visualstudio, SQLitePCLRaw.bundle_e_sqlite3.
- [x] **0.4** Create empty projects + one `Class1`-free placeholder each so the solution builds:
      `src/Lyntai.Core`, `src/Lyntai.Storage.Sqlite`, `src/Lyntai.Providers.ClaudeCli`,
      `src/Lyntai.Providers.OpenAiCompatible`, `src/Lyntai.Providers.ExtensionsAi`,
      `samples/Lyntai.Playground` (Exe), `tests/Lyntai.Tests` (xUnit). Each `src/*` is `<IsPackable>true</IsPackable>`
      with package metadata; Playground/Tests are not packable.
- [x] **0.5** Add project references: every adapter + Playground + Tests → `Lyntai.Core`; Tests → all adapters.
- [x] **0.6** One trivial passing xUnit test (`SmokeTests.SolutionBuilds`) so `dev.mjs test` has something green.
- [x] **0.7** Commit: `chore: solution scaffolding + central package management`.

**Acceptance:** `dev.mjs build` restores + builds all 7 projects; `dev.mjs test` runs 1 passing test;
`dev.mjs check-sensitive --tree` is clean.

---

## Phase 1 — Core abstractions (`Lyntai.Core`)

Goal: every interface/type from spec §5 exists; the pure logic (router fallback, dedup, cooldown, prompt
render + placeholder guard, scoring aggregation, `FtsQuery`, `ProcessRunner`) is unit-tested. No provider
or DB yet — router is tested against fake in-memory `ILlmProvider`s.

- [x] **1.1 LLM value types** — `Llm/LlmMessage.cs`, `LlmRequest.cs`, `LlmReply.cs`, `LlmChunk.cs`, `LlmUsage.cs`, `LlmTool.cs`, `LlmVerdict.cs`, `LlmCandidate.cs`. Records exactly as spec §5.1. Test: construction + record equality. Commit.
- [x] **1.2 `ILlmProvider` / `ILlmRouter` interfaces** — `Llm/ILlmProvider.cs`, `Llm/ILlmRouter.cs`. No impl yet. Commit.
- [x] **1.3 `DeadHostTracker`** — `Llm/DeadHostTracker.cs`: N consecutive fails → cooldown window; any success resets; thread-safe (lock). **Inject a clock** (`Func<DateTimeOffset>` / `TimeProvider`) — no `DateTime.Now` in logic, so tests are deterministic. Tests: fails-below-threshold stays live; hits-threshold goes dead; success resets; cooldown expiry re-lives. Commit.
- [x] **1.4 Candidate dedup** — `Llm/CandidateDedup.cs`: drop repeat `(providerId, model)`, first wins, preserve order. Tests: dup primary stripped; order preserved; empty → empty. Commit.
- [x] **1.5 `LlmRouter` (non-streaming fallback)** — `Llm/LlmRouter.cs` implementing `ILlmRouter.CompleteAsync`. Semantics from spec §6: dedup → try in order → `Failed`/`Timeout` advances, `RateLimited` circuit-breaks (stop, surface), `Refused` surfaces (no fallback), skip dead hosts, log each attempt (`ILogger`). Tests (fake providers returning scripted verdicts): first-ok returns it; first-failed→second-ok; all-failed→last error; rate-limited stops immediately; refused stops immediately; dead provider skipped. Commit.
- [x] **1.6 `LlmRouter` (streaming, no-fallback-after-token)** — `StreamAsync`: pre-content error advances to next candidate; **once any content chunk is yielded, errors pass through unchanged**. Tests: pre-content failure falls over; mid-stream error after a token is passed through (no second candidate invoked); success streams straight through. Commit.
- [x] **1.7 `ProcessRunner`** — `Process/ProcessRunner.cs`: `UseShellExecute=false`, `ArgumentList` only, stdin write (BOM-less UTF-8), stdout/stderr capture (BOM-less UTF-8), per-call timeout, `Kill(entireProcessTree:true)` on cancel/timeout, resolved-path cache (`where.exe`/`which`, prefer `.cmd`/`.exe`). Tests (spawn `dotnet --version` or a tiny node script): captures stdout; honors timeout→kill; passes stdin through. Commit.
- [x] **1.8 `IPromptRegistry` + `PromptRegistry`** — `Prompt/IPromptRegistry.cs`, `Prompt/PromptRegistry.cs`: override key `lyntai.prompt.<name>` from `IKeyValueStore`, `{placeholder}` fill, **reject an override that drops a placeholder present in the default**. Tests: no-override renders default+vars; override wins; missing-placeholder override rejected (throws/falls back to default — pick one, document it); unknown `{var}` left literal or errors (document). Commit.
- [x] **1.9 Cortex interfaces** — `Cortex/IScorer.cs`, `Cortex/LlmScorerBase.cs` (abstract; one-shot judge via `ILlmRouter`, parses `{score,reason}`), `Cortex/IScoringService.cs`, `Cortex/ScoreModels.cs` (`ScoreContext`, `ScoreResult`, `ScoredResult`), `Cortex/ITraceService.cs` + `TraceModels.cs` (`RunTrace`, `TraceStep` — kind/label/tokens/cost/durationMs). Interfaces + models only. Commit.
- [x] **1.10 `ScoringService`** — `Cortex/ScoringService.cs`: iterate `IEnumerable<IScorer>`, skip `null` results, aggregate. Tests: two fake scorers both run; a scorer returning null is omitted; grouping preserved. Commit.
- [x] **1.11 Storage domain interfaces** — `Storage/IKeyValueStore.cs`, `Storage/IConversationStore.cs`, `Storage/IMemoryStore.cs`, `Storage/IScoreStore.cs`, `Storage/ITraceStore.cs`, `Storage/IDbConnectionFactory.cs`, plus DTOs (`Thread`, `ChatMessage`, `MemoryEntry`, etc.). Interfaces + DTOs only; impls in Phase 2. Commit.
- [x] **1.12 `FtsQuery`** — `Storage/FtsQuery.cs`: drop `<3`-char tokens, quote the rest, OR-join; return null when nothing usable (caller falls back to LIKE). Tests: short tokens dropped; special chars quoted; all-short → null. Commit.
- [x] **1.13 DI builder** — `DependencyInjection/LyntaiBuilder.cs` + `ServiceCollectionExtensions.AddLyntai(...)`. `LyntaiBuilder` collects provider registrations, storage registration, scorer registrations, default candidate order; `AddLyntai` wires `ILlmRouter`, `IPromptRegistry`, `IScoringService`, `ITraceService` into DI. Provider/storage-specific `Add*`/`Use*` extension methods live in their adapter packages but extend `LyntaiBuilder`. Test: `AddLyntai` with a fake provider + in-memory KV resolves `ILlmRouter` and round-trips a completion. Commit.
- [x] **1.14 Options + env overrides** — `LyntaiOptions.cs`: timeouts, cooldown threshold/window, default model per consumer; bind from config + `LYNTAI_*` env. Tests: env override beats config; defaults applied. Commit.

**Acceptance:** `dev.mjs test` green; router fallback + streaming semantics + prompt guard + dead-host + dedup all covered by passing unit tests; no I/O in Core tests.

---

## Phase 2 — SQLite storage (`Lyntai.Storage.Sqlite`)

Goal: every storage domain interface has a working SQLite implementation, migrated + FTS-indexed, verified
by integration tests against a temp db. `builder.UseSqliteStorage(path)` wires them all.

- [x] **2.1 `SqliteConnectionFactory`** — `IDbConnectionFactory` impl: `MatchNamesWithUnderscores=true` (static ctor), pooled `Open()` with `PRAGMA journal_mode=WAL; busy_timeout=5000; foreign_keys=ON`. Test: opens, pragmas applied, round-trips a scalar. Commit.
- [x] **2.2 Migration runner + base** — `Migrations/` with FluentMigrator wiring; `MigrationRunnerService` discovers + applies on `UseSqliteStorage`. Test: fresh temp db → runner applies → `VersionInfo` populated. Commit.
- [x] **2.3 Migration `202607170001_KeyValue`** + `KeyValueStore` — `app_config(key PK, value, updated_at)`. Tests: set/get/delete; overwrite updates `updated_at`; missing key → null. Commit.
- [x] **2.4 Migration `202607170002_Conversation`** + `ConversationStore` — `thread`, `message` tables (FK message→thread, `foreign_keys=ON`). Tests: create thread, append messages, list by thread ordered, delete cascades. Commit.
- [x] **2.5 Migration `202607170003_Memory` (+ FTS5 trigram)** + `MemoryStore` — `memory_entry` external-content `memory_fts` (trigram) kept in sync by AFTER INSERT/DELETE/UPDATE triggers, backfilled in-migration. Recall via `FtsQuery` MATCH + `bm25()`, LIKE fallback; task/scope filter; bounded (cap entries), fail-open (recall never throws on empty/short query). Tests: remember→recall by substring (incl. a CJK substring, proving trigram); scope filter; cap enforced; short-query LIKE fallback. Commit.
- [x] **2.6 Migration `202607170004_Score`** + `ScoreStore` — persist `ScoredResult`s per session (`CAST(score AS REAL)` in SELECTs). Tests: save+load; double round-trips exactly (guards the affinity trap). Commit.
- [x] **2.7 Migration `202607170005_Trace`** + `TraceStore` — `run_trace` + `trace_step`. Tests: save trace with steps, load by session, token/cost totals preserved. Commit.
- [x] **2.8 `UseSqliteStorage` extension** on `LyntaiBuilder` — registers factory + all five stores + runs migrations. Test: `AddLyntai(b => b.UseSqliteStorage(tempDb))` resolves every store interface and each round-trips. Commit.

**Acceptance:** integration tests green against a per-test temp db (created, migrated, deleted); FTS CJK-substring recall proven; no double-affinity regressions.

---

## Phase 3 — Claude CLI provider (`Lyntai.Providers.ClaudeCli`)

Goal: `builder.AddClaudeCliProvider()` yields an `ILlmProvider` (`Id="claude-cli"`) that spawns the
authenticated `claude` CLI via `ProcessRunner`, parses stream-json, maps to `LlmReply`/`LlmChunk` +
verdict. Tested entirely against the **provider-stub** (no real tokens).

- [x] **3.1 Arg builder** — `ClaudeArgs.cs`: static argv (`--output-format stream-json`, `--verbose`, model, disallowed UI tools); dynamic content (the prompt) goes via stdin, never argv. Unit test: argv shape; prompt never in argv. Commit.
- [x] **3.2 stream-json parser** — `StreamJsonParser.cs`: translate `{system,assistant,user,result}` lines → `LlmChunk`/text + `LlmUsage` + cost. Unit test against captured fixture lines (incl. the stub's output). Commit.
- [x] **3.3 `ClaudeCliProvider`** — `CompleteAsync` + `StreamAsync` over `ProcessRunner`; `CLAUDE_CMD` / `LYNTAI_PROVIDER_CMD` env override (points at the stub in tests); no-output → `Failed` with stderr tail in `Detail`; timeout → `Timeout`. Integration tests (env → provider-stub): completion returns stub text + `Ok`; empty-output → `Failed`; streaming yields chunks then done. Commit.
- [x] **3.4 `AddClaudeCliProvider`** extension on `LyntaiBuilder`. Test: registered, resolvable via router by id. Commit.

**Acceptance:** provider tests green against the stub with zero network/real-CLI dependency; spawn hygiene (ArgumentList, stdin, kill-tree) exercised.

---

## Phase 4 — OpenAI-compatible provider + router end-to-end (`Lyntai.Providers.OpenAiCompatible`)

Goal: an HttpClient-based provider covering OpenAI/Ollama/OpenRouter-style endpoints, with URL-native
detection + payload normalization, wired so the **router fallback works across a CLI provider and an HTTP
provider**.

- [x] **4.1 Provider detection** — `ProviderDetect.cs`: hostname/path shape → `openai` | `ollama` | …, fail-open to OpenAI-compat. Host-match must be exact/subdomain (not substring — guard `anthropic.com.evil.com`). Tests table-driven. Commit.
- [x] **4.2 Payload builders** — `Payloads/OpenAiPayload.cs`, `Payloads/OllamaPayload.cs`: canonical `LlmRequest` → provider schema (Ollama tool `arguments` as object vs OpenAI string; `num_ctx`; `response_format` for structured output). Unit tests: message mapping; tool-arg normalization; schema round-trip. Commit.
- [x] **4.3 `OpenAiCompatibleProvider.CompleteAsync`** — `HttpClient` (from `IHttpClientFactory`), map HTTP status → verdict (429→`RateLimited`, 5xx/timeout→`Failed`/`Timeout`, content-filter→`Refused`), tolerant JSON extraction. Tests against a stubbed `HttpMessageHandler`: 200→`Ok`+text; 429→`RateLimited`; 500→`Failed`; malformed→one-retry→`Failed`. Commit.
- [x] **4.4 `OpenAiCompatibleProvider.StreamAsync`** — SSE parse (`data:` lines, `[DONE]`), first-token marks committed. Tests: chunks parsed in order; `[DONE]` terminates; pre-content 500 surfaces as error chunk (lets router fall over). Commit.
- [x] **4.5 `AddOpenAiCompatibleProvider(id, cfg)`** extension (BaseUrl, apiKey, default model, dead-host wired to `DeadHostTracker`). Commit.
- [x] **4.6 Router end-to-end integration** — in Tests: `AddLyntai` with claude-cli (stub) + openai-compatible (stubbed handler) + `DefaultCandidates`. Tests: primary-fails→secondary-serves; streaming never falls back after a token across the two real provider types; dead-host cooldown skips a downed provider then re-tries after expiry. Commit.

**Acceptance:** two heterogeneous providers behind one router; all §6 fallback semantics proven end-to-end.

---

## Phase 5 — Cortex layer implementations

Goal: prompt registry, scoring (incl. an LLM judge), traces, and task-scoped memory work end-to-end over
the stores + router.

- [x] **5.1 Wire `PromptRegistry` to `IKeyValueStore`** (Phase 1.8 used a fake) — integration test: override persisted in SQLite KV changes the rendered prompt. Commit.
- [x] **5.2 Two built-in deterministic scorers** — e.g. `OutcomeScorer`, `StructureScorer` in `Cortex/Scorers/` (generic, no domain assumptions; document what each checks). Tests. Commit.
- [x] **5.3 One `LlmScorerBase` judge scorer** (e.g. `RelevancyScorer`) — runs through the router; against the provider-stub's `SCORING TASK` path returns a deterministic `{score,reason}`. Integration test. Commit.
- [x] **5.4 `ScoringService` → `IScoreStore`** — evaluate persists results. Integration test: evaluate a context, results readable from the store. Commit.
- [x] **5.5 `TraceService` → `ITraceStore`** — `Begin`/record steps/token+cost totals persisted; `GetAsync` reads back. Integration test. Commit.
- [x] **5.6 `MemoryStore` composition helper** — task-scoped recall bounded + appended to a prompt (the `IPromptComposer`-style helper from Sonora, fail-open). Integration test: remembered facts surface in a composed prompt; outage → prompt still renders. Commit.

**Acceptance:** the LLM-ops loop (prompt override → run → score → trace → remember) works against SQLite + the stubbed router.

---

## Phase 6 — MEAI bridge, sample, e2e

Goal: any `Microsoft.Extensions.AI` `IChatClient` becomes a Lyntai provider; the Playground exercises the
full stack; the devtools e2e harness is green.

- [x] **6.1 `ExtensionsAiProvider`** — `Providers/ExtensionsAiProvider.cs`: adapt `IChatClient` → `ILlmProvider` (map `LlmRequest`↔`ChatMessage`/`ChatOptions`, streaming via `GetStreamingResponseAsync`, usage, verdict from exceptions). Tests against a fake `IChatClient`. Commit.
- [x] **6.2 `AddExtensionsAiProvider(id, IChatClient)`** extension. Test: a fake `IChatClient` serves through the router by id. Commit.
- [x] **6.3 `Lyntai.Playground`** — console app: `AddLyntai` with SQLite + claude-cli + an openai-compatible endpoint + default candidates; run a completion, score it, persist a trace, recall memory; print results. Honors `LYNTAI_PROVIDER_CMD` so it runs against the stub with no real tokens. Commit.
- [x] **6.4 devtools e2e** — `devtools/scripts/e2e/p1.mjs`: boot the Playground against a temp data dir with `LYNTAI_PROVIDER_CMD` = provider-stub, assert it completes + wrote a trace + a memory row. Wire into `dev.mjs e2e`. Commit.

**Acceptance:** `dev.mjs e2e` green (Playground full-stack smoke against the stub); MEAI bridge round-trips a fake `IChatClient`.

---

## Phase 7 — Packaging & docs

Goal: the library is consumable as NuGet packages with a clean README.

- [x] **7.1 Package metadata** — per `src/*` csproj: `PackageId` (`Lyntai.Core`, …), description, authors, license, repo url, `PackageReadmeFile`. Version from `src/Directory.Build.props` (`VersionPrefix`).
- [x] **7.2 `dev.mjs pack`** — `dotnet pack` all packable projects → `publish/packages/*.nupkg`; print ids + sha256. Commit.
- [x] **7.3 README** — the §10 "consuming Lyntai" story: install, `AddLyntai(...)`, the four provider/storage add-ons, a minimal working snippet. Commit.
- [x] **7.4 Final self-review** — `dev.mjs test` + `dev.mjs e2e` + `dev.mjs check-sensitive --tree` all green; spec §5 interfaces all implemented; out-of-scope items (§9) genuinely absent.

**Acceptance:** `dev.mjs pack` produces restorable packages a throwaway consumer project can `AddLyntai` against and run a stubbed completion.

---

# Review follow-up (2026-07-18) — active backlog

Backlog from an independent review of v0.27.2 (four adversarial reviewers over LLM core/governance,
jobs/agents/guards/secrets, storage/memory, plus a Sonora-adoption gap analysis). Findings with a
`file:line` were verified in code. **Part 1** = confirmed defects the 571 tests + prior review passes
missed. **Part 2** = capabilities Lyntai still lacks for the Sonora app to adopt it. Read
`.claude/knowledge/pitfalls.md` first; several of these are "passing tests ≠ correct" — add the test that
would have caught the bug.

## Part 1 — Review fixes

- **T1 · Denylist jail bypass on the native tool-calling path**
- **T2 · Durable-job poison-pill is unbounded on a worker crash**
- **T3 · Response-cache cross-model collision when per-consumer default models differ**
- **T4 · Streaming `finish_reason=tool_calls` emits a spurious `Refused` after content**
- **T5 · Memory recall matches "any token" (SQLite FTS) vs "contiguous phrase" (Postgres/InMemory)**
- **T6 · Usage-budget consumer key: InMemory case-insensitive vs SQL case-sensitive**
- **T7 · pgvector throws on a dimension-mismatched row; semantic recall isn't fail-open**
- **T8 · Router treats a provider's own `OperationCanceledException` as caller-cancel**
- ...and 5 more closed items (full text in git history).

## Part 2 — Sonora-adoption gaps (features Lyntai lacks)

- **S1 · Portable secret vault: DPAPI protector + recovery-key DEK envelope**
- **S2 · Job admission-control seam + first-class `Paused` state**
- **S3 · Live job progress + step reporting on `JobContext`**
- **S4 · Per-request refusal-pattern seam**
- **S5 · Document the "rate-limit → surface" recipe for single-provider adopters**
- **S6 · (nice-to-have) curated-memory variant of `IMemoryStore`**

## Part 3 — Review round 2 (2026-07-18)

- **N1 · Concurrent step-log reports lose steps on the SQL backends**
- **N2 · Recovery-KDF iteration count is honored from the envelope with no floor**
- **N3 · Envelope `version` is written but never enforced on read**
- **N4 · Nits (batch, non-blocking)**

## Part 4 — Consumer-driven gaps (Sonora integration)

- **C1 · Per-request timeout override (for the CLI-agent / long-tool-loop path)**

## Part 5 — Adoption gaps: cortex + scoring (2026-07-18)

- **A1 · `IScoreStore`: upsert + cross-session aggregate + bulk export — HARD (blocker)**
- **A2 · `IScoringService`: evaluate WITHOUT persisting even when a store is wired — HARD (blocker)**
- **A3 · `LlmScorerBase`: per-scorer model + consumer hook — HARD (blocker)**
- **A4 · `IScorer.Description` (optional) — nice-to-have**
- **A5 · Document the `ScoreContext.Extra` domain-dimension pattern — nice-to-have**
- **A8 · `LlmScorerBase`: an applicability skip hook (don't judge N/A dimensions) — HARD (blocker)**
- **A6 · Live per-consumer model override read into `ResolveModel` — HARD (blocker)**
- **A7 · Surface the placeholder-contract violation to the caller — should-have**

## Part 6 — Agentic self-driving-agent session (generic primitive) (2026-07-19)

Surfaced trying to migrate a real adopter's (Gatherlight's) **interactive two-gate chat** — plan
(read-only) → human approve → execute (write, scope-guarded) → human review diff → commit — off its
hand-rolled native `ClaudeCliRunner` onto Lyntai. This is the ONE remaining Lyntai gap blocking that
adopter, **and the prerequisite for its cortex migration** (Part 5): the app's cortex — prompt/model
tuning — is overwhelmingly consumed by THIS flow, so cortex can't move onto Lyntai until the flow does.

## Part 7 — App-owned storage: use your own table, no duplication (2026-07-19)

- **P1 · Configurable KV key prefix on the cortex stores — should-have (adoption)** — `keyPrefix` ctor arg on both stores + `LyntaiOptions.PromptKeyPrefix`/`ModelKeyPrefix`; `KeyPrefix` const → `DefaultKeyPrefix` + instance property;...
- **P2 · Generic conversation store — a typed event stream, not just role/text chat — should-have (generic capability)** — `ChatMessage` gains `Kind`/`Payload` (Role/Content kept as aliases); `ChatThread` gains opaque `Metadata` + `SetThreadMetadataAsync`; message colum...
- **P3 · App-owned storage — REDESIGNED per the design principle — should-have (adoption)**

## Part 8 — "Generic + sustainable" review sweep (2026-07-19)

- **R1 · "Plug your own impl" is broken for storage + the README claim is false** — Sqlite+Postgres domain stores now `TryAddSingleton` (match InMemory); pre-registered app impl wins; README claim now true; AddEmbeddings audited (e...
- **R2 · Guards don't cover the agent tool loop** — `IGuardRail.InspectToolCallAsync`/`InspectToolResultAsync` (default methods reusing existing guards); `ToolLoop` gates each call's args + observati...
- **R3 · Response-gate `Replace` only rewrites `Text`, leaving `ToolCalls`/`Detail`** — response Replace now clears `ToolCalls`+`Detail` too (GuardedLlmClient + rail re-threading); replacement is the whole sanitized reply. - `Guards/Gu...
- **R4 · Trace subsystem is orphaned from the agent flows** — chosen: document `ITraceService` as the BYO/app-driven persisted-trace API; OTel Activity spans are the automatic path. Clarified in `ITraceService...
- **R5 · Cross-backend parity is under-verified (Postgres false-green + missing shared contracts)** — `[SkippableFact]`+`Skip.IfNot` (Xunit.SkippableFact) so Postgres tests SKIP visibly, not false-green; extracted KeyValue/Conversation/Memory/Trace/...
- **R6 · SQLite memory dedup is non-atomic (data-integrity divergence)** — added `UNIQUE(task_key, scope, content)` (`ux_lyntai_memory_dedup`, replaces the non-unique prefix index) + `INSERT … ON CONFLICT DO UPDATE` (match...
- **R7 · README/CHANGELOG version drift (ships in every nupkg)** — README Status refreshed to v0.28.5; agent-session moved from Unreleased → `## 0.28.5`; added `dev.mjs doctor` pack-guard (README Status version mus...
- **R8 · Verdict classifier is English/regex-biased + not extensible; `ContextWindowExceeded` unreachable on typed-exception paths** — `FromException` scans the inner-exception chain (typed "too long" → ContextWindowExceeded); added `AddErrorTextMatcher` consumer seam (disposable,...
- ...and 13 more closed items (full text in git history).

## Part 9 — Feature/module toggles: enable only what you use (2026-07-20)

- **F1 · Feature toggle model + gated registration + selective migration — should-have** — `[Flags] StorageFeature` (9 domains + All); `UseSqliteStorage`/`UsePostgresStorage(…, features)` gate registration per feature AND migrate only sel...

## Part 10 — Actor/mailbox model for durable jobs (2026-07-20)

- **A1 · Ordered single-owner-per-key durable jobs (actor mailboxes) — should-have** — `JobSpec`/`IJobQueue.EnqueueAsync` gain an optional `partitionKey`. Jobs sharing a `(lane, partitionKey)` run **one-at-a-time in FIFO (enqueue) ord...

## Part 11 — Consumer-driven gaps: Gatherlight conversation-store adoption (2026-07-20)

- **G1 · `ClaudeToolCalls.FilePathOf` should also read `notebook_path` / `path`, not only `file_path`**
- **G2 · Agent-session `FinalText` should fall back to accumulated assistant text when the terminal `result` is empty**
- **G3 · `IConversationStore` count + filtered/paged list (avoid list-all-then-filter)**

## Part 12 — Consumer-driven gap: curated memory with task + scope (Sonora adoption, 2026-07-22)

- **CM1 · Optional `task` + `scope` on curated memory**

## Part 13 — Assistant coding-system: no-global-memory + sibling coding pattern (2026-07-22)

✅ done 2026-07-22 — Adopted a sibling project's in-repo coding-system discipline: project
facts live in the repo, not in Claude Code's global auto-memory. Added `.claude/rules/no-global-memory.md`
(+ `minimise-bash-prompts.md`, `no-tmp-for-repo-files.md`, `TEMPLATE.md`) and the `RULES_INDEX.md` loading
model / evolve-the-system / invariants; migrated the 9 `lyntai-*` global memories into `docs/DECISIONS.md`
(the `ILlmClient` front door/the `lyntai_` prefix rule already covered two, D3–the `StorageFeature` selective-migration design added the rest).

## Part 14 — App-configurable memory retention policy (multi-strategy) (2026-07-22)

✅ done 2026-07-22 — `IMemoryStore` size management is now an app-configurable `MemoryRetentionPolicy`
(DECISIONS — the configurable memory-retention policy), mirroring the configurable `RoutingPolicy`. Requirement (user): "multi-way / configurable
so the app has control", production-grade, drawing on existing agent-memory systems (LangChain
buffer-window/token-buffer, MemGPT eviction).

## Part 15 — Opt-in memory-prune cron job (2026-07-22)

✅ done 2026-07-22 — Follow-on to Part 14 (DECISIONS — the configurable memory-retention policy). On-write eviction only bounds scopes you keep
writing to; a cold `(taskKey, scope)` accumulates expired rows. `builder.AddMemoryPruneJob(cron,
olderThan?, taskKey?)` registers an internal `MemoryPruneJobHandler` (`IJobHandler` over
`IMemoryStore.PruneAsync`, idempotent) + a cron `JobSchedule` on the EXISTING durable-jobs + cron
machinery — Lyntai owns the prune work, the app owns the pump (no self-run timer; consistent with the "no
host" boundary the platform-kit direction/the platform-kit direction). Handler + payload record are internal (only `AddMemoryPruneJob` is public surface).
TDD'd (handler parses payload / removes; registration wires one handler + N schedules; bad cron throws).
Decided WITH the user: needed because this is a generic library used across many apps (unbounded cold-scope
growth is the real case).

## Part 16 — Code-review follow-ups: close every deferred finding (2026-07-22)

✅ done 2026-07-22 — The workflow code review of Part 14/15 surfaced 10 findings; 4 confirmed bugs + the
dedup landed in `f6fc301`. Per the user's "complete them all", the deferred/refuted rest were closed too:

## Part 17 — CLI runner: `StreamLinesAsync` stdin/stdout pipe deadlock on large prompts (2026-07-23)

✅ done 2026-07-23 — `StreamLinesAsync` now fires the stdin write **concurrently** with the stdout read loop
(was: `await` the full write + close stdin BEFORE the first read) and observes the write's outcome after the loop
(a broken pipe / cancel is already swallowed in `WriteStdinAsync`; the real signal stays exit-code / stderr /
`timedOut`). The old write-then-read serialization deadlocked on a prompt > the OS pipe buffer against a child
that emits stdout before draining stdin (parent filling the stdin pipe ⟂ child filling the un-drained stdout
pipe) and hung to the caller's timeout; now stdout drains as stdin is fed, matching `RunAsync`'s read-first
ordering. TDD: `Stream_lines_does_not_deadlock_on_large_stdin_with_interleaved_stdout` (512 KB stdin + a node
child that writes ~256 KB stdout BEFORE reading stdin) FAILED with `ProcessTimeoutException` on the pre-fix code
and passes now; `Stream_lines_passes_small_stdin_through` guards the small-prompt path. Windows-deterministic
(node's pipe writes are synchronous, so the child's up-front stdout burst blocks its event loop before it reads

## Part 18 — CLI completion: inactivity-based dead detection (buffered path) (2026-07-23)

✅ done 2026-07-23 — Took option (a): `ProcessRunner.RunAsync` now measures child **inactivity**, not wall
clock — it reads stdout in chunks and re-arms `timeout` on each read (stdin written concurrently, its clock
re-armed too), so a slow-but-ALIVE turn (big prompt / long tool loop) runs to completion while a child gone
SILENT for the window is killed — the same discipline `StreamLinesAsync` already used. A new absolute
`maxDuration` backstop bounds a child that never stalls but never finishes, and `ProcessResult.TimeoutKind`
(`Inactivity` vs `MaxDuration`) reports which clock fired. `ClaudeCliProvider.CompleteAsync` passes the
resolved timeout as the inactivity window and `MaxProviderTimeout` (raised to the window if a consumer budget
exceeds the ceiling, never below it) as the backstop, surfacing the distinction in the timeout `Detail`.
**Seam note:** `IProcessRunner.RunAsync` gained an optional `maxDuration` parameter — callers stay
source-compatible; a BYO `IProcessRunner` must add it to its override (the three test fakes did). TDD:

## Part 19 — agent-manager desktop adoption + curated-memory papercuts (CM1/CM2/CLI1/TL1/TL2/PR1)

- **CM1 — dedup-on-add for `ICuratedMemoryStore.AddAsync`.** — Added `dedup` (default false) to `ICuratedMemoryStore.AddAsync`. When true the add is idempotent on the (kind, content, task, scope) identity: retu...
- **CM2 — `scope` filter on `ICuratedMemoryStore.ListAsync`.** — Added a strict-equality `scope` filter to `ListAsync` (before `limit`; null = no filter, unchanged). Across all three backends. TDD: `CuratedMemory...
- **CLI1 — headless "skip all permissions" for `ClaudeAgentSession`.** — Added an opt-in `SkipAllPermissions` bool to `ClaudeAgentOptions`. When set, `ClaudeAgentArgs.Build` emits `--dangerously-skip-permissions` and sup...
- **TL1 — surface token usage on `ToolLoopResult`.** — Added nullable `ToolLoopResult.Usage` (init property, like `LlmReply.ToolCalls`). The loop aggregates every front-door reply's `LlmUsage` (summed i...
- **TL2 — live progress from `IToolLoop`.** — Added `IToolLoop.StreamAsync(req, maxIterations?, ct)` yielding `AgentStreamEvent`s (ToolCall/ToolResult per round-trip, assistant TextDelta(s), a...
- **PR1 — default `IProcessRunner`: Windows launcher-shim resolution + forced UTF-8.** — On inspection the default `ProcessRunner` ALREADY forced BOM-less UTF-8 on all three streams and resolved `.cmd`/`.exe` shims; the real remaining g...

## Part 20 — Whole-library foundation-hardening pass (2026-07-26)

✅ done 2026-07-26 — Not a `TASKS.md` task but the archive records it as the third consolidation review:
six parallel subsystem reviews (~80 findings) → verified per finding → three correctness clusters
(router/rate-limiter/cache · infra/DI/scheduler/vault · provider bridges/guards/orchestrator/prompts), a
storage refactor (async `OpenAsync` sweep, `JobStoreSql`+`JobRow` shared state machine,
`LazyMigratingConnectionFactory`, `VectorMath`, `TagPasses`, cross-backend divergence fixes), an
LLM/agents dedup cluster (`DelegatingLlmClient` base, router `LiveCandidates`, `GuardRail` shared gate
loop, API-honesty renames), and test-suite hygiene (shared fakes, per-db pool clears, coverage pins).
Then a **round-2 adversarial review of the pass's own diff** (48-agent workflow) confirmed 5 regressions
round 1 introduced — composed-prompt gating, placeholder key-grammar narrowing, stdin drain-liveness,
thrown-Refused terminality, inert streamed-usage fix — all fixed with regression tests, plus

## Part 21 — 1.0-prep: infrastructure + final API sign-off (2026-07-27; unreleased)

✅ done 2026-07-27 — Also in the part (not `TASKS.md` items): push/PR CI running the full `verify` gate
[later removed the same day at the owner's direction — process is fully manual, see `DECISIONS.md` the manual-verification call];
SourceLink/deterministic CI builds; the design-contract reconciliation amendment; and the **final API
sign-off pass** — an 18-finding audit of the whole public surface, closed by a batch of pre-1.0 breaking
renames/reshapes (`UseDefaultCandidates`, `SchemaMigration` enum, required `AddSecretVault` key +
`AddPlaintextSecretVault`, `IResponseCache.GetAsync`/`RemoveAsync`, `IProcessRunner`
inactivity/maxDuration reshape, `TaskKey`/`ContextSize`/`*Tokens`, wire-format types internal) plus
additive read paths (`IKeyValueStore.ListKeysAsync`, `IJobQueue.GetAsync`/`ListAsync`,
`AddScorer(factory)`/`AddEmbeddings<T>`), an ApiSurface renderer upgrade
(sealed/abstract/static/required) with all 11 baselines regenerated deliberately, and a real

- **P3 — Azure OpenAI preset endpoint shape.** — Outcome: verified against Azure's current `/openai/v1` (v1 GA API) docs; `ProviderDetect.AzureOpenAi` flavor (detects `*.openai.azure.com`), bare-r...
- **L8 — async `IUsageTracker`.** — Outcome: `RecordAsync`/`TotalAsync`/`ResetAsync` (`ValueTask`) across all 3 backends + `BudgetedLlmClient`; per-consumer totals aggregate case-inse...

## Part 22 — Curated-memory as a searchable, metadata-carrying catalog (CMEM3–CMEM6)

- **CMEM3 — optional `Title` on `CuratedMemory`.** — Outcome: `CuratedMemory.Title` (trailing optional record param), `AddAsync` `title` param placed AFTER `dedup` so no pre-existing positional call s...
- **CMEM4 — keyword `SearchAsync` on `ICuratedMemoryStore`.** — Outcome: `SearchAsync(query, kind?, taskKey?, scope?, enabledOnly?, limit?)` matching CONTENT + TITLE with the ListAsync-family strict filters (ena...
- **CMEM5 — `kind` on `ICuratedMemoryStore.UpdateAsync`.** — Outcome: `UpdateAsync` gains a trailing optional `kind` param (placed AFTER `title`, before `ct`, so no pre-existing positional call site silently...
- **CMEM6 — generic `Metadata` field + relational query index; fold & drop `Source`/`Title`.** — Outcome: `CuratedMemory` drops `Source`/`Title`, gains `IReadOnlyDictionary<string,string>? Metadata`; `AddAsync`/`UpdateAsync` drop the `source`/`...

## Part 23 — Deferred-findings burn-down (post-sign-off maintenance)

- **I14 — bound `StreamLinesAsync`'s stderr capture** — Outcome: `ReadTailAsync` (rolling 500-char StringBuilder window, chunked reads, completes on child EOF like `ReadToEndAsync` did) replaces the unbo...
- **L10/L11 — rate-limiter half-live options claim + `LlmVerdictClassifier` custom-matcher lock/copy-per-call** — Outcome: **L10** — `TokenBucketRateLimiter` options are now FULLY live (matching `HasEffectiveLimit`'s documented claim): rate/burst are per-acquir...
- **S3 — shared cap-evict SQL for the memory stores.** — Outcome: `MemoryEviction.CapEvictSql(mode)` in Core returns the one statement; both stores' `CapEvictAsync` collapse to a Dapper one-liner executin...
- **S11 — drop the `(object?)x ?? DBNull.Value` dance in the Postgres stores** — Outcome: all 20 sites (PostgresCuratedMemoryStore + PostgresMemoryStore) now bind typed nullable members directly — Dapper infers the DbType from t...
- **T14 — de-flake the two wall-clock-coupled tests** — Outcome: the abandonment test now POLLS to a 15s deadline for the heartbeat file to hold its size across two consecutive 300ms windows (≥5 missed b...
- **T5 — mid-stream CALLER-cancellation tests** — Outcome: **T5** — router pin (cancel after the first committed chunk → OCE propagates, no fabricated terminal Error, zero fallback calls; `FakeLlmP...
- **T4 remnants — Postgres coverage:** — Outcome: `Fail_with_retry_requeues_available_later` lane-parameterized and routed through the `JobPg` runner (timestamptz retry math now exercised)...
- **S8 — move the remaining 4 Row-DTO pairs (trace/score/prompt-version/usage) to Core**
- ...and 3 more closed items (full text in git history).

## Part 24 — Built-in embedder for the OpenAI-compatible provider (2026-07-27)

- **EMB1 — ship an `IEmbedder` over an OpenAI-compatible `/v1/embeddings` endpoint.** — Outcome: `HttpEmbedder` + `OpenAiCompatibleEmbedderOptions` + `builder.AddOpenAiCompatibleEmbedder(id, cfg, httpClient?)` in `Lyntai.Providers.Open...

## Part 26 — Generalize the MCP tool-hosting seam (2026-07-29)

**Outcome (whole part):** shipped in two commits — the split (additive), then the shim removal
(breaking). Net: a new `Lyntai.Tools.Mcp.Hosting` package (5 files), `ClaudeCliMcpDialect` +
`IMcpCliDialect`/`McpEndpoint`/`McpCliContext`, and `Lyntai.Providers.ClaudeCli.Mcp` gone — 11 packable
projects, down one from 1.0. The relocation itself touched no public surface (every moved type was
`internal`); the only break is the removed package + `AddClaudeCliMcpTools`, migrated by
`AddMcpToolHost(new ClaudeCliMcpDialect())`. Version consequence settled by the deferred-SemVer-strictness rule (documented breaks
may ship in a minor while all consumers are first-party); the bump itself is the release pipeline's job.
Docs: the 1.0 sign-off decisions (git history), CHANGELOG header amendment and an Unreleased
**Breaking** entry with a migration diff, README (generic host + worked custom-dialect example), AOT.md,
ROADMAP, CLAUDE.md, both design docs, and `.claude/knowledge/extending-lyntai.md` gained a fifth

- **MCPH1 — extract `Lyntai.Tools.Mcp.Hosting`** — **Outcome:** `src/Lyntai.Tools.Mcp.Hosting/` with `McpToolHost`, `ToolFunction`, `McpToolHostProvisioner`, `McpToolHostOptions`, `AddMcpToolHost(di...
- **MCPH2 — `IMcpCliDialect` seam** — **Outcome:** `IMcpCliDialect` + `McpEndpoint` + `McpCliContext` in **Core** (`Lyntai.Agents`). Core placement is load-bearing — it lets a provider...
- **MCPH3 — claude dialect into the PROVIDER package; the add-on package removed.** — **Outcome:** `ClaudeCliMcpDialect` ships in `Lyntai.Providers.ClaudeCli` (owner's call) at **zero new dependencies** — it is JSON + strings over Co...
- **MCPH4 — keyed `ICliToolProvisioner` resolution** — **Outcome:** `AddMcpToolHost` registers keyed on `IMcpCliDialect.ProviderId`, with the first registration also taking the unkeyed slot as fallback;...

## Part 27 — Backend version & upgrade awareness (2026-07-30)

✅ done 2026-07-30 — **Outcome:** shipped as a **Core capability pair with the claude CLI as first
implementer**, not as adapter-only methods (mid-task steer: "building for one provider often means adding
the interface in Core so other providers implement their own logic"). `IProviderInstallation.ProbeAsync` →
`ProviderProbeResult { Available, Version, Model?, Detail }` and `IProviderUpdater.UpdateAsync` →
`ProviderUpdateResult { Succeeded, Updated, FromVersion, ToVersion, Detail }` (Core, `Lyntai.Llm`) — two
OPTIONAL interfaces rather than members on `ILlmProvider`, so a backend that can't answer cheaply just
doesn't implement one and callers pattern-match over the registered provider collection. The capability
generalizes beyond CLIs (a server version endpoint, a local runtime naming its loaded weights).
`ClaudeCliProvider` implements both via `--version` / `update` through the existing `IProcessRunner` +
`ClaudeCommand` seams, neutral cwd, no stdin; parsing is `ClaudeVersionLine` (internal, source-gen regex).

- **CLI2 — Claude CLI version/model probe**
- **CLI3 — CLI self-update seam**

## Part 28 — Provider probe/update CLI spawn on Windows (2026-07-30)

✅ done 2026-07-30 — **Outcome:** fixed **one layer below where it was filed**. The report's premise (probe/
update spawn differently from a completion) doesn't hold in the code: `ProbeAsync`/`UpdateAsync` already go
through the same `ClaudeCommand.Resolve` + `IProcessRunner` seams as `CompleteAsync`/`StreamAsync`. The real
defect was in the SHARED spawn path — `ProcessRunner.ResolveLauncher` special-cased only `.ps1`, so any
resolved launcher CreateProcess can't exec was spawned raw. An npm/nvm global install writes three launchers
side by side (`claude` = a POSIX `sh` script, `claude.cmd`, `claude.ps1`); whenever resolution landed on the
extensionless one — a `where.exe` hit list without the `.cmd` (`Locate`'s `hits[0]` fallback), or a
caller-supplied/`CLAUDE_CMD` path pointing straight at the shim, which bypasses `where.exe` entirely — the
spawn threw Win32 193. Fix: `ResolveLauncher` now swaps a non-exec'able launcher for its spawnable **sibling**
(`.cmd`/`.bat`/`.exe`/`.com`, then `.ps1` via the existing PowerShell host), probing siblings only for paths

- **CLI2 — probe/update spawn the RAW resolved command → fail on a Windows npm/nvm shim**

## Part 29 — Turn-free backend AUTH + pinned self-install (2026-08-04)

✅ done 2026-08-04 — **Outcome:** two more Core capabilities with the claude CLI as first implementer,
following Part 27's pattern exactly. **CLI3:** `IProviderAuth` (`StatusAsync`/`LoginAsync`/`LogoutAsync`) +
`ProviderAuthStatus { Authenticated, Method?, Account?, Detail? }` / `ProviderLoginRequest { Mode?, Email?,
Sso }` / `ProviderAuthResult { Succeeded, Status?, Detail? }` in `Lyntai.Llm`; `ClaudeCliProvider` implements
it over `claude auth {status,login,logout}`. **Deviations from the suggested shape, both deliberate:**
`LoginAsync(ProviderLoginRequest? request = null, …)` — a UI that just wants "sign in" shouldn't have to
construct an all-defaults record; and `Succeeded` is defined as "the command reported success" with `Status`
(re-read AFTER the command, as `UpdateAsync` re-probes) as the authority on the resulting state, which is the
same split `ProviderUpdateResult` already uses. Answers to the task's two explicit questions, now in the XML
docs: `LoginAsync` **blocks** until the flow finishes/fails, bounded by a 10-minute budget applied to BOTH

- **CLI3 — a turn-free AUTH seam for the CLI provider (`IProviderAuth`), completing the pair CLI1 started.**
- **CLI4 — let `IProviderUpdater` (or `IProviderInstallation`) drive the backend's own PINNED install.**

## Part 30 — Version-authorship guard (2026-08-04)

✅ done 2026-08-04 — **Outcome:** both layers ported, env var renamed to **`LYNTAI_RELEASE=1`**, and both
sabotage-verified HERE (hand-bumped `VersionPrefix` → `doctor` exits 1 and the staged edit is blocked;
`LYNTAI_RELEASE=1` clears both; the version was restored and `git status` re-checked). Layer 1 is
`versionDoctor()` in `dev.mjs`, wired into `doctor` alongside the existing README check (both always run, no
short-circuit, so one pass reports all drift); `--fix` deliberately does NOT "fix" the version — a
hand-authored version is the problem, not the symptom. Kept OUT of `verify`/`pack` for a load-bearing reason:
the release workflow writes the new version *before* running both, so during a real release `VersionPrefix`
is *supposed* to be ahead of the newest tag; wiring it into `verify` would have failed every release. Layer 2
is `devtools/scripts/check-version-bump.mjs` + a second line in `devtools/hooks/pre-commit` (now `|| exit 1`
per guard so the first failure stops the commit), also exposed as `dev.mjs check-version`. **One deviation

- **REL1 — guard the version against hand-edits (`src/Directory.Build.props`, `devtools/hooks/pre-commit`).**

## Part 31 — Generalize the CLI provider seam + a second CLI backend (2026-08-04)

✅ done 2026-08-04 — **Outcome:** `CliProviderEngine` + `ICliProviderDialect` / `CliProviderDialectBase` /
`CliOutputEvent` / `CliPromptDelivery` / `CliCommand` in Core (`Lyntai.Llm.Cli`), with `ClaudeCliProvider`
refactored into `ClaudeCliDialect` + a dozen forwarding members. **Behaviour preservation was verified, not
asserted:** all ~90 existing claude tests pass UNTOUCHED, and the `ApiSurface` diff showed `ClaudeCliProvider`'s
members byte-identical (the only ClaudeCli addition was the new public dialect). Duplication genuinely
removed: the version-line parser, prompt flattening and command tokenizer are now single copies in Core, and
the claude forwarders for the first two were DELETED (their tests retargeted to the Core primitives with
byte-identical assertions) rather than left as aliases. 21 engine tests drive the generic contract through a
`FakeCliDialect`, so they can't pass by accident via claude's behaviour. Recorded as `docs/DECISIONS.md` — the `CliProviderEngine`-plus-dialect rule.

- **CLI5 — extract the shared spawned-CLI logic behind a per-CLI dialect seam, and prove it with a second backend.**
- **CLI6 — support a PORTABLE CLI (an app-bundled binary), not just a global install.**

## Part 32 — Generation platform + a coherent package graph (2026-08-04)

✅ done 2026-08-04 (Plans 1–2 + the restructure; Plans 3–7 remain open) — **Outcome:** research changed the
contract before any code was written, and that is the part worth keeping. Measured across the August-2026
provider landscape: image generation is **inline**, video is **universally an async job** (WAN documents 1–5
minute renders as create-task-then-poll; Kling is `POST /v1/videos/generations` then `GET /v1/tasks/{id}`), and
audio **splits** — TTS streams (playback before generation ends) while music is a batch job. A single
`GenerateAsync` can therefore only express image, so the seam is three OPTIONAL capabilities
(`IGenerationProvider` inline, `IGenerationJobProvider` submit→poll→fetch, `IGenerationStreamProvider`), with
the **operation id exposed** so a paid render survives a process restart and composes with `Lyntai.Jobs`.
Two further findings: aggregators serve 1,000+ models across image/video/audio/**3D** behind ONE queue API, so
routing selects **backend + model** (`GenerationCandidate`) rather than one-provider-per-model; and capability

- **MED1 — a generation domain as a Lyntai platform**

## Part 33 — Generation backends: local engine, durable renders, first remote queue (2026-08-04)

✅ done 2026-08-04 — **Outcome:** `LocalDiffusionProvider` runs stable-diffusion.cpp locally — no key, no
network, no content policy in the path, which is what makes it the local half of the pair
`GenerationRoutingPolicy` exists for. Its argv and size clamping are PORTED from a sibling app's working
implementation (no engine on the dev machine) and pinned by exact-argv tests, because that failure would
otherwise land on a user's render rather than on CI. Two ported details that look incidental and are not, both
asserted: the spawn's working directory is the BINARY's directory (the engine loads `ggml*.dll` from beside
itself) and sizes clamp to multiples of 64 within 256–768 (an engine requirement, and above that a CPU render is
minutes of waiting). It improves on the source implementation by going through `IProcessRunner` rather than
`Process`: BYO-runner seam, kill-tree cancellation, and an INACTIVITY clock with an absolute backstop instead of
one wall clock that would kill a healthy slow render.

- **GEN3 — local subprocess backend**
- **GEN4 — async video composed with `Lyntai.Jobs`**
- **GEN6 (tool/MCP bridge half)**
- **GEN5 — governance/telemetry parity for generation**
- **GEN11 — the `Add*` shims' infinite HTTP timeout rests on a per-call deadline that does not exist.**

## Part 35 — the 2.0.1 release hardening + a packaging policy with gates (2026-08-04)

✅ done 2026-08-04 — **Outcome:** the audit found six real defects, and the most serious was self-inflicted:
`Lyntai.Providers.Default` stamped `IsTrimmable` into its assembly — a promise to a consumer's trimmer — while
three generation backends built request bodies by reflection-serializing anonymous types. The warnings had been
there all along; nothing failed on them. Also fixed: docs pointing consumers at three package ids the
restructure had deleted (an install line that cannot restore), `GuardedStream.ReadAll` silently dropping
`WithCancellation` on a public async iterator, an empty symbol package on the new bundle, an unconfigured image
backend reporting `AuthFailed` (so the new cooldown benched it) instead of `NotConfigured`, and two dead package
pins left by the ASP.NET removal.

- **A pre-release audit of the shipped artifact, not the repo.**
- **A bundle membership policy (the bundle dependency budget) + a dependency-budget gate.**
- **Granularity settled (the many-small-packages shape) + an inventory gate + a package scaffolder.**
- **The media backends split out (the release-cadence package split) and generation marked EXPERIMENTAL.**

## Part 36 — generation ergonomics: the misbinding trap and the missing wiring (2026-08-04)

✅ done 2026-08-04 — **Outcome:** ten static factories on `GenerationInput` (`Init`/`FirstFrame`/`Reference`/
`Voice`, each with a bytes and a `System.Uri` overload, plus `From(role, …)` for a role a backend documents
itself), and five `Add*` shims covering every backend the package ships — the fifth, `AddLocalDiffusionProvider`,
takes `IProcessRunner` from DI rather than an `HttpClient`, since it spawns rather than calls. The URI overloads
take `System.Uri` rather than `string` on purpose: two adjacent strings would reintroduce the exact
transposition being fixed, and a wrong type is a compile error where a wrong string is a silent one. Reasoning
in `docs/DECISIONS.md` — the named-factories rule.

- **GEN10 — `GenerationInput`'s ctor order is a silent-misbinding trap; give `Role` a safer path.**
- **generation backend wiring helpers**

## Part 37 — provider lifetime: a pool keyed on the configuration, for externally-owned settings (2026-08-05)

✅ done 2026-08-05 — **Outcome:** `Lyntai.Lifecycle` in Core — `IProviderIdentity` (now the shared base of both
provider seams), `ProviderKey` + its named-contribution builder, `IProviderPool<TProvider>` with two shipped
strategies (`BoundedProviderPool` reuses within LRU + idle bounds, `TransientProviderPool` never reuses),
`ProviderAdmission`, `ProviderRegistration`, and `IGenerationRouterFactory` / `ILlmRouterFactory` composing a
governed router over a caller-chosen provider set; wired by `UseProviderPool` / `UseTransientProviders` /
`ConfigureProviderAdmission`. **The task's premise was corrected during design and that correction is the
reason the fix works:** providers hold no cooldown state at all — every backend is a constructor and immutable
fields — so pooling instances alone would have changed nothing. `DeadHostTracker` holds it and the **router**
owns it, and both routers snapshot their provider set at construction, so a consumer wanting a different
backend per call rebuilds the router and *that* is what destroys the cooldown. The unit that has to be

- **GEN12 — own the provider POOL: keep one instance per configuration and deprecate it when the configuration changes.**

## Part 34 — findings from the pre-2.0.1 consumer smoke (2026-08-04)

- **LLM-side parity for the no-credentials verdict**

## Part 25 — post-1.0 additive ergonomics from the 1.0 API review (2026-08-05)

- **verdict helpers** — Outcome: shipped as `LlmVerdictExtensions.IsOk()` / `IsTransient()` on the ENUM rather than as per-verdict methods on `LlmReply`. Two reasons, both...
- **`AddMcpTools` convenience overload** — Outcome: both. `AddMcpTools(params ITool[])` sits beside the sequence overload and delegates to it (an array argument binds to the params overload...
- **agent-event contract** — Outcome: **no code change; the item was stale on both halves.** `FilePathOf` already reads `file_path` → `notebook_path` → `path` in that order, wi...
- **curated-memory ergonomics**
- **member/type XML docs** — Outcome: `ExtensionsAiProvider` gained `<param>` docs for all four constructor slots (notably that `id` is a LABEL for one configured client, not a...
- **async migration entry points** — Outcome: shipped on both backends, deliberately **narrow and documented as such** (`docs/DECISIONS.md` — the honest `MigrateUpAsync` scope). Fluent...
- **semantic-memory wiring helper** — Outcome: shipped as `b.AddSemanticMemory(…)` in **Core**, not as a storage-package composite (`docs/DECISIONS.md` — the named semantic-memory regis...

## Part 39 — `CodexAgentSession`: the agent-session shape is not claude-only (2026-08-05)

- **CLI11 — a `CodexAgentSession`, so the agent-session shape isn't claude-only.**

## Part 38 — verdict-translation gaps found while closing Part 34 (2026-08-05)

- **`GenerationVerdictClassifier.Translate` flattens `Unsupported` to `Failed`**

## Part 43 — the deferred behaviour cluster from the pre-2.2.0 review (opened and closed 2026-08-05)

**Outcome (2026-08-05):** all seventeen landed, none skipped, each with a failing test first. Tests
1567 → 1657; `verify` and `consumer-smoke` green.

- **GEN-DEDUP**
- **GEN-SUBMIT-VERDICT**
- **GEN-SUBMIT-DETAIL**
- **ROUTER-ID-CASE**
- **CLI-STREAM-CEILING**
- **CLI-EMPTY-CONTENT**
- **OLLAMA-ATTACHMENTS**
- **OPENAI-LONG-FIELD**
- ...and 12 more closed items (full text in git history).
- **Part 40** — a media verdict that is both BLAMELESS and REPORTABLE. `GenerationRouter` now keeps a
- **Part 42** — the API-surface gate's blind spots. The renderer now emits a method's type parameters,
- **Part 25** — curated-memory `taskKey`/`scope` can now move in place, with the identity question

## Part 45 — a measured `turn.failed` shape, and the exit-code precedence it exposed (2026-08-05)

✅ done 2026-08-05 — **Answered on the first arm, because the second turned out to be false.** Three of the
four claims were already handled and are now pinned rather than assumed: `turn.failed.error` as an OBJECT is
read by `CodexEnvelope.FailureMessage` (nested `error.message`, then a flat `message`, then a generic line);
the bare `error` line stays non-terminal; and the double-report is prevented in `StreamAsync` (the in-band
`Failure` ends the stream before the runner's non-zero-exit exception surfaces) and in both agent sessions
(the `sawTerminal` guard). **The fourth found a real defect the consumer could not have seen from outside:**
`CliProviderEngine.CompleteAsync` returned on a non-zero exit *before* parsing stdout, so this exact pair
classified the stderr chatter — `Failed` / "exit 1: Reading prompt from stdin..." — and lost both the reason
and the `AuthFailed` verdict that benches the host. The engine now parses first and lets the backend's own
account win, with the exit code kept as context; a non-zero exit with no in-band failure is unchanged. Same

- **CLI15 — a measured `turn.failed` shape, filed as EVIDENCE for the failure half of the mapping.**

## Part 44 — an agent session can only be given the app's own tools if the backend is claude (2026-08-05)

✅ done 2026-08-05 — **The NEUTRAL arm, at the owner's direction**, and a sibling type rather than growing
`McpEndpoint` (which describes the loopback host *Lyntai* stands up for in-proc `ITool`s and would then mean
two things). New in Core: `AgentMcpServer` (stdio: command/args/env · http: url/token, with `Stdio`/`Http`
factories), `McpTransport`, and `AgentSessionOptions.McpServers` — additive, three `ApiSurface` additions and
no removals. `ClaudeAgentArgs` renders an owner-only `--mcp-config` document deleted when the turn ends and
**kept alongside** a caller's own `McpConfigPath` (the flag takes a list); `CodexMcpConfig` renders repeated
`-c mcp_servers.<n>.…` TOML overrides passed THROUGH `CodexExecArgs`, so a resumed turn carries them
identically and none can land past the `-` where codex would read it as prompt text.
**Every backend detail was measured turn-free before it was written** — `codex mcp list`/`get` with the
overrides applied (both CLIs are installed here), and claude's document shape read back through

- **CLI14 — an `IAgentSession` has no way to be pointed at the app's own MCP servers unless it is `ClaudeAgentSession`.**

## Part 46 — MEM1: a named memory-engine seam (2026-08-08)

- **MEM1 — the memory engine seam (Spec A).**

## Part 47 — MEM2a: the graph memory engine on the InMemory backend (2026-08-08)

- **MEM2a — the decay policy, the graph store contract, the engine, and the InMemory backend.**

## Part 48 — MEM2b: graph memory on SQLite and Postgres (2026-08-08)

- **MEM2b — `IMemoryGraphStore` for SQLite and Postgres**

## Part 49 — MEM2c: the agent-facing half of graph memory (2026-08-08)

- **MEM2c — per-engine agent tools, and similarity enrichment.**

## Part 50 — decay is measured in events, not wall-clock time (2026-08-08)

- **Replace the wall-clock decay dimension with a logical position, and damp bursts.**

## Part 51 — MEM-TUNE: the decay constants, measured (2026-08-08)

- **MEM-TUNE — measure the decay defaults, don't ship them as if tuned.**

## Part 52 — decay buries a memory, it does not cut it (2026-08-08)

- **Replace the absolute recall floor with a relative one.**

## Part 53 (item 1 of 3) — a ranking POLICY seam for salience (2026-08-09)

✅ done 2026-08-09 (memory-ranking-seam plan, Tasks 1–4 — Task 4, reciprocal rank fusion, this domain's
second implementation, shipped the same day as `ReciprocalRankFusionPolicy`/`ReciprocalRankFusionOptions`,
available but not the default) — **Outcome (Tasks 1–3):** `IMemoryRankingPolicy` (`Lyntai.Memory.Ranking`) —
`Rank(candidates, context)`, set-based rather than per-candidate — plus `MultiplicativeRankingPolicy`, today's
formula ported verbatim (`Relevance × Retrievability × boost × HopAttenuation^hop`, then a relative floor) so
nothing about what a candidate scores changed, only where the computation lives and whether it is
swappable. `GraphMemoryEngine.RecallAsync` now resolves the policy from the container (`TryAddSingleton`,
so a consumer's own registration always wins) instead of hardcoding the formula; the three tunables —
`HopAttenuation`, `RelativeFloor`, `SalienceRankWeight` — moved off `GraphMemoryOptions` onto the policy's own
`MultiplicativeRankingOptions`, each now construction-guarded (previously silently accepted any value).

- **A ranking POLICY seam, not a single hardcoded formula constant.**

## Part 54 (item 1 of 5) — measure the two forgetting curves against a real corpus (2026-08-09)

✅ done 2026-08-09 (`feat/memory-corpus-harness`, Tasks 1–4 — the corpus-harness plan) — **Outcome:** a
deterministic corpus (`tests/Lyntai.Tests/Memory/Corpus/MemoryCorpus.cs`), two metrics
(`RecallQuality.MissRate`/`.PollutionRate`), and a four-arm `{MultiplicativeRankingPolicy,
ReciprocalRankFusionPolicy} × {HalfLifeRetrievability, DsrRetrievability}` sweep
(`bench/Lyntai.Benchmarks/MemoryPolicySweep.cs`, `node devtools/dev.mjs memory-sweep`) across a six-shape
grid, replayed against a live SQLite-backed `GraphMemoryEngine`, controlling for both confounds DSR1 named
plus a third found during implementation (the engine's default `BurstDampenedClock` keys off wall-clock time
and would have flattened the whole interference axis for a fast in-process replay — fixed with an undamped
`PerWriteClock`, the same substitution `MemoryDecaySimulationTests` uses for the same reason). **The
measurement is real and controlled, but the RESULT on the curve question is an honest null, not a

- **DSR1 — measure the two curves against a real corpus**

## Part 55 — memory ranking × forgetting policy measurement: findings recorded, no default changed (2026-08-09)

✅ done 2026-08-10 (`feat/dsr-default`, Tasks 1–4 — the DSR-default falsification plan) — **Outcome:** the
owner's decision is `docs/DECISIONS.md` — the `DsrRetrievability` default curve — `DsrRetrievability` ships as the registered 3.0 default
forgetting curve (FSRS's own external validation is the primary evidence, never this corpus); ranking stays
`MultiplicativeRankingPolicy`, unchanged, still on this library's own weak evidence. The curve question got
there by first RETARGETING the corpus into the band the two curves actually diverge in (Task 1 — fixed
delay constants replacing the old shape-scaled formula, a force-drain bug fix, `CriticalBudget` raised
12→240), which is what made a real measurement possible at all: the second-seed, intermediate-shape and
`hot-ephemeral`-delay probes this item asked for were effectively subsumed by that retarget plus Task 2's
30-seed paired sweep (seeds `12345`–`12374`, pilot SD 0.2092, implying N=35 for 80% power at a 0.10
`MissRate` difference — 30 was run, the shortfall disclosed rather than rounded away). **The targeted

- **Owner's decision: does either default change?**

## Part 57 — FSRS-A: per-review difficulty updates (2026-08-10)

✅ done 2026-08-10 (`feat/fsrs-properly`, Task 2, fix round 1) — **Outcome:** `MemoryDecayState`/`GraphNode`/
`GraphTouch` gain a `Difficulty` member (additive-source/binary-breaking); `DsrRetrievability.Reinforce` now
maintains it every review, deriving FSRS's rating from retrievability at recall — restricted to FSRS's
success sub-range, `grade = 2 + 2·r ∈ [2, 4]`, never the lapse rating; computed from the state BEFORE this
reinforcement (pinned and mutation-checked); bypassed on a same-day/zero-elapsed recall so a session burst
cannot pump it (also pinned and mutation-checked) — and adapts FSRS-5's `next_difficulty` law with FSRS-6's
own recalibrated constants, INCLUDING mean reversion (dropping it, as a first draft did, makes
`Difficulty = 10` absorbing; restored and mutation-checked). The three graph stores promote the signal into a
`difficulty` column with its OWN precedence, not salience's: an explicit write-time signal NAMING difficulty
wins (not merely a non-empty bag, which a fix-round review caught resetting a tracked value via an unrelated

- **FSRS-A — per-review DIFFICULTY updates.**

## Part 58 — RELEASE GATE: the memory subsystem's Postgres leg was unexercised for two sessions (2026-08-11) — CLOSED

**Closed 2026-08-11, and it caught a real defect on its first run** — which is the whole argument for having
filed it as a gate rather than a note.

## Part 60 — the guard scripts that gate this repository have no tests of their own (2026-08-11)

✅ done 2026-08-11 (`feat/close-gate-gaps`) — **Outcome:** `node --test` (no dependency, nothing added to any
`package.json`), 62 tests in `devtools/scripts/__tests__/`, wired as `node devtools/dev.mjs test-devtools` and
as the **first** step of `verify` — before the guards it covers, because everything after it is enforced BY
those scripts. Coverage in the priority order this item set: **check-sensitive** (19 — each built-in fires,
both Windows shapes, negative controls, the `local/sensitive-patterns.txt` mechanism incl. a bad regex not
disarming the rest, UTF-16 LE/BE/no-BOM decoding, binary skip, the ENOENT-vs-unreadable split, and end-to-end
over fixture repositories in both tree and staged mode — every value synthesized, never a real credential);
**check-docs** (13 — the three defects above are the first three tests, each **mutation-checked**: revert that
one fix and that one test goes red, confirmed for all three); **check-version-bump** (13 — every rule over
exact diff text plus a real staged fixture, and the `LYNTAI_RELEASE=1` hatch); **check-packages** (17 — one

- **Nothing tests `devtools/scripts/`.**

## Part 61 — no gate can see a stale PARAMETER NAME, and parameter names are frozen public API (2026-08-11)

✅ done 2026-08-11 (`feat/close-gate-gaps`) — **Outcome:** `devtools/scripts/check-api-vocabulary.mjs`, a new
gate scanning the committed API baselines (`tests/Lyntai.Tests/Api/Baselines/*.txt`) against its **own**
registry, `retiredApiNames` in `devtools/project.config.mjs`. Wired as `node devtools/dev.mjs
check-api-vocabulary` and into `verify` directly after `check-docs` — the two vocabulary gates now sit
together, one asking whether the PROSE still says what a decision settled and one asking it of the frozen
public SURFACE.

- **Nothing checks whether a public parameter name still matches the vocabulary its own decision settled.**

## Part 59 — no gate compiles the code samples in our own documentation (2026-08-11)

✅ done 2026-08-11 (`feat/close-gate-gaps`) — **Outcome:** `devtools/scripts/check-samples.mjs`, wired as
`node devtools/dev.mjs check-samples [--list]` and into `verify` directly after `check-api-vocabulary`. The
three documentation gates now sit together: `check-docs` on the prose, `check-api-vocabulary` on the frozen
surface, `check-samples` on the code a consumer copies. **Default-ON** — a block is compiled unless it
opts out; an opt-IN marker would make coverage whatever someone remembered to tag, which is the "checklist
in someone's head" failure `dotnet-package-layout.md` already names.

- **Nothing verifies that a documented code sample compiles.**

## Part 63 — `tests/` still speaks the vocabulary the `IMemory<Domain>Policy` naming shape retired, and one rename made it self-contradictory (2026-08-11)

✅ done 2026-08-11 (`feat/close-gate-gaps`) — **Outcome:** swept across 16 files. **33 test method names**
(the filed estimate of 38 counted the three shared `MemoryGraphStoreContract` facts once per backend caller;
they are three declarations with nine call sites), **all 7 helper types**, and **~100 comment / XML-doc
lines**. `212 insertions, 212 deletions` — exactly balanced, which is the arithmetic signature of a pure
rename: no line was added or removed, only rewritten.

- **Sweep `tests/` for the retired salience/retention vocabulary.**

## Part 54 (items DSR3 and DSR5 of 5) — the unguarded half of `DsrOptions`, and a per-engine forgetting curve (2026-08-11)

✅ done 2026-08-11 (`feat/dsr-guards-and-per-engine-curve`) — **Outcome:** both closed; 38 new test cases,
`verify` green on all eleven gates (2431 passed / 0 failed / 9 skipped, e2e 3/3 — 9 skips, so the Postgres
leg ran for real).

- **DSR3 — `MaxStability` is the one option path to a permanently PERSISTED poisoned stability.**
- **DSR5 — per-engine forgetting-policy selection is impossible.**

## Part 54 (items DSR2 and DSR4 of 5) — a ceiling that CUT instead of capping, and the untested connection axis (2026-08-11)

✅ done 2026-08-11 (`feat/dsr2-and-dsr4`) — **Outcome:** both closed; 7 new facts plus one existing contract
fact widened and one pathology fact inverted, `verify` green on all eleven gates (2438 passed / 0 failed /
**9 skipped** / 2447 total, e2e 3/3 — 9 skips, so the Postgres leg ran for real).

- **DSR2 — `Reinforce` can SHORTEN a memory whose stored stability exceeds `MaxStability`**
- **DSR4 — `Reinforce`'s connection/`Strength` axis is untested.**

## Part 53 (item 3 of 3) — a ranking score could overflow to `+Infinity` from FINITE inputs (2026-08-11)

✅ done 2026-08-11 — **Outcome:** a post-hoc `double.IsFinite(score)` filter, applied where the score is
computed rather than to what went into it, in **three** policies rather than the two the item named: an
overflowed score now drops its own candidate and nobody else's, and `best`/`floor` are computed over a set
that is finite by enforcement.

- **A ranking score can still overflow to `+Infinity` from FINITE inputs, and both policies' docs over-claim that it cannot.**

## Part 63 (residue item 1 of 2) — the 19 fixture STRING LITERALS the vocabulary sweep left behind (2026-08-11)

✅ done 2026-08-11 — **Outcome:** all 19 moved, content and assertion in the same edit, into the vocabulary
the surrounding prose had **already** been swept to: `judgement` / `judged` / `unjudged`. The literals were
the last holdouts of a word their own doc comments had stopped using — `Seeding_treats_a_below_neutral_salience_as_the_neutral_value`
already read *"a half-judged entry must order LEVEL with an unjudged one"* three lines above a fixture called
`"a half-appraised note"`. Mapping: `a non-finite appraisal` → `a non-finite judgement` (9),
`reappraised fact` → `rejudged fact` (6, which also carries the two `a reappraised fact` sites),
`a half-appraised note` → `a half-judged note` (2), `an appraised row` → `a judged row` (2).

- **19 fixture STRING LITERALS in `tests/` still say `appraisal`/`appraised`.**

## Part 63 (residue, `src/` sites) — the 12 `apprais*` comment and XML-doc sites (2026-08-11)

- **`src/` has 12 surviving `apprais*` sites, all in comments and XML docs.**

## Part 63 (residue item 2 of 2) — `clock` still named AGE POLICIES in `tests/` (2026-08-11)

✅ done 2026-08-11 — **Outcome:** **42** `clock` occurrences moved across 7 files (39 changed lines).
`MemoryAgePolicyTests.cs`'s locals became `policy` (every one of them constructs an `IMemoryAgePolicy`, never
a `Func<DateTimeOffset>`), the four class docs' *"an undamped per-write clock"* became *"an undamped per-write
age policy"*, and the scattered prose sites moved with them. One test method renamed:
`Damping_composes_over_whichever_clock_was_chosen` → `..._whichever_age_policy_was_chosen`; checked for
quotes elsewhere first and found none in any tracked file.

- **`clock` still names AGE POLICIES in `tests/` prose and locals**

## Part 56 (item 3 of 3) — the measuring corpus's own filler competed with the entries it was measuring (2026-08-11)

✅ done 2026-08-11 — **Outcome:** taken as the **test-corpus** fix, the second of the two options the item
itself named and the one its own parenthesis preferred. `MemoryCorpus.WriteFiller` now writes
`"padding filler{n} …"` in place of `"item filler{n} …"`. **`FtsQuery.Build` is untouched** — this was a flaw
in the measuring instrument, not in the product, and changing the library's tokenizer to accommodate a test
corpus would have been the tail wagging the dog.

- **A handful of early corpus entries are never recalled at all for any of their own relevant queries — outranked by the corpus's own filler padding, a corpus/ranking interaction sh...**

## Part 67 — the multilingual memory work: four languages measured, the cluster gap closed, and objective (1) found broken (2026-08-13)

- **CLOSED 2026-08-12 — the corpus has a LANGUAGE axis and Chinese is measured, not just pinned.** — `CorpusLanguage` + `CorpusLexicon` (templates AND readers together, so a language cannot be half-added); `memory-language` sweep; goldens prove Eng...
- **CLOSED 2026-08-13 — two-character CJK terms are matched on the substring path, two-phase.** — most Chinese words are two characters, so this is the common case, not a corner. The first two cost measurements were both wrong (a 20k table too s...
- **CLOSED 2026-08-13 — Japanese was fixed by SCRIPT-RUN SEGMENTATION, with no model involved.** — `SearchTerms.ScriptRuns` + `ScriptProfile`; digits and punctuation are neutral so `第3轮` and `重复0` do not shatter. Superseded the two entries below,...
- **Superseded — the record of what was measured before the segmentation fix:** — the options considered at the time (morphological segmentation, a longer kana n-gram, or documenting the loss) were ALL wrong; the cause was upstre...
- **Superseded — JAPANESE IS A RANKING FAILURE, NOT A GATHER FAILURE, and the cluster case is the exact opposite (2026-08-13).** — the cluster half held and drove the annotation work. **The Japanese half was MISLEADING and that is why it is kept**: it was a correct measurement...
- **CLOSED — co-activation cannot link an entity cluster, in either language, and "strengthening" it was a trap (2026-08-13).** — the option the owner had CHOSEN ("strengthen co-activation") was shown unable to work before any of it was built, and that was reported rather than...
- **CLOSED — the graph's contribution does not transfer to Chinese (2026-08-12).** — the leading hypothesis recorded at the time (co-activation windows crowded out by a wider Chinese candidate set) was WRONG: the edge census showed...
- **CLOSED 2026-08-13 — SUBJECT ANNOTATION TAKES CLUSTER RECALL TO ZERO IN CHINESE.** — `IMemoryAnnotationPolicy` + `LlmMemoryAnnotationPolicy` + `AddMemoryAnnotation` + `UseGraph(annotation:)`, over a durable subject index (`RecordSub...
- ...and 4 more closed items (full text in git history).

## Part 68 — the final pre-freeze research sweep: closing what 3.0 must not defer (2026-08-13)

✅ done 2026-08-13 — **both items closed, and the second one REFUTES this Part's own headline.**
`docs/DECISIONS.md` — the effects-not-acts reinforcement seam (the effect seam) and the unverified-signal reinforcement rule (the act seam); `MemoryReinforcementActTests`.
<br>The seam question closed first because it was freeze-gated: `GraphMemoryOptions.Reinforcement` cuts at
the two EFFECTS (age reset vs stability growth), and `GraphMemoryOptions.ReinforceOn` then cut the two ACTS
(recall vs expansion) as a separate, composing type — which is exactly the relationship the effects-not-acts reinforcement seam predicted when it
argued the act question "composes rather than competes".
<br>**The measurement, over `ExpandRatio = 3`, English, seed 909, 20 expansions replayed:** expansion-only
beats the default on BOTH miss and pollution in BOTH growth configurations (0.4429/0.1056 vs 0.5786/0.1878
with growth on; 0.4214/0.2301 vs 0.5357/0.3331 with the shipped growth-free setting). `both` and `recall
only` land in the same place, so essentially all of the shipped configuration's cost comes from reinforcing

- **`consumer-smoke` is still untested**
- **Part 53** — 's remaining items — memory retention (Plan 2): salience's ranking effect is still UNMEASURED (2026-08-09)
- **Part 64** — reinforcement may be NET-HARMFUL to recall quality, and nothing currently rules it out (2026-08-12)
- **Part 66** — what the 3.0 pre-freeze sweep left open (2026-08-12)
- **Part 62** — the guard tests cover four scripts; the rest of `devtools/` is still untested (2026-08-11)

## Part 71 — four closed records that were left in the OPEN backlog (2026-08-14)

_Moved out of `TASKS.md` by the 3.0 pre-freeze documentation sweep. Each was already CLOSED and each was
still sitting under an open Part, which is the defect `.claude/rules/task-lifecycle.md` names: a backlog
that accumulates finished work stops answering the one question it exists for. Nothing here is new — the
text is moved verbatim, so the record of how each was closed is unchanged._
- **Part 69** — ’s two non-embedder items, built the day they were filed (2026-08-13)

## Part 73 — a COUNT in prose is this repository's most-repeated drift, and nothing derives one (2026-08-14)

_**CLOSED 2026-08-15** by building the gate. The open question the entry posed — DERIVE the counts or GATE
them — was decided in favour of GATING: `CLAUDE.md` is hand-written prose a session reads first, and a
generated block inside it would be a new kind of thing this repository does not have, while a curated
registry is a shape the repo already trusts (`retiredTerms`, `retiredApiNames`,
`staleReferenceAllowances`). Shipped as `devtools/dev.mjs check-counts`, the fourteenth `verify` gate,
beside its two twins._

## Part 72 — `check-links` scans markdown only, and the defect it was built for was alive in the code tiers (2026-08-14)

_**CLOSED 2026-08-15.** Decided in favour of widening, with the scope drawn at the TARGET rather than the
comment style: comment lines only, `docs/` targets only. `local/` stays skipped (untracked by design) and
source paths stay unchecked, because `pitfalls.md` records an all-paths existence check over prose
returning ~45 hits and zero defects — source files are renamed for legitimate reasons, documents moving is
the defect._

## Part 70 — the cross-backend contract guard is blind in one direction (2026-08-14)

_**CLOSED 2026-08-15.** All three backends now drive `MemoryGraphStoreContract` from one reflection-fed
theory source (`MemoryGraphStoreFacts.Names`), so exhaustiveness holds BY CONSTRUCTION and the hand-bumped
`covered` literal is gone. The per-fact test name survives as the theory argument._

## Part 69 — the embedder costs recall quality on this corpus, and nothing yet says whether that generalizes (2026-08-13)

_**CLOSED 2026-08-15, both items.**_

## Part 74 — the pre-3.0 whole-library review (2026-08-15)

✅ done 2026-08-15 — Not a `TASKS.md` task; the archive records it as the fourth consolidation review, after
Part 8 ("generic + sustainable"), Part 20 (foundation hardening) and Part 21 (the 1.0 API sign-off). Scope
settled with the owner before any code moved: **whole library, breaks on the table, the Part 20 shape,
stopping at release-ready rather than cutting 3.0.**

## Part 76 — `local/` is now genuinely untracked, and the document describing it overclaimed (2026-08-16)

_Split out of `TASKS.md` Part 75 on closure — that Part stays open for the five items this did not touch, so
this gets its own number rather than colliding with the still-open one (`.claude/skills/archive-task`'s rule:
an open Part N and an archived Part N are never the same N)._

## Part 77 — the two generation items that were never blocked on a key (2026-08-16)

_Not from `TASKS.md`. Both were sitting INSIDE Part 33, which is marked blocked on a fal.ai key and a ~1.7 GB
model download — and neither of these needed either. That is the finding, and it is now a caveat on the
backlog's own banner: **a Part is blocked when its DELIVERABLE is, which does not make every sentence in it
blocked.**_

## Part 78 — memory can be removed by the blend people actually use (2026-08-16)

_Closes `TASKS.md` Part 75's "make the remaining memory engines forgettable". `docs/DECISIONS.md` **D72**._

**Outcome.** `UseCurated("glossary").UseGraph()` — a blend from the README — can now remove at all: the
curated member could not forget, so a consent withdrawal had nothing to call, and `PruneAsync` with its
durable `MemoryPruneJobHandler` was unreachable through the common blend. `LexicalMemoryEngine` gained
forget (the store takes the same optional scope, null included) and prune; `SemanticMemoryEngine` gained
forget and NOT prune; `CuratedMemoryEngine` needed no change, because the default removal policy reads its
authoritative-only grade.

## Part 79 — the three §9 leftovers, and what re-reading a deferral is worth (2026-08-16)

_Not from `TASKS.md` — from `docs/ROADMAP.md`'s standing §9 list, taken up on the owner's "all three".
`docs/DECISIONS.md` **D71**, **D73**, **D74**._

**Outcome.** All three were picked up as work rather than dismissed. The native-tool-calling one was
measurable because the claude CLI (v2.1.220) was installed here, unlike the codex half, and measuring it is
what retired it (**D74**).

## Part 80 — the memory corpus can finally SEE headline search (2026-08-16)

_Closes `TASKS.md` Part 75's "widen the memory corpus to author headlines disjoint from content"._

## Part 81 — a guard Block: forced asymmetry, accidental silence (2026-08-16)

_Closes the last startable item in `TASKS.md` Part 75. `docs/DECISIONS.md` **D75**._

**Outcome.** The item read: *"`ToolLoop` ends the turn with `ProviderVerdict.Refused`; `ToolFunction`
returns a refusal string, so the model may retry with perturbed arguments, unbounded, and the host gets no
signal … Needs a decision about what a hosted refusal should DO."* It was half right: the difference in
FORCE is imposed by MCP and stays, documented; the difference in SIGNAL was an accident, and `ToolFunction`
now logs a block as `ToolLoop` does.

## Part 82 — a whole-library review: dedup, then the comment problem it exposed (2026-08-16)

**Outcome.** Storage-pair identical code lines 867 → 730 and private row types 23 → 5 across the two
backends; every public-surface change purely additive (the API baseline gained 157 lines and lost none, so
nothing a consumer compiled against moved). Four measured baselines in `CLAUDE.md` re-measured. `verify`
15/15; suite 3022 passed / 3043 with 21 skipped, which is the count that says Docker was up and the whole
Postgres leg actually ran.

**The shared row types (`docs/DECISIONS.md` **D77**), measured per pair.** The memory graph pair: 291 → 215
distinct identical code lines, 1008 → 825 code lines, the API baseline +66 and nothing lost; the six further
pairs: 405 → 304. One rename was forced on the way in — the score store's private `ExportRow` would have
shadowed `Lyntai.Cortex.ScoreExportRow`, the contract type it builds, so it is `ScoreExportEntryRow`. The
option-domain guard (**D78**): 237 lines deleted and 111 added across five files, the API baseline untouched.

## Part 83 — the adversarial re-check, and the three findings it unblocked (2026-08-16)

_Not from `TASKS.md` — the continuation of Part 82, after its own conclusion was challenged._
`docs/DECISIONS.md` **D82**, D30 and D36 amended, two `FIXES.md` incidents, two `pitfalls.md` entries.

## Part 84 — the daoris references come out, and the stale index they were blocking is rebuilt (2026-08-17)

_Not from `TASKS.md` as an item of its own — the owner asked for it directly. It CLOSES the one open
backlog entry that was waiting on a tool run._

## Part 85 — the subsystems the review had not reached (2026-08-17)

_Not from `TASKS.md` — the tail of the whole-library review, aimed at the areas no earlier pass had
touched: durable jobs, the secret vault, the generation backends and the MCP surface._

## Part 86 — the pre-3.0 release reconcile: what the gates structurally cannot see (2026-08-17)

_Not from `TASKS.md` — asked as "what is left for 3.0, we want a good version with no unfinished dev work".
Every gate was already green (`verify` 15/15, 3057/3078 with 21 skips and Docker up so the Postgres leg
really ran, `consumer-smoke` clean, `decisions-index` current), so this pass is entirely about the class of
defect no gate covers. **v2.5.0 needed exactly the same pass** (commit 7ebbd0e, "reconcile the
state-describing docs with what actually shipped"), for the reason its own message gives: `check-docs` gates
VOCABULARY, not ACCURACY, so a document that quietly stops being true survives everything._

## Part 87 — the last three startable items, and the three defects closing them found (2026-08-17)

_`TASKS.md` §Startable, opened by Parts 85 and 86 and closed here on the owner's instruction that there is no
reason left to defer anything to 3.1. **Each item was coverage work; each uncovered a real defect.** That is
the argument for the whole shape, so it is stated first: a contract is not paperwork over code that already
works — writing three of them found three things that did not._

## Part 88 — the whole-repo review's twelve verified findings, fixed (2026-08-17)

_Opened and closed the same day. The review: nine parallel subsystem reviewers over every `src/` file plus
devtools and the test infrastructure, 13 candidates raised, one retracted by its own finder, and each
survivor independently re-verified against the code with a confidence score (85–55). All twelve fixed
TDD-first — every behavioural fix watched its test fail for the recorded reason before the change landed.
The per-incident records are `docs/FIXES.md` (nine entries dated 2026-08-17); the consumer-facing lines are
`CHANGELOG.md` `## Unreleased`._

## Part 89 — FROM AN ADOPTER: two seams that forced a bespoke `IMemoryEngine` (2026-08-20)

✅ done 2026-08-21 — **Outcome: all three asks answered with the FIRST branch of their two-sided acceptance,
additively.** (A) `MemoryComposition.Render(basePrompt, items, options)` is public and `ComposeAsync` now
calls it, so the two cannot diverge; it takes `IReadOnlyList<MemoryItem>` because composition reads nothing
else off a recall, and the missing sentence about the reserve is on
`MemoryCompositionOptions.AuthoritativeCharacters` (**D83**). (B) `CuratedMemoryEngine.Grade` is an optional
read-path `Func<CuratedMemory, MemoryGrade>` — a delegate rather than a reserved metadata key, because which
key carries provenance is the deployment's convention — and `Supported` deliberately does NOT widen, since
widening would route associative writes to a store with no grade column to mark them with; the adjacent
`kind: null` whole-catalog read shipped with it, read-only and loud about why (**D84**). (C) answered by a
wiring check rather than by teaching a second engine to judge: `MemoryWiring` reports an

## Part 90 — FROM AN ADOPTER: semantic memory is unreachable on a scope-OPTIONAL recall, and a composite hides it both ways (2026-08-21)

✅ done 2026-08-21 — **Outcome: both halves closed, and B got BOTH of its asks because neither alone is
enough.** (A) `ISemanticMemory.RecallAsync`'s `scope` is `string?` and null means "every scope of this task",
bounded by `k`, with `SemanticHit.Scope` naming where each hit came from; `SemanticMemoryEngine` passes a
null `MemoryQuery.Scope` through. Shape 2 from the item's own list, made ADDITIVE by putting the enumeration
on its own optional interface — `IListableVectorStore : IVectorStore`, implemented by all three shipped
stores — so no BYO store gains a required member and one that does not implement it yields nothing, exactly
as before. A default interface implementation was refused: it would have made a store that CANNOT enumerate
indistinguishable from one that holds nothing, which is the silent shape this whole part is about (**D86**).
Forgetting stays scope-mandatory, because an enumeration that misses a scope costs a recall some hits and
costs a consent withdrawal its whole promise.

## Part 91 — FROM AN ADOPTER: 3.0.1 confirmed, and one small thing (2026-08-21)

✅ done 2026-08-21 — **Outcome: took the FIRST branch, not the cheap one.** The ask offered "skip the
separator" or "document that a non-empty prompt is expected", and the second costs nothing — but
`Render` exists *for* callers doing their own retrieval, so documenting the friction would have shipped the
consumer's workaround as the contract. The blank line is a SEPARATOR; with no prompt there is nothing to
separate from, so it is not emitted. Both uses are now stated as first-class on the method's own doc.
<br>**Both heading sites go through one local `Separate()`**, because a fix applied to the authoritative site
alone leaves the associative-only recall — the COMMON case — still leading with the separator. That is pinned
as its own fact rather than folded into the first: two call sites is two chances to fix one of them.
<br>A base prompt is still passed through verbatim, whitespace included. Trimming it would have made this
path disagree with the no-items early return about the same input, which is the kind of inconsistency that

## Part 92 — FROM AN ADOPTER: an embedder is registered, every write pays for it, and no recall reads it (2026-08-21)

✅ done 2026-08-21 — **Outcome: both items taken, and the adopter's own framing of item 1 was right — it is
the first finding that needs no hedge.** The three existing ones go silent the moment a member is an engine
this library does not recognise, because a BYO engine may consult those seams; this one reads two
registrations and one options value **off the engine itself**, via an internal
`GraphMemoryEngine.EmbedsWithoutSeeding`. A property rather than reflection, because `pitfalls.md` records
that a reflected name is a rename site the compiler cannot see, and this lives in `src` rather than in a
bench nobody runs on a schedule (**D85**, amended).
<br>Item 2 SPANNED rather than documented, through the same `IListableVectorStore` Part 90 added, merged and
bounded by `SemanticSeedK` with ties broken by id — those scores become RANKING input, so an untiebroken
merge writes run-to-run arbitrariness into what a recall returns (**D86**, amended). Documenting it would

## Part 93 — FROM AN ADOPTER: a named client cannot route when `DefaultCandidates` names a backend outside its own pool (2026-08-21)

✅ done 2026-08-23 — **Outcome: the adopter's option (1) taken, but on a wider rule than they proposed, plus
their option (2) for the case no rule can derive** (`docs/DECISIONS.md` **D87**).

- **`AddLlmClient(name, c => c.UseProviders("x"))` is unusable whenever `UseDefaultCandidates` pins ids that are not in `x`.**

## Part 94 — FROM AN ADOPTER: subject handles are WRITE-ONLY — recorded, paid for, and reachable by no recall (2026-08-22)

✅ done 2026-08-23 — **Outcome: taken as filed, including the part the report was most careful about — the
default is NOT 0** (`docs/DECISIONS.md` **D88**).

- **Nothing in the engine ever searches a subject.**

## Part 95 — FROM AN ADOPTER: with `VerificationFilters` off, what a verdict DOES to the ranking is undocumented and easy to get backwards (2026-08-22, corrected 2026-08-23)

✅ done 2026-08-23 — **Outcome: both items documented — and the CORRECTED report was still wrong about the
mechanism, which is the finding worth keeping.**

- **Say what a verdict does when `VerificationFilters` is false**
- **A benchmarking note worth shipping, because recall MUTATES.**

## Part 96 — six gates are blind to a file that is not yet committed (2026-08-23)

✅ done 2026-08-23 — **Outcome: closed by hoisting, and the Part's own inventory was wrong in a way worth
recording.**

- **Give the remaining gates the same file list.**

## Part 97 — the memory proposal, assessed then executed: Phase 1 closed, Phase 2 measured, three defects found (2026-08-26)

**Outcome.** Phase 1 closed, Phase 2 measured, three defects found (two of them introduced during this
work), `verify` 15/15 throughout. The prototypes named their own price: `MemoryItem.Metadata`, a metadata
predicate on `SeedAsync`, and the vector collection address — all additive, none shipped, because the
proposal's own PR5 bar is two applications needing the same field and that has not happened.

- **Assess the proposal against the tree before building anything.**
- **A real defect, found by the research rather than by a consumer**
- **…and a second defect inside the fix for the first**
- **Phase 1's invariants, all of them.**
- **`memory-scale`**
- **The harnesses take any OpenAI-compatible endpoint**
- **`Metadata` pinned, and it is WRITE-ONCE**
- **A bitemporal resolver prototype**
- ...and 4 more closed items (full text in git history).

## Part 98 — the `many-candidates` salience regression, closed by moving the shipped default (2026-08-23)

**Outcome (2026-08-23).** `ReciprocalRankFusionOptions.SalienceWeight` ships at `0` — salience does not
vote on ranking — on a third run across two embedding models × five languages × five shapes × 10 seeds.
**D45 had reasoned this without a measurement**, and the item is closed not by finding the bounded-admission
rule it was opened to find but by establishing there was no gain for a bound to protect.

## Part 100 — `taskKey` isolation, asserted as a property instead of assumed (2026-08-26)

- **Cross-tenant leakage had no dedicated surface.**

## Part 101 — `MemoryGrade.Inherit` on a re-remember inherits from the ENTRY (2026-08-26)

- **DECIDE what `MemoryGrade.Inherit` means on a RE-REMEMBER — it downgraded.**

## Part 102 — what a RE-REMEMBER overwrites, all four rules (2026-08-26)

- **`Silent overwrite = 0` was settled for METADATA and not for content.**

## Part 103 — a `taskKey` is a real boundary, not a boundary-except-along-edges (2026-08-26)

- **DECIDE whether `LinkAsync` may assert a link ACROSS tasks.**

## Part 104 — gist support: RAW support is refuted, so the planned two-armed seam does not survive (2026-08-27, closed 2026-08-28)

**Outcome:** re-planned, and the answer was that there is nothing to plan a seam around — support was two
quantities under one name, so `IMemorySupportPolicy` is never written (`docs/DECISIONS.md` **D94**).

- **Re-plan the gist tier's support rule around ONE candidate, not a two-armed seam.**

## Part 107 — a maintained document cites a section that does not exist, and no gate can see it (2026-08-28)

✅ done 2026-08-28 — Both halves closed. All seven citations repointed to §7 (`CLAUDE.md`, `devtools/dev.mjs`,
`docs/task-archive.md`, `docs/superpowers/INDEX.md` ×2, `bench/Lyntai.Benchmarks/{Program,MemoryScaleSweep}.cs`),
and the numbering hole deliberately LEFT — see below. The gate question was **measured, then answered yes**:
`check-links` grew a third half (`ANCHOR_PATTERN`, `declaredAnchors`, `unresolvedAnchor`), 13 new guard-script
tests, 401 → 416.

- **`docs/memory.md` has no `## 8`, and SEVEN citations across six files name one.**

## Part 106 — the working tree is CRLF against an LF index, and nothing in the repo says so (2026-08-28)

✅ done 2026-08-28 — The convention is declared in a tracked `.gitattributes` (`* text=auto eol=lf`,
`docs/DECISIONS.md` **D95**) and the working tree refreshed: `git ls-files --eol` went from 656 `i/lf w/crlf`
/ 171 `w/lf` / 3 `w/mixed` to **830 of 830 `i/lf w/lf`**. **The renormalize commit this entry planned around
does not exist.** Every tracked file already read `i/lf` and none is binary, so with the attributes in place
`git add --renormalize .` staged ZERO files — the commit is one new file, and only the working tree needed
refreshing, which is not a commit. That measurement removed the entry's own stated reason for deferral ("it
wants its own change… that commit buries anything landing beside it"). Three CRLF passages moved from
standing hazard to closed (`pitfalls.md` ×3, plus `windows-machine.md`, `repo-mechanics.md` and
`RULES_INDEX.md` ×2), a fourth `pitfalls.md` entry was added for the trap below, and the `archive-task`
skill was corrected to the compressed-archive convention it still contradicted.

**Four claims about git's behaviour were written into the records from inference and each was refuted by
running one command** — `checkout-index -a -f` on an up-to-date file, a stray CRLF file's visibility to
`git status`, whether it heals on `git checkout --`, and whether `eol=lf` is redundant with `text=auto`. Three
of the four were caught only by re-reading prose already written. D95 carries the measured versions; the
reusable form is `pitfalls.md` §Environment / tooling.

- **Decide the line-ending convention and commit it as `.gitattributes`.**

## Part 108 — gist support: the cardinality axis, and the threshold it refuted (2026-08-28)

✅ done 2026-08-28 — `RoutineCount` is now a fourth axis on `MemoryGistSupportSweep`'s grid: **2400 replays**
(60 shapes × 4 rungs × 5 seeds × 2 injected clocks), all seven controls holding 2400/2400. Rungs 3/5/8/12 give
|A|/|B| of 2.00/4.00/3.00/2.00, with **two rungs at ratio 2.00 and different sizes** so a moving result is
attributable to the ratio rather than to |A| growing. Tables in `docs/memory-measurements.md` §5; **D94**'s "honest limit"
paragraph is now a measured result.

**The finding is negative and it removes the last candidate.** D94 named θ = 0.1 and θ = 0.9 as the two
degenerate-but-pacing-independent thresholds; cardinality splits them. **θ = 0.1 is invariant on both axes**
(phase A on all 2400 replays, both clocks, both curves) and is the raw count, which the corpus declares wrong
for the assistant host. **θ = 0.9 is not invariant** — it walks tie → A → B → B across the ratio, the
order-statistic behaviour D94 predicted and could not test. `count@0.8` flips too, which re-reads the
`tie 115` cell the 600-replay run had called merely non-unanimous as a cardinality boundary. `ConnectionBoost
= 0` isolates the mechanism: θ = 0.9 is B 300/300 at every rung with the boost off, so the connection term
lifting phase A's most-connected members over 0.9 is what creates the dependence.

**A control caught the axis before the axis caught anything**, which is the instrument half worth carrying.
C5 asserted "both regimes fully enumerated (8/4)" — the `RoutineCount = 12` split as a LITERAL — so the first
run failed it on 1800 of 2400 cells and refused to publish. It was asserting the very constant the new axis
exists to vary; it is now a function of each cell's own shape (**D60**'s rule). Both instrument defects the
Part named were fixed too: the 60-shape grid is hoisted to `CorpusGrid` in `MemoryCorpus.cs` so the sweep and
`MemoryCorpusTests` share ONE definition, and the `After` snapshot now brackets the final routine query
exactly rather than being taken once the timeline runs out.

**And a pooled control nearly hid the whole finding**: the `ConnectionBoost = 0` comparison reports "verdict
did NOT move" on both clocks, which is true of the ARGMAX while the per-rung distributions differ completely.
A control comparing pooled verdicts cannot see a split that cancels in the pool.

- **Sweep `RoutineCount`, because the question is about cardinality and the run held it at 12.**

## Part 110 — the first measurement on an instrument this repository did not build (2026-08-29)

✅ done 2026-08-29 — `node devtools/dev.mjs memory-locomo` ingests LoCoMo (10 conversations, 5882 turns) and
scores **evidence-hit@k, model-free**: the benchmark names the evidence turn by dialogue id, so it is
checkable with no reader and no judge. Result on 200 stratified questions: shipped defaults **11.0%**,
`SemanticSeedK = 20` **11.0%**, `+ RetrievabilityWeight = 0` **22.5%**, plain cosine at the same k
**80.5%**. Every arm returned a full 20 items, so it is ranking the wrong 20, not filtering. Tables and
scope in `docs/memory-measurements.md` §5; what it left open became `docs/task-archive.md` Part 233.

**The finding is that this engine's ranking defaults are built for a workload LoCoMo deliberately is not.**
`RelevanceWeight` and `RetrievabilityWeight` both ship at 1, so a recall weighs how-reachable equally with
how-relevant; LoCoMo spreads its questions evenly over the whole history, so recency is actively wrong
there. The synthetic corpus cannot see this because its relevance is recency-correlated by construction —
the two signals never disagree in it.

**Two harness defects were caught BEFORE publishing, and each would have produced a wrong headline.** The
first arm ran `SemanticSeedK = 0` — the shipped default, which recalls lexically — against a cosine
baseline, which is benchmarking a misconfiguration rather than a system. The second was sharper: the arms
shared a store, and **a recall reinforces what it returns**, so adding a fourth arm moved `lyntai` from
10.0% to 5.5% with the seed and the data unchanged. Same-seed drift is the tell that arms are not
independent. Each arm now ingests into a pristine store; `MemoryReinforcementEffects.None` would have been
cheaper and was refused because its own doc calls it the worst arm for recall quality, so it would have
biased the comparison toward this library.

**Also landed in the same pass:** a literature comparison against the 2026 field (`docs/memory-measurements.md` §5) —
only MemoryBank models decay with a curve at all and nobody surveyed uses FSRS or a power law; nothing
surveyed measures age in interference rather than elapsed time; and the newest work reaches this session's
own salience conclusion from the other direction, calling static single-signal importance "mis-specified"
and replacing it with seven learned-weight factors, one of which is usage history that this engine already
records and salience does not read.

- **Build a LoCoMo harness so this library has a number against the field's own benchmark.**

## Part 111 — a candidate nobody scored used to outrank every candidate that was (2026-08-29)

✅ done 2026-08-29 — **D97**. Both row projections materialized every node with `Relevance = 1`, the
MAXIMUM, and only `SeedAsync` overwrote it — so every graph-walk candidate, and every semantic or subject
seed fetched by id, outranked everything that had actually been scored. `GraphNode` now carries
`bool? Matched` (default `true`); an unscored read reports `Relevance 0` with `Matched null`, and
`MultiplicativeRankingPolicy` omits the relevance factor rather than multiplying by it.

**Measured on LoCoMo** (`docs/memory-measurements.md` §5), evidence-hit@20: defaults **11.0% → 31.0%**, `SemanticSeedK`
**11.0% → 36.0%**, `+ RetrievabilityWeight = 0` **22.5% → 63.5%**, with the cosine control unmoved at 80.5%.
`SemanticSeedK` becomes worth **+5.0 points** where it was worth exactly 0.0 — a real 0.785 cosine could
never beat a fabricated 1.000, so the option was unreachable rather than weak.

**The obvious fix was tried first and REFUSED, which is the part worth carrying.** Reporting `0` alone gets
byte-identical retrieval numbers and deletes graph traversal: a multiplicative policy scores a product, so a
zero annihilates a candidate instead of ranking it low, and `GraphMemoryRankingGoldenTests`' walked entries
vanished from the result rather than moving down it. It also broke a recorded finding — the "model-free
ranking has no headroom" conclusion, whose indistinguishability turned out to be an artifact of relevance
being a constant. D97 keeps both green because it is narrower: seeded nodes are untouched.

**The default is `true` rather than `null`, and a failing test chose that direction.** `null` as the default
silently stripped the relevance factor from every hand-constructed node, including any BYO store unaware of
the member; two multiplicative tests caught it within one run.

**Five hypotheses were refuted by reading the code before a control found this** — a misconfigured
`SemanticSeedK`, cross-arm contamination, unstored vectors, a wrong collection name, unparseable ids. The
control that settled it printed one line: 369 of 369 vectors stored, collection name right, top-20 returned,
all ids parsing. The seeds arrived and lost. `pitfalls.md` carries the reusable form — an incommensurable
score moves a result by *exactly* zero, where a merely weak one moves it a little.

- **Why does `SemanticSeedK` change nothing, and what should an unmeasured relevance be?**

## Part 112 — the haystack run, and the cheap variant was biased BOTH ways (2026-08-29)

✅ done 2026-08-29 — `node devtools/dev.mjs memory-longmemeval --haystack` reads `longmemeval_s` instead of
the oracle file, putting the same questions among ~490 turns of distractors. Both classes ran in FULL — 70
knowledge-update (34,242 turns per arm) and 132 temporal-reasoning (64,911) — so nothing is sampled and the
`--n`/`--seed` sampling built for it went unused. Tables in `docs/memory-measurements.md` §5.

**The knowledge-update win survives at +40.0**, and what moved is suppression rather than retrieval.
**The temporal result REVERSED** — −4.6 on the oracle becomes +3.8 on the haystack — which is the finding:
where there is finally something to suppress, suppressing it stops being a cost even in the class built to
penalise it. Read it as "the cost is gone" rather than "this engine wins temporal"; +3.8 on 132 questions is
five questions, and what carries it is that all three columns agree.

**So the oracle is not a cheap unbiased proxy — it is biased PER CLASS and the sign is not predictable.**
The caveat that filed this item guessed it flattered both; it flattered one by 9.8 points and penalised the
other by 8.4, enough to invert a sign. The mechanism is one number nobody had looked at: at `k = 10` the
oracle returns 40% of its store, so it barely tests retrieval at all. **This is why `--haystack` is the
variant to run**, at ~40× the ingestion cost.

**A latent loader defect the haystack exposed** — a rule that was right BY ACCIDENT on oracle data and found
nothing on the haystack — is written up in `docs/memory-measurements.md` §5 with its two controls, including the
byte-identical fourteen-cell re-run that proves the fix moved no published number.

- **Extend `memory-longmemeval` past the knowledge-update class.**

## Part 113 — the twenty slots are spent on the right candidates; the gap is the DESIGN (2026-08-29)

✅ done 2026-08-29 — closed by the second LoCoMo ladder. Tables in `docs/memory-measurements.md` §5; every arm holds
`RetrievabilityWeight` at its shipped default, so nothing here measures the engine with forgetting switched
off. **The absolute levels this ran on were superseded by Part 118's contamination fix** — read the ladder
there, not from any figure quoted in this entry's original form.

**Both misallocation hypotheses are refuted, in the opposite direction to the guess.** Graph traversal is
CARRYING the arm rather than stealing slots (`HopWeight = 0` costs 24.5 points), and MORE semantic seeds make
it worse — **D82** behaving as documented, since RRF ranks by competition and widening one signal re-ranks
every candidate within it.

**The pre-committed fallback is refuted by CONSTRUCTION rather than by another run.** The item said a plateau
would mean the evidence never enters the pool; `+sem80` seeds the top-80 by cosine, which contains cosine's
top-20 by construction, and that top-20 holds the evidence 80.5% of the time. So the pool holds it while the
arm loses about fifty points ranking candidates that were present — settled by a containment argument over
the same embedder and index, not by instrumenting the pool.

**So the boundary is located, and that is the deliverable.** What remains is the DESIGN: the signal demoting
those candidates is retrievability, every knob that closes the gap turns forgetting down, and the two that
leave forgetting alone both made things worse. LoCoMo's role here is a **differential instrument, not a
scoreboard**.

- **Spend the twenty slots better, WITHOUT turning off forgetting.**

## Part 114 — the decay model got BETTER under distractors and the fusion threw it away (2026-08-29)

✅ done 2026-08-29 — chasing the one row of Part 112's table that did not fit: `stale@k` ROSE (54.3 → 62.9)
while twenty times more candidates competed for the same ten slots. `memory-longmemeval --ranks` installs a
probe `IMemoryRankingPolicy` that observes the candidate pool and delegates the real ranking untouched.
**No library change** — `MemoryCandidate` already exposes `Retrievability`, `Hop` and the whole pool, which
is the seam doing its job. Tables in `docs/memory-measurements.md` §5.

**The answer inverts the question.** Under distractors the decay model separates the pair **3.6× better** by
value (0.0347 → 0.1235) and **2.6× better** by rank (10 → 26 positions) — and the score separation RRF
actually sums fell **29%** (0.00179 → 0.00127). `1/(K + rank)` is convex, so the same gap is worth far less
at ranks 74/102 than at 10/20, and distractors written after the current fact push both there. **The loss is
in the fusion, not the forgetting**, which is the opposite of what a decay-model regression would look like.

**`K` selects a REGIME, and the intuitive fix is backwards.** A LOWER K makes suppression monotonically
worse in both variants, because at low K being top-few on ONE signal beats being mediocre on the rest, and
the stale fact is relevance rank 4; at high K the order tends to the SUM of ranks (Borda), rewarding being
good on all of them.

**The haystack is what BOUNDS the lever, and the oracle would have hidden it.** Past 120 the variants
disagree — the oracle saturates harmlessly through K = 1000 while the haystack pays −16.7 points of
`current@k` at K = 300. Read on the cheap variant alone, K = 1000 looks free. Part 112's finding recurring on
a second question.

**Two controls, and the first caught a defect that would have shipped a wrong table** — the offline replica
must reproduce the SHIPPED policy's own top-10, and did not at first because it broke score ties the wrong
way round. That is now a rule in `pitfalls.md`. The second control is that the ladder's K = 60 row reproduces
the arm's own published numbers on the same sample exactly.

**Left open as `docs/task-archive.md` Part 233**: `K` is global, every LoCoMo figure was measured at 60, and
one class of one benchmark is not a mandate to move a published constant.

- *(No backlog entry — this came from a measurement, not a plan.)*

## Part 115 — the QA half, the shot curve, and a defect where forgetting had no vote (2026-08-29)

✅ done 2026-08-29 — the QA half of `docs/task-archive.md` Part 233 ran, and it grew a second half nobody
had asked for because the first one measured the wrong mode. Tables in `docs/memory-measurements.md` §5.

**The QA half, on Mem0's own benchmark.** LoCoMo, 100 questions, local reader, token-F1 primary and the LLM
judge beside it: `lyntai` 20.3%, `lyntai-2shot` 22.5%, `vector` 45.8%, `vector-40` 49.8%. Grading is now
MODEL-FREE first — a model is not better at exact comparison, and this judge is the same 4B model that wrote
the answer. The judge is uniformly more generous (36.0% against 20.3%) and preserves the ordering, so it
changes no conclusion.

**The reframing: a single top-k is not the mode this engine is built for.** A recall returns HEADLINES
because associative content is withheld until expansion, and `ExpandAsync` reinforces what it walks. So
`--shots` measures the walk. On LongMemEval knowledge-update (haystack) shot-1 delivers a clean context
**40.0% of the time on 1,165 characters** against cosine's **16.0% on 9,769** — 2.5× the precision at
one-eighth the context, which is the design's own claim measured on the field's data.

**The defect that found (D98).** `clean` FELL as the walk went deeper (40.0 → 36.0) while `stale@k` climbed:
`EdgeHalfLife` decays the EDGE and nothing consulted the ENTRY, so expansion resurrected what recall buried.
`ExpansionRetrievabilityFloor` holds it flat at 40.0% across all three shots. **An ordering weight shipped
first in draft, measured zero, and was withdrawn before commit** — ordering cannot matter unless the
caller's budget binds, and it did not.

**The shot optimum is a property of the QUESTION.** Search wants two shots (LoCoMo +6.0 at shot 2 against
+0.5 at shot 3); resolution wants one. That is the useful half of a negative result.

**Four harness defects found, each of which would have published a wrong number**: the `full` ceiling arm
exceeds the reader's window (needle-probed at 85,508 good / 109,908 bad), the walk deduped by id and threw
away the headline→content upgrade that IS the payload of expanding, `ExpandSeeds` was an unmeasured
arbitrary cap (ruled out — 20 seeds finds the same 36.0%), and LoCoMo questions within a conversation share
a store so a recall reinforces what the next question reads. The last is filed rather than fixed.

- **Run the QA half, and more of it.**

## Part 117 — the write-back is one store call, and the review log moved to the end (2026-08-29)

✅ done 2026-08-29 — `docs/task-archive.md` Part 234's write-back item, opened by **D99**'s own closing
note. The touch, the co-activation edges and the review-log rows were three store calls, and on a relational
store each opened its own connection: `IMemoryGraphStore.WriteBackAsync` takes all three as one, with a
default body running the existing members so a BYO store loses nothing. `docs/DECISIONS.md` **D101**.

**Reported as a COUNT, which is the point.** Connection opens went **3 → 1**, measured by a counting
`IDbConnectionFactory` decorator — the "before" is the same test failing at exactly 3, not an estimate. **No
millisecond is quoted at all**, because this repository has already published a 19% "improvement" from
`memory-scale` that was noise, on this very write-back; the position-totals read also halved but nothing
observes it, so that is a code fact rather than a measured one.

**The ORDERING turned out to be the real finding, and an existing test proved it.** The review log sat
BETWEEN the touch and the co-activation loop, so a log failure skipped the edges — which its own test
already documented from a live mutation check. Moving the log LAST makes that isolation structural rather
than conditional, and the `try/catch` is gone. **That test passed unchanged**, which is what a positive
control is for, and the ORDER is now contract on `WriteBackAsync`.

**Two contract facts hold all three backends to it**, discovered by reflection rather than registered: the
combined path writes what the three separate calls would, and an empty part is SKIPPED rather than written
as a no-op — because the engine turns its own switches off by handing an empty part, and a store that
stamped an age on an empty touch list would reset an age the caller asked to hold still.

**What it does NOT do:** no transaction. "One unit of work" means one connection and one totals snapshot, so
the parts still commit independently — which is precisely what the review log going last relies on.

- **Collapse the recall write-back into ONE store call.**

## Part 118 — LoCoMo's questions shared a store, and it was worth 20-25 points (2026-08-29)

✅ done 2026-08-29 — `docs/task-archive.md` Part 234's contamination item. LoCoMo ran every question of a
conversation against one store, and this engine WRITES on every read: a recall reinforces what it returned and
`ExpandAsync` reinforces what it walks, so question N read a graph questions 1..N−1 had already dug through.
Each question now runs against a private byte-copy of the ingested store — `SweepDb.Clone()`, ingest once
into a template nothing reads. **No library change**; `MemoryLongMemEvalBench` already built one store per
question, which is how this was recognisable as a defect rather than as a property of the data.

**The positive control is the finding, not the fix.** Two runs differing ONLY in how much a LATER shot
expands must leave `shot-1` untouched. Pre-fix it read 65.4% and 53.8%; post-fix, 65.4% both times — and the
fix was stashed so the old code had to FAIL that check, or it would only be evidence the number was stable.

**Every LoCoMo figure moved 20-25 points and `vector` did not move at all** — byte-identical at 80.5%,
because it never touches the graph store. An arm that structurally could not gain did not gain, which is
what makes the other five readable as isolation rather than drift. The gap to cosine is −26.0, not −49.5.
Tables: `docs/memory-measurements.md` §5.

**It cost a published claim, and that is the honest headline.** *"Search wants two shots"* is WITHDRAWN:
**D100** cited shot 2 at +6.0, and isolated the curve is +1.5 on a shot 1 that was 24.5 points too low — a
shared store depressed shot 1 and later shots recovered ground never lost. D100 stands on its other leg,
amended in place.

**The clone control counts rows per conversation** because a lossy copy presents as a recall-quality
regression rather than a broken harness; the WAL trap that makes that possible is in `pitfalls.md` §Testing.
**Not re-measured**, stated rather than implied: D97's before/after tables share the contaminated regime so
their DELTA stands, and the QA half needs a reader (`docs/task-archive.md` Part 233).

- **Fix LoCoMo's cross-question contamination before widening any LoCoMo number.**

## Part 119 — the shot curve, extended: the class where expanding pays, and the one where it never did (2026-08-29)

✅ done 2026-08-29 — two thirds of `docs/task-archive.md` Part 234's shot-curve item: knowledge-update went
from a 25-question sample to all 70, and the temporal class got its first shot curve, on both variants.
Tables in `docs/memory-measurements.md` §5. The remaining third — LongMemEval's four other classes — is
re-scoped rather than closed: each needs a metric matching what that class ASKS, which is design work and not a run.

**The full knowledge-update sample moved the LEVEL down and the RATIO up** — every `clean` figure fell 6–9
points against the 25-question sample, but cosine fell further, so the multiple **D100** argues went
2.5× → 3.1×. The shape is unchanged and the absolutes from that sample were all too high.

**The temporal class is the only workload measured where walking clearly pays** (shot 2 worth +4.5 points of
all-evidence recall, against +1.5 on LoCoMo and −2.8 on knowledge-update), because a temporal question needs
EVERY flagged turn. The counterweight is in the table beside it: size-matched cosine wins that column
outright, since all-evidence recall is an ARCHIVE metric. **Shot 3 is worth nothing — three classes in a
row**, so the lesson is *expand once*, not *expand until the budget runs out*. And the ORACLE overstates the
multi-shot gain by 2.7×, Part 112's bias recurring on a third question.

**A one-question disagreement was chased rather than published and became a measurement**: the haystack has
a reproducibility floor of ONE QUESTION on the graph arms while both vector arms stayed byte-identical, so
deltas are stable and levels are good to about a point. `docs/memory-measurements.md` §5 has it, and `pitfalls.md`
§Testing the general form.

**One refactor, proven neutral before it was trusted.** `WalkAsync` was extracted rather than written a
third time, and equivalence was shown by stash/run/restore/re-run — byte-identical on every column across
all five arms.

## Part 120 — the n-shot walk is a SURFACE now, and both harnesses drive it (2026-08-30)

✅ done 2026-08-30 — `docs/task-archive.md` Part 234's first item, the one its banner called the biggest
thing **D100** opened. `MemoryWalk.WalkAsync` is a static extension on `IMemoryEngine` yielding
`IAsyncEnumerable<MemoryWalkStep>`; **nothing was added to `IMemoryEngine`, `IExpandableMemory`,
`MemoryQuery` or `MemoryItem`**. The reasoning, the three rejected surfaces and what reversing costs are
**D102**.

**The verification was the point, and it is stronger than "the tests pass".** Both harnesses were moved onto
the surface and **every published cell reproduced exactly** — both LongMemEval variants, LoCoMo `--shots`,
and all six arms of the LoCoMo retrieval ladder including every per-category fraction. The oracle class was
additionally run as a true before/after by stashing only the bench file, identical down to the same embedder
call and cache-hit counts, and the after arm was run twice, so the instrument is known deterministic here
rather than merely agreeing once.

**Two rules in the merge are corrections rather than ports**, both mutation-checked: identity is the whole
`MemoryRef` rather than its id (now in `pitfalls.md`, since a composite is what makes it reachable), and the
headline→content upgrade is SEMANTIC rather than the harnesses' `body.Length >` proxy.

**Three defects the plan did not predict**, two of which became reusable traps in `pitfalls.md`: a rule only
the NON-DEFAULT path can break had no coverage at all and its mutation check reported it as dead code; and
the LoCoMo refactor changed a DENOMINATOR rather than a retrieval, which is the one that would have
published a wrong number. The third was `check-samples` catching its own baseline going stale.

**What is deliberately NOT done.** The merge accumulator stays internal (D102 says what would change that).
The public NAMES were provisional when this landed and were settled the same day — Part 121. The working
records are untracked by design (**D43**); everything in them that had to outlive this version is in D102,
design §5.7, `pitfalls.md` and these two Parts.

## Part 121 — the walk's names, passed before the surface shipped (2026-08-30)

✅ done 2026-08-30 — `docs/task-archive.md` Part 234's naming item, unblocked by Part 120 itself (its blocker
was the TREE: `MemoryWalk` did not exist). Five renames, against `.claude/rules/dotnet-package-layout.md`
§Naming:

| was | now | why |
|---|---|---|
| `MemoryWalkStep.Ordinal` | `Number` | `Ordinal` reads as `StringComparison.Ordinal`, which is about comparison rather than position |
| `MemoryWalkStep.Discovered` | `NewItems` | pairs with `Items`; "discovered" is walk-mechanics vocabulary, not a domain noun |
| `MemoryWalkStep.Upgraded` | `UpgradedCount` | a past participle returning an `int` |
| `MemoryWalkOptions.MaxEntries` | `MaxItems` | the word is already spent on STORE CAPACITY in five places (`CacheOptions`, `MemoryEvictionPolicy`, `BoundedProviderPool`, both response caches), and a walk's bound is a per-call context limit — the `AuthoritativeReserve` shape |
| `MemoryWalkOptions.SelectSeeds` | `SeedSelector` | noun form for a delegate property, matching .NET's `*Selector`; **not** `*Policy`, which here means a DI seam |

**What did NOT move, each on a precedent:** `Items` and `Ran` mirror `MemoryRecall`; `Hops` mirrors
`ExpandAsync(hops:)`; `SeedsPerStep` keeps "seed"; `MemoryWalk`/`MemoryWalkOptions` mirror
`MemoryComposition`/`MemoryCompositionOptions`. The prose sites were found by grepping the identifiers,
scoped so `StringComparison.Ordinal` survived (`.claude/knowledge/pitfalls.md` §Refactoring & namespace moves).

## Part 122 — the `K` sweep: a compromise, not a default nobody looked at (2026-08-30)

✅ done 2026-08-30 — `docs/task-archive.md` Part 233's `K` sweep: built `node devtools/dev.mjs memory-locomo
--ranks` and re-ran the LongMemEval haystack ladder at full sample (`docs/memory-measurements.md` §5,
`k-ladder-locomo-shipped-k60-n200`). **No default moved, and the item's own premise is what the measurement
overturned.**

**The premise was that K = 120 is free, and BOTH halves of it failed**: 60 → 120 costs LoCoMo evidence-hit
monotonically, and costs knowledge-update `current@k` at full sample where the small sample read nothing.
**60 is a priced compromise** — "K selects a REGIME", measured on more than one regime.

**The sharper result is that `K` is not where the LoCoMo gap is**: a sixth of the questions had no evidence
in the pool at all, so the residual gap is seeding for that sixth and ranking SHAPE for the rest.

**One replica, proven neutral before it was trusted.** Both ladders share
`bench/Lyntai.Benchmarks/RankLadder.cs`; equivalence was shown by stash/run/restore/re-run, and LoCoMo's
replica reproduces the shipped policy's top-20 on 200/200 recalls and its K = 60 row to the decimal.

## Part 123 — the expansion floor, swept: a better deal than its own doc said (2026-08-30)

✅ done 2026-08-30 — `docs/task-archive.md` Part 234's `ExpansionRetrievabilityFloor` sweep: `--expand-floor`
added to the LoCoMo harness and the knowledge-update arm re-run at 70 questions
(`docs/memory-measurements.md` §5, `floor-08-knowledge-update-70q`). **The default did not move; the
DOCUMENTATION did, and that is the finding.**

**The shipped XML doc quoted a superseded sample** — the 25-question figures, which overstated the cost by
2.7× at 70. `docs/memory.md` had carried the "not re-run at 70" caveat all along; the XML doc did not, and XML
docs SHIP. It cannot be swept the cheap way: the floor changes which neighbours are FETCHED, and expansion
reinforces what it walks, so each value needs its own run against its own store.

**On a SEARCH workload the floor is close to free** — the opposite of what **D98** worried about. **0.5 is
inert**, because LoCoMo is ingested fresh and nothing has decayed that far, while on knowledge-update 0.8
sits between the current and the superseded fact's retrievability: the value that binds is a property of
**how decayed a store is**, not of the questions, which is what makes "adopt 0.8" the wrong lesson.

**One control is exact and one is not.** Two LoCoMo floor-0 runs reproduced byte-identically; no repeat was
taken on the haystack arm, so its gain is a shape, not a decimal.

## Part 124 — the 3D survey: neither option was on the menu (2026-08-30)

✅ done 2026-08-30 — GEN7's survey item asked **mesh vs turntable stills**, and **both options turned out not
to exist as posed** — the second time in two days a backlog item's own premise is what the work overturned
(Part 122 was the first). Working record:
`local/superpowers/specs/2026-08-30-3d-backend-survey.md`.

**The answer.** The dominant 3D family returns a mesh and nothing renderable; a minority adds one fixed
preview thumbnail, not a turntable; and turntable output belongs to a different model family altogether
(SV3D-class orbital synthesis), which is **image→views** and so does not occupy a 3D stage's place in a
chain. **So `3d → image → video` corresponds to no buildable chain, and the chain that IS buildable contains
no 3D stage** — the 3d→image edge is a RASTERIZATION, which no vendor here performs and which belongs to an
application with a renderer rather than to a library promising a small dependency footprint.

**A DESK survey, and the caveat is load-bearing:** every vendor fact was read from a published API page and
never called, so the shapes transfer, no field name is confirmed, and no unverified marker may be deleted.

**What it left elsewhere.** Two chaining traps (a texture atlas is the only `image/*` a mesh backend emits;
`MediaType` is opaque exactly where it would be branched on) went to `.claude/knowledge/pitfalls.md`. Two
OUTPUT-stage defects it found — `ComfyUiProvider` declaring a capability it never implemented, and a false
shipped XML doc on `GenerationKinds.Model3d` — were fixed the same day as **Part 125**, and the capability
one is in `pitfalls.md` and `docs/FIXES.md`.

**What it opened.** **GEN7a**, the pipeline runner at `image → video` — GEN7's design minus the stage with no
backend — built and closed the same day as **Part 126**. So the survey replaced itself in the startable set
rather than shrinking it, and what stays blocked is the 3D STAGE alone, on a rasterizer.

## Part 125 — the capability nothing implemented, and the contract fact that now catches it (2026-08-30)

✅ done 2026-08-30 — the two output-stage defects Part 124 found, both fixed. `docs/FIXES.md` carries the
incident and `.claude/knowledge/pitfalls.md` §Second doors the reusable rule.

**`ComfyUiProvider` declared `SupportsInputs = true` and never read `request.Inputs`.** The flag is an
ADMISSION filter, so declaring it made the router SELECT the backend for input-carrying work it could not
do — the input dropped, the render plausible and billed. Wrong since the commit that added the backend, and
it survived 26 days after the identical bug was fixed in `FalQueueProvider`, because that cure was written
as one provider's comment rather than as a shared fact.

**The guard went into the CONTRACT rather than the provider, which is the transferable part.**
`GenerationProviderContract.A_handed_input_is_consumed_or_refused` hands every HTTP backend an input and
asserts it was consumed or refused, never quietly discarded. **Written against the unfixed tree it failed
for ComfyUI alone and passed for the other three**, which is what makes it a fact rather than a restatement
of the bug. `GenerationKinds.Model3d`'s false XML doc was corrected in the same pass.

**One correction reached two committed records before it was caught**: the filter is
`GenerationCapabilities.Supports`, written throughout as `CanServe` from a grep showing the method BODY
without its signature. A member name quoted in prose had no gate at all — it has one now (`check-links`'
fourth half), and `pitfalls.md` carries the rule.

## Part 126 — GEN7a: the pipeline runner, at the half of GEN7 that is buildable (2026-08-30)

✅ done 2026-08-30 — `router.RunPipelineAsync(stages)` in `Lyntai.Generation.Routing`
(`src/Lyntai.Core/Generation/Routing/GenerationPipeline.cs`): ordered stages, each feeding the next through
`GenerationArtifact.ToInput(role)`, per-stage candidates, per-stage failure semantics. Three public types
(`GenerationStage`, `GenerationPipelineResult`, `GenerationPipeline`), 18 facts, nothing added to
`IGenerationRouter`. Opened by Part 124, which replaced GEN7 in the startable set with this.

**It composes the ROUTER rather than the providers, and that is the load-bearing choice** — every stage is an
ordinary `GenerateAsync`, so spend caps, throttling and dead-host cooldown govern a pipeline exactly as they
govern one render. Pinned as a fact that drives a real `BudgetedGenerationRouter` and fails the day anyone
moves the runner below the seam, mutation-checked by removing the decorator.

**Chaining is one-or-refuse, and the refusal is the design.** Exactly one artifact chains automatically;
zero or several REFUSE without calling a backend. Part 124 ruled out both cleverer rules, and the failure
costs are asymmetric — a refusal is a message, a wrong pick is a plausible billed render of the wrong thing.
`GenerationStage.SelectInput` and `InputRole` are where a caller states their own rule, since the same PNG
is a first frame to one backend and an init image to another. **Nothing is ever re-run**, so a later
stage's failure keeps what earlier stages paid for, and two settings that nothing would read THROW rather
than being ignored — the Part 125 defect in miniature.

**It also found the README asserting the chain Part 124 had just disproved**, surviving two passes that each
fixed the claim only where it was found. That became a rule in `pitfalls.md`: when a decision falsifies a
claim, grep the CLAIM.

- GEN7a — the pipeline runner at `image → video`, the half the survey unblocked

## Part 127 — the salience defaults: measured on both embedders, and neither default moved (2026-08-30)

✅ done 2026-08-30 — `TASKS.md` Part 65's "two option defaults, and one makes the other inert". The owner
was asked whether `SalienceOptions.MaxSalience` (4) and `NoveltyWeight` (1.5) should stay and answered
**measure it**, so the question stopped being a decision and became a ladder
(`docs/memory-measurements.md` §5, `salience-novelty-nw15-true-off`). **Outcome: both defaults stay**,
because the two real embedders pick OPPOSITE ends of the ladder — `NW0.5` under `nomic-embed-text`, `NW3`
under `embeddinggemma:300m` — so no best weight exists to adopt: **D89**'s precedent holding a second time.

**The instrument had to be repaired twice before it could answer, and the second repair is the finding.**
The verdict reported Δ miss ALONE and now reports pollution beside it under §5.7.0's lexicographic order;
and **the `SalienceOff` arm was never off**, so every table this sweep had published kept salience's
ADMISSION consumer live in both arms (`docs/FIXES.md` 2026-08-30 has the incident, `pitfalls.md` the rule).
It was widening the study to six corpus shapes that exposed the confound, not checking it.

**The corrected run is DETERMINISTIC** — the clamp's neutral rung reads exactly `0.0000` against the off arm
on every cell of both embedders — so no separate repeat was needed. `high-noise` is where salience pays, and
it is the cell most exposed to the corpus's templated-noise blind spot.

- Two option defaults, and one makes the other inert

## Part 130 — `check-decision-claims`: the gate for drift no other gate can see (2026-08-31)

✅ done 2026-08-31 — `TASKS.md` Part 129's gate item. **The FIFTH member of the prose family**, and the first
that gates a decision's TRUTH rather than its form: `check-docs` asks whether a document still SAYS what a
decision settled, `check-links` whether what it POINTS AT exists, `check-counts` whether what it COUNTS is
true, `check-comments` whether a comment still does a comment's job — and none can see a decision that stops
describing the code, because that retires no vocabulary, dangles no path and moves no registered count.

**The measured cost of not having it** is the audit that produced it: the log is accurate about VALUES and
drifts on COUNTS and CLASSIFICATIONS. Every stated constant verified; every defect was a number of things or
a category — D46's own title said "four DOMAINS" against seven (and `decisions-index` rendered it into the
index table on top), and `CLAUDE.md` claimed five required `IMemoryGraphStore` members against **13**.

**Six predicates, each verified BY HAND before being registered** — D54 `ReinforceGain == 0`, D89
`SalienceWeight == 0`, D62 the fan effect present AND off, D88 `SubjectSeedK > 0`, D46's live policy-domain
count, and D47's "every `IMemory*Policy` lives in a domain folder EXCEPT the composite-level removal policy".
That last one earns its place twice over: it is the exception this audit filed as a violation on the strength
of the name alone and nearly moved, breaking the API for nothing. The predicate is what makes the exception
checkable rather than arguable.

**A registry, not a scan**, for the reason `pitfalls.md` gives — an existence check over this repository's
prose returned ~45 hits and zero defects, because naming something absent is frequently correct here. Its
honest limit is stated in its own header: it covers what is registered.

**Two things the build itself taught, both kept.** Its first run went RED on a predicate that was wrong, not
a decision that was stale — `_diagnosticityWeight` ships at 0 by declaring no initializer, and a matcher
requiring `= 0` read that as the field being ABSENT. The helper now returns 0 for a declared-uninitialised
field and NaN only for a missing one, so "ships at 0" and "deleted" stay distinguishable, and a throwing
predicate is reported as a broken GATE rather than as stale prose. And the tests drive it against SYNTHESIZED
trees: asserting only that the real repository is green passes on a predicate that can never go red, which is
the exact failure `test-devtools` exists for.

- Build `check-decision-claims`, the gate the audit argued for

## Part 131 — per-source fusion clears cosine: `+sem+rel-only` at 83.0%, and the 63.5% bar it replaces (2026-08-31)

✅ done 2026-08-31 — `docs/task-archive.md` Part 235's first item, "make `Relevance` comparable before it
is ranked." Shipped as `IMemorySeedSource` (`docs/DECISIONS.md` **D103**): `ReciprocalRankFusionPolicy` now
fuses each source's own ranked list instead of one pooled `Relevance` field. Tables and the full reading
are `docs/archive/memory-measurements-retired.md`, `locomo-fusion-sem-rel-only`.

**Outcome, controls beside the result.** Three controls reproduced exactly across two runs — `vector` 80.5%,
`+rel-only` 60.0%, `lyntai` 54.5% — so the harness did not move. `+sem+fuse` clears the old 63.5% bar at
**76.5%**; `+fuse` (lexical only, where the pre-registered weight-shift confound cannot occur by
construction) does not move at all, so the gain is per-source fusion. **`+sem+rel-only` — not `+sem+fuse` —
is the actual best mechanical arm**: the spec's own control assumption was wrong (it called that arm inert
at 63.5%; it is in fact the arm MOST sensitive to fusion), and it now reads **83.0%, above plain cosine's
80.5%** — the first mechanical arm to beat the formula this engine was losing to by 26 points. The two runs'
arm tables are byte-identical, which establishes determinism only (the harness is deterministic by
construction) and bounds no stochastic noise, since there is none to bound. **No default moved** —
`SemanticSeedOptions` still ships unregistered.

**Two findings kept though neither is this item's headline.** `+sem+fuse` and `+sem` are IDENTICAL at
76.5% — their config tuples match except the name (`MemoryLocomoBench.cs:247` vs `:358`) — so the arm is
**permanently redundant** and should be removed or renamed rather than kept as two names that can never
disagree. And the Multiplicative arms moved as a side effect nobody targeted: `+sem80+mult` from a recorded
21.5% to **57.0%**, because `SemanticSeedSource` now reports `Matched = true` carrying an honest cosine and
`MultiplicativeRankingPolicy`'s existing `Matched is null ? 1 : Relevance` read stopped treating a semantic
seed as "nobody asked" — `MultiplicativeRankingPolicy` itself was never touched.

- Make `Relevance` comparable before it is ranked.

## Part 134 — the QA half converts, ~~superadditively~~, but leaves a VOLUME-vs-FORM question open (2026-09-01)

✅ done 2026-09-01 — `TASKS.md` Part 134's one item, separating volume from form in the walk's residual gap
against `vector-40`. A third `--seeds` measurement (16, after 3 and 8) answers it: **mostly volume**. The gap
to `vector-40` narrowed **11.3 → 5.3 → 2.5** points as chars/q rose 5010 → 5727 → 6747 (`vector-40`'s own
7090), and the pre-registered "at least ~4 points is FORM" floor is falsified — a 2.5-point total residual
cannot contain a 4-point floor. Full tables and reading: `docs/memory-measurements.md` §5.

**RETRACTED 2026-09-01, same day — the superadditivity claim.** Every reading here was taken at n = 100; at
the full 1,540 questions the interaction reads **+1.0**, not distinguishable from zero. An interaction is a
difference of differences, so its error runs roughly double any one component's. **The category wins are
retracted with it** — +6.2 and +5.5 became four deltas of −0.6, −2.1, +0.1, −0.3. What survives is the
volume-vs-form reading, which was never a difference of differences: the residual reads −0.6 points at full
sample, still "mostly volume, not form". `docs/memory-measurements.md` §5's retraction subsection.

**A methodological correction rides along and matters more than the number.** The interaction was reported
+6.7, corrected to +4.2, and the third point read +6.8 — **non-monotonic**, so the direction drawn from two
points did not survive a third. That is the second time in this line of work one extra measurement
overturned a published conclusion. What replaces the point estimate is size-free: fused ranking raises the
CEILING on what the walk can use, where the shipped-ranking arm plateaus.

**A pre-registered prediction held on a stated LOW confidence**, which does not vindicate the reasoning
behind it — that model was already known wrong from the previous round.

**What is left is a different question than the one this Part opened**: an EFFICIENCY gap (~1.9× the context
for matching accuracy), not a capability one. Recorded as a finding in `docs/memory-measurements.md` §5, deliberately not
opened as a task.

- Separate volume from form in the walk's residual gap against `vector-40`.

## Part 135 — the context-efficiency gap: the walk's cost is in SLOTS, not characters

✅ done 2026-09-02 — Built `node devtools/dev.mjs memory-locomo --composition` (`MemoryLocomoBench.cs`), a
model-free two-arm mode that decomposes a returned context into headline versus content and counts
duplication within it. Full sample, 1,540 questions, 1,269.7s. Findings and tables:
`docs/memory-measurements.md` §5 finding 9. **Three of the four questions needed no run at all** — they fall out of the
published QA table divided through by its own `items/q`, validated by a corpus reconstruction that
reproduces the `full` row (601.4 items/q, 101209 chars/q) to the character.

**The Part's own premise was half a comparison.** The ≈1.9× that opened it compares 40 items to 20. At
matched count the walk spends **3.6% LESS** than `vector-40`, a row the same table already carried. **The
cost is in SLOTS, not characters** — 40 slots to reach what cosine does in 20, at a cheaper price per slot.

**And the Part named a dump that could not answer it**: it records what the READER answered, for judge
calibration — no context, no pieces, no chars. Censused rather than inferred from the flag's name, and the
~5-hour regeneration cost quoted for it was the QA run's, never this diagnostic's.

**The upgraded share is STRUCTURAL rather than empirical** — `SeedsPerStep × (shots − 1) / MaxItems`, since
the seed budget bounds the raise rather than the corpus. That is why the pre-registered 88–95% was falsified
at 80%: it was reached by inverting mean lengths, which assumes both sub-populations sit at the corpus mean
and neither does. **A structural quantity was never the kind of thing an interval over corpus statistics
could find.** The mode also measured the WRONG ARM on its first run, defaulting to a different `--seeds`
than the table it explains and reporting a plausible number with nothing erroring; `pitfalls.md` has the rule.

**It turned up something bigger than itself** — `evidence-hit@k` matches an id that survives headline
truncation in 5,882 of 5,882 turns, so the metric scores a half-turn and a whole turn identically while the
graph arms return the first and the cosine arms the second. That became Part 136.

- Diagnose what the 40 items behind `lyntai-fused-3shot` actually contain.
- Measure the two things the derivation could not.

## Part 133 — the gate for the withdrawn position rule is narrower than the rule

✅ done 2026-09-02 — Broadened the `retiredTerms` entry that fences D103's withdrawn "position IS the rank":
connectors `is`/`as`/`a`/`the` are now case-covered individually (they were spelt lowercase-only with no `i`
flag while `Position` and `Rank` WERE case-covered, so capitalising one connector defeated the rule) and the
article is OPTIONAL. The article requirement had existed solely to dodge one legitimate line; that line, and
two more this newly reaches, carry a visible `drift-ok` instead. Four regression tests in
`devtools/scripts/__tests__/check-docs.test.mjs`, driven against the REAL registry entry rather than a
fixture rule, with one asserting the entry still exists so the others cannot pass vacuously.
**Mutation-checked**: reverting to the narrow pattern fails exactly the two "bites" tests and nothing else.

**The Part's other half was MEASURED AND REFUSED, which is the finding.** It asked for a
`ranks`/`ranked BY position` branch to catch paraphrases. Compiled and run over the tracked tree — by the
gitignored `devtools/_part133-probe.mjs` <!-- link-ok: gitignored scratch, named as provenance; re-creatable from this paragraph -->, which imports `check-docs`' own scope predicates and two-line
window rather than restating them — that branch
produces **15 hits**, most of them `ReciprocalRankFusionPolicy` and its contract test describing what the
policy legitimately DOES — reciprocal rank fusion ranks by position within each source's own list, which is
the algorithm rather than the withdrawn rule. The two are not separable by pattern, so its false positives
are legitimate authorial choices: the shape `.claude/knowledge/pitfalls.md` records as untightenable, fixable
only by an exclusion list nobody can see rot. The paraphrase stays UNCOVERED, named in the registry comment
and pinned by a test, so the gap is a decision a reader can find rather than an oversight.

**What the Part got wrong, for the next reader.** It said "annotate the ONE legitimate quote"; broadening
reaches **three** — `CompositeRankingPolicy.cs`'s warning plus two lines of the Part's own prose, which quote
the withdrawn rule as their subject. It also asked to "prove it bites on a PARAPHRASE", which the refusal
above makes unsatisfiable; the capitalised-connector and article-less proofs stand.

- Broaden the pattern, and annotate the one legitimate quote instead of dodging it.

## Part 136 — is TRUNCATION the retrieval-win/QA-loss gap? The rehydration arm settles it

✅ done 2026-09-02 — **Yes, almost entirely: +11.7 of a 12.0-point gap.** Built `lyntai-fused-full`
(`MemoryLocomoBench.cs`), which reuses `lyntai-fused`'s OWN returned set and swaps each item's headline for
the whole turn behind it — identical retrieval, ranking and 20 slots, so the arms differ in truncation and
nothing else. It builds no engine and issues no second recall. CONTROL: 4,000 of 4,000 items rehydrated, no
misses. `memory-locomo --n 200 --no-judge`, seed 12345, 2,712.4s. Tables: `docs/memory-measurements.md` §5.

**token-F1 goes 29.3% → 41.0%, landing on plain cosine's 41.3%** at the same 20 slots and within 1.2% of the
same context. **The engine's ranking is not worse than cosine — the entire measured QA deficit was headline
truncation**, and the retrieval ladder was right about the ordering all along. The reader's refusals
corroborate it: 29 truncated against 13 rehydrated, on the SAME 20 turns.

**A design fact falls out, and it is the durable half.** One shot with full content beats three shots with
mixed content for LESS context, so expansion is an expensive way to obtain content already in hand. That
does not touch **D100**, whose claim is about DISCOVERING material a first load did not hold.

**What the Part got wrong, for the next reader.** A pre-registered 38–45% was REVISED DOWN to 32–40% before
the run, on a fixed-slot contrast that prices the low-value half — the pre-registration had already named
that reason. The outcome was 41.0%, so the original was right and the revision wrong by an order of
magnitude. **The lesson is about extrapolating a natural experiment past the population it measured**, not
about the arithmetic, which was correct.

**CONFIRMED at full sample (Part 138)** — 42.0% against `vector`'s 42.4%, a −0.4 where this read −0.3. It
was filed as a Part rather than believed, because the same session's 40-slot claim flipped sign at full
sample. What did NOT survive is the category detail: multi-hop's near-tie reads −4.0.

**What it measured was a HARNESS arm, not a shipped path** — and the decision it left open was taken the
same day as **D104**, so a caller now asks for whole entries with `MemoryQuery.Detail`. Still open: one
reader tier, one embedder, and category splits that do not all point one way.

- Build the REHYDRATION arm and run it.

## Part 137 — does the WALK gain from its extra 20 slots the way deeper cosine does?

✅ done 2026-09-02 — **Yes: LEVEL with plain cosine at 40 slots.** `lyntai-fused-3shot-full` — the three-shot
walk asking for `MemoryDetail.Full` — scores **44.0%** token-F1 against `vector-40`'s **44.4%** at 39.7 slots
and 6,941 chars against 6,780, on all 1,540 questions. Tables: `docs/memory-measurements.md` §5. The engine was measured
12 points behind cosine before headline truncation was found; it is now within half a point.

**An n = 200 pass read this as +0.9 and AHEAD, and the full sample RETRACTED it** — the sign flipped, and
the retraction is in `docs/memory-measurements.md` §5 rather than only here because the "first time the engine is ahead"
claim had already been written into the record. The noise floor is why: two arms sending byte-identical
prompts scored 40.7/41.1 at n = 200 and 42.2/42.2 at full sample, so ±1 point was never resolvable at 200.
**Pre-registration protects nothing if the run that judges it is underpowered** — the pre-registration here
was right and its n = 200 adjudication wrong.

**A flaw in the confirming run's own design** — its arm set dropped `vector`, leaving Part 136's 20-slot
parity without a full-sample control — was filed and CLOSED the same day as **Part 138**, which also gave
this run the cross-run reproducibility check it could not give itself.

**Two reusable traps went to `.claude/knowledge/pitfalls.md`**, both from the first, VOID run of this arm: a
prediction landing where you expected is when you are least inclined to ask what produced it (the accuracy
column could not show the defect and a `chars/q` column did), and a SELF-HEALING mechanism absorbs the bug
you are asserting against, so that fix's test passed with the fix reverted.

- Run `lyntai-fused-3shot-full` and read it against `vector-40`.

## Part 132 — the two seam-name diagnostics key on a hardcoded string, and a BYO channel can trip them

✅ done 2026-09-02 — `IMemorySeedSource.Kind` (`MemorySeedKind`: `Lexical` / `Semantic` / `Subject` /
`Custom`), and `GraphMemoryEngine.EmbedsWithoutSeeding` / `.RecordsSubjectsWithoutSeeding` now ask a
channel's ROLE instead of comparing `Name` by ordinal string. A BYO vector channel called anything at all
answers the question; renaming a shipped source can no longer mute the finding.

**Additive and DEFAULTED, so nothing outside breaks.** `Kind` has an interface default of `Custom`, so a
source written before the property existed compiles unchanged — the API diff is purely new members, with no
signature changed and therefore no binary break (unlike **D104**'s two).

**A `Custom` channel makes the diagnostics ABSTAIN rather than accuse**, which is the design decision inside
this fix. An undeclared source may BE the channel a diagnostic would report missing and the engine cannot
tell, so silence is the safe direction — `MemoryWiring`'s own class doc says a finding that is usually wrong
is worse than no check, and the false-positive case was the one that THREW under `StrictWiring()`.

**Three tests, one of which is the control that matters:** a BYO semantic channel under its own name is not
reported; an undeclared channel silences rather than trips; **and an embedder with no semantic channel at all
is STILL reported** — without that last one the first two pass on a diagnostic that was simply switched off.
Mutation-checked: reverting to name-matching fails exactly the two "must not accuse" tests and leaves the
positive control passing.

The consumer-facing finding text moved with it — it named `IMemorySeedSource named 'semantic'` and now names
the kind, and tells a consumer with their own channel to declare it.

- Give a seed source a way to say WHAT it is, not just its `Name`.

## Part 138 — the 20-slot parity claim had no full-sample control

✅ done 2026-09-02 — **The claim SURVIVED**, unlike the 40-slot claim measured beside it:
**`lyntai-fused-api` 42.0% token-F1 against `vector`'s 42.4%** on all 1,540 questions, a −0.4 where Part 136
read −0.3 at n = 200. Same sign, same magnitude. `docs/memory-measurements.md` §5 has the table and the reading.

**Why it was worth confirming something that did not change.** The claim was measured in the same session as
a 40-slot claim that flipped sign at full sample, and the confirming run had dropped `vector` (20 items) —
so parity rested on exactly the sample size just shown unable to support a difference of that size. The
run's pre-registration declined to predict the sign, because confirming and retracting are the same job.

**A flaw in this run's own design, recorded rather than argued away:** the item asked for a noise floor
measured IN the run and this used a cross-run one, which is stricter on one axis and still not the control
that was specified. That is the third consecutive Part here whose limitation was in the RUN DESIGN rather
than the code. What did not survive is the category detail — multi-hop's n = 200 tie reads −4.0 at full
sample.

- Run the 20-slot pair at full sample.

## Part 181 — the traps record is findable by SHAPE, not only by heading

✅ done 2026-09-10. **D112**; the gate is `node devtools/dev.mjs check-pitfalls [--write]`, and the
vocabularies are `pitfallFacets` in `devtools/project.config.mjs`.

A cold-start probe's nine relevant traps spanned five of nine headings, two of which nobody would have
opened. Retitling was REFUSED — any single hierarchy files a trap in one place and these belong in two —
so every trap now carries `<!-- trap: sub=… shape=… -->` and the index at the head of the file is generated
from them. Closed vocabularies, where an unknown value AND a value no trap uses both fail.

**The subtle half is now shared** (`devtools/scripts/_markers.mjs`, with `check-backlog`): the attribute
RESIDUE check, the line-number fixed point, escape carrying, and anchor uniqueness. `check-backlog`'s tests
staying green is what makes that refactor a claim rather than a hope.

**Four defects, and only two were caught by its own tests** — the generated index's rows start with `- `,
so the parser read them back as unfiled traps; and a `- ` inside a fenced block would have been demanded a
marker, a gate whose only remedy is corrupting what it guards. **The other two came from an adversarial
review after every gate was green, and both made the gate WRITE a truncated read**: an unclosed fence took
158 traps to 131 with `--write` publishing it at exit 0, and the parser located the generated block by its
own scan while the splicer used `blockRange`, so a duplicate anchor moved the block and a write deleted
prose. The general trap is in `.claude/knowledge/pitfalls.md`; the fix deleted the second derivation.

- Give `.claude/knowledge/pitfalls.md` a generated facet index.

## Part 180 — the backlog's roster is GENERATED from a state authored on each item

✅ done 2026-09-10. **D111**; the gate is `node devtools/dev.mjs check-backlog [--write]`, and the rule it
enforces is `.claude/rules/task-lifecycle.md`.

`TASKS.md`'s banner had advertised finished work four times and `.claude/knowledge/pitfalls.md` had refuted
all three obvious gates — each INFERS a state from a `- [ ]`, which cannot say *watch* or *decision-only*.
So the state moved onto the item as `<!-- item: state=… kind=… needs="…" -->` and the table at the head of
the file is derived from those markers. An unmarked item, an unknown state, a blocker with no KIND and a
hand-edited table all FAIL; the startable count is registered in `COUNTED_CLAIMS`.

**Reclassifying was deliberately NOT part of it.** Every marker records what the file already asserted — 12
startable, 7 blocked, 1 watch, 1 decision-only — the last being the one item whose own prose said it was
not startable. The harm `task-lifecycle.md` measures runs the other way: an item left labelled blocked after
its blocker cleared.

**Two defects the build found and review would not have**, both recorded in D111: a generated row
reproduced a `link-ok`-annotated path without the annotation, so `check-links` fired on the copy; and every
row publishes the line number of a checkbox that writing the row moves. **A third came from an adversarial
review after every gate was green** and is in `.claude/knowledge/pitfalls.md`: the marker parser validated
what it matched and was blind to what it skipped, so an unquoted multi-word `needs=` was truncated to its
first word and `--write` published it while reporting every marker sound.

- Generate the open-item manifest at the head of `TASKS.md`, and gate the startable count.

## Part 179 — the rule template left the always-on tier

✅ done 2026-09-10. Moved to `.claude/templates/rule-template.md`.

It auto-loaded into every session (~410 tokens) while `RULES_INDEX.md` called it *"deliberately absent —
the template for writing a new rule, not a rule to follow"* and its own frontmatter agreed. The claim was
true of the index TABLES and false of the directory, which is the only place it cost anything. Its steps
2–3 now say to copy it out and spell the index's path, since it no longer sits beside one.

- Move `.claude/rules/TEMPLATE.md` out of the always-on tier. <!-- link-ok: the original wording, preserved; the file is at .claude/templates/rule-template.md -->

## Part 176 — three rerankers, one score: a 468 MB model matches a 636 MB one, and recency buys nothing

✅ done 2026-09-10, at the owner's direction ("try to improve with a smaller judge < 500mb"). Table:
`docs/memory-measurements.md` §5. Four traps went to `.claude/knowledge/pitfalls.md`.

**`LAMAR-600m` is a near-perfect control for MODEL AGE** — same `XLMRobertaForSequenceClassification`, same
567,755,777 parameters as `bge-reranker-v2-m3`, released 28 months later. **At matched quantisation it is
IDENTICAL**: 91.0% against 91.0%, cell for cell. The one arm that differs is the SMALLER file by a single
question of 200, inside the near-tie band.

**The usable result is the size**: 468,393,760 bytes captures 6.0 of the 7.0 points a perfect judge offers,
at 74% of the incumbent's bytes. Both anchors reproduced exactly across all three runs.

**It is silent on the owner's actual hypothesis**, and says so: it tests recency in the RERANKER role, while
the model measured as costing 10.5 points is an LLM JUDGE facing a different task shape.

- Try to improve the memory result with a smaller judge (< 500 MB).

## Part 175 — the endorsement CAP is not the lever, and the comparison that suggested it was confounded

✅ done 2026-09-10. **D110**; table in `docs/memory-measurements.md` §5.

**The repo's own source named the confound and nobody had read it**: the cross-encoder endorses a FIXED
top-k, so the failure that cost the 4B judge its points is unreachable for it by construction. So
"reranker beats judge" differed in the count rule as well as the model.

**The control was built and refutes the count-rule explanation.** Capped at the page size the judge scores
71.0% against its uncapped 71.0%, identical in every cell, while the cap BOUND on 138/200 calls and dropped
16.1 endorsements per call. The `+top80` null control reported itself INERT.

**The audit bounds every future promotion rule on this judge**: 14 of 200 calls are rescuable, and the judge
put the evidence in its own top five on none of them.

- Give the LLM judge the same fixed-count rule the reranker gets, and see what the model is worth.

## Part 174 — the fail-open CHAIN: the remaining 16 sites answered, and four contracts corrected

✅ done 2026-09-09, closing the item Part 173 opened the same day. Detail: `docs/FIXES.md`; the two reusable
traps are in `.claude/knowledge/pitfalls.md`.

**The filing's premise was wrong.** It said the 16 needed individual answers because "cancellation semantics
differ"; they do not. All 16 sit above the same promise and all wrap a **BYO interface** a consumer may
implement over HTTP. The driver question that framing invited is irrelevant — `Lyntai.Core` references
neither Npgsql nor Microsoft.Data.Sqlite.

**The handlers NEST, which is why a subset fix was worthless**: one embedder timeout crosses four of them
before reaching the caller, and a bare rethrow at any link breaks every link above it.

**Fixed 15, DELETED 1** — `CollectSignals` guards a synchronous policy with no token in scope — and
corrected **four seam contracts** that stated the false premise in shipped XML docs (`IMemoryEngine`:
"because cancellation belongs to the caller"). Each now states the TEST, not the type.

**Mutation-tested twice**, which caught a vacuous test of its own: 12 of 17 facts fail against the unfixed
tree and only the 5 caller-cancel controls pass.

- Answer the 16 remaining bare cancellation sites, or decide they need no answer.

## Part 173 — the annotation seam had the defect too, and so did two more places

✅ done 2026-09-09. Detail: `docs/FIXES.md`; the trap is in `.claude/knowledge/pitfalls.md`.

**Yes, and in two more places than filed** — `LlmMemoryAnnotationPolicy`, `GraphMemoryEngine.AnnotateAsync`,
and `LlmMemoryVerificationPolicy`, which the original fix left because the engine's outer catch masks it on
the shipped path. The write path is the worse half: annotation runs before the upsert, so a slow annotator
lost the FACT. The promise moved onto both seam contracts.

**The reusable finding is that the first fix's own control could not fail.** Both caller-cancel twins passed
under the wrong repair; both now assert on a MARKED exception.

**A count wrong in three documents at once** ("20 other sites", derived by subtracting one fixed site from a
grep total) was corrected and GATED — `check-counts` grew a counter.

- Does the ANNOTATION seam fail closed on its own timeout too?

## Part 172 — the RIF trigger measured: INVERTED, not merely uninformative

✅ done 2026-09-09. The one measurement **D109** named as able to reopen the direction. It closed it
instead. All 70 knowledge-update questions, haystack, shipped judge over `gemma3:4b`, 40 candidates per
call, zero judge failures. Table in `docs/memory-measurements.md` §5.

**The judge endorses the SUPERSEDED fact 3.4× more often than the current one** — 36.2% against 10.8%,
against a 9.0% base rate. So the unendorsed half is enriched for the CURRENT fact. Of the 65 calls showing
both, a penalty would demote the superseded fact alone 5 times and the current fact alone **23**.

**D109 predicted "at base rate" as the killing result and the truth is worse**, which is the rarer and more
useful outcome: query relevance is mildly ANTI-correlated with recency here, the same effect behind the
cross-encoder taking `stale@k` 44.3% → 95.7%.

**REPRODUCED on llama.cpp the same day** with the paired cells identical (5 against 23) across a different
server and embedder, once the model's own GGUF was pulled — the Ollama blob will not load upstream.

**It also found a shipped defect** — a fail-open seam failing CLOSED on its own timeout (`docs/FIXES.md`),
which cost 40 minutes of ingestion before it was read.

- Run the trigger-precision measurement D109 named.

## Part 171 — RIF analysed and REFUSED, and three of its premises were wrong

✅ done 2026-09-08, closing the last of the 2026-09-07 handover's three threads. Nothing built. **D109**;
the corrected reading is `docs/memory-measurements.md` §5.

**It addresses the wrong half of the gap it was filed against**: the name claims a semantic relation
(supersession) and RIF supplies a weakening ACT over competitors. **D106** already put the semantic half at
ENCODING and named valid-time on the write as what fills it.

**"The contract blocks it" was never true.** `Reinforce`'s monotonicity is scoped to a successful recall,
and `ModulatedRetrievability` already lowers retrievability while persisting nothing. The real constraint is
`IMemoryRetentionPolicy`'s `[1, declared]` clamp, which exists because a narrowing factor would make
`PruneAsync` delete — D41's refusal.

**Three premise errors, each refuted by the tree**: the unendorsed signal is not persisted on the shipped
`Partition` (the judge endorses more than the limit) and does not exist by default; the stated null control
contributes exactly zero, because a write advances age as a common addend and RRF reads rank POSITIONS; and
the proxy is measurably blind to supersession (`stale@k` 44.3% → 95.7%).

**One measurement would reopen it** — trigger precision from the review log, which is already persisted.

- Thread 3 of the 2026-09-07 handover: RIF as the shape of the "contradicted" gap.

## Part 170 — a verifier is shown the CONTENT, and the reranker gets its 13 points back for free

✅ done 2026-09-08, taking the decision Part 168 filed. `MemoryVerificationCandidate.Content` (**D108**),
additive, engine-supplied, `null` when nobody built one. `docs/memory-measurements.md` §5.

**Validated rather than argued**: with the field read, `+sem+rel-only+rerank` goes **78.0% → 91.0%** at the
SHIPPED `HeadlineChars = 120` and lands exactly on the `+hl512` arm that bought the same text with **+24%
of content bytes**. Zero storage, zero extra query — `SeedAsync` already selected the column, so the seam
was withholding data it had paid for.

**Why not the other two options.** Raising `HeadlineChars` costs the storage AND changes what every recall
RETURNS to callers, so an internal verifier concern would leak into user-visible output. An option
selecting the text is redundant once a policy holds both and can choose.

**Nothing changes for an existing consumer**: the shipped `LlmMemoryVerificationPolicy` still reads the
headline, because a judge pays by the token and only the policy knows whether it is paying.

- Decide what TEXT a verifier may read.

## Part 169 — the cross-encoder's knowledge-update visit: not the trade LoCoMo winners usually make

✅ done 2026-09-08. The check `docs/memory-measurements.md` §5's standing rule demands of any arm that wins LoCoMo, run
because a reranker reorders by RELEVANCE and a superseded fact reads as relevant as its replacement. Table
is `docs/memory-measurements.md` §5. All 70 knowledge-update questions, haystack, 34,242 turns per arm.

**Predicted badly and it came out mixed.** `prefers current` falls 90.3% → 86.8% while the absolute count
RISES **56 → 59 of 70**, because the metric is scored only over decidable questions and the reranker makes
six more decidable. `current@k` +8.5. **`stale@k` 44.3% → 95.7%**: it returns both facts, which is what a
relevance scorer must do when they are near-identical text.

**So it is not the `RetrievabilityWeight = 0` shape** — it does not buy finding with burying. Decay still
orders the current fact first inside the promoted set, which is why preference holds where plain cosine at
the same breadth collapses to 40.0%.

**No paired test of reranked against shipped exists** — the bench pairs everything against `vector` — so
three questions with overlapping intervals is not a result, and no default moved.

**Two instrument defects fixed to get here**, both silent: an over-long embedding input crashes
`llama-server` where Ollama truncated quietly, and a character budget cannot bound a token limit. The
embedder now shrinks and retries on the server's own complaint and REPORTS the count.

- Take the cross-encoder to the workload this design makes its claim on.

## Part 168 — the cross-encoder is worth +5.0, and the seam was starving it

✅ done 2026-09-08. Closes the ranking lever the 2026-09-07 handover filed as blocked on "a model download
and an ONNX adapter package". Neither was needed: `llama-server --reranking` serves `bge-reranker-v2-m3`
over HTTP, and the arm reaches the engine through the verification seam that already ships. Tables are
`docs/memory-measurements.md` §5.

**The result, on LoCoMo n = 200**: at the shipped `HeadlineChars = 120` a cross-encoder SPENDS 7.5 points
(85.5% → 78.0%), refuting a pre-registered 86–90%. With headlines long enough to hold the turn it reads
**91.0% against a matched base of 86.0%** — **+5.0**, and 1.5 short of a perfect judge's 92.5%.

**The finding is the seam, not the model.** A verifier sees `Headline` and never `Content`, and 55.8% of
LoCoMo turns exceed 120 characters, so the reranker scored a truncation. Its audit was clean throughout
(48,002 pairs, 31,340 distinct scores), which is what makes "the model cannot do this" the wrong reading —
`pitfalls.md` carries that as the reusable half.

**Fusion generalises D105 and disappoints the same way**: `+rerank+fuse` scores exactly the base in every
category, so competing on rank removes the partition's whole loss and adds nothing.

**No default moved**, and none should on one workload — an arm winning LoCoMo owes the knowledge-update
table a visit first. What is open is a library decision, filed in `TASKS.md`.

- Measure the cross-encoder reranker filed as the supported fix for the ranking gap.

## Part 167 — what serialises a pure-read recall: SQLite's memory STATISTICS, not any lock

✅ done 2026-09-08. Closes the open question `docs/memory.md` §7 carried since 2026-09-07. Tables and the
full refutation chain are there; the decision is **D107**.

**The answer**: SQLite collects memory-allocation statistics by default and maintaining them takes a
process-global mutex on every allocation and free, so concurrent readers serialise on a counter rather than
on the database. Eight concurrent read-only recalls go 340/s → **4,665/s** and sixteen 216/s → **6,275/s**,
and the peak at TWO WORKERS becomes monotonic scaling. One thread is unchanged.

**Shipped**: `SqliteRuntime.DisableMemoryStatistics()`, opt-in and never called by Lyntai (D107). The bench
gained the two controls that found it — a CPU-over-wall `cores` column and `--queries`/`--warmup` — plus a
wrap fix its own `hit` control caught, where a widened cell addressed rows that did not exist.

**What the chain cost, and the reusable half is in `pitfalls.md`**: six hypotheses refuted first (the
connection open, GC, exceptions, the WAL, journal mode, the measurement window), then the engine and all
shared state. What located it was scope, not SQLite knowledge — `cores` showed 7.7 busy cores, killing every
lock hypothesis at once, and an isolation ladder ending in separate PROCESSES separated global from shared.

- Explain why `read-only` recalls peak at TWO workers on 22 cores.

## Part 166 — the reconciler fix: built, run, INCONCLUSIVE, and the reason is the finding

✅ done 2026-09-07. `extract+reconcile-fixed` is in the tree and this is its record, so nobody re-derives
why it exists. `docs/memory-measurements.md` §5 carries the diagnosis it tests.

**The hypothesis**: the shipped reconciler gates on top-1 similarity ≥ 0.80, but `memory-density` measured
that a CORRECTION resembles ~1 stored entry and a RECURRENCE ~6 — so a pairwise gate fires on both, and
every wrong deletion removes a CONFIRMATION of a still-true fact. The arm changes both axes: gate on
neighbourhood DENSITY, and REINFORCE the replacement rather than deleting what it supersedes (the
retrievability contract forbids weakening, so raising the winner is the only non-destructive direction).

**It could not be answered.** Against the good-standard session extractor the mechanism barely fires: **4
replacements** in the run and **10 dense pairs of 244 asked** (4%), against a pre-registered "substantially
> 0". `prefers current` and `stale@k` are IDENTICAL across control and fix; `current@k` moved 2 questions on
10 decidable, at p = 1.000.

**The reason is the result worth keeping**: good extraction (0.55× compression) leaves almost no
near-duplicate pairs to supersede — 4 replacements where the unbounded 4B extractor produced 122. **Write-time
reconciliation has little to do when extraction is good**, which weakens it as a lever rather than supporting
the fix. A powered re-run needs a corpus where supersession is dense, and none exists here.

- Test whether the reconciler's gate is what made it delete the wrong entries.

## Part 165 — the performance pass: the write-back share did NOT fall, and concurrency is measured

✅ done 2026-09-07, at the owner's direction to focus on performance. `docs/memory.md` §7.

**The write-back share is unchanged by D99 and D101.** §7 said it was *"expected to have fallen"* after ten
round-trips became one and three write-back calls became one. Re-run at the baseline's own 5 repeats it
reads **76% at 1k and 49% at 10k** against the recorded 75% and 50%. **The COUNT fell and the latency share
did not**, which is consistent with D101 — its claim is a count — and says the write-back's cost is not
dominated by store-call count.

**A single-repeat run said otherwise and was noise** (71% / 45%), which is the `pitfalls.md` trap about a p50
moving less than its own spread, met by the person who had just quoted the warning. The 100k cell is sharper:
35% at one repeat, **7%** at five, with the arms' spreads overlapping outright.

**CONCURRENCY is no longer a blank.** A default recall is **writer-bound**: throughput pinned near 160/s at
every worker count while p99 climbs **23× past a second**, at **zero errors** — the wait is absorbed by a 5s
`busy_timeout` under a 30s command timeout and never reaches a log. `ReinforceOn = None` is a concurrency
knob, not only a latency one.

**Pure reads do not scale either**, peaking at two workers on 22 cores. One explanation — `PRAGMA
journal_mode=WAL` on every connection open taking a lock — was implemented, measured, **refuted** (every cell
inside its spread) and reverted. What serialises a read-only open is still open.

- Re-measure the write-back share after D99/D101, and measure concurrency.

## Part 164 — what `Fuse` costs a GOOD judge, and the shipped default is a bet on judge quality

✅ done 2026-09-07, from "ranking is the lever — what can we do about it". `docs/memory-measurements.md` §5, **D105**
amended. That decision kept `Partition` as the default having measured its cost only against a WEAK judge;
what fusion costs at PERFECT judgement was never run, and it is the whole justification.

**The partition is right for a good judge, and only just: +2.0** (92.5% → 90.5%). So the default is not
merely inherited — but it is a **bet on judge quality**, paying +2.0 when right and costing **−10.5** with a
4B model (−12.0 on a second embedder). About 5:1 against, in a library whose own §6 spends three criteria on
choosing a small local model.

**No default moves**: the weak-judge side replicates on two embedders, the oracle side is one run on one
workload, and D105's objection stands — flipping it is a silent reordering no consumer detects at compile
time. What would justify it is the same pair on LongMemEval, where a verdict's effect on supersession is
unmeasured.

**The ranking lever itself is otherwise exhausted cheaply**, and the answer was already in the repo: a
cross-encoder reranker (`docs/memory-measurements.md` §5, 2026-08-15), blocked on a model download and an ONNX adapter
package rather than on a design question.

- Answer what can be done about ranking, given it is the lever.

## Part 163 — the ceiling rises with the pool, and the gap to it widens faster

✅ done 2026-09-07, from the owner's question "can we make the ceiling higher". `docs/memory-measurements.md` §5.
At shipped defaults the question cannot be asked: `VerificationDepth` (`limit × 4` = 80) and the gathered
pool (`limit × CandidateMultiplier` = 80) are the SAME 80, so the oracle already sees every candidate.

**Yes, it is raisable — 92.5% → 94.0% → 96.0% as the pool doubles, no knee.** So the residual misses are
material that was never GATHERED, not material the seed queries cannot reach.

**And it is not a fix, because ceiling and floor move OPPOSITE ways**: ×16 raises the ceiling 3.5 and costs
the real arm 2.5, widening the reachable-vs-retrieved gap from **9.5 to 15.5**. The lever is RANKING, and
9.5 points of headroom already sit inside the pool the engine gathers today — of which a real 4B judge takes
at most +1.0. **D59 quantified at every pool size rather than asserted at one.**

**A degenerate result was caught rather than published**: `+oracle+pool32` gathers 640 candidates from
369–689-turn conversations and scored 100.0% in every category — the fixture, not retrieval. This is the
SAME defect the LongMemEval bench already had a counter for, recurring here because the counter lived in the
other bench. `WarnIfPoolSwallowsStore` now guards it and reports zero for the rungs above.

- Answer whether the oracle ceiling can be raised.

## Part 162 — the pool knob is nearly FREE on the best arm, and the judge guidance was stale

✅ done 2026-09-07, prompted by the owner asking why the tables read 54.5% when "we hit 93% before".
`docs/memory-measurements.md` §5, §6, §9.

**The 92.5% is `+sem+rel-only+oracle` — a PERFECT judge, a reachability ceiling, not a score.** Answering it
exposed that Part 161 priced `CandidateMultiplier` on the SHIPPED arm (54.5%) rather than the one a search
deployment runs (83.0%).

**Run on the best arm, the knob is nearly free**: −2.5 at ×16 and −1.5 at ×32, against −10.0 on the shipped
arm. So *"a wider pool only adds competitors"* is a property of the FUSED ranking, not of the pool.
`+sem+rel-only+pool16` lands on **80.5%**, `vector`'s score to the decimal — a relevance-only ranking over a
widening pool converges on plain cosine.

**And the consumer-facing guidance was two weeks behind the measurements.** §6 said a judge is worth ~28
points and is *"the only shipped mechanism that repairs"* ranking — true of the synthetic corpus, while the
field runs put a small local judge at **−10.5** on LoCoMo at shipped defaults. §9's recipe handed a consumer
exactly that configuration. Both now carry the field table and the rule: halve `VerificationDepth` or set
`VerdictCombination = Fuse`. **No gate could see this** — no retired vocabulary, no registered count, nothing
dangling.

- Answer why the published tables read 54.5% against a remembered 93%.

## Part 161 — the SEARCH rung closes the pool ladder, and the shipped default is vindicated

✅ done 2026-09-07 — the third and last rung, on the workload the engine loses. `--pool` became shared
`FieldArms` entries (`+pool8/16/32`) rather than a second bench flag, so an arm name means one configuration
on both benches. `docs/memory-measurements.md` §5.

**LoCoMo evidence-hit falls 54.5 → 50.0 → 44.5 → 43.5** across multipliers 4/8/16/32. With
knowledge-update's +27.2 and temporal's −28.0, the three-workload sum at 4 → 16 is **−10.8**: the knob buys
suppression and costs both coverage workloads, so **the shipped `4` is vindicated rather than merely
unmoved.**

**It SHARPENS D59** (amended there). That entry established every miss as *reachable-but-outranked* by
replaying "wide open", which lifted `Limit` and so widened pool AND output together. This ladder holds
output fixed and gains nothing, so the evidence is already inside the shipped 80-candidate pool —
the tighter of the claim's two readings, and the one that makes its "a better formula is not the fix"
argument bite.

**Three exact controls**: `lyntai` reproduces its published 54.5%, `vector` its 80.5%, and `items/q` is 20.0
on every arm. Pre-registered as monotone-decreasing and smaller than temporal's −28; both held.

- Price `CandidateMultiplier` on SEARCH — the third rung, and the one that touches the retrieval gap.

## Part 160 — the coverage ladder INVERTS the pool curve, at almost exactly 1:1

✅ done 2026-09-07 — Part 159's successor, run the same day. `--pool 4,8,16,32` on `--temporal`, the class
that wants every flagged turn. `docs/memory-measurements.md` §5.

**All-evidence recall runs 47.7 → 33.3 → 19.7 → 18.2 as the multiplier rises**, exactly opposite to
knowledge-update's 31.4 → 42.9 → 58.6 → 57.1. **Δ 4 → 16 is +27.2 suppression for −28.0 coverage**, and
every intermediate rung is the same ~1:1 trade.

**So the shipped `4` is not an unexamined default — it is the COVERAGE END of a real axis**, and Part 159's
"27 points below the knee" is true of `clean` alone. Recorded because that framing was published first and
is one-sided; it is corrected in place rather than left to age.

**It is a better-behaved knob than `RetrievabilityWeight`** (~1:1 against that one's ~7:1), which makes it
the more honest dial to expose — but no default moves on either.

**Both controls held from a separate run**: `pool-4` reproduces `shot-1` to the decimal and `pool-32`
reproduces `fill` exactly, the same two identities as on the other class. The 18.2% was pre-registered from
the earlier `fill@1200` figure and landed on it exactly.

- Price `CandidateMultiplier` on a COVERAGE workload before anyone proposes moving it.

## Part 159 — it was the POOL, and the shipped `CandidateMultiplier` sits far below the knee

✅ done 2026-09-07 — Part 158's own load-bearing caveat, closed the next hour. `docs/memory-measurements.md` §5.
`fill` raised `Limit` and the engine gathers `Limit × CandidateMultiplier`, so it moved POOL and OUTPUT
together; `--pool M` varies the multiplier at a fixed output and separates them.

**The lever is pool depth, exactly**: `pool-32` reproduces `fill` on every quality column while returning
ten items from a `Limit: 10` recall. The two see the same 320 candidates and the shipped RRF policy never
reads `MemoryRankingContext.Limit`, so output size contributed nothing.

**`clean` runs 31.4 → 42.9 → 58.6 → 57.1** across multipliers 4/8/16/32: the shipped **4** is 27.2 points
below a knee at **16**, for 23% of `ms/q`.

**No default moves, and that is the finding rather than a hedge.** It is a SUPPRESSION dial — `stale@k`
62.9% → 12.9% while `current@k` falls 87.1% → 67.1% — so it buries both facts and the superseded one harder.
The same depth reads 18.2% on temporal all-evidence against `shot-1`'s 47.7%, which is the
`RetrievabilityWeight` shape again. A coverage ladder is the successor item.

**Control**: `pool-4` is the shipped configuration by a different route and reproduces `shot-1` to the
decimal, so the arm measures the multiplier and nothing about its own construction.

- Separate the POOL from the OUTPUT: `CandidateMultiplier` at a fixed `k`.

## Part 158 — the lever is RECALL DEPTH, and it corrects Part 157's closing claim

✅ done 2026-09-07 — the `k`-raised arm Part 157 filed as its own load-bearing caveat, plus a `--budget A,B`
ladder that shares one ingestion. `docs/memory-measurements.md` §5. Part 157 held every arm to the same characters and
concluded the walk beats cosine; it could not see that **`shot-1` never spent its allowance** (1,173 of
5,400, bound by `k = 10`).

**The same configuration is the best arm on one class and the worst on the other**, and the budget flips it:
depth with a WIDE output wins coverage (temporal 68.2%, +20.5 over the best walk arm), depth with a NARROW
output wins suppression (`clean` **57.1%** against the flagship 31.4%, +25.7), and each is catastrophic in
the other corner. `Limit` sets both the candidate POOL and the output SIZE, and the two metrics want them
split.

**57.1% is the best figure this repository has measured on the metric this design is for**, and it needs no
new surface — `Limit: 80, CharBudget: 1200`. Not a free lunch: a deeper pool buries both facts, the
superseded one harder (`stale@k` 62.9% → 11.4%, `current@k` 87.1% → 65.7%).

**Part 157's closing claim is retracted**: *"the best body is shot 1"* is false. Its conclusion survives on
different grounds — the winning arm does not walk, so a walk-level budget still earns nothing.

**The caveat is load-bearing and named rather than buried**: `fill` moves POOL and OUTPUT together, so
"depth is the lever" is a hypothesis. `CandidateMultiplier` isolates the pool and is the successor item.

- Let one shot FILL the budget: a `k`-raised arm under `--budget`.

## Part 157 — the walk wins at an EQUAL CHARACTER BUDGET, and expansion stops paying

✅ done 2026-09-06 — `memory-longmemeval --shots --budget N`, three haystack runs at full sample.
`docs/memory-measurements.md` §5. Every shot table until now let each arm spend whatever its slot count cost, so
all-evidence recall rewarded whoever returned MORE — the axis **D100**/**D102** say this design does not
optimise. The cap reproduces the engine's own `MemoryQuery.CharBudget` rule rather than inventing one.

**The claim survives its first equal-spend test on both classes** (+17.1, +28.8 and +10.6 points over
cosine), with the knowledge-update ratio narrowing 3.1× → **2.2×** — the part that was bought with a 9×
character advantage, now priced.

**Expansion never pays under a budget**, on either class at either value: shot 1 wins every table. The
published +4.5 for shot 2 on temporal reads **0.0** at 5,400 and **−28.1** at 1,200, because `Hold` upgrades
in place and the budget then drops the tail. *"Expand once"* becomes *"under a budget, do not expand"*.
**And the section's own "size-matched cosine wins" counterweight flips** — it matched ITEMS, and matching
CHARACTERS reverses the sign. Both readings are kept, because the disagreement is the finding.

**The instrument fix was worth 30 points on the smoke sample and is the reusable half**: the first cap
stopped at the first item that did not fit, where the engine SKIPS it and keeps filling
(`.claude/knowledge/pitfalls.md`, the replica bullet's second instance).

- Price the walk against cosine at equal context spend, which no published table had done.

## Part 156 — the write-time baseline, rebuilt to a standard worth losing to

✅ done 2026-09-04, at the owner's direction: *"we're not reproducing mem0, but we need close logic done to a
good standard — then what's left is our own invention."* The earlier extraction verdict rested on a 4B model
with an unbounded turn-by-turn prompt, so *"write-time consolidation does not substitute for decay"* was
partly a statement about the extractor. `docs/memory-measurements.md` §5.

**The baseline is better by its own numbers** — a strong model reading a whole SESSION and citing each
fact's turn, compressing to 0.56× where the old one inflated to 7.1×, mis-citing 1 fact in 921 — **and it
changed nothing about the verdict, which is the point.** Both halves ran.

**Decay alone beats the FULL write-time design without it by 21.8 points** (87.0% against 65.2%) on the same
extracted facts, and the two extract arms share an identical store, so the decay contrast has no seeding,
corpus or model confound. **Reconciliation COSTS 18.9 points on top of decay** and does so without losing
the answer — the found sets are identical and only the ORDER moves — which settles what the 4B run left
open: a capable model deleting 27 entries still hurts, so the harm is the mechanism as implemented rather
than the model tier.

**Two caveats grew.** Evidence survival fell to 90.1% because reconciliation deletes, bounding the extract
arms against `lyntai`; and the reconciler is OURS (top-1 candidate, 0.80 cosine gate), which is now the live
limit rather than the model.

- Build a field-standard write-time baseline with a strong model, so decay and the walk are measured against
  something worth losing to.

## Part 155 — the multi-session shot curve, and a finding that lasted one hour

✅ done 2026-09-04 — `docs/task-archive.md` Part 234's runnable third: `--multi --shots` on both variants,
with the class switch reusing temporal's all-evidence path because Part 234 measured the metric to be shared
rather than assuming it. `docs/memory-measurements.md` §5.

**The oracle overstated the second shot's gain by 4×** — +19.2 against the haystack's **+4.8** — the fifth
question on which that variant has proved biased unpredictably, and worse than the 2.7× Part 112 measured.
**Shot 3 is worth exactly nothing on the haystack**, so *expand once* holds, four classes in a row.

**A retraction, recorded because the wrong number was the exciting one.** The oracle's +6.4 for shot 3 was
read as refuting *expand once* — "a property of the two classes measured, not a rule" — and published for
about an hour before the haystack said otherwise. The pre-registered prediction had called both halves
right; the oracle is what moved me off it. **The lesson is the one already in `CLAUDE.md` — run it with
`--haystack` — and it now has a fifth instance and a retraction attached.**

**Plain cosine wins this class outright on BOTH axes**, which no earlier class showed: better recall AND
better recall per character. All-evidence recall is an archive metric and burying is what this engine does.

- Give LongMemEval's four remaining classes a shot curve (the multi-session third of it).

## Part 154 — the fusion result replicates on a second embedder, and CORRECTS its own shipped doc

✅ done 2026-09-04 — `+sem+rel-only,+judge,+judge+enginefuse,vector` re-run under `embeddinggemma:300m`,
because every figure behind **D105** was one embedder and this repository's standing trap is that a
recall-quality number is a property of the INSTRUMENT until shown otherwise. Prediction registered before
the run: levels move, `+judge` sits below the base, `+enginefuse` lands on it. `docs/memory-measurements.md` §5.

**The harm replicates and is slightly larger — the partition costs 12.0 points against 10.5** — which is
D105's load-bearing half and is not an artefact of one embedder. **The CURE does not fully replicate**:
fusion recovers 9.5 of the 12.0 and lands 2.5 short of the base, where on the first embedder it landed
exactly on it. About five questions at n = 200, above this instrument's ~1-point near-tie floor.

**So "removes a loss and adds nothing" was one embedder's phrasing of "removes MOST of the loss"**, and the
correction went to all four live copies — the shipped XML docs on `VerdictCombination` and
`MemoryVerdictCombination.Fuse`, D105, and the changelog entry. The archive keeps its original wording,
being a record of what that run measured. **The advice a consumer reads did not survive contact with a
second embedder, and that is the whole reason to run one.**

- Check whether the fusion result is a property of the embedder.

## Part 153 — the gist tier is REFUTED AS SCOPED, and closed rather than built

✅ done 2026-09-04 — `TASKS.md` Part 105, closed at the owner's direction after a research pass rather than
by building it. **A read-time tier cannot assert what its name promises**: three sweeps refuted every
combining form over member retrievability, and the field puts the abstraction at ENCODING — Zep/Graphiti
invalidate a superseded edge bi-temporally, Mem0 has a model decide ADD/UPDATE/DELETE/NOOP as the fact
arrives, both using information only the writer has. The read-time rules inverted because what distinguishes
the regimes was never recorded. Reasoning, the rejected alternatives and what would unblock it: **D106**.

**The name was borrowed and meant the opposite of the design** — fuzzy-trace theory encodes verbatim and
gist in PARALLEL and calls "gist is extracted from verbatim" a misconception, while its opponent-processes
principle warns that gist supports false memory where verbatim suppresses it. An abstraction outliving its
members is confabulation by construction, which is what **D41** already guards.

**The three untracked design records now have INDEX rows**, because their conclusions were live on one disk
and in no history — the column that file exists for.

- Build the gist tier.

## Part 152 — the SHIPPED fusion reproduces the bench-local proof, cell for cell

✅ done 2026-09-04 — the loop Part 151 left open. Its 83.0% came from a bench-local verifier emitting a
fused page as its verdict, which is not the engine's path: the engine reorders and then applies its own cut.
`+sem+rel-only+judge+enginefuse` drives the shipped `GraphMemoryOptions.VerdictCombination` and reads
**83.0%, identical to `+fuse` in all four categories**, with all three controls reproducing.
`docs/memory-measurements.md` §5.

**The two arms are provably INDEPENDENT, which is what makes the agreement evidence rather than a
tautology** — separate model call sequences, audits differing at 29.2 endorsements per call against 29.1 —
so identical cells are two implementations of one rule agreeing, not one path measured twice. Both declined
0 of 200, so neither was inert, and an arm landing on the partition's 72.5% was the pre-registered branch
meaning the option never reached that path.

**What it still does not measure is the REORDERING**, and that item stays open: evidence-hit@k reads the
returned set, so a fused page that contains the same 20 entries in a different order scores identically.

- Confirm the shipped option reproduces the fusion measurement.

## Part 151 — the verdict can COMPETE instead of partitioning, and the partition stays the default

✅ done 2026-09-04 — `GraphMemoryOptions.VerdictCombination` (`MemoryVerdictCombination.Partition` /
`.Fuse`), the one library change the judge measurements earned. Partition remains the default, so nothing
moves for anyone who does not set it. Reasoning and the rejected alternatives: `docs/DECISIONS.md` **D105**;
the measurement it rests on is `docs/memory-measurements.md` §5.

**The surface was the decision, not the code** — the item had been blocked on it. Additive won: changing the
default would be a silent reordering no consumer can detect at compile time (D18's major-bump shape), bought
on one model and one workload, which is the same reasoning that kept every other default in this subsystem
still this season.

**One contract fact carries the whole arithmetic: an unendorsed candidate is ranked LAST, never unranked.**
Scoring absence as zero makes the worst endorsement outscore the best non-endorsement at every rank, which
silently reproduces the partition — the error the bench made first. `MemoryVerdictFusionTests` pins it, and
the assertion was mutation-checked against that exact mutant rather than trusted for passing.

- Ship the verdict as a FUSION rather than a partition — the one library change today's runs earned.

## Part 150 — a budget in the JUDGE's prompt, and the API change it argues AGAINST

✅ done 2026-09-04 — **The judge does not obey a budget, and the number the library was going to supply is
the worthless one.** The shipped prompt says "Be selective" and names no count, so both budget arms were run
at the SHIPPED depth, injected into the system message at the `ILlmClient` seam so the shipped policy still
composes, parses and fails open. All three controls reproduced CELL FOR CELL, including the unbudgeted judge
at 72.5%/29.1 endorsed — the structural null control for the change itself. `docs/memory-measurements.md` §5 has the
table.

**It did not bind: asked for at most 20 of 80 the model endorsed 34.9, MORE than the 29.1 it endorsed
unbudgeted**; at most 5 gave 27.4. So input shaping is **two cases, not one rule** — the extractor obeyed the
same instruction at 8.3% over, because a generative task takes a count and a selective task over a visible
list does not. That correction went to `pitfalls.md`, amending the entry written the same day.

**The decision is negative and it is the useful part.** `budget20` — the caller's own limit, the number
`MemoryVerificationRequest` cannot carry — is worth **+0.5 points**, while `budget5` is worth **+4.0**. The
proposed API change would have shipped the useless arm. Budgeting is also the weakest lever measured: depth
40 reads 84.0% and fusion 83.0%, both removing the whole loss, where the best budget still lands 6.5 below
the unjudged base. **No default moved and the fusion item already filed stays the right one.**

**A pre-registered prediction was half wrong**, recorded rather than quietly restated: both arms were
predicted to land near the unbudgeted judge because 27–28 endorsements still exceed the 20-slot page. The
size claim held and `budget5` gained 4.0 anyway, so endorsement-set > page is necessary but not sufficient.

- Give the judge a budget in its prompt, and consider carrying the recall limit on
  `MemoryVerificationRequest`.

## Part 149 — the extractor's inflation was the PROMPT, and bounding it does not change the verdict

✅ done 2026-09-04 — **Part 148 filed its own load-bearing caveat and this closes it.** That run's 7.1
facts/turn was *"a property of this model and this prompt as much as of the design"*, so the extractor was
given a budget: `memory-longmemeval --extract --facts 2`, stated in the prompt and never truncated in code.
Inflation fell to **2.1 facts/turn** (11,271 → 3,308) with **evidence survival still 142/142**, and both
controls reproduced CELL FOR CELL including their McNemar counts, which is what licensed reading the two
runs against each other. Table, findings and limits: `docs/memory-measurements.md` §5.

**The verdict survives the strongest version of its own counter-arm.** Dilution is confirmed — `current@k`
recovered 75.7% → 87.1%, and on the fixed 70-question denominator the arm goes 49 → 59, so bounding recovers
10 of the 14 questions the unbounded extractor lost. But `stale@k` ROSE 40.0% → 57.1%: compression lets both
facts compete and resolves nothing between them, so extraction reshapes what is FOUND and still cannot BURY.
**`extract+forget0` remains indistinguishable from cosine (p = 0.327)** — the pre-registered prediction, and
the fourth arm in a row to land flat once forgetting is silent.

Two reusable rules went to `.claude/knowledge/pitfalls.md`: bound a model in the PROMPT and never truncate
its reply in code (a code truncation measures truncation), and COUNT how often it exceeds the bound, because
"the bound did not help" and "the model ignored it" are the same score. Here 8.3%.

- Give the extractor a budget and re-run `--extract`.

## Part 148 — write-time extraction against read-time decay: extraction is not a substitute

✅ done 2026-09-04 — **Extraction cannot stand in for decay, and without reconciliation it costs.** With
forgetting silent, extracted facts score 53.0% and are **statistically indistinguishable from plain cosine**
(McNemar p = 0.572) — the same verdict `+sem+forget0` earned on raw turns, so removing decay lands at
flat-retriever behaviour whatever the store holds. Alongside decay it *hurt*: 96.9% → 86.0%, `current@k`
90.0% → 75.7%. `docs/memory-measurements.md` §5 has the table; both controls reproduced their published oracle figures.

**The mechanism is dilution, not data loss, and the control is what settled it.** All 142 flagged turns kept
a fact (142/142), so nothing was deleted — but 1,589 turns became **11,271 facts**, a 7.1× inflation of
near-duplicate one-liners. Without that column the loss reads as a ranking failure and the wrong thing gets
fixed.

**It is measurable at all because the extractor carries each fact's source marker**, so a synthesized fact
keeps the provenance the model-free metric matches on. A third-party system's facts cannot be scored this
way, which is why this comparison is internal rather than a head-to-head.

**The load-bearing caveat, and it points at the next build:** reconciliation was NOT implemented — facts are
extracted, never merged or superseded. The failure mode measured is precisely what an ADD/UPDATE/DELETE pass
removes, so this isolates the halves rather than judging write-time consolidation, and says the value would
have to be in the reconciling half. `IMemoryGraphStore.DeleteAsync` makes it reachable.

**The RECONCILING half ran the same day and does not change the verdict.** A superseding fact now deletes
what it replaces, and it fired — **asked 1,427 times, replaced 122** — so the arm is not a duplicate of
`extract`. But `stale@k` moved the WRONG WAY (28.0% → 44.0%): removing 122 entries thinned the corpus and
let stale facts surface, so **it deleted the wrong 122**. And `extract+reconcile+forget0` reads p = 0.508
against cosine, the third arm in a row to land indistinguishable from a flat index once forgetting is
silent. **At n = 25 only `lyntai` clears significance**, so the ordering among the extract arms is not a
result — what the run supports is that neither half substitutes for decay.

- Try adding LLM extraction, and find out whether it replaces decay.

## Part 147 — the acceptance test, on one knob and two workloads

✅ done 2026-09-03 — **Decay off is a flat retriever; decay on is the entire supersession win.**
`+sem` and `+sem+forget0` differ in exactly one vote, which no earlier pair did — `+forget0` also drops the
semantic channel and `+sem+rel-only` also drops traversal. On the supersession class decay-off is
**statistically indistinguishable from plain cosine** (49.3% against 46.4%, McNemar p = 0.791 over 68 paired
questions) while decay-on reads 72.5% at p < 0.001; on LoCoMo decay-off reaches **83.0% against cosine's
80.5%**, so the base claims nothing extra. `docs/memory-measurements.md` §5 has both tables.

**`current@k` is IDENTICAL at 90.0% with the knob either way**, so decay changes what is buried and never
what is found — Part 140's mechanism, now on a one-knob pair instead of across differently-seeded arms. The
price is 6.5 points of LoCoMo, which a decay improvement is SUPPOSED to cost.

**A refinement the pair exposed:** here `stale@k` barely moves (90.0% vs 92.9%) while preference moves 23
points, so the win is ORDERING rather than exclusion — the semantic channel pulls the superseded fact back
onto the page and decay ranks it below. At the shipped default, which registers no semantic channel,
`stale@k` is 62.9% and the same headline comes from genuine suppression. Two mechanisms, one number.

**Not a statement about the default's level:** `+sem` reads 72.5% where the shipped engine reads 86.4%,
because the semantic channel costs supersession. The pair is internally valid, not a benchmark of the ship.

- Prove decay off reaches flat-retriever parity, and that decay is what adds the rest.

## Part 146 — D41's invariant measured at last: decay buries, and the weight at which it starts deleting

✅ done 2026-09-03 — **26 of 26 buried entries recover at the shipped default, mean rank 5.0.** A focused
query in the entry's own words returns every entry decay suppressed — 76.9% inside an ordinary ten-slot
page, 100% within a hundred — so decay costs an entry its position and never its existence. **The invariant
the whole design rests on had never been measured**, because every metric on record scores what a recall
RETURNED and D41 is a claim about what it did not. `docs/memory-measurements.md` §5 has both tables.

**The boundary is real and the shipped weight is inside it.** Recovery is 100% at weights 1 AND 2 and
collapses to 18.8% at 4, while the entry sinks continuously under its own query (mean rank 5.0 → 41.7 →
76.8) — so recoverability degrades gradually and then falls off a cliff between 2 and 4. Weight 4 is the arm
whose `stale@k` of 1.4% is the best suppression figure the benchmark has produced, and it was bought by
deletion. Walking the weight UP also showed the vote is
a volume knob rather than a discriminator: `stale@k` 62.9 → 41.4 → 1.4 and `current@k` 87.1 → 77.1 → 32.9
move together, because the vote ranks by AGE and the current fact survives only by being newer.

**Two controls did real work.** `decidable` caught `+forget4`'s "100% prefers current" for what it is — 23
of 70 questions answered at all. And a first recovery run measured only a ten-slot page, which cannot tell
"the ranking put it below the cut" from "gone"; it read as *"decay deletes one in five"* and was re-run with
a `deep@100` probe before anything was published.

**Two findings this opens.** An exact-content query never returns a buried entry FIRST (0% at rank 1), and
mechanically so: RRF weights retrievability equal to relevance, so recency outranks an exact match. And the
WALK recovers 76.9% using the original question — expansion does not consult retrievability, since
`ExpansionRetrievabilityFloor` ships at 0, so an n-shot walk partly undoes what one-shot decay buried. That
is the first figure **D98** has ever had.

- Prove decay buries rather than deletes, and find where that stops being true.

## Part 145 — the PARTITION was the harm, and the judge's confidence is anti-correlated with its usefulness

✅ done 2026-09-03 — **Fusing the verdict instead of partitioning it removes the entire 10.5-point loss**
(72.5% → 83.0%, same model, same depth, same 29.1 endorsements — only the combination rule changes). The
verdict is the one signal this engine combines by a hard partition while every other is fused by rank
competition (**D82**, **D103**), so an unendorsed candidate ranked 1st loses to an endorsed one ranked 80th.
Depth mattered only because it grew the endorsed set until the partition ate the page. `docs/memory-measurements.md` §5.

**It removes the harm and adds nothing**, and the diagnostic that explains why is the one this Part exists
for. A verifier can only change a call whose page held no evidence while something deeper did — **19 of
200**, matching the oracle's headroom exactly. On those the judge endorsed the deep evidence **10 times
(53%)** and put it in its own top five **0 times (0%)**, while its cumulative precision by its own rank runs
34.5% at rank 1 against a pool density of 1.49%. **Its confident picks are the ones the ranking already
had; the useful ones sit in a 2.6%-precision tail.** So no truncation or reweighting of this judge's order
can win, and the ceiling for this model is +5.0 points.

**Two instrument lessons, both paid for in this session.** A `+top5` arm scored its base and the run said
why — `! DEGENERATE, 99% same page` — because a fused arm is compared against the partition and a fusion
can be arithmetically EQUAL to one. The first fusion attempt was exactly that, silently, by giving
unendorsed candidates a zero judge term rather than a low RANK; `MemoryVerification.RelevantIds`' own doc
says a "no" is a judgement, not an absence. Both controls are now in the harness.

**Nothing shipped.** The fusion is measured through a bench-local verifier, which is sound for a metric that
reads the returned SET and is not a substitute for implementing it.

- Make the judge stop making results worse.

## Part 144 — it was the DEPTH: the same judge is level at 2× and catastrophic at 4×

✅ done 2026-09-03 — **Part 143's "capability floor" is a depth×capability interaction, and this corrects
it.** Varying only `GraphMemoryOptions.VerificationDepth` on one 4B judge: **83.0% at depth 20, 84.0% at 40,
72.5% at the shipped 80.** Same model, same prompt, same base arm. `docs/memory-measurements.md` §5 has the table.

**The mechanism is that selectivity collapses with list length.** The model endorses ~17% of a 20-item list
and ~19% of a 40-item one, then **36% of an 80-item one**, and its lift over chance holds at ~3.2× for the
short lists before falling to 1.74×. So a long candidate list does not merely dilute a fixed judgement — it
degrades the judgement, which then overflows a 20-slot page and displaces a ranking that was better.

**The null control is the half that licenses the rest.** At depth 20 the verifier sees exactly the page
being returned, so promotion can only reorder within it and the metric CANNOT move — it read the base cell
for cell in all four categories while its audit showed 3.4 endorsements per call and zero declines. The
judge ladder had never carried an arm that structurally cannot move.

**+1.0 at depth 40 is reported as LEVEL, not as a win** — two questions out of 200, inside the near-tie band
Part 119 measured. The robust result is the −10.5 → +1.0 swing, which is 21 questions.

**No default moved.** What changed is the ADVICE, on the two shipped options a consumer reads:
`GraphMemoryOptions.VerificationDepth`'s doc had cited D59's saturation sweep as locating the knee without
saying that sweep used a PERFECT judge, for whom depth is free.

- Test the depth the judge inherits before concluding anything about the judge.

## Part 143 — the REAL judge on that arm, and the capability floor it found

✅ done 2026-09-03 — **A 4B judge costs 10.5 points where the perfect one gains 9.5.**
`+sem+rel-only+judge` reads **72.5%** against the same arm's unjudged **83.0%** and the oracle's 92.5% —
the third branch of the prediction registered in the ladder before the run, and the one meaning the seam has
a capability FLOOR rather than a capability curve. Table, audit and caveats: `docs/archive/memory-measurements-retired.md`, `locomo-judge-4b-depth80-n200`.

**The mechanism was measured, not inferred.** A `JudgeAudit` decorator (added this Part, mirroring the
existing `EvidenceRankProbe`) scores the model's endorsements against LoCoMo's own labels: **29.1
endorsements per recall out of 80 shown, at 2.6% precision and 63.4% recall, with 0 of 200 calls declined.**
The endorsement set is larger than the 20-slot page, so promotion REPLACES the ranking rather than refining
it, and unendorsed evidence leaves the page however well it was ranked. The judge beats chance by 1.74× and
that is far worse than what it displaces.

**Two controls make it a finding rather than a wiring report.** Fail-open scores the base exactly, so 72.5%
is only reachable by a judge that answered and was wrong — and the audit's zero declines confirms it. The
run was repeated cell-for-cell; the bench judge is temperature 0, so that bounds HARNESS variance and not
sampling variance, which the write-up says rather than implies.

Consequence for consumers: `LlmVerificationOptions.ClientName`'s XML doc now carries the floor, since the
sizing advice above it read as a pure cost/quality trade. One header defect fixed on the way past — the
`--retrieval` preamble claimed "no reader and no judge" for a ladder that has had verdict arms since
2026-08-31, in the raw output that gets cited as provenance.

- Finish the REAL judge arm — and BUILD IT ON THE RIGHT BASE, which is the part that changed.

## Part 142 — the judge on the arm that is actually good, and the headline it corrects

✅ done 2026-09-03 — **Worth +9.5 points, so the real-judge run IS worth spending.**
`+sem+rel-only+oracle` reads **92.5% against the same arm's 83.0%** at n = 200, improving every category —
the highest figure this benchmark has produced from this engine, against plain cosine's 80.5%. The
pre-registration called 88–95% with a smaller absolute gain than the +17.5 the oracle bought on `+forget0`;
both clauses held. `docs/memory-measurements.md` §5 has the table.

**It corrects a claim published earlier the same day.** Every verdict arm was built on `+forget0`, which
registers no semantic channel, so *"a pure formula beats formula-plus-oracle, the deficit was never the
model tier"* compared two arms differing in SEEDING as well as in the judge. The limitation was written down
when that claim was made, and measuring it turned the conclusion around. **What survives is narrower: a
judge cannot rescue a badly-seeded pool** — which is what `+forget0+oracle`'s 74.6% measures — and it says
nothing about a judge on a good one.

Consequence for the backlog: `docs/task-archive.md` Part 235's real-judge item builds on `+sem+rel-only`,
not `+forget0`.

- Run the oracle on the best mechanical arm before spending a model run on a dominated base.

## Part 141 — is there a configuration good at BOTH workloads? A frontier, and no free lunch

✅ done 2026-09-03 — **No, and the decision rule was missed by about a point on each clause, so no default
moves.** `+sem+forget2` (semantic seeds at shipped K, `RetrievabilityWeight = 2`) reads **69.5% LoCoMo /
78.8% knowledge-update** against the pre-registered ≥70% / ≥80%. It buys search at the best exchange rate
measured — 2.0 points per point of suppression — but the trade is smooth and irreducible rather than free.
Table and the mechanism: `docs/memory-measurements.md` §5.

**The clause that could have killed the idea did not fire**: `+sem+forget2` beats `+sem` on suppression
(78.8 vs 72.5), so pool and burial are separable and strengthening the burying vote works independently of
seeding. **`+sem5` is the keeper and it is backwards from its prediction** — a narrower semantic channel
retrieves identically (76.5% both) and suppresses far worse (59.1%), because per-source fusion ranks by
position WITHIN a source, so narrowing one concentrates its rank weight on its top hits and a near-identical
superseded fact is one of them.

Also closed here: the LoCoMo retrieval path now honours `--arms` when dropping configs (13 ingested to score
3 became 2; 4,706s → 755s for identical cells), and the ladder's arm names, which lived in three lists that
drifted twice in ten minutes, are asserted equal before a run starts.

- Find whether any configuration is good at both workloads.

## Part 140 — the two field workloads disagree by 7×, and the shipped defaults are the right side of it

✅ done 2026-09-02 — **`RetrievabilityWeight` stays at 1.** The LoCoMo-winning config ran on LongMemEval
knowledge-update for the first time and collapsed: `+forget0` **49.3% against the shipped default's 86.4%**,
a −37.1 where the same change is worth +5.5 on LoCoMo. Roughly 7:1 against moving it, so the question
`docs/task-archive.md` Part 235 filed as "not startable until both workloads are measured" is settled.
Table, mechanism
and the cross-workload trade: `docs/memory-measurements.md` §5.

**Why the cell was empty**: the LongMemEval bench had no arm ladder — arms hardcoded `["lyntai", "vector"]`,
engine taking no ranking policy — so every LongMemEval figure ever published here was the shipped default.
Built `FieldArms`, a registry both field benches read so an arm name denotes one config on each, and gave
LongMemEval `--arms` with per-arm stores and an ingestion filter.

**The durable half is the mechanism**: removing forgetting's vote leaves `current@k` unchanged and destroys
`stale@k`. It changes what the engine BURIES, not what it FINDS — and LoCoMo only scores finding, so its own
winner's cost is invisible there. **Any future arm that wins on LoCoMo owes this table a visit.**

Controls: the LoCoMo retrieval table reproduced all thirteen arms cell for cell at n = 200, and
LongMemEval's oracle variant reproduced its published pair. A third control was WRONG in the spec and caught
by reading — `.claude/knowledge/pitfalls.md` carries the rule.

- Take the arm ladder to LongMemEval, and price the LoCoMo winner where the design makes its claim.

## Part 139 — multi-hop: the item's premise was refuted twice, and the ladder had never run at full sample

✅ done 2026-09-02 — **The gap is 3.2 points, not 16.2, and the "depth or seeding" framing is dead.** The
item's premise fell twice. **By reading**: its "64.9% even with a PERFECT judge" is a PRE-FUSION arm that
**D103** superseded the day the item was written, and `docs/archive/memory-measurements-retired.md` (`locomo-fusion-sem-rel-only`) had recorded the post-fusion cell
as level ever since — the doc was updated and the item beneath it was not. **By measurement**: both readings
were n = 200 cells of ~37 questions, and at full sample `+sem+rel-only` reads 79.8% multi-hop against
`vector`'s 83.0%. Ordinary category deficit, no depth question follows. Tables: `docs/memory-measurements.md` §5.

**Two results outrank the one it was filed for.** `+sem+rel-only` clears plain cosine on the whole benchmark
(**82.6 against 81.1**) — the first powered confirmation of that — and the PERFECT-JUDGE arm is the worst of
the three at **74.6%**. A pure formula beats formula-plus-oracle. That does NOT establish that a judge adds
nothing: no arm pairs the judge with semantic seeding, which is what re-aims `docs/task-archive.md`
Part 235's judge item.

**The run needed a harness fix**, and it exposed a class of defect: `+forget0+oracle` could not be
CONSTRUCTED at n = 1,540, so the arm whose ceiling three maintained records quote had never run on the whole
benchmark. `docs/FIXES.md` has the incident; `pitfalls.md` has the rule and the two instrument facts.

- Multi-hop is the one category no judge fixes.

## Part 182 — the always-on tier, paid down 60% behind a generated command table

✅ done 2026-09-10. **D113**; the new gate is `node devtools/dev.mjs check-dev-loop [--write]`.
`CLAUDE.md` + `.claude/rules/*` went **141,330 → 55,828 characters** (~35k tokens to ~14k) against the
item's ~13k target. `## Dev loop` — 65% of `CLAUDE.md`, 44,909 characters documenting 38 of the 51
commands `dev.mjs` declares — became a GENERATED table of 4,172.

**Nothing was deleted without a home.** The per-gate narrative is the new `docs/GATES.md`; eleven traps
went to `.claude/knowledge/pitfalls.md`; the multilingual arms, the enrichment deltas and the
`memory-scale` clauses to `docs/memory-measurements.md` §5; the migration asymmetry to `.claude/knowledge/storage.md`
§Migrations; the `IMemoryGraphStore` default-body roster to `.claude/knowledge/extending-lyntai.md`.

**Six `check-counts` claims were anchored in exactly one sentence each, all in `CLAUDE.md`** — the trap
the item named, now filed. Each moved verbatim with the gate run between the copy and the delete, and the
three mechanisms that read `CLAUDE.md` BY PATH (`claude-doctor`, `check-samples`' baseline, D46's
predicate) all still resolve. Four dead or misleading references were repaired on the way, none of which
any gate could see: D101's "invariant 8", `extending-lyntai.md`'s bare `CLAUDE.md`, and two `§"quoted"`
citations.

**One claimed saving was refuted before it was taken:** deleting the rules tier's frontmatter buys 2,857
bytes on disk and ZERO context, because the harness strips it before injection.

- Pay `CLAUDE.md` and the rules tier down to ~13k tokens.

## Part 183 — the measurement record, split out behind a generated results index

✅ done 2026-09-10. **D114**; the new gate is `node devtools/dev.mjs check-measurements [--write]`.
`docs/memory.md` went **4,248 → 800 lines**: §5 is now `docs/memory-measurements.md`, keeping its number,
with `memory.md`'s §6–§10 deliberately NOT pulled up into the hole. Every result carries a
`<!-- result: … -->` marker and the index is derived from them — 75 results across 57 sections, of which
**13 measure the arm that actually ships**.

**Two of the item's own premises were refuted by the record and are the durable half.** *Backwards-only
`supersedes=`* — "chronological, so a replacement is written below" — is false in 6 of 75 cases, all one
shape: a heading announces the correction and quotes the figure it replaces beneath itself. Acyclicity is
what was actually wanted, so it is checked directly. And the item's proposed BODY scan for
`CORRECT(ED|ION)|RETRACT|STALE|SUPERSED` was built and measured at **63 hits, ZERO defects** — `stale@k` is
a metric here and supersession is the subject matter — so it was refused for a HEADING scan (5 of 57
flagged, 4 genuine). `.claude/knowledge/pitfalls.md` holds both, plus the two traps the split itself paid
for.

**141 `§5` citations repointed across 30 files**, which `check-links` names — plus **ten bare ones it
structurally cannot see**, its pattern needing a filename before the `§`.

- Split `docs/memory.md` §5 into `docs/memory-measurements.md`, with a generated results index.

## Part 184 — a superseded fix entry says what it KEEPS, at its head

✅ done 2026-09-10. Closes Part 178. Two `docs/FIXES.md` entries gained a `<!-- keeps: … -->` marker and a
head blockquote naming what still holds and what does not; the one correction block that sat at an entry's
FOOT moved up, and the two false claims it corrects gained an inline pointer where a grep actually lands.

**Not gated, and the refusal is the finding.** Both candidate signals were measured rather than assumed.
The vocabulary scan is the one `check-measurements` had already refused the same day at 63 hits and zero
defects. The structural one — content after the `**Verify.**` paragraph — is present in **42 of 50**
entries, because `**Introduced by.**` is part of the entry shape; the genuine self-retraction population is
**one**. A gate for a population of one, on a signal measured at 84% noise, is the mistake this Part spent
the day recording. The convention lives in `.claude/rules/repo-mechanics.md` §Fix log with that reason
attached.

- Add a `keeps=` header to superseded `docs/FIXES.md` entries.

## Part 178 — the cold-start measurement, closed in full

✅ done 2026-09-10, six items, `docs/task-archive.md` Parts 179–184. Opened from five instrumented probes,
not an opinion. It bought four gates — `check-backlog` (**D111**), `check-pitfalls` (**D112**),
`check-dev-loop` (**D113**) and `check-measurements` (**D114**) — paid the always-on tier down from
141,330 to 55,828 characters, and cut `docs/memory.md` from 4,248 lines to 800.

**The measurement and the four findings it produced are `docs/GATES.md` §The cold-start measurement**,
which is the record that owns them; this entry does not carry a second copy. The last of those findings —
*measure a candidate signal before shipping a scan over it* — came out of building the gates rather than
out of the probes, and refused two scans on its own terms.

## Part 185 — the task-shape taxonomy, and the four shapes it was scoped around were not the set

✅ done 2026-09-10. **`docs/model-tasks.md`** — every model-backed seam grouped by the SHAPE of the question
it asks. Reached from `CLAUDE.md`, `README.md`, `docs/memory.md` §Model-backed steps and §10, and
`.claude/knowledge/model-decoupling.md` §Give the model only what it is genuinely better at. A new
maintained doc rather than a `docs/memory.md` section, at the owner's call: it spans cortex scorers, the
tool loop, agent sessions and the embedder, and that file's banner scopes it to the memory subsystem.

**The item's own four shapes were not the set, and that is the durable finding.** Sweeping `src/` found
four more it could not name (affordance, embed, repair, delegate-a-run); **`score-a-pair` is two unrelated
tasks** — the cross-encoder carrying the only sub-500 MB evidence, and a generative graded-quality scorer
unmeasured at any size; and **`classify` overstated what this library hands a model**, whose largest
classify surfaces are deliberately deterministic. The doc's §3 carries the size evidence and the eight
blanks.

**A figure was corrected on the way through**, because it sets the bar for a still-open item. `TASKS.md`
Part 177's first item quoted the shipped judge depth as costing **−14.5**, which is in no maintained record
and follows from no published pair; the owning table gives 83.0% unjudged against 72.5%, so the cost is
**−10.5**.

- Write the task-shape taxonomy down as guidance.

## Part 186 — the pre-memory decision sweep: two defects, a hole in an existing gate, one new ratchet

✅ done 2026-09-10, closing Part 129. Swept `docs/DECISIONS.md` **D1–D38**, the range the item called
essentially untouched. `check-decision-claims` goes to ten predicates; guard-script tests 625 → 633.

**Two live defects.** **D2** claimed twelve storage domain interfaces against **thirteen** —
`.claude/knowledge/extending-lyntai.md` and the `add-storage-backend` skill both enumerate thirteen. And
**D6's own predicate had a hole**: it scanned DDL only, while the FluentMigrator version table D6 names
explicitly is declared as metadata PROPERTIES. Probed rather than assumed — renaming it back to the
colliding `VersionInfo` left the gate reporting a CLEAN tree. Both fixed.

**One new predicate, D9**, for what nothing else could see: renumbering a RELEASED migration leaves the
fresh schema byte-identical and the tags untouched, so both migration guards stay green while a consumer's
already-migrated database re-runs it. A ratchet over the numbers `v3.1.0` shipped.

**Two gates were designed and REFUSED, which is the reusable half.** A text predicate for D29 is defeated
by a one-token edit to the flag's definition (`.claude/knowledge/pitfalls.md` §A text predicate that checks
a flag's CALL SITES). A counter for D2 has nothing to derive from — no backend implements all thirteen and
`StorageFeature` groups them — so it would be a fourth hand-written copy of the number.

**Already gated, so deliberately not registered:** D31 (`RoutingPolicyTests`), D12 (`FeatureToggleTests`).
D3, D20, D21 and D29 hold and stay ungated; a claim with no extractable shape stays invisible to a predicate.

- Finish the sweep: `only` (21) and `placement` (12) claims, and the pre-memory entries.

## Part 187 — the RetrievabilityWeight frontier is a STRAIGHT LINE, so there is no knee to find

✅ done 2026-09-11. The item offered two branches and the measurement picked the second: **not worth
walking**. Six rungs over the weight, `docs/memory-measurements.md` §5 (`locomo-frontier-ladder-n200`);
four new arms in `FieldArms`, added to the ladder AND the report list the bench asserts equal.

**The argument was arithmetic before it was a run, and the run tested the arithmetic's assumption.** The
two known rungs interpolate to non-overlapping windows against the pre-registered rule — LoCoMo ≥ 70 needs
weight ≤ 1.93, knowledge-update ≥ 80 needs weight ≥ 2.19 — so on a straight frontier no weight passes.
Every rung then landed within **±1.0 point** of the straight line, slope **−6.8** against a predicted −7.0.
The exchange rate is constant, so no weight is a bargain. `RetrievabilityWeight` stays at 1.

**The suppression half was deliberately not spent**, on a rule fixed before the run: a straight search axis
settles it. The four new rungs therefore carry no knowledge-update figure, stated so nobody infers one.

**Two findings the item did not ask for.** All three published anchors reproduced cell for cell across a
SERVER swap — Ollama then `llama-server`, same weights — so the server is neutral on this workload,
measured rather than assumed. And the environment nearly ate the run: a port believed free was already held
by a neighbour serving a DIFFERENT embedder of the SAME dimension, so the request succeeded, the dimension
check passed, and only reading back the served model caught it (`.claude/knowledge/pitfalls.md`).

- Walk the `RetrievabilityWeight` frontier, or decide it is not worth walking.

## Part 188 — the last three LongMemEval classes, and the one where expansion buys nothing at all

✅ done 2026-09-11, closing `docs/task-archive.md` Part 234. All six classes now have a shot curve; the
three single-session ones had no `--class` switch at all until this run. `docs/memory-measurements.md` §5
(`longmemeval-single-session-user-shot2-haystack`), 3,141.2s over 74,887 ingested turns.

**Shot 3 is worth exactly zero on all three, so *expand once* holds a sixth time.** `single-session-user` is
FLAT outright — 82.8% at every shot while the walk returns 7× the characters — which is a sharper negative
than a diminishing return, and the right answer for a class whose evidence is all in one session.

**The item's own prediction was half right, in the useful direction.** It expected
`single-session-assistant` to be unmeasurable even on the haystack; it moved 85.7 → 89.3. The reasoning was
right about the ORACLE (63% of its questions fit inside `k = 10` there) and `--haystack` is what fixed it.
Its zero-evidence warning also held exactly: 6 of `single-session-user`'s 70 questions carry no flagged turn
and `Load`'s guard dropped them, which is why n is 64.

**The finding worth carrying is not the curve.** Plain cosine wins all three, and
`single-session-preference` is the widest gap this record holds — **30.0% against 73.3%** at the same k.
No judge or reranker was in the loop for any cell.

**Two bench defects fixed to get here**, both of which would have published a wrong table: the three classes
were unreachable, and the all-evidence path printed `multi-session`'s banner and statistics for whatever ran
on it. A third cost an hour — a server whose batch was too small for the harness's own inputs passed every
short probe (`.claude/knowledge/pitfalls.md`).

- Give LongMemEval's four remaining classes a shot curve.

## Part 189 — a 1B judge is INERT, and the two sizes fail in opposite ways

✅ done 2026-09-11. Narrows Part 177's judge item to its RECENCY half; the smaller-model half is answered
and the answer is no. `docs/memory-measurements.md` §5 (`locomo-judge-1b-n200`), 791.0s, n = 200.

**`gemma-3-1b-it` Q4_K_M (806,058,240 B) against the 4B incumbent (2,489,757,856 B)** — same family, same
quantisation, so the run isolates SIZE rather than confounding it with family, recipe and recency at once.
It reads **83.0% at every depth**: on the base, on `@40` and at the shipped depth alike. Not a broken arm —
200 calls, 0 declined, 2.4 endorsed per call.

**The finding is that the two sizes fail in OPPOSITE ways.** The 4B ranks well and stops badly (17× lift at
its own top-1, 29.1 endorsements of 80, so it floods a 20-slot page and destroys 10.5 points). The 1B stops
fine and cannot rank — a 1.7× lift, which the harness reads as noise. **Its ceiling is zero**: on the 19
rescuable calls it endorsed the deep evidence 0 times where the 4B managed 10, so no promotion rule,
threshold or combination over it could win a point. It is safe by being inert, which is an operational fact
rather than a gain.

**So the route to a small-footprint deployment is a cross-encoder, not a small instruct model** — 468 MB
captures 6.0 of 7.0 points where 806 MB of instruct model captured 0.0, and that seam shipped the same day
(**D115**).

**Two probes nearly published a wrong mechanism** — they suggested template-copying, then instability,
while at n = 200 the endorsement count was stable at 2.4. **A probe sets a hypothesis; it does not measure
one**, and the pre-registered instrument check is what separated "inert" from "broken".

- Does a newer small INSTRUCT model judge better? (size half)

## Part 190 — ONE model serving MANY seams, priced: the CONTENTION half is bigger than the model-size half

✅ done 2026-09-11, closing Part 177's contention item. `docs/memory-measurements.md` §5
(`contention-mixed-recall-quiet-rerank`) holds the grid — {quiet, busy} × {judge, rerank} × {solo, mixed},
`dedicated` topology, repeat 3 — and every figure and control stays there rather than being copied here.

**Outcome: moving verification off the shared instruct model is worth most of the mixed-workload recall p50,
and only the first 2x of it is the smaller model.** The cross-encoder is about twice as fast solo; the judge
then pays a further ~10x for SHARING the chat server with annotation, which is the larger and more durable
half. Neither arm ships — verification is opt-in in full, and the `rerank` cells ran the bench-local
`CrossEncoderVerifier` rather than the shipped `CrossEncoderVerificationPolicy` (equivalent for COST, same
endpoint and same fixed top-N rule), so the row prices a cross-encoder's SHAPE in that slot.

**The bench's scope was wrong before it ran, and the correction is the reusable part.** It was planned around
FOUR contending seams. `IMemoryVerificationPolicy` is a SINGULAR slot (**D115**), so judging and reranking are
alternatives that can never contend with EACH OTHER; the seams are three and only annotation can contend.

**Two structural facts came out of the SETUP rather than the measurement**, and live in
`.claude/knowledge/pitfalls.md`: llama.cpp's router is a process SUPERVISOR (one child server per model, so
consolidating saves no memory), and `--embedding` / `--reranking` are PROCESS-WIDE. A quiet-device `rerank`
cell where contention does not resolve at 3 runs also produced a bench wording fix — the NOT-READABLE line
told a `--repeat 3` reader to re-run with `--repeat`.

- Price ONE model serving MANY seams, against one model per seam.

## Part 191 — the fused verdict, measured against a READER, and the item's own prediction fails

✅ done 2026-09-11, closing `docs/task-archive.md` Part 235's reader-facing item. `docs/memory-measurements.md` §5
(`locomo-verdict-partition-reader-n300`, `locomo-verdict-enginefuse-reader-n300`) holds the arms, both paired
bounds, the resolvable floor and every control; nothing is copied here.

**Outcome: the item predicted a null and the run refutes it — the SHIPPED partition costs a reader token-F1
and `+enginefuse` gives most of it back, with both paired 95% bounds excluding zero.** The half that held is
that fused, the arm still lands just short of its base (**D105**'s "removes a loss and never beats the
base"). The half that failed is the premise: it is the PARTITION that moves the score, downward, so "this
option costs nothing a reader notices" was never the question the run was going to answer.

**The mechanism is the one D105 names, now seen on a reader-facing metric.** The judge endorses far more
candidates than the page holds, so under `Partition` an endorsed set larger than the page REPLACES the
ranking rather than refining it. **The default is not re-opened** — one workload, one small local reader,
and D105 decided it on a different metric.

**The reusable half is the BOUND.** This instrument has been caught manufacturing effects at small n that
vanished at full sample, so a bare "we saw no difference" from it is worth nothing; the paired CI half-width
lets a null read as "nothing larger than X", and building it before the run is what turned an expected tie
into a refutable result either way.

**One defect found, fixed as its own concern** (`docs/FIXES.md`): the harness printed a hardcoded caveat
about its own judge-graded column whatever it had measured — wrong in size here, wrong in SIGN on the
bring-up run. It now derives that gap from the rows it just printed.

- Give the fused verdict a READER-facing measurement.

## Part 192 — the selective shape BELOW 20 candidates: a 468 MB cross-encoder wins

✅ done 2026-09-12, closing `docs/task-archive.md` Part 236's first item. `docs/memory-measurements.md` §5
(`decision-shape-single-evidence`) holds the grid, the controls, the noise floor and the prediction
scorecard; nothing is copied here. The instrument is `node devtools/dev.mjs memory-decision`, new.

- **Measure the selective shape BELOW 20 candidates.** One `select-from-list` call showing N options,
  against N `score-a-pair` calls scored independently and argmax'd. Which wins at N = 3..7, and at what
  size.

**Outcome: the best arm is the SMALLEST model in the grid, and the winning generative shape inverts with
model size.** A cross-encoder doing the scorer shape in one round trip matches a 5.3x larger instruct model
at three options and pulls ahead as the list grows. Among the generative arms, the large model wants to be
asked to CHOOSE and the small one wants to be asked to SCORE — but the small one in the select shape is not
judging at all: it emits a constant, which accuracy alone reads as "at chance" and only a position column
can distinguish.

**The first grid was RETRACTED, and the retraction is the more useful half.** It let a second correct
answer into the options — LoCoMo's evidence is a LIST and the harness read its first element — which
flattered the arm that ignores the options and penalised every arm that reads them. Three instrument
defects were found and fixed the same day: that one, a vacuous `oracle` control hardcoded to 100%, and a
position table pooled over list lengths. All three are in `.claude/knowledge/pitfalls.md`; the retraction
and what it cost each arm are in `docs/archive/memory-measurements-retired.md`, `decision-shape-hard-n200`.

## Part 193 — a decision IS expressible through a seam that already ships, and what is missing is the margin

✅ done 2026-09-12, closing `docs/task-archive.md` Part 236's second item — a desk audit, no code. Every
claim was read off the tree and spot-verified by hand.

- **Is a decision EXPRESSIBLE through the seams that already ship?** Answer this before proposing any
  surface. Which of `IPairwiseComparer`, `IToolLoop` and the verification seam already expresses it, and
  what is genuinely missing.

**Outcome: `IMemoryVerificationPolicy` already takes `(query, bounded candidate list with ids and full
`Content`)` and already distinguishes the two answers a decision seam must not conflate** —
`MemoryVerification.NoOpinion` (`Judged: false`, the seam did not answer) from `NothingRelevant`
(`Judged: true`, a first-class "none of these"). And `CrossEncoderVerificationPolicy` with
`EndorseCount = 1` **is** argmax over N scorings in one round trip, reachable from configuration via
`AddMemoryCrossEncoderVerification` (**D115**). So Part 177's "no new API is needed" held a second time.

**What is genuinely missing is ONE thing: no score or margin on the way out**, so a confidence threshold
cannot be expressed — left as a `decision-only` backlog item, because it is a surface question and the
owner's call.

**Why the other three seams are worse fits — and the fourth the item's own list missed
(`IMemoryAnnotationPolicy`, whose `Known` IS a bounded candidate set) — is `docs/model-tasks.md` §6**, which
gained the comparison so it sits beside the shape taxonomy rather than in an archive nobody reads end to
end.

## Part 194 — `affordance` measured: a 4B routes a roster well and cannot decline, and no prompt fixes it

✅ done 2026-09-12, closing `docs/task-archive.md` Part 236's third item. New bench `tool-affordance`; one
additive public option; **the shipped default deliberately unchanged.**

- **Measure `affordance` through the PROMPT protocol — the transport this library authors.** Roster size
  3-7, both models, a `random` null and an `oracle` through the real path, and the same trials posed as
  plain `select-from-list`. Count the failure modes a forced choice cannot express.

**Outcome: the selective half works and the REFUSAL half does not.** A 4B routes a seven-tool roster better
than a 333,590,944 B embedder and recovers most of what that embedder gets wrong — then invokes a tool on
**90-95%** of requests nothing on the roster serves, fabricating arguments to force a fit. A 1B fails the
mirror way and will not call a tool when one DOES fit. Figures: `docs/memory-measurements.md` §5; consuming
advice: `docs/model-tasks.md` §3.1; the reusable trap: `.claude/knowledge/pitfalls.md`.

**Two preamble rewrites were measured and BOTH refuted**, so **prompt wording is not the lever** — and that
negative result is the deliverable, because it stops the next session spending a round on it.
`LyntaiOptions.ToolProtocolPreamble` and `ToolLoop.DefaultProtocolPreamble` shipped so a deployment can try
its own wording; the default was left alone because no tested wording earned the change.

**What is NOT closed**: the native transport (blocked on a positive control), any roster larger than seven,
and argument QUALITY. The corpus is synthetic, so only arm differences transfer. The follow-up — bound the
roster before the model sees it — is in `TASKS.md` as decision-only.

## Part 195 — the newer-4B-judge question, retired by ruling rather than answered

✅ closed 2026-09-12 by the owner's ruling, **not by measurement** — no run was spent and nothing here says
a newer 4B judges no better. Moved out of `TASKS.md` Part 177.

- **Does a NEWER same-size instruct model judge better?** What remained open was RECENCY at a comparable
  size — a newer 4B-class instruct model that beats `+judge@40`'s 84.0%.

**Outcome: a 4B-class model is not a production candidate here, so its quality questions do not earn runs.**
The owner's words: *"we not really going to use 4B in most of our real production case, so our current 4B
benchmark should be enough."* That is an application of the ~500 MB sizing position `docs/model-tasks.md` §3
already carried, sharpened into a scope rule; the ruling is recorded there rather than as a `D<n>`, because
that is where the sizing target lives and what it governs is which candidates get surveyed.

**The 4B does NOT leave the benches** — it stays as the CEILING arm that makes a small model's score
readable. What stops is asking whether a better 4B exists.

**Its reranker shortlist survived the retirement** and moved to `docs/model-tasks.md` §3.2: it is the
candidate list for the shipped `AddMemoryCrossEncoderVerification` (**D115**), so it is maintained state
rather than open work, and leaving it inside a retired backlog item would have lost it.

**What this does NOT close**: the sub-100 MB cross-encoder item in the same Part, which is blocked upstream
on llama.cpp PR #21729 and is about the reranker role rather than an instruct model.

## Part 196 — sub-100 MB in the EMBEDDER role: it works, and the floor belongs to the vocabulary

✅ closed 2026-09-12. Moved out of `TASKS.md` Part 196, which opened the same day.

- **Survey and SMOKE-TEST sub-100 MB embedders — the role the sizing target was never aimed at.**

**Outcome: YES — four sub-100 MB embedders screen HEALTHY on llama.cpp today, and a 25,008,064 B one costs
2.4 points of tool routing at three options and 11.4 at seven.** A slope, not a point.
`docs/model-tasks.md` §3.3 is the filled cell; `docs/memory-measurements.md` §5 owns every figure and
caveat (`embed-screen-sub100mb`, `affordance-cosine-sub100mb`).

**Three findings the item did not ask for**, each recorded where it belongs: the multilingual size floor is
the TOKENIZER's rather than the cross-encoder role's, every candidate is a 512-position model and so cannot
be `IEmbedder`, and the STATIC class has no GGUF in existence — which is what the sibling decision-only
item now turns on.

**Instruments:** `embed-screen` is new; `tool-affordance` grew paired embedder arms and `--scorers-only`,
taking a candidate from ~2 hours to 94 seconds, which is what makes this axis a survey. **The screen was
wrong first** — it asserted a HARD fixture and failed four healthy models; `pitfalls.md` carries why a
screen asserts health and reports sharpness.

**Ratio, per `task-lifecycle.md`:** ~430 instrument lines against 0 in `src/`, and no default moved —
correct for a survey whose YES fills a documentation cell. Two runs followed the first actionable finding,
each pricing one decision (quantisation; the pooling mode).

## Part 197 — the NATIVE tool transport, unblocked by a survey and measured

✅ closed 2026-09-13. Moved out of `docs/task-archive.md` Part 236.

- **Measure `affordance` through the NATIVE transport — the positive control is a SURVEY, not a wait.**

**Outcome: the blocker was discharged by looking, and the measurement says the transports tie on accuracy
and differ completely in HOW they fail.** `docs/memory-measurements.md` §5 owns every figure
(`native-tool-positive-control`, `affordance-native-transport`).

**The control took one survey and one probe.** `tokenizer.chat_template` read out of the GGUF header shows
Qwen2.5, Qwen3 and Llama-3.2 all carry a tool section and gemma-3 none; `qwen2.5-0.5b-instruct` Q4_K_M then
emitted `tool_calls` on all six cells where `gemma-3-4b-it` emitted none, same run, same build. The item had
been marked `blocked · env` for a model nobody had gone looking for — which is the case
`task-lifecycle.md`'s *a NAMED download is a step* rule was written for, and it held.

**Three findings beyond the item's question**, each recorded where it belongs: accuracy is a wash while
CONVERGENCE is not (11-24% on the prompt protocol against 99.4-100% native, the largest effect in the
grid); `--jinja` is byte-irrelevant on this build and `tool_choice: "required"` binds only where the
template supports it; and **§3.1's headline was refuted** — a 491,400,032 B model reads six times a
806,058,240 B one on the same arm, so that result was the model's and not the size class's.

**Instruments:** a native `ILlmClient` for the bench, `--skip-baseline`, a paired transport table, and a
truncation counter that bounded the decline rate at 1.09% rather than leaving it arguable.

**Ratio:** ~250 instrument lines against 0 in `src/`. Two runs, the second added only after the first
raised an artifact the first could not rule out.

## Part 198 — the native transport's FALSE-CALL rate: the first lever found on §2's hardest case

✅ closed 2026-09-13. Moved out of `docs/task-archive.md` Part 236, which opened it the same day.

- **Measure the NATIVE transport's FALSE-CALL rate.**

**Outcome: on requests NO tool serves, native function-calling invokes one on 20-30% where the prompt
protocol invokes one on 90-100%.** And it is discrimination rather than blanket restraint — the same model
fires on 70-78% of requests a tool DOES serve, about **50 points of separation** where the prompt protocol
has none at all. `docs/memory-measurements.md` §5 (`affordance-native-false-calls`) owns the figures.

**What that changes is a shipped conclusion.** `docs/model-tasks.md` §2 recorded that an affordance task
*"cannot be bounded by the model AT ALL"*, with narrowing the roster the only remedy — a finding from
**D110** measured entirely through the prompt protocol. It replicates there on a second model and size
class, and the TRANSPORT turns out to be a second lever worth 65-75 points. §2 and §3.1 now say so.

**It also CORRECTED the previous Part's own headline, within hours.** Part 197 published *"on accuracy it
is a wash"* because two runs each had one cell under p = 0.05 and it was a different cell each time. The
third run showed the effect sizes had been stable throughout: native costs **2.4-9.6 points** at N = 3..6.
`pitfalls.md` carries the general form — a wandering p-value is an underpowered test, not a null.

**One instrument defect fixed on the way in:** the negative runner counted a trial the endpoint could not
answer as the model declining, which on an arm whose whole signal is declining would have read as
restraint. Now counted and excluded.

## Part 199 — a SECOND EMBEDDER on the LoCoMo QA half: no arm moves

✅ closed 2026-09-13. The EMBEDDER half of `docs/task-archive.md` Part 233; the reader half stayed open
there and was recorded `blocked · env`.

- **Widen the QA half: a SECOND EMBEDDER and a SECOND READER.**

**Outcome: swapping a 333,590,944 B embedder for a 146,146,432 B one moves no arm** — paired per question,
−5.5 to +2.9 token-F1 with all four CIs spanning zero — **and the conclusion the arms support survives
it**: the engine's arms sit below plain cosine under both. `docs/memory-measurements.md` §5
(`locomo-qa-second-embedder`) owns the figures and states the bound, which matters here because the result
is a null: ±7-12 point intervals exclude a large effect only.

**The reader half stays open, and its scoping was CORRECTED the same day.** This entry first said it needed
a model STRONGER than the 4B, to stop the reader's ceiling confounding the memory layer. The owner rejected
that and was right twice over: `--retrieval` already separates the layer model-free, and a reader above the
4B prices a configuration the sizing position rules out. The question is the deployment's — do the arm
differences survive at the size class that would actually run — so the second reader is a SMALLER one, and
both candidates were already on disk.

**Two caveats worth carrying** rather than rediscovering: the bench's embedder double implements only the
role-less `IEmbedder` overload, so every asymmetric model is measured without the prefixes it was trained
with — fair between models, below ceiling for all of them; and `memory-locomo` has no server orchestrator,
so a run takes whatever is listening.

**Ratio:** zero instrument lines in the tree — both halves were env changes behind a scratch orchestrator —
against three runs. The cost is now measured rather than guessed: four arms at n = 61 is ~16 minutes.

## Part 200 — the QA half widened: a smaller reader registers the memory layer LESS

✅ closed 2026-09-13. `docs/task-archive.md` Part 233's remaining half; the embedder half closed as
Part 199.

- **Widen the QA half: a SECOND EMBEDDER and a SECOND READER.**

**Outcome: the arm ORDERING broadly holds across three readers and the SPREAD collapses with reader size
— 14.7 / 8.8 / 4.7 points across 4B / 1B / 0.5B.** `lyntai-fused` is last under all three and `vector`
first or second; the top two swap at 0.5B within 0.9 points, which is a near-tie rather than a reordering.
So the differences the QA half exists to establish are real at 4B and shrink toward noise below it.
`docs/memory-measurements.md` §5 owns the figures.

**The consequence is a limit, and it is the useful half**: a smaller reader discriminates less between a
good page and a bad one, so memory quality buys less the smaller the consumer. That bounds what any
future memory work can be worth to a very small deployment, and it is now in `docs/deployment-shapes.md`.

**The item's own framing was CORRECTED mid-flight** and the correction is the durable part. It called for
a reader STRONGER than the incumbent, to separate the reader's ceiling from the memory layer's. Two things
were wrong: `--retrieval` already separates them model-free, and a reader above the 4B prices a
configuration the sizing position rules out. The right second reader is a SMALLER one, and both were
already on disk — so what read as a multi-gigabyte download was a re-run.

**Two caveats carried forward** rather than rediscovered: the `unknown` rate differs enormously by reader
(4B 5.3%, 1B 22.1%, 0.5B 0.0%), so token-F1 flatters a model that always guesses and cross-reader
ABSOLUTES are not comparable; and the DEPTH lever is a null at this power, not a demonstration of no
effect.

## Part 201 — mean-centering REFUTED, and a static embedder priced on the memory workload

✅ closed 2026-09-13. Opened the same day by `docs/task-archive.md` Part 233's successor and closed by
replication.

- **Re-test mean-CENTERING at power — the direction is consistent and the grid cannot resolve it.**

**Outcome: REFUTED, which is the outcome the item said would be the more useful one.** Centering looked
like it helped the static embedder (+8 / +6 / +3 paired trials) and hurt every transformer (−7 / −8 / −8)
on the hard fixture. Re-run on the `easy` fixture — a genuinely different confusable set over the same
tools — the static model's gain becomes **−1 / 0 / −2** and nothing moves anywhere. The sign flips; the
direction was the fixture's, not the model class's. `docs/memory-measurements.md` §5
(`affordance-centering-refuted`) owns it, including the one half that stays untested: the claimed harm to
a transformer is compressed by a 94-97% ceiling on that fixture.

**Power could not be bought the obvious way and the item said so.** The corpus is 168 trials by
construction, so `--n` cannot raise it — a second FIXTURE was the available replication, and it was enough
because the arm the claim was about had room to move.

**Alongside it, the static class was priced on the MEMORY workload** (archive entry shared deliberately:
one session, one instrument). `potion-base-8M` costs **0.5 points** on the shipped default and reproduces
`+forget0` exactly, because those arms do not seed semantically — it costs 10 points only where semantic
seeding is on. **How much an embedder is worth is a property of the arm**, which is why a class that looked
~12 points behind on a purely embedding-bound task is nearly free here.

## Part 202 — COMPLETENESS priced on the suppression workload, and the confound it was blocked on refuted

✅ closed 2026-09-13. `docs/task-archive.md` Part 233's last open item, and the last startable item in the
backlog.

- **Price COMPLETENESS on the memory workloads, where the reader half only measured LoCoMo QA.**

**Outcome: the lever is BUDGET-DEPENDENT on this class and at a tight cap it COSTS**, so the search
workload's *"completeness, not count"* is not a general rule about context budgets.
`docs/memory-measurements.md` §5 (`longmemeval-ku-completeness-budget`) owns the figures;
`docs/deployment-shapes.md` now names the workload its recommendation was measured on.

**The item's stated blocker was WRONG in both halves, which is why this took a scoring change to nothing.**
The class is scored by a turn TAG that survives truncation, not by the fact's text — so the confound could
not reach it — and `Detail` is not inert either: it changes item SIZE, which feeds every character cap and
`MemoryWalk`'s termination rule. The durable trap is filed in `.claude/knowledge/pitfalls.md`.

**So neither fix the item offered was the answer.** Identifier scoring was already in place, which makes an
unbudgeted run VACUOUS rather than confounded; a reader was never needed to get a figure. The measurable
arrangement was the third one — a CHARACTER CAP, which is what turns whole items into fewer items.

**The instrument is one arm and one rejection.** `memory-longmemeval --detail` adds `full` and REFUSES to
run without `--budget`, where it would be identical to `shot-1` by construction. Its vacuity control is the
non-binding rung, which reproduced `shot-1` to the decimal at 9.7× the characters — the thing that makes
the other rows readable as retrieval rather than eyesight.

**Unmeasured, named rather than implied:** completeness for a READER on this class, and whether the one
positive cell survives replication — this mode keeps no per-question outcomes, so it reports no interval.

## Part 203 — the tool loop's silent transport fallback becomes visible

✅ closed 2026-09-13. `docs/task-archive.md` Part 236's fallback item, ruled by the owner the same day.

- **Decide whether the PROMPT-protocol fallback should announce itself.**

**Outcome: it announces itself through `ToolLoopResult.Transport`, and NOT through a warning** (**D117**,
`CHANGELOG.md`). The distinction that decided it: reporting which transport ran is a FACT about the run, so
it needs no evidence and cannot age; a warning would have had to ship a roster-size threshold taken from one
model on a synthetic English corpus, which is the genuinely thin part of the evidence.

**Two shape choices worth keeping.** It is an init-only PROPERTY, never a record parameter — widening
`ToolLoopResult`'s primary constructor is a BINARY break, which the backlog item missed when it called the
addition simply "additive". And it is NULLABLE, because `None` (nothing registered, one plain completion)
and "a BYO `IToolLoop` never reported" are different claims that must not collapse.

**What it deliberately does not reach:** the STREAM door. `SessionEnded` is shared with `IAgentSession`,
which has no transport to report, so widening it for one producer was the worse trade.

## Part 204 — the verification seam stops discarding the score it judged on

✅ closed 2026-09-13. `docs/task-archive.md` Part 236's score item, ruled by the owner the same day.

- **Decide whether a verification verdict should carry a per-option SCORE.**

**Outcome: it carries them** (**D118**, `CHANGELOG.md`). `MemoryVerification.Scores` is an init-only
`IReadOnlyDictionary<string, double>?` keyed by candidate id, populated by `CrossEncoderVerificationPolicy`
and left null by the LLM judge, which has no per-candidate number to report.

**Two shape choices carry the reasoning.** EVERY scored candidate, not the endorsed subset — an endorsement
says nothing about how far ahead it was, so returning only winners would have shipped the same gap under a
new name. And NULL is not an empty map: null is a policy that reported nothing, a map of zeros is a
judgement that nothing matched, which is `Judged`'s own distinction one level down.

**The item's framing was wrong in one load-bearing way**, corrected before implementing: it called adding
the scores "additive", which is true of the surface and false of the CONSTRUCTOR. Widening the primary
constructor is a binary break and changes `Deconstruct` arity, which is why this and `Content` (**D108**)
are both properties.

**The vocabulary question is deliberately still open.** A decision is not memory and
`Lyntai.Memory.Verification` is the wrong home for one, but minting a parallel namespace for a single
property would have answered it by accident.

## Part 205 — a seam's `Model` stops losing silently

✅ closed 2026-09-13. `docs/task-archive.md` Part 235's last item, ruled by the owner the same day.

- **Decide whether a memory seam's `Model` should beat a candidate's — today it silently loses.**

**Outcome: neither of the item's three options — the ruling was a FOURTH** (**D119**, `CHANGELOG.md`). The
router's precedence stays, because `candidate.Model ?? request.Model` is correct: a candidate IS a
provider-and-model pair and letting the request win would dissolve its identity. What was wrong was only
that the losing case was SILENT, both seams being fail-open. Composition now throws when every candidate
the seam's client routes over pins a model of its own and none is the one asked for.

**The narrowness is the part that made it shippable.** A single unpinned candidate makes the request
reachable, so a partly-pinned list is not a contradiction and does not throw. The check catches what could
never work, never what is merely fragile — so a deployment that set one value keeps working, and one that
set both meant something and was getting the other.

**Recorded at registration, checked at composition**, so composition-root order stays irrelevant: the
client a seam names may be registered after it. A named client is checked against its OWN resolved
candidates, never the global list, since a name narrows candidates as well as providers.

**Two shipped XML docs said this was "inert, silently" and are now false**; both were corrected with the
code rather than left to rot.

## Part 206 — the tool roster gets a bound, after the measurement that justified one

✅ closed 2026-09-13. `docs/task-archive.md` Part 236's roster item. Ruled *measure first, decide after*,
and it closed in that order.

- **Bound the tool roster BEFORE the model sees it — the model supplies no bound of its own.**

**Outcome: measured, then built** (**D120**, `CHANGELOG.md`). `IToolSelector` with `EmbeddingToolSelector`
shipped and `AddEmbeddingToolSelector` to register it; `ToolLoop` narrows through it and is unchanged when
none is registered. Figures: `docs/memory-measurements.md` §5 (`affordance-roster-catalogue`).

**The item's stated blocker was wrong and cheaply so.** It read *"this grid tops out at seven tools"*; the
FIXTURE holds 42, and the cap was the `hard` difficulty drawing distractors from the gold tool's own
family, which holds seven. `easy` draws from every other family, so catalogue scale was reachable the same
afternoon rather than needing a new corpus.

**What the measurement bought, and why it is a floor.** A model-free embedder reads **81.5%** at 35 options
against 3% chance. It bounds the seam from BELOW twice: argmax, where a selector is scored on recall at a
cut; and the `easy` fixture, whose added options are semantically distant where a real catalogue is a mix.

**Fail-open in three ways** — no selector, a faulting one, an empty result — because the failure that
matters is dropping the tool the request needed. A `Limit` of zero or less narrows nothing, so a
misconfiguration cannot blind the loop.

**One real cost, declared rather than buried:** `ToolLoop`'s constructor gains an optional trailing
parameter, which is binary-breaking. It sits under **Breaking** in the changelog; an overload was refused
because it would pay for a pre-compiled caller that does not exist.

## Part 207 — the STATIC in-process embedder ships; the ONNX half is scoped, not built

✅ closed 2026-09-13 for the static half. `TASKS.md` Part 196's item, ruled the same day. The item stays
open for the TRANSFORMER × CPU package and now carries its scoping.

- **Ship an IN-PROCESS embedder: BOTH CPU cells of the 2×2, as two adapter packages.**

**Outcome: `Lyntai.Embeddings.Static` shipped** (**D121**, `CHANGELOG.md`) — `AddStaticEmbedder(dir)` over a
`model2vec` lookup table, no server, GPU or port. Verified against a real `potion-base-8M`, not only a
fixture.

> **The PACKAGE did not survive the next day** (**D122**): its dependency was priced, the tokenizer written
> instead, and the pieces split by kind — adapter to `Lyntai.Providers.Default`, tokenizer to
> `Lyntai.Core`. `AddStaticEmbedder` and every namespace
> are unchanged. Read the package name above as history; the capability is current.

**The framing improved while building it, and that is the half worth carrying:** the packaging boundary is
**MANAGED against NATIVE**, not static against transformer — `docs/deployment-shapes.md` owns it, and
**D122** owns what it then costs to cross.

**One worry checked rather than assumed.** A `model2vec` export ships a PRUNED vocabulary — 29,528 rows
against the base model's 30,522 — so a table and tokenizer disagreeing about which row an id names would
produce finite, plausible, wrong vectors. `vocab.txt` turned out to be the pruned list, exactly matching the
table, and a live test now pins it because the synthetic fixture structurally cannot.

**A contract pinned that would otherwise be invisible:** CONTENT tokens only, no `[CLS]`/`[SEP]`. Bracketing
would fold two rows into every mean and shift each vector by an amount no smoke test could see.

## Part 208 — the TRANSFORMER x CPU embedder ships, and the CPU column of the 2x2 is complete

✅ closed 2026-09-14. `TASKS.md` Part 196's remaining item, authorised by the 2026-09-13 ruling.

- **Ship the TRANSFORMER × CPU embedder — an ONNX Runtime adapter.**

**Outcome: `Lyntai.Providers.Onnx` shipped** (**D124**, `CHANGELOG.md`) — `AddOnnxEmbedder(dir)`, managed
half only so the app picks CPU / DirectML / CUDA. One package fills BOTH transformer cells of
`docs/deployment-shapes.md`'s 2×2, which had the GPU one down as unbuilt.

**The owner's ruling was MEASURE FIRST, and the measurement changed what the package is for.** Before
building, the reranker hypothesis was tested: ONNX Runtime reproduces `ms-marco-MiniLM-L6-v2`'s published
pair to four decimals where llama.cpp's GGUF ranks it backwards, and an int8 export scores correctly at
23,200,716 B. So the package unblocks `TASKS.md` Part 177 as well as filling this cell
(`docs/memory-measurements.md` §5, `rerank-screen-onnx-runtime`).

**Embedders became providers on the way through.** `IEmbeddingProvider` gives them the `Id`/`IsAvailable`
the LLM and generation seams already had — additive, because adding a base to `IEmbedder` would break every
BYO implementation. **D124** carries why.

**Two things pinned that would otherwise be invisible:** correctness is checked against Python's
`onnxruntime` rather than against plausibility — a wrong pooling mode still returns finite, unit-length,
well-ordered vectors — and the DI registration uses a factory, because `AddSingleton(instance)` does not
dispose a native session.

---

## Part 209 — a vector-collection address could be forgotten ACROSS a task boundary

✅ closed 2026-09-15. `TASKS.md` Part 179's first item, from the D125–D138 design review.

- **Task isolation can be CROSSED: the graph engine's vector-collection address uses a bare `|`.**

**Outcome: `MemoryVectorCollection` now owns the address for every side**, separated by U+001F, so two
different (engine, task, scope) triples cannot name one collection and a task prefix cannot reach a
neighbour. The incident — symptom, the THREE spellings the address actually had, why validating keys was
rejected, and the re-index a deployment owes — is `docs/FIXES.md`, 2026-09-15.

**The reusable half is how the third spelling was found.** Two were obvious (the engine's helper, the seed
source's copy); the third was an inline interpolation on the engine's own similarity-SEARCH path, which
grepping for calls to the helper cannot see, because the sites that BYPASS an owner are the only ones that
can drift. The tests caught it, and only because they were first confirmed to FAIL with the separator
temporarily restored.

---

## Part 210 — the reranker becomes a provider, and the memory policy that uses it moves to Core

✅ closed 2026-09-15. `TASKS.md` Part 179's second item, from the D125–D138 design review.

- **A provider package implements a MEMORY seam, which is the thesis violation itself.**

**Outcome: `ProviderKinds.Score` + `IModelProvider.ScoreAsync` (**D139**).** An HTTP reranker is
`AddHttpProvider(id, o => o.Produces = ProviderKinds.Score)` — no new registration method, no new options
type, no new package, because `Produces` picks the `/v1/rerank` route exactly as it picks `/embeddings`.
The memory half is `ScoringVerificationPolicy` in `Lyntai.Core`, over any backend declaring that kind.

**It collected D130's own prediction verbatim** — *"a reranker is `Produces: [score]` — no new operation,
no new interface, no new family"* — which is the strongest evidence the capability model is right, since
the shape was predicted three days before anything needed it.

**The proof the split worked is in the tests.** The fused class's suite drove every POLICY assertion
through a scripted HTTP handler; the policy's tests now use a fake provider and need no wire at all, and
only the wire-shape tests kept the handler. D115's placement argument was FOOTPRINT ("no new dependency, no
new package"), which answers a packaging question — the layering question was never asked, and its entry
now carries that correction at its head.

---

## Part 211 — the routing action and the media kinds join the taxonomy they were copies of

✅ closed 2026-09-15. `TASKS.md` Part 179's third item, from the D125–D138 design review.

- **Two more instances of the D136 class — one taxonomy under two names.**

**Outcome (**D140**): `GenerationFallbackAction` → `Lyntai.Lifecycle.FallbackAction`, and
`GenerationKinds.Image/Video/Audio/Model3d` → `ProviderKinds.*`.** D136 merged the routing table's KEY and
left its VALUE duplicated; the kinds matched by name AND value, with backends setting one in a request and
the other in their capabilities — adjacent fields of one record.

**The test that separates this from a real distinction: is the difference in the TABLE or the VOCABULARY?**
The two routing policies genuinely differ — `Unsupported` surfaces on one and advances on the other, and
their unmapped defaults differ — and none of that moved. `GenerationInputRoles` is likewise NOT merged: it
says what an input IS TO a generation rather than what a backend produces, and it moved to its own file so
the next reader is not deciding by proximity.

---

## Part 212 — the FuseVerdict constant: a review finding REFUTED, and the comment that invited it

✅ closed 2026-09-15 as a **negative result**. `TASKS.md` Part 179's fourth item.

- **`FuseVerdict` reads a fresh default, not the configured options.**

**Outcome: NOT a defect — the code does exactly what its remark says.** The remark reads *"READ from
`ReciprocalRankFusionOptions` … so the engine and the shipped ranking DEFAULT cannot drift apart"*, and
`new ReciprocalRankFusionOptions().K` is the shipped default, read from the type rather than restated as
`60`. Nothing drifts. No code changed.

**And it should not track a consumer's configured `K` either.** This fuses the RANKING's order with the
VERDICT's — a different pair of signals from the lexical/semantic ones a `ReciprocalRankFusionPolicy`
combines — measured at the shipped constant, and the neighbouring `weight` states the same rule outright
(*"deliberately not a knob, because no run has priced any other value"*).

**What it cost, and what changed instead.** A careful reviewer read "READ from `ReciprocalRankFusionOptions`"
as "read the configured instance", which is a fair reading of an ambiguous sentence sitting two lines above
a `new` expression. The remark now says SHIPPED DEFAULT, says it is deliberately not the consumer's value,
and says why. The finding was worth having: it cost one comment and bought the next reader the answer.

---

## Part 213 — the memory domain roster: a second review finding REFUTED, by the gate that derives it

✅ closed 2026-09-15 as a **negative result**. `TASKS.md` Part 179's fifth item.

- **`CLAUDE.md`'s graph-memory roster says SEVEN domains and the tree has EIGHT.**

**Outcome: SEVEN is correct, and `check-counts` is why we know.** That claim is gated by a counter derived
from the tree whose rule is explicit — *"the seam is what makes a sub-namespace a DOMAIN — `IMemory<X>Policy`
declared in it"* — and `Lyntai.Memory.Seeding`'s seam is `IMemorySeedSource`. Editing the roster to EIGHT
turned the gate RED within a minute, which is the whole argument for having counted claims at all.

**The distinction is real, not bookkeeping.** The seven are pluggable DECISION rules over what the engine
already holds; a seed source PRODUCES the candidates they then decide about. `.Seeding` has the same
file shape — one seam, three implementations, its own options — which is exactly why a careful reader
looking only at the tree concluded it belonged.

**What changed: the sentence, not the number.** It now says the seven are `IMemory*Policy` seams and names
`.Seeding` as deliberately outside, with the reason. Two of Part 179's seven findings were refutations, and
both came from prose that was true and misreadable — the same shape as Part 212.

---

## Part 214 — shared vector arithmetic moves to Core, and a tamper test that tampered with nothing

✅ closed 2026-09-15. `TASKS.md` Part 179's sixth item.

- **Pooling maths is `internal` to the ONNX package and re-implemented by hand next door.**

**Outcome (**D141**): `VectorMath.NormalizeInPlace` in `Lyntai.Core`**, called by both the ONNX adapter and
the model2vec one. The two ship in different packages and adapters never reference each other (**D25**), so
Core was the only home either could reach — the general rule being that an adapter holding
runtime-INDEPENDENT arithmetic has put it one layer too low.

**Half the finding was REFUTED.** The two MEANS are not duplicates: ONNX pools a `[token, width]` tensor
over an attention mask, where including padding shifts every vector by how long the batch's longest text
happened to be; model2vec accumulates lookup-table rows by id, with no mask and no tensor. Merging them
would have needed a flag. Only the L2-normalize was genuinely one function twice, and the split copies had
already cost something measurable: the zero-length NaN guard was ARGUED in one and merely present in the
other.

**A separate defect surfaced on the way and was fixed.** `Tampered_recovery_wrap_throws` replaced the last
two base64 characters of a RANDOM wrap with a constant `"AA"`, so on the runs where the wrap already ended
that way it tampered with nothing and asserted that an untouched envelope throws. It presents as flakiness
and is not — an instance of `TASKS.md` Part 99's watch item with a real root cause. The mutation is now
derived from the input with an `Assert.NotEqual` control; the trap is in `pitfalls.md`.

## Part 215 — ONE small model doing MANY jobs: the sub-100 MB cross-encoder, reached and priced

✅ closed 2026-09-15. `TASKS.md` Part 177, both halves.

- **MEASURE the sub-100 MB cross-encoder that now exists — and give the library a way to reach it.**

**Outcome, reaching it: `AddOnnxCrossEncoder`** (`Lyntai.Providers.Onnx`, commit `c1a62871`) — an
`IModelProvider` producing `ProviderKinds.Score` over `[CLS] q [SEP] d [SEP]`. **It needed no new seam**,
which is the reusable half: `AddMemoryScoringVerification` already selects on that kind (**D139**), so the
bespoke `IMemoryVerificationPolicy` the item assumed was never required. A multi-label head is refused
rather than read at column 0.

**Outcome, pricing it (`docs/memory-measurements.md` §5, `locomo-onnx-sub100mb-n200`): it WORKS and is a
THIRD as good.** +3.0 evidence-hit at 23,200,716 B against `LAMAR-600m`'s +9.0 at 468,393,760 B, of 9.5
reachable, same tree and embedder. The fp32 sibling is identical in every cell, so precision is not the
lever; the 512-token window never bit (0 of 16,000 pairs), so the pre-registered confound is ruled out; it
regresses multi-hop by 5.4 points, which is the row a deployment should read rather than the overall.

**What the item got WRONG**, both already-fixed premises rather than open questions: it assumed a bespoke
policy after opening with "no new API is needed", and its blocker ("no sub-100 MB reranker scores
correctly") was llama.cpp's converter rather than the model class.

**A stale bench control nearly made it unreadable** — the locomo semantic probe still spelled the
pre-U+001F vector-collection address and reported `vectors=0` over a full store. At the head of its own fix
(`docs/FIXES.md`), with the trap that a harness asserting against an internal address IS a spelling of it;
the Windows symlink byte-count trap it also surfaced is in `pitfalls.md`.

## Part 216 — a real annotator DRIFTS, and size is not the lever

✅ closed 2026-09-15. `TASKS.md` Part 65's last item, opened 2026-08-12.

- **Subject drift is bounded but not eliminated, and nothing measures how often a MODEL drifts.**

**Outcome (`docs/archive/memory-measurements-retired.md`, `annotation-drift-three-models`): drift is 41.7%-87.5% across
three local models, and it does NOT fall with size.** 5× the bytes made English worse and Chinese better,
with no monotone relationship and the best English model the worst Chinese one. The failure modes are
OPPOSITE — a small model answers a near-unique handle per fact, a larger one topic-level handles spanning
unrelated clusters — so a prompt fix aimed at one moves the other the wrong way. The instrument is
`node devtools/dev.mjs memory-annotation-drift`; the practical rule landed in `docs/memory.md` (screen the
annotator you intend to ship) and `docs/model-tasks.md` §3 (annotation is no longer a blank cell).

**The item was UNBLOCKED by a re-check, not by anyone acting on it.** It had read "this machine holds
exactly one chat model" since 2026-08-28 while three sat on disk, every one of them already quoted by other
measurements here. **An `env` blocker expires silently**, because nothing fails when an environment grows;
that is now the banner's fourth route an item arrives by.

**What the published CEILING now needs.** `memory-annotation` reports the mechanism with a PERFECT
annotator, and this says a real one reaches a fraction of it — so that figure is a ceiling to read with a
discount rather than a result a deployment inherits.

**The instrument gates itself**, which is the reusable half: drift alone is vacuous (a model answering one
handle for everything drifts 0%), so collapse and empty are reported beside it and a PERFECT self-check arm
must score 0/0/0 or the table is declared broken. It needs no engine, store or recall — drift is a property
of `IMemoryAnnotationPolicy` alone.

## Part 218 — the code-side half of subject linking: all three signals refuted, and a retraction

✅ closed 2026-09-15. `TASKS.md` Part 217, opened and closed the same day, at the owner's direction:
"find a way to improve by CODE rather than purely rely on the model".

- **Price a RECENCY/adjacency channel for subject linking.**

**Outcome: subject linking is MODEL-BOUND.** All three signals entity resolution uses are now priced and
all three fail (`docs/memory-measurements.md` §5). Name similarity and shared fragments move 1 of 6 cells
(`annotation-drift-code-reconciler`); co-occurrence cannot reach a drifted handle, which never appears
alongside its anchor; and recency is `annotation-drift-recency-gap`. **Spend on the annotator, not on
reconciling its output** — now in `docs/memory.md` and `docs/model-tasks.md` §3.

**The recency result is the one to remember, because the naive version of it was spectacular.** Scored on
the consecutive fixture it reads 87.0% → 34.8% drift at no collapse cost, the largest single win in the
memory record. Interleaved one fact apart it buys 8 points and collapses HALF the handle space; seven apart
it makes one model worse. The item was opened refusing to measure it without an interleaved fixture, and
that refusal is what stopped an artifact shipping as a finding.

**It also RETRACTED a headline published hours earlier.** Building the interleaved fixture meant reading
the engine's own call site, which showed the harness had been assembling the annotator's context itself and
assembling a cleaner one — `Recent` per-cluster and unbounded against the engine's global 8, `Known`
unbounded against 24. Drift is worse in five of six cells, and because the bias was worth +24.5 points to
the smallest model and −4.2 to the largest it **inverted the ranking**: "size is not the lever" became "the
2.49 GB model is best in both languages". Both traps are in `pitfalls.md`.

## Part 220 — annotation as `select-from-list`: the fourth and last lever, refused

✅ closed 2026-09-15. `TASKS.md` Part 219, opened and closed the same day.

- **Price annotation as `select-from-list` instead of `extract`.**

**Outcome (`docs/memory-measurements.md` §5, `annotation-shape-select-from-list`): REFUTED, and the shipped
generative shape stands.** Making reuse structural rather than instructed does not reduce drift — it trades
drift for COLLAPSE. `gemma-3-4b-it` answered ONE handle for eight unrelated entities (0.0% drift, 1 of 1
handles collapsed, 8 of 32 facts declined); `qwen2.5-0.5b-instruct` managed four to six handles, three to
five of them spanning clusters, and did not beat the shipped shape. A shorter list does not rescue it.

**The mechanism reproduces a finding this repository already had.** Offered a list and a "none of these",
both models take the list — §3.1's constant-emitter, one seam over.

**This closes the question the owner asked** ("improve by CODE rather than purely rely on the model") for
this seam: all four alternatives to a bigger annotator are now measured and refused — name similarity,
co-occurrence, recency, and the shape. `docs/memory.md` and `docs/model-tasks.md` §3 say so.

**One harness bug, and it is a design rule for any selective seam.** Offering the list when nothing is in
use yet is an ABSORBING STATE — an out-of-range pick is dropped, so no handle is recorded, so the list never
grows: 32 of 32 unlabelled, presenting as "this model cannot do the shape". A selective seam must bootstrap
generatively. In `pitfalls.md`; the figures above are from after the fix.

## Part 221 — full code review of the 2026-09-15 line

✅ closed 2026-09-15. `TASKS.md` Part 221, scheduled by the owner and run before anything else.

- **Review `bfd49190..ca670dd4`, the whole 2026-09-15 line.**

**Outcome: seven findings, all startable, filed as `TASKS.md` Part 222.** Two are defects of SILENCE rather
than of logic — a loud refusal placed under a fail-open consumer (RV1), and a seam whose backend is chosen
by DI registration order while both its siblings can be told (RV2). The rest are a shipped internals door
with a cheaper alternative already in the same csproj, a test whose citation overstates it, an undocumented
divergence between three duplicate-name policies, a judging seam with no cheap-backend lever, and five
one-sentence documentation gaps.

**The six judgement calls it was asked to second-read all stand**, one with a correction: the label-count
check must ALSO run at composition, because `ScoringVerificationPolicy` swallows the exception the refusal
raises. The `JsonExtract` split, the ordinal short-circuit, and omitting `BatchSize` were endorsed as
written. The `SelectingAnnotator` prompt needed nothing — `docs/memory-measurements.md` §5 already carries
the "ONE selective prompt, not a prompt search" disclosure, in the record that owns the measurement rather
than in the archive entry.

**What the review did NOT find, which bounds what the findings mean.** No adapter→adapter edge, no
namespace/folder divergence outside the documented exceptions, no public-surface break (the API baseline
delta is purely additive), and no DI captive dependency. The four observations judged not worth an item are
recorded in Part 229 so they are not re-derived.

## Part 223 — a cross-encoder refused a multi-label export where nothing was listening

✅ closed 2026-09-15. `TASKS.md` Part 222, RV1.

- **RV1 — a multi-label head must be refused at COMPOSITION, where the refusal survives.**

**Outcome: the refusal moved to composition and the shape rule now has ONE spelling.**
`CrossEncoderLogits.ShapeProblem` states it; `CrossEncoderLogits.Read` and the new
`CrossEncoderLogits.ScoreOutput` both ask it, so a graph cannot be refused at one time and accepted at the
other. `OnnxCrossEncoder.FromDirectory` resolves its output through `ScoreOutput` against the graph's
DECLARED `OutputMetadata`. A dynamic label axis states too little to refuse on and is still judged at read
time. Root cause and the mutation check are `docs/FIXES.md`; the reusable trap — **a guard's audibility is a
property of its CALLER** — is `.claude/knowledge/pitfalls.md` §Second doors.

**The sub-question it carried was answered by KEEPING fail-open.** A backend declaring `ProviderKinds.Score`
without serving it stays `NoOpinion`, because that is the seam's contract and is pinned separately; only the
LOG LEVEL moved, to Warning, since a mis-declaration is permanent where a transport blip is not. Audibility
was the defect, never the verdict.

**What it got wrong on the first pass, and the reason the fix is shaped as it is.** The composition check was
written against `InferenceSession` directly — unreachable by any test, so deleting it left the suite green.
That is the same defect the review filed as RV4 against `OnnxRegistrationTests`, reproduced by the hand that
filed it. Taking the DECLARATION rather than the session is what made the mutation check possible.

## Part 224 — the scoring verification seam can name its backend

✅ closed 2026-09-15. `TASKS.md` Part 222, RV2.

- **RV2 — the scoring verification seam cannot NAME its backend, and both its siblings can.**

**Outcome: `ScoringVerificationOptions.ProviderId`, and the reasoning is `docs/DECISIONS.md` D148.**
Additive and defaulted to null, which reproduces today's first-registered-wins exactly, so no existing
deployment moves. A name matching no registered backend — or one that does not declare
`ProviderKinds.Score` — throws where the policy is composed, because reporting `NoOpinion` instead is
indistinguishable from a reranker that simply had no opinion.

**A provider id rather than a `ClientName`, which is the part worth carrying.** The two sibling seams name
an `ILlmClientFactory` client because a judge is ROUTED and inherits candidates, fallback and governance. A
scoring backend is not routed at all — it is picked by what it `Produces` and called directly — so the only
thing to name is `IModelProvider.Id`, and reusing `ClientName` would have implied a routing story that does
not exist.

**Why it was reachable at all is D139**, not an oversight: *the declaration is the wiring*, so a
cross-encoder registered for a tool selector or a ranking policy became the memory verifier as a side effect
of existing. The option is the cost of that design, not a correction to it.

## Part 225 — the bench reaches one internal address by a compile-LINK, not an internals door

✅ closed 2026-09-15. `TASKS.md` Part 222, RV3.

- **RV3 — `InternalsVisibleTo(Lyntai.Benchmarks)` ships on a published assembly for two static methods.**

**Outcome: the grant is removed and `bench/Lyntai.Benchmarks` compile-links `MemoryVectorCollection.cs`.**
Same source file, so the one-spelling guarantee that motivated the door is untouched; the door is not. That
csproj already linked three files for this exact reason, so the mechanism was sitting four lines away.
`Lyntai.Tests` keeps its grant — it must reach what it gates, and that trade is worth making once.

**What made it worth undoing rather than tolerating.** `Lyntai.Core` is published and NOT strong-named, so
`InternalsVisibleTo` matches on assembly NAME alone and ships in the nupkg: anything built under that name
reads every internal in Core. Bought for two static string-composing methods. The correction is written at
the HEAD of the `docs/FIXES.md` entry that introduced it, because a reader arrives inside that entry from a
grep and its **Fix.** paragraph now describes a mechanism that is gone.

**No changelog line, deliberately.** It changes no public API and no runtime behaviour — a consumer could
only have depended on it by naming their assembly `Lyntai.Benchmarks`. Recorded so the omission is not read
as one.

## Part 226 — the ONNX registration is ONE call site, and therefore testable

✅ closed 2026-09-15. `TASKS.md` Part 222, RV4.

- **RV4 — `OnnxRegistrationTests` pins the RULE; the comment citing it claims the CALL SITE.**

**Outcome: both builder calls go through `OnnxBuilderExtensions.RegisterOwned`, and `OnnxOwnershipTests`
asserts the registration they really perform.** A tracking fake plus a real container, so it needs no model
on disk; a theory covers both the embedding and the plain path. Mutation-checked — rewriting `RegisterOwned`
to `AddSingleton(instance)`, the "tidy-up" the doc warns about, fails both theory cases.

**The two fixes are the same fix, which is the part worth carrying.** `pitfalls.md` already prescribes ONE
call site for a decision that was copied (the `MemoryEngineBuilder` entry), on the grounds that a second
copy drifts. Collapsing the copies is also what made the decision reachable by a test — the comment had
been citing `OnnxRegistrationTests`, which proves the DI premise against a hand-rolled fake and could not
see either builder call. That claim is now corrected in place rather than deleted, since the premise is
still worth pinning.

**The review filed this and then reproduced it**, hours later, writing the composition check of Part 223
against `InferenceSession`. Recorded because the lesson is not "remember to test the call site" — it is that
a decision welded to a native handle is unreachable by construction, and the tell is that you are about to
assert the rule beside the code instead of on it.

## Part 227 — a duplicate NAME follows two rules, and now says which

✅ closed 2026-09-15. `TASKS.md` Part 222, RV5.

- **RV5 — one hazard, three duplicate-name policies, and the divergence is written down nowhere.**

**Outcome: documentation only — `.claude/knowledge/extending-lyntai.md` opens with the two rules and a
table of which seams are under each.** THROW where the name is an address a caller uses
(`CompositeMemoryEngine` members, `AddLlmClient` names); first-wins where the collection is a fallback list
the router walks (`IModelProvider` ids, `ITool` names, `IJobHandler` types). Both were correct; what was
missing is that all five justified themselves with the SAME sentence and reached opposite conclusions, so a
reader who learned the rule from one seam got the other wrong.

**Nothing was changed in code, deliberately.** `LlmRouter`'s first-wins is load-bearing — the lookup folds
case on purpose, and the pooling and cooldown paths key on the same id — so refusing a duplicate would
reject registrations that are already merged one step earlier. The entry says so, to stop the next reader
"fixing" it.

**The concrete cost is named rather than left general**: give every `*Options.Id` a distinct value per
registration. Two `AddOnnxCrossEncoder` calls on the default id load two models, and the second is invisible
to the router and a coin-flip for `AddMemoryScoringVerification` unless `ProviderId` names one (**D148**).

## Part 228 — REFUTED: the pairwise judge CAN be pointed at a cheap backend, and always could

✅ closed 2026-09-15. `TASKS.md` Part 222, RV6.

- **RV6 — `IPairwiseComparer` is the one judging seam with no way to name a cheap backend.**

**Outcome: the premise was WRONG and no API was added.** `docs/model-tasks.md` §5 already prescribes the
route — resolve `ILlmClientFactory`, ask it for the name you want, hand the client to
`LlmPairwiseComparer`'s public constructor; the container registration is try-add, so yours wins. The
asymmetry with the two `ClientName` seams is deliberate and §5 names the distinguishing property: those two
also suppress reasoning on the request, worth ~25 s against ~1.5 s per judgement.

**What was actually missing was evidence and a pointer, and both shipped.** §5's claim had no test, which is
how a documented path stops being wired (`pitfalls.md`); there is now one driving it end to end through a
real container, with a positive control proving the unconfigured case really does run on the app's default
backend. The type's own doc had no reference to §5, so a reader of `LlmPairwiseComparer` could not find the
answer from where the question arises.

**Worth carrying: the review read the CODE and not the model-task inventory.** A finding of the form "seam X
cannot be configured" is answerable from `docs/model-tasks.md` §1's *named client* column, which had this
one filed as `composition root` the whole time. Check that table before filing another.

## Part 229 — the five documentation gaps, and the four observations the review REFUSED to file

✅ closed 2026-09-15. `TASKS.md` Part 222, RV7 — the last of that Part, which is now empty and removed.

- **RV7 — five documentation gaps the review found, each a sentence or two.**

**Outcome: all five landed.** The batched ceiling on `IModelProvider.ScoreAsync` and `OnnxCrossEncoder`
(the caller owns the list size; no `BatchSize` knob, deliberately); `JsonExtract`'s lenient/strict postures
stated where the frozen NAMES cannot carry them; that scan's comment-blindness; `EndorseCount` trimmed to
the rule with `docs/memory.md` holding the mechanism; and `CLAUDE.md`'s namespace map admitting the one
namespace Core does not own alone.

**One of the five became a test instead of a sentence.** The claim that a block comment containing `}` ends
extraction early was written, then pinned in `JsonExtractTests` with the no-brace control beside it — an
unverified caveat is worth no more than an absent one, and this one was inferred from reading rather than
observed.

**The four observations Part 222 judged NOT worth an item**, relocated here so Part 221's pointer resolves
and nobody re-derives them: `OnnxGraph.Pad` is unreachable without a model but the tokenizer guarantees its
three arrays are one length, so there is no route in; `SentenceTransformerConfig` is a bi-encoder name
serving a cross-encoder for one field, and its call site already says why; `Model2VecProvider` ships publicly
from `Lyntai.Providers.Basic` into Core's `Lyntai.Embeddings`, a real inconsistency frozen by **D70** and
now merely findable; and the eager `InferenceSession` leaks if a LATER composition step throws, which is
named on the builder doc because loading lazily would trade a loud startup failure for a quiet one.

## Part 231 — the two governance domains get the cross-backend contract every other domain had

✅ closed 2026-09-15. `TASKS.md` Part 230, GOV1.

- **GOV1 — the two GOVERNANCE domains have three implementations each and no cross-backend contract.**

**Outcome: `UsageTrackerContract` (9 facts) and `ResponseCacheContract` (5), wired to InMemory, SQLite and
Postgres, and both added to `PostgresContractCoverageTests`'s roster** so the Postgres leg is structural
rather than remembered. Two table-wide usage facts — the global total and reset-everything — are excluded
there by name with the reason, because on a shared container they read and delete other tests' rows.

**The tracker half found a real asymmetry; the cache half found none.** Postgres asserted a strict SUBSET of
SQLite's tracker behaviour: no global total, no unrecorded-consumer read, and — the sharp one — nothing
checking that `ResetAsync(consumer)` leaves the OTHER consumers intact, so a reset that dropped the whole
table would have passed. `PostgresUsageTracker` scopes its `DELETE` correctly, so this was LATENT; what was
missing was the mechanism keeping it that way on a domain where drift means a budget cap stops binding and
`BudgetedLlmClient` stops refusing. The cache, by contrast, already covered the same four behaviours on all
three backends — recorded so this is not read as evidence it had drifted.

**Mutation-checked on the gate, not just the facts**: deleting one Postgres delegator failed
`PostgresContractCoverageTests` naming the exact missing fact.

**What stayed per-backend, and why that is the boundary**: the cache's size-cap trim is set at CONSTRUCTION
and needs a far-future clock on the shared container, and "a fresh handle reads what another wrote" is
meaningless where there is only one handle. Neither is portable, so each suite states its own.

## Part 232 — a policy seam at the memory ROOT is no longer invisible to the gate that counts domains

✅ closed 2026-09-15. `TASKS.md` Part 230, DOM1.

- **DOM1 — the memory-domain RULE and the gate that counts domains disagree about the root.**

**Outcome: `countMemoryDomains` now counts an UNEXEMPTED root-level `IMemory*Policy`**, so one raises the
number and fails `check-counts` against every document saying seven. Proven by probe: a throwaway root seam
took the count to 8 and the gate named the claim. `IMemoryRemovalPolicy` is the one recorded exemption, in
`ROOT_MEMORY_POLICY_EXEMPTIONS` with its reason, and a guard test fails if that entry stops matching.

**The two rules had agreed by accident.** `CLAUDE.md` derives a domain from the seam's NAME; the counter
derived it from a seam in a SUB-namespace, and a policy declared at the root matched neither. This gate's
own reason for existing is that "two public seams sat outside the documented domain list on the eve of the
3.0 freeze" — it was built for this defect class and was blind to this variant.

**No namespace moved, and could not have.** Removal is a BLEND concern — which members a forget or prune
visits (**D72**) — rather than a stage of the decay pipeline the seven describe, and the namespace is public
and frozen (**D70**) either way. `CLAUDE.md` now says that where the SEVEN claim is made, so the seam stops
reading as a missing eighth domain.

## Part 233 — `TASKS.md` Part 109: LoCoMo says the shipped ranking defaults lose to plain cosine

✅ closed 2026-09-16 as part of `TASKS.md` Part 233, BL1. Opened 2026-08-29 by Part 110; retired holding
**zero** open checkboxes, having carried 49 lines of closure notes.

**The thread, and where each half landed.** It asked why defaults read 11.0% evidence-hit@20 against plain
cosine's 80.5% on a uniform-history workload. Ranking closed as Part 113 (traversal carries the arm;
`HopWeight = 0` costs 23 points). The QA half ran as Part 115 and found **D98**. Three harness defects moved
every figure it opened with — question isolation alone took defaults 31.0% → 54.5% (Part 118). The QA
widening closed as Part 200, centering as Part 201 by REFUTATION, completeness as Part 202.

**What it leaves standing**, since an empty Part reads as a live home for a question and that is what kept
it cited: the residual gap is the DESIGN, not a defect, and no arm measured has closed it.
`docs/memory-measurements.md` §5 owns every figure.

**Its "remaining half" had closed and the citations did not notice** — two records still called a second
READER "Part 109's remaining half" after Part 200 ran both halves. That stale pair is what BL1 predicted an
empty Part would produce, and is why the retirement is a repoint rather than a delete.

## Part 234 — `TASKS.md` Part 116: the n-shot WALK, and the surface D100 opened

✅ closed 2026-09-16 as part of `TASKS.md` Part 233, BL1. Opened 2026-08-29; retired holding **zero** open
checkboxes over 36 lines.

**The thread.** **D100** reframed the engine as a WALK rather than a single top-k, and this Part tracked
what that opened. The n-shot SURFACE shipped as Part 120 (**D102**, `MemoryWalk.WalkAsync`), the write-back
collapse as Part 117 (**D101**), LoCoMo contamination as Part 118, the expansion-floor sweep as Part 123,
and the last three LongMemEval shot curves as Part 188.

**The durable finding is not a curve.** *Expand once* holds on all six classes — shot 3 is worth exactly
zero — and `single-session-user` is FLAT outright at 82.8% while the walk returns 7× the characters. Plain
cosine wins all three of the last classes measured, and `single-session-preference` is the widest gap this
record holds: **30.0% against 73.3%** at the same k, with no judge or reranker in the loop for any cell.
`docs/memory-measurements.md` §5 owns the figures.

## Part 235 — `TASKS.md` Part 128: the retrieval gap is RANKING OUT candidates the engine already holds

✅ closed 2026-09-16 as part of `TASKS.md` Part 233, BL1. Opened 2026-08-31; retired holding **zero** open
checkboxes over 138 lines — the largest of the four.

**The thread.** Three LoCoMo ladders run at the owner's direction after "the memory system performance is
not good enough". **D59** decomposed the misses — 100% reachable-but-outranked, 0% unreachable — so the
edges were never the problem. Per-source fusion closed it as Part 131 (**D103**): the same arm reads
**83.0%** fused against cosine's 80.5%. The real judge closed as Part 143 (a 4B judge SPENDS 10.5 points
where a perfect one gains 9.5 — the seam has a capability FLOOR), multi-hop as Part 139 by refuting its own
premise twice, fusion as Part 151 (**D105**), the reader-facing check as Part 191, the frontier as Part 187
(no knee), `HeadlineChars` as Part 170 (**D108**), and seam-`Model` as Part 205 (**D119**).

**Two dead directions, recorded so nobody re-runs them:** weight-tuning is retired (semantic candidates are
outranked by CONSTRUCTION when a rank position and a cosine share one field), and preserving the cosine
MAGNITUDE is not the fix.

**One stale claim closes with it:** `model-tasks.md` called the `Model`-precedence question "still open
here" after **D119** settled it by KEEPING the precedence.

## Part 236 — `TASKS.md` Part 178: a DECISION system on a small model

✅ closed 2026-09-16 as part of `TASKS.md` Part 233, BL1. Opened 2026-09-12 at the owner's direction;
retired holding **zero** open checkboxes over 72 lines.

**The thread.** `docs/model-tasks.md` §1–§3 is its brief. Every item closed inside two days: the shape
comparison as Parts 192–193, per-option scores as Part 204 (**D118**), the tool roster as Part 206
(**D120**, `IToolSelector` + `EmbeddingToolSelector`), native transport as Part 197, false calls as Part
198, and fallback visibility as Part 203 (**D117**).

**The finding that governs the next decision seam.** The winning SHAPE inverts with model size — at
2,489,757,856 B one `select-from-list` call beats N `score-a-pair` calls at every length (`p<0.0001`), and
at 806,058,240 B it loses, because the small model stops choosing and emits a CONSTANT. **Pick the shape
from the size, never in advance.** And the arm to actually reach for is neither: a **468,393,760 B**
cross-encoder doing the scorer shape in ONE round trip matches the 5.3× larger instruct model at three
options and pulls ahead as the list grows — the only arm flat in N.

## Part 237 — a full-tree review: what a nine-decision day left behind, and the two gates that would have caught it

✅ closed 2026-09-16. A code-design + documentation review at the owner's direction, not a filed task.

**The finding that organises the rest: D140–D149 landed in one day, the code sweep was complete and the
PROSE sweep was not.** `src/*.csproj` descriptions were correct while `CLAUDE.md`, the README status
headline, `TASKS.md`'s goal line, `docs/AOT.md` and two shipped XML docs still advertised the
`Microsoft.Extensions.AI` bridge **D146** had deleted. `src/Directory.Packages.props` still declared it,
with a comment claiming NuGet unifies the transitive copy upward — measured against `project.assets.json`,
transitive pinning is off and the restore resolves MCP's own 10.5.2. The README said twelve packages
against eleven, in a phrasing `check-counts` could not see.

**Two gates, both measured before built** (`docs/GATES.md` §Writing a new gate) — details in that file:
`check-tautology` (6 defects / 0 false positives; validated RED against `git show HEAD:` copies, which
caught a duplicate-report bug in its own first version), and `check-backlog`'s empty-`## Part` rule (BL2).
`check-links`' Part half reached the CODE tier, where a stale scope note had excluded it: re-measured at
**150 citations across 73 files, 88 of them dead**.

**Three things the review REFUSED**, a negative result being the deliverable: widening the
`Providers.Default` rule (2 true against 16 false — the two sites fixed by hand), the noun form of the
MEAI rule (it fires on **D123**'s own heading), and any baseline claim from a Docker-down run — discharged
the same day at `3820 / 3853 / 33`, Part 239.

**Detail lives where it belongs**: the rename-collapse incident in `docs/FIXES.md`; the document
retirements in **D149**; five traps in `.claude/knowledge/pitfalls.md`; the gate descriptions in
`docs/GATES.md`; the five refactored methods and the dead `GenerationRouter` branch in `CHANGELOG.md`.

## Part 238 — the backlog's own accumulation, retired and then GATED

✅ closed 2026-09-16. `TASKS.md` Part 233, both items — opened 2026-09-15 by the owner asking why 736
lines held 8 items.

- **BL1 — retire the four Parts that hold no open work, and repoint what cites them.**
- **BL2 — `check-backlog` must fail a `## Part` that holds no open checkbox.**

**Outcome: `TASKS.md` went 760 → ~480 lines**, and the accumulation is now a gate rather than a habit.
Parts 109/116/128/178 are `docs/task-archive.md` Parts 233–236, one per thread. `check-backlog` fails a
`## Part` heading with zero open checkboxes; a heading that is not `## Part <n>` is invisible to it, which
is what lets a retirement leave a pointer behind without tripping the rule it just satisfied.

**BL1 estimated "19+ inbound references" and there were 96.** The gap is the finding: most citations are in
`bench/` and `devtools/` comments naming the thread an instrument belongs to, and **only 20 of the 96 were
ever visible to a gate** — `check-links` skipped the Part half on code entirely, and reads no archive at
all. That measurement is what put the Part half on the code tier (`docs/GATES.md`), where it immediately
found **88 more** dead references that had accumulated over every archiving since.

**BL1's stated premise was wrong and its conclusion survived.** It said all four numbers COLLIDE in the
archive; only 178 does — 109, 116 and 128 are gaps. They could not keep their numbers anyway, because the
archive allocates in LANDING order. **The real trap is the other shape:** `TASKS.md` Part 69's
`NeutralSaliencePolicy` citations belong to archive Part **71**, while archive Part 69 exists and is about
the embedder — a blind renumber would have resolved, gone green, and sent every reader to the wrong entry.

## Part 239 — the follow-on: an attestation withheld, and three items that were never blocked

✅ closed 2026-09-16, at the owner's direction after `docs/task-archive.md` Part 237. Not a filed task —
it began as two loose ends that Part 237 named and the owner asked to close.

**The attestation.** Part 237 refused to re-attest the baseline from a Docker-down run whose arithmetic
reconciled perfectly. Docker up, `verify` green on all 24 gates: **3820 / 3853 / 33** at `a8819277`, +3 on
the previous attestation (`DeclaredDeliveryIsBackedTests`), skip roster unmoved. **The withheld run is
worth as much as the taken one** — it is the concrete case for why that line takes a measurement, and
`CLAUDE.md` now carries it.

**Three items were never blocked, and the owner refuted the framing twice.** The first challenge —
*"verify properly rather than just call it blocked"* — found CLI12 (`@openai/codex` 0.154.0 is on npm with
a `win32-x64` binary) and GEN-VERIFY's `sd-cli` half (a 17.1 MB public zip) were both one download away,
which `task-lifecycle.md` calls a STEP in as many words. GEN6 moved to `decision-only`, the state's first
occupant, because its `env` half was contingent on the ruling rather than independent of it.

**The second challenge — "we should not only focus on fal" — found the bigger one.** THREE surfaces are
documented-not-measured and only fal needs a vendor; ComfyUI is self-hosted, free to probe, declares both
Image and Video, and was named in no summary sentence anywhere. It had survived two passes, **including
the pass that split the item**, because the split followed the axis the NAME suggested.

**What generalises is filed, not summarised here**: the re-check procedure in `.claude/rules/task-lifecycle.md`
(a negative re-check is evidence only of the question it asked), and the framing trap in
`.claude/knowledge/pitfalls.md` (an item named after its most expensive instance hides the cheapest, and
the reader who splits it inherits that framing). Startable set: 3, from 0.

## Part 240 — the nine-decision day's THIRD sweep of residue, in the tiers no prose gate reads

✅ closed 2026-09-16, at the owner's direction. Not a filed task — a documentation-drift pass over the same
D139–D149 window `docs/task-archive.md` Part 237 swept, asked of the tiers that pass did not scan.

**The finding that organises the rest: Part 237 swept `.md` and `.cs`, and the residue that survived is in
neither.** A published package id in `devtools/nuget-unlist.mjs` (`docs/FIXES.md`, and the trap in
`.claude/knowledge/pitfalls.md`) and FOUR `*.csproj` comments — the bundle still advertising the deleted
MEAI bridge, `Providers.Basic` calling itself "the DEFAULT set" with its deleted dependency's
justification orphaned onto the survivor, `Providers.Onnx` naming `Providers.Default`, and a bench note
listing `ExtensionsAi`. Part 237 had recorded *"`src/*.csproj` descriptions were correct"*, which was true
of the `<Description>` elements and false of the comments around them.

**Two gates measured, one widened and one refused.** `retiredTerms`' D70 pattern demanded a VERB and an
uppercase spelling, so the README's package table cell — `**Experimental.**`, in the file a consumer reads
first — matched nothing for a month in a document that gate does scan; widened at 1 true / 1 false (**D67**
takes `drift-ok`) and proven RED against the pre-fix line. Scanning `*.csproj` for retired vocabulary is
REFUSED: 0 hits over 18 files, so the four defects above are pattern misses, not scope misses.

**`CLAUDE.md` contradicted itself about the Postgres leg** — "+204 skipped is the Postgres leg" eleven lines
above "**The Postgres leg is 195 tests**… the quantity that carries forward". Re-measured off this session's
Docker-down run (`3616 / 3853 / 237`): it is 204, and it GROWS with the tree, so the DERIVATION carries
forward and the number does not.

## Part 241 — the duplicated commentary in the two SQL adapters, relocated to its owners

✅ closed 2026-09-16, at the owner's direction after `docs/task-archive.md` Part 240. Not a filed task.

**Measured first, which redirected the pass.** Duplication in `src/` is one axis — **380 of 397 cross-file
duplicated 8-line blocks are the SQLite↔Postgres pair**, and `Lyntai.Core` is effectively clean — but the
CODE half is already answered by `.claude/knowledge/storage.md` §Don't "dedup", and Core takes no database
driver, so the plumbing has nowhere to go. The PROSE half had never been looked at; the measurement and the
rule now live in that same section.

**Outcome over two rounds: 431 → 365 comment lines, identical 119 → 84, near-duplicate 96 → 82**, each
relocated rule landing on the thing that owns it — `MemoryNodeRow`, `MemorySignals.Salience`,
`MemoryEvictionPolicy.TracksAccess`, `MemoryPositionRow`, `MemoryReviewLogPacing`, and the contract members
`IMemoryGraphStore.{UpsertAsync,TouchAsync,LinkManyAsync,SeedAsync}`, `IJobStore.{ListAsync,ReportStepAsync}`,
`ITraceStore`, `IScoreStore`, `ICuratedMemoryStore.UpdateAsync`. **Round two was mostly DELETION**: the owner
already held the rule in most cases, so the second copy went without anything having to be written. Several
were CONTRACT rules living only inside two concrete backends, where a BYO store never looks, so this closed
gaps rather than only shortening files. **D150** takes the Governance-guard argument; the Dapper
process-global type-handler registry is now a trap in `.claude/knowledge/sql-storage.md`.

**§Don't "dedup" was itself stale**: it named `JobStoreSql` as "the one thing that IS shared" after four more
had joined it, so a reader was told to re-derive an extraction that already exists.

**Deliberately NOT deduplicated:** the `Use*Storage` XML docs, ~34 identical lines. Both are public surfaces
and a consumer sees only one, so that is the contract working rather than drift.

## Part 242 — release readiness: the release gate had not run, and it had not worked

✅ closed 2026-09-17, at the owner's direction — the framing that reorganised the session. The review was
not tidying; it was getting the tree ready to cut a release.

**The release gate was broken and nothing could have said so.** `consumer-smoke` — the only check that
compiles a fresh app against the PACKAGES — failed with four compile errors, its consumer fixture never
having been updated through the D125–D147 renames. Fixed against the shipped API baselines and green end to
end. Incident in `docs/FIXES.md`; the general shape in `.claude/knowledge/pitfalls.md`; `docs/GATES.md` now
states the cost of being outside `verify`, which it previously did not.

**A live release note said a package was renamed to itself**, with a refusal sentence naming the name that
shipped — both halves of one rename entry rewritten by the same sweep. `check-tautology` was green: its four
patterns are CONTRAST joiners, and a rename entry is written old-then-new, so the shape most exposed to a
rename campaign was the one it could not see. Two patterns added, measured at 1 true / 0 false over 811
files and driven RED against the real pre-fix file (`docs/GATES.md`).

**Two results that stop the next session re-deriving them.** The next release is a MAJOR — `## Unreleased`
holds 36 Breaking entries — and the deferred unlisting happens after it ships. **A separate migration guide
is REFUSED**: 24 of those entries carry an explicit old → new mapping and the other 12 are source-compatible
widenings that state their own compile-time consequence, so the Breaking section IS the migration path, on
the standard **D149** used to untrack the last guide.

**Baseline re-attested with Docker up**: `3820 / 3853 / 33` at `aae8cbcb`, unchanged across the session.

## Part 243 — `check-decision-claims` widened over the band nothing re-checked

✅ closed 2026-09-17, at the owner's direction, following `docs/task-archive.md` Part 242.

**The gap: 10 machine-checked claims against 150 decisions, and none of them in the D125–D147 band** —
nine decisions that landed in one day and reshaped the provider layer, shipping in the next MAJOR. Three
added, each verified by hand first and each chosen because its violation is SILENT: **D25** (a third-party
dependency in `Lyntai.Core`), **D127** (only `Id` and `Capabilities` required of an `IModelProvider`), and
**D129** (nothing outside `Core/Embeddings/` implements `IEmbedder`). 13 claims, all green.

**Validated RED twice over**: synthesized fixtures for the patterns, and then the REAL files mutated in a
temp copy — one operation's `=>` removed from `IModelProvider`, one off-band `PackageReference` added to
Core — which is the proof a fixture cannot give. `docs/GATES.md` carries what each covers.

**The finding worth carrying is about the predicate, not the decisions.** The first D127 predicate reported
ZERO required members on an interface that has two: it merged each property into the next member's chunk,
so the first `=>` made the whole run look defaulted. It was green, plausible, and would have stayed green
over the defect it exists to catch. A red case proves the pattern; only a POSITIVE CONTROL proves the gate
was looking at anything — and this gate's own header already said a predicate nobody checked is a second
unverified claim.

## Part 244 — `IEmbedder` removed: an embedder is a capability, not a front door

✅ closed 2026-09-17. `TASKS.md` Part 100, opened and closed the same day — **D151** recorded the decision
first at the owner's direction, then the change landed.

**The argument is D151's; what the work cost is this.** 12 entries off the frozen surface (the interface,
two extension helpers, four `Add*` overloads, four public constructors), 19 source files, 33 test files,
the bench doubles and the playground. `RoutedEmbedder` became `EmbeddingRouting` — an internal helper
keeping D129's capability filter and failover, which were the substance; only the type wrapping them went.
The four consumers take `IEnumerable<IModelProvider>`, exactly as `ScoringVerificationPolicy` already did.

**Bring-your-own needed nothing new.** `AddEmbeddingProvider(factory)` was already public, so the route
D151 describes existed before the entry was written — the removal took a seam away and added no
replacement.

**Two gate findings, both about gates this session had just built.** The **D129 claim went vacuous the
moment its subject did**: `check-decision-claims` would have reported it green for ever over a rule with
nothing left to break, which is worse than not having it (`docs/GATES.md`). And a broad `IEmbedder` prose
ban measured **102 hits across ten documents, 47 in `docs/DECISIONS.md`** — entries accurate by naming what
they were about — so the registry took the CALL form instead, at 1 hit against 0 false, and the identifier
half stayed on `retiredApiNames` where it actually stops the type returning.

**No test was lost**: 3853 total before and after, and the four failures the change produced were all
assertions about the deleted seam, each repointed at the question it was really asking.

## Part 245 — a five-dimension release review, and the regression it caught in work committed hours earlier

✅ closed 2026-09-17, at the owner's direction: a full code-and-docs review before cutting the major,
run as five parallel reviews — test integrity, public surface, structure/boundaries, maintained docs,
release mechanics.

**The finding that justified the pass: D151 broke bring-your-own embedding**, and `verify` was green over
it because the one test covering the route had both arms rewritten into the same call. A test that cannot
fail independently is the failure mode this repository builds gates against, and here it hid a shipped
defect for the length of a session. Incident in `docs/FIXES.md`.

**What the review changed immediately**, beyond that fix: the orphaned `Lyntai.Embeddings` namespace root
(`TASKS.md` Part 101), `CLAUDE.md`'s namespace map — which listed a Core namespace that no longer exists
and undercounted shared namespaces by two — and `AddEmbeddingProvider`'s shipped XML doc, which pointed at
an `Add…Embedder` convention D132 retired.

**What it found and did NOT change** is `TASKS.md` Part 102, one decidable item each — filed rather than
fixed because each is a decision rather than a defect: the cross-encoder's names (`AddOnnxCrossEncoder` / `OnnxCrossEncoder`, the one backend D137/D138
missed), `HttpDialect` as a closed enum where a DI seam belongs, `AddProvider` versus
`AddEmbeddingProvider` as a silent mis-wiring trap, four surface changes since v3.1.0 that no changelog
entry announces, and a `### Breaking` section carrying nine additive entries.

**The reusable half is REVIEW SHAPE, not embeddings.** Each finding came from asking a different question
of one tree, and none would have surfaced from the others — the regression was invisible to four of the
five, because only the reviewer told to assume a green suite hides weakened tests looked for arms that had
become identical.

## Part 246 — the role word leaves PROVIDER names, and stops there (2026-09-17)

**Closes `TASKS.md` Part 102's REL4 and all of Part 101 (NS1)** — filed as two unrelated items, resolved as
one decision (**D152**). The backlog framed REL4 as a mis-wiring trap and NS1 as a stray namespace; both are
the same thing, which is that **D151** removed the embedder INTERFACE and left the word on the names around
it. Detail and the alternatives that lost are in D152; the migration table is in `CHANGELOG.md`.

**REL4's four listed options were all worse than a fifth nobody had written down.** Each — a distinct
parameter type, an analyzer, a startup warning, louder docs — accepted that a second registration method had
to exist. `AddProvider(factory, declares)` removed the need. **An options list inherited from a review is a
starting point, not a menu.**

**It took THREE readings to land, and only the last one was derived from the code.** The first retired the
word everywhere; the second pulled back to "the vendors put it on the operation"; the third — prompted by a
reader refusing the appeal to convention — read `Produces` and got the rule that held: the NOUN is the kind
(`Vector`), the VERB is the call (`Embed`). Each earlier reading was right about the cases it had looked at
and silently wrong elsewhere, which is why a review caught residue both times.

**The reusable half is in `.claude/knowledge/pitfalls.md`** §Environment / tooling — one trap for the blind
token sweep that rewrote prose and a user-facing error string, one for taking a rename's SCOPE from
convention instead of from your own model.

**A review also caught new public surface with no test**: `AddProvider<T>(declares)` had none, and the test
claiming to cover it called the factory overload twice — the same collapsed-arms defect the file's own
comment records from D151, reintroduced within the change that quoted it.

## Part 247 — the MEDIA call shape is `Media*`, in `Lyntai.Inference` (D154 NS-3b)

✅ done 2026-09-18 — **Outcome:** `Generation{Request,Result,Chunk,Usage,Artifact,Input,InputRoles}` →
`Media{Request,Response,Chunk,Usage,Artifact,Input,InputRoles}`, moved out of `Lyntai.Generation` into
`Lyntai.Inference` beside the text, vector and score shapes. One rewrite per file: 664 occurrences over 66
files, plus five `git mv`s and two splits (`MediaInput`, `MediaUsage` got their own files, matching the
`Text*` layout). `GenerationResult` → `MediaResponse` closes the last name disagreeing with
`dotnet-package-layout.md` §Naming. Both `retiredTerms` and `retiredApiNames` gained an entry — the SURFACE
half also backfills NS-3a, which had only registered the prose half. Detail in `CHANGELOG.md` §Unreleased.

**The prefix check that NS-3a's trap demands was run and came back clean** — all seven types are read only
by the media domain and by the shared seam (`IModelProvider`, `LyntaiDiagnostics`), which is the argument
for moving them rather than against it. What KEPT the word is the finding: the domain machinery
(`GenerationRouter`, `GenerationPipeline`, `IGenerationJobProvider`, the media tools) and the telemetry
names, which are a consumer's subscription string rather than a type.

**Left for the step that decides `Lyntai.Generation`'s residual membership:** the root namespace now holds
exactly two types, `IGenerationJobProvider` and the internal `GenerationJson`. A seam whose whole signature
is `Lyntai.Inference` types sitting alone under a domain root is the same shape D153 used to justify
`IVectorProvider`'s home.

- **NS-3b — the MEDIA call shape: rename AND move in one pass.**

## Part 248 — the text FRONT DOOR is `ITextClient`, and `Lyntai.Llm` is gone (D154 NS-4, carrying NS-2)

✅ done 2026-09-18 — **Outcome:** `ILlmClient`/`LlmClient`/`ILlmRouter`/`LlmRouter` and their factories,
builder, registration and five decorators became `Text*`; `Lyntai.Llm{,.Routing,.Caching,.Budgeting,
.RateLimiting,.Cli}` folded into `Lyntai.Inference{,.Caching,.Budgeting,.RateLimiting,.Cli}`, with Routing
flattened into the root because `RoutingPolicy` and `DeadHostTracker` were already there. 782 occurrences
over 224 files. NS-2 closed inside it, as its own refutation required. Detail in `CHANGELOG.md` §Unreleased.

**The rename has a BOUNDARY, and it is the deliverable a later sweep needs:** `Llm` is retired as a
call-shape and front-door prefix only. It stays live where it means *"asks a language model"* —
`LlmScorerBase`, `LlmPairwiseComparer`, the two `LlmMemory*Policy` types, and `IScorer.IsLlm`, which is also
the `is_llm` COLUMN in both SQL backends and the `"llm"` score group. Renaming the types alone would split
one vocabulary across two words and strand the persisted half.

**Three defects the move surfaced, none of which any gate could see beforehand:** `check-decision-claims`
had a hardcoded `src/Lyntai.Core/Llm` root that would have scanned NOTHING and reported clean — the SECOND
time that function has been broken this way by a directory move, now commented in place; a `<see cref>`
written `Llm.Cli.…` rather than fully qualified, which a `Lyntai.Llm` pattern cannot match; and three sites
naming `LlmRoutingPolicy`, a type that has never existed — `RoutingPolicy` is the SHARED default table, not
the text one, which is why NS-4 left its name alone.

- **NS-4 — the front door: `ILlmClient` → `ITextClient`.**
- **NS-2 — the governance sub-namespaces move WITH the front door, not before it.**

## Part 249 — the media router joins its peer: `GenerationRouter` → `MediaRouter` (D154, the spec's step 5)

✅ done 2026-09-18 — **Outcome:** the media router family moved to `Lyntai.Inference` as `Media*` —
`IMediaRouter`, `MediaRouter`, `IMediaRouterFactory`/`MediaRouterFactory`, `BudgetedMediaRouter`,
`RateLimitedMediaRouter`, `MediaRoutingPolicy`, `MediaSubmission` — plus `IMediaJobProvider`, a provider
seam typed entirely in Inference types. `GenerationOptions` → `MediaOptions` with the four registrations
that configure the router. 378 occurrences over 69 files. `Lyntai.Generation.Routing` is gone: the pipeline
moved to the `Lyntai.Generation` root rather than being left alone in a namespace that no longer had a
router in it. `TextRouter` and `MediaRouter` are now neighbours, which is what D153 refusing to MERGE them
always implied. Detail in `CHANGELOG.md` §Unreleased.

**What kept the word is the test D154 states:** the pipeline, the render job, the artifact sink and the
`generate_*` tools RUN a generation — the act, not the shape of a call. The tools' wire names and the
`lyntai.generation.*` telemetry are untouchable for the separate reason that a consumer subscribes to them
by string.

**One name was deliberately NOT swept and is now an open item:** `AddGenerationProvider`. It would have
become `AddMediaProvider`, which is the exact shape D152 retired `AddEmbeddingProvider` for — a
registration named for what a provider produces. A sweep that renames it answers a question nobody asked;
leaving it visibly odd among five `Media*` siblings is the honest state for an undecided one.

**The partially-qualified `<see cref>` bit for the THIRD time in this restructure**, and the reusable half
is in `.claude/knowledge/pitfalls.md` §Refactoring & namespace moves.

- **NS-6 — the MEDIA router joins its peer: `GenerationRouter` → `MediaRouter`.**

## Part 250 — `Lyntai.Providers` means adapters and nothing else (D154, the last step)

✅ done 2026-09-18 — **Outcome:** `AgentMcpServers`, `CliAgentTerminal`, `CliTempFile` and `WireJson` moved
from the bare `Lyntai.Providers` root to `Lyntai.Providers.Basic`, the package that owns them, so that
family is now one segment per adapter with no root tenants. Eleven files gained an import; **all four types
are internal, so the API baseline did not move** — the one step of this restructure that broke nothing.

**The item's own description was wrong, and checking it is what picked the home.** It called them "shared
CLI helpers", which is **D144**'s stated invariant — *"a file arriving there is making a claim a reviewer
can check: every CLI backend in this package uses it"*. Nobody checked it: `WireJson` is read by
`HttpModelProvider`. So a CLI-named namespace would have been false for one of the four, and the package
that owns them is the only thing true of all four. D144 now carries the supersession at the paragraph that
made the claim, because a reader arrives inside a record from a grep.

**Nothing was added to `retiredTerms` or `retiredApiNames`, deliberately:** no name was retired here.
`Lyntai.Providers` is still live as the family parent and all four types kept their names — only their
namespace changed, and it was never public.

**With this, D154 is fully executed** and its six steps are Parts 246–250 plus the NS-4 follow-up.

- **NS-5 — `Lyntai.Providers` stops meaning three things.**

## Part 251 — ROUTE-1: the generic router gets a factory, so cooldown and admission reach every kind

✅ done 2026-09-18 — **Outcome:** `IProviderRouterFactory` + `ProviderRouterFactory` in `Lyntai.Inference`,
binding the ONE `DeadHostTracker`, the ONE `IProviderAdmission` and the pool's configuration key.
`EmbeddingRouting` and `ScoringVerificationPolicy` route through it; `SemanticMemory`, `SemanticSeedSource`,
`VectorToolSelector`, `GraphMemoryEngine` and `ScoringVerificationPolicy` each gained ONE optional trailing
parameter, wired by `AddLyntai`. Reasoning and the alternatives that lost are **D155**.

**The item's own plan was not what shipped, and the reason is the deliverable.** It said to change four
public constructors to take a router instead of `IEnumerable<IModelProvider>`. That changes each
parameter's TYPE *and* NAME — and a named argument is source-compatible surface, the bill **D47** already
paid once — for 39 call sites, while still leaving cooldown keyed on the backend id. The library already
had the right answer twice (`ITextRouterFactory`, `IMediaRouterFactory`) and `ITextRouterFactory`'s own doc
already stated the rule both broken call sites violated: *"building a router per call is cheap; what must
NOT be rebuilt is the bookkeeping."* **A backlog item is a plan, not a ruling** — this one was written
before the precedent was looked for.

**Additive, so it is the general fix rather than a patch for two kinds.** Passing no factory still routes,
and an application closing `IProviderCall<,>` over its own kind can now inject the same factory — which is
what D153 promised and could not deliver. Pinned by a BEFORE/AFTER pair: a per-call tracker asks the failing
backend all three times, the shared one asks it once.

- **ROUTE-1 — vector and score have the routing MECHANISM but not the WIRING.**

## Part 252 — `AddGenerationProvider` is deleted, not renamed (D156), closing Part 103

✅ done 2026-09-18 — **Outcome:** the method is gone. A media backend is registered through
`AddProvider(factory, declares)` — the one door every backend comes through — and `AddMediaRouting()` wires
the media router, which was the deleted method's other, unnamed half. The five vendor presets call both, so
`AddOpenAiImageProvider` and its siblings are unchanged. ~33 call sites and 14 test builders updated.
Reasoning in **D156**; this closes the `decision-only` item NS-6 deliberately left open, and with it Part 103.

**The owner's framing is what settled it:** generation and media are not KINDS of provider — each backend is
named for its engine. The evidence was in the same file all along: `AddOpenAiImageProvider`,
`AddAutomatic1111Provider`, `AddComfyUiProvider`, `AddFalProvider` and `AddLocalDiffusionProvider` each name
an ENGINE; the one method naming a domain was the one with no engine to name, because there was no provider
in it to name. So `AddMediaProvider` was never the answer — it would have respelt the defect **D152**
removed from `AddEmbeddingProvider`, in the same builder, four decisions later.

**A `decision-only` item earned its keep.** NS-6 could have renamed this in passing and nobody would have
noticed; it was left visibly odd among five renamed siblings instead, and the ruling that followed deleted
it rather than moving it. That is the state's whole purpose — a sweep that renames a name it never examined
has decided something invisibly.

- **What `AddGenerationProvider` should be called, or whether it should exist.**

## Part 253 — REL1, and the two halves of REL2 that survived re-checking

✅ done 2026-09-18 — **Outcome:** the Unreleased changelog now announces the four surface changes it was
silent on, and its thirteen `###` headings are four. REL1's claims were re-verified against the tree before
acting, as Part 102 requires: all four held.

**The sharp one was sharp.** `ProviderProbeResult`'s entry said the LLM domain had duplicated it *"in a
different field order"* and never said the survivor took GENERATION's. Every member but the first is
`string?`, so a positional call written for `(Available, Version, Model, Detail)` still COMPILES against
`(Available, Detail, Version, Model)` and files the version string into `Detail` — a silent data defect on
upgrade. The entry now states the surviving order and says to check every multi-argument construction.
The other three: `MemoryReview.Grade` → `ReviewGrade` (unannounced, and `MemoryReviewWrite` is constructed
by every BYO graph store), `GraphNode`'s trailing `Matched` (the read-side member of a break class already
listed for four write-side types), and the LLM-side `FallbackAction` namespace move, which D140's entry
described only from the generation side.

**REL2's third half was REFUTED and is now a decision, not work.** It claimed nine `### Breaking` entries
are additive; five genuinely are source-compatible to construct — but the same release files
`GraphNodeWrite gains two trailing flags` under Breaking, which is the identical shape. The repository has
never written down what Breaking MEANS here, so re-filing on a review's assertion would ship a migration
path resting on an unstated rule. The rule goes first; `TASKS.md` Part 102 carries the two candidates.

- **REL1 — four surface changes since `v3.1.0` that NO changelog entry announces.**

## Part 254 — REL3 answered by DELETING the fork: one ONNX provider, `Produces` says the kind (D157)

✅ done 2026-09-18 — **Outcome:** `OnnxCrossEncoder`, `AddOnnxCrossEncoder` and `OnnxCrossEncoderOptions`
are gone. `OnnxProvider` is the engine — session, tokenizer, feed, run — and `OnnxProviderOptions.Produces`
says whether a registration embeds or reranks, exactly as `HttpModelOptions.Produces` does one package
over. Which internal dialect serves it is `internal`. Reasoning, and the EF Core model it follows, in
**D157**; the consumer story is in `CHANGELOG.md` §Unreleased.

**REL3 asked the wrong question and the owner caught it.** The item proposed renaming
`OnnxCrossEncoder` → `OnnxCrossEncoderProvider` for suffix consistency; that shipped and was **reverted the
same day**. The objection: generation and media are not KINDS of provider, each backend is named for its
ENGINE — and both ONNX classes ran the IDENTICAL `session.Run(OnnxGraph.Feed(…))`. They were one backend
split by what they produced, which is the shape **D152** retired `AddEmbeddingProvider` for. A rename would
have made the wrong split permanent and tidier.

**Three passes of naming before it settled, and each was refuted by the library itself:** `Pipeline` (a word
this codebase does not use), then `Dialect` (matching `ICliProviderDialect` — but EF exposes no such option,
and neither should this), and finally `Produces` — which `HttpModelOptions` had been doing all along.
**The answer was already in the sibling provider both times.**

**A gated suite hid a defect mid-refactor:** the live cross-encoder tests loaded a reranker export with the
default vector dialect and would have stayed SKIPPED, green, in `verify`. Caught by reading, not by a gate.

- **REL3 — the cross-encoder is the one backend the D137→D138 suffix sweep missed.**

## Part 255 — REL6: the Tier-B how-to errors, each re-verified before it was touched

✅ done 2026-09-19 — **Outcome:** nine documentation defects fixed across `extending-lyntai.md`,
`pitfalls.md`, `memory.md` and `llm-and-router.md`. Every claim was checked against the tree first, as the
item and Part 102 both require; all nine held, and two were sharper than the item said.

**The two that would have cost a reader real time.** `memory.md`'s "turn the judge on" recipe set
`VerificationDepth = 40` while its comment said it HALVED the depth — but that option is absolute and
defaults to `DefaultVerificationDepthFactor` (4) × `DefaultLimit` (10) = **40**, so the recipe written to
avoid a measured −10.5-point outcome changed nothing. It now sets 20 and shows the arithmetic. And the
salience table's `4.0` column is unreachable: `MaxSalience` defaults to 4, but at the shipped
`NoveltyWeight` of 1.5 the ceiling is `1 + 1.5` = **2.5**, which the option's own XML doc already said.

**`extending-lyntai.md` taught three things that do not compile or do nothing:** `BuildCompletionArgs` with
one parameter where the seam takes two; `public bool SupportsToolCalls => true;` on a provider, which is a
`ProviderCapabilities` FIELD and so compiles as a member nothing reads; and a native-provider sketch
omitting `Capabilities`, the one member with no default body. Its "THREE of the thirteen carry a default
body" was self-contradictory — the thirteen ARE the required ones of sixteen.

**The stale-name half was already discharged** by this session's D154 sweeps — except three **slashed**
paths (`Lifecycle/ProviderVerdict.cs`, `Llm/Caching/`, `Llm/Routing/`), invisible to a dotted-namespace
rewrite for the third time in two days. `pitfalls.md` §Refactoring already records that shape.

- **REL6 — the review's Tier-B list: ~30 internal how-to errors, none consumer-facing.**

## Part 256 — the design-closure review: `TASKS.md` Part 102's three rulings, made and landed in one pass

✅ done 2026-09-19 — **Outcome:** a full pre-release review (five parallel reviewers: post-D152–158 public
surface, four-call-shape symmetry, design-doc coherence, REL2 changelog evidence, the five ungated memory
invariants) put the three open Part 102 calls in front of the owner with costs attached, and all three were
ruled and implemented the same day: **D159** ("dialect" is not public vocabulary; the seam renames, the
`MediaBackendBuilderExtensions` rename, the `McpTransport` clearance and the refused prose gate),
**D160** (`OllamaProvider` + `HttpDialect` deleted; detection moved to composition; internal
`HttpChatEngine`/`IHttpChatWire` hold the shared invariants once), **D161** (the Breaking action rule,
written into the changelog header; nine entries re-filed, three double-filings resolved, action sentences
added), **D162** (shape-neutral `ProviderUsage`; governance slots on the vector/score shapes; the
`TextResponse`-symmetry and duplicate-id-guard refusals). The review's additive findings landed with it:
`ConfigureRouting` now reaches factory-built routers, cooldown keys are namespaced per closed shape
(`vector::`/`score::`), `AddHttpProvider`'s declaration is derived from the built provider, and the design
doc took five dated amendments (§5.1, §5.5, §5.6, §6, §10 — it is exempt from every prose gate, which is
now a filed decision item). Detail: `CHANGELOG.md` Unreleased; incidents: `docs/FIXES.md` 2026-09-19.

- DIALECT-1 — does this library HAVE a "dialect" concept, or only providers? → ruled: providers only (D159)
- REL5 — `HttpDialect` is a closed enum plus an if-chain where a DI seam belongs → provider per wire (D160)
- REL2 — what counts as BREAKING here has never been written down → the action rule (D161)

## Part 258 — vector/score governance WIRING: the one wallet reaches every attributable kind (D163)

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 257's startable half, opened by Part 256 the same
day. Factory-built `ProviderRouter<,>` routers now budget, rate-limit and record spend for any request they
can attribute (`IConsumerTagged` + the defaulted `IProviderOutcome.Usage`), activated only by the host's
existing `AddUsageBudget()`/`AddRateLimit()` opt-ins; token caps bind embeds/reranks while renders stay
cost-only, enforced by the one shared `BudgetGate` all three doors now use; the library stamps its own
traffic (`"memory"`, `"agent"`); `ResolveTimeout(int?, string?)` gives the transports the text shape's
consumer-tier ladder; and the score kind's compose-it-yourself recipe is in
`.claude/knowledge/llm-and-router.md` §Routing recipes. Reasoning and refusal boundaries: **D163**;
release-facing detail: `CHANGELOG.md` Unreleased.

- Vector/score governance WIRING (the slots froze as D162; this is the behavior)

## Part 259 — the design record's gate exemption, ruled and narrowed to its seeds (D164)

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 257's decision-only half, and with it the whole
Part (both halves closed the day they were filed). The owner ruled for region-scoped scanning over a
release-checklist read, a document restructure, and accepting the hole; `LIVE_REGIONS` + `liveLineMask`
now serve all three prose gates from `check-docs.mjs`, the design record's eleven inline amendments are
gated (seven announcing lines took `drift-ok`/`link-ok`, the standard pattern), its seven period
blockquotes stay exempt on the 49-hits-in-157-lines measurement, and the reading note states the two-tier
convention so the split is writable, not just inferable. Reasoning and alternatives: **D164**. Guard tests
862/862 (two added for the mask).

- The design contract is exempt from every prose gate — decide the exemption's scope

## Part 260 — CLI12: the codex tool-step mapping, measured and CONFIRMED (2026-09-19)

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 41 (its only open item; the whole Part retires).
codex-cli 0.155.1, captured on the authenticated ChatGPT path (shell + file edit) and the `--oss` local
path via llama-server (MCP + web search), CONFIRMED every inference in `CodexAgentReader` — nothing needed
correcting, which is the deliverable. The measurement detail and what it settled live in `docs/DECISIONS.md`
D35 (amended); in short: the shell item is `command_execution`, `item.started` fires for every tool item,
and failure is the top-level `status`/`exit_code` the reader already read. Docs flipped INFERRED→MEASURED
(reader docblock, README bullet, D35); the stub gained a `TOOL_TURN` scenario; two tests added.

- **Ratio, per the measurement-task rule:** ~8 capture runs (the actionable finding landed on the first
  authenticated tool run; the rest completed the shape set) against ~15 lines of stub and 2 tests. No `src/`
  behaviour changed — every inference was correct, so this is a confirmation, not a repair.
- CLI12 — measure codex's tool-step items and confirm (or correct) the inferred mapping → confirmed (D35).
  Part 41 also carried the CLI15 pointer (closed 2026-08-05 as archive Part 45); it retires here.

## Part 261 — GEN-VERIFY-SD: the sd-cli argv and clamp, measured — and the mode pair corrected

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 33's GEN-VERIFY-SD item. A real engine
(stable-diffusion.cpp `master-874-656a135`, CPU build) ran one txt2img and one img2img render end to end
through the library (`LocalDiffusionLiveTests`, gated on `LYNTAI_SD_CLI` + `LYNTAI_SD_MODEL`). Nine of
ten ported argv tokens confirmed verbatim; the tenth was wrong — upstream retired the `img2img` mode
value, the engine selects img2img by the init flag's PRESENCE, and the explicit pair is an argv ERROR. The
default argv now omits the pair; `Img2ImgMode` (nullable now) restores it for an older build
(`docs/FIXES.md` 2026-09-19, D69 amended). The clamp's justification sharpened: the engine silently
ROUNDS a non-multiple-of-64 (500→512, measured) rather than rejecting it, so the clamp is what keeps the
declared size equal to the delivered one. Docs flipped ported→measured throughout.

- **Ratio, per the measurement-task rule:** two downloads, three cheap probes and one live render pair,
  against one corrected default and one live test. The actionable finding (the rejected mode value) came
  from the engine's own argv parse, before the model had even finished downloading.
- GEN-VERIFY-SD — run one real `sd-cli` render and confirm the argv and the multiple-of-64 clamp → done;
  mapping fixed, the "unverified" notes replaced with measured claims.

## Part 262 — GEN-VERIFY-COMFY stage 1: the ComfyUI HTTP surface, measured and CONFIRMED

✅ done 2026-09-19 — **Outcome:** closes the HTTP-surface half of `TASKS.md` Part 33's GEN-VERIFY-COMFY
(the item stays open, reshaped to the VIDEO half). A live ComfyUI 0.36.0 (CPU-only torch in the gitignored
`local/comfyui`, SD 1.5 hardlinked from Part 261's download) CONFIRMED every documented default — nothing
needed correcting, which is the deliverable: `system_stats` + `system.comfyui_version` (probe),
`prompt` → `prompt_id` (submit, the dotted-path substitution landing the prompt in the graph),
`history/{id}` keyed by id with `status.completed`, the `outputs` walk to
`filename`/`subfolder`/`type`, the `view` URI serving the 256×256 PNG it named, and `interrupt` →
200. `ComfyUiLiveTests` (gated on `LYNTAI_COMFYUI_URL` + `LYNTAI_COMFYUI_CHECKPOINT`) is the
measurement and the durable instrument. Docs flipped documented→measured (provider, options and tests
docblocks, README rows).

- **Found in passing, fixed with it:** README still recommended `AddOnnxCrossEncoder(dir)` — D157's
  renames had entered `retiredApiNames` and never `retiredTerms`, so no gate could read the prose. The
  prose rule now exists (16 hits triaged: two Unreleased entries net-edited, five dated records annotated),
  and gating the PAIRING is `TASKS.md` Part 263.
- **Ratio:** one clone + one CPU-torch venv + one 12-second render against zero src/ changes and one live
  test — every documented default was already right.
- GEN-VERIFY-COMFY stage 1 (HTTP surface) → confirmed; stage 2 (the video kind) remains open.

## Part 264 — GEN-VERIFY-COMFY stage 2: the video half, measured WITHOUT a video model

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 33's GEN-VERIFY-COMFY entirely (stage 1 is Part
262). The planned route — CUDA torch plus a video diffusion model, with the Wan-vs-LTX licence question —
was REJECTED as unnecessary: the provider only ever reads the history DOCUMENT, so what stage 2 actually
needed was a video FILE in outputs, not a video MODEL. An SD 1.5 frame batch through the core
`CreateVideo`/`SaveVideo` nodes produced a real MP4; the journey ran as `Kind = Video` end to end
(`ComfyUiLiveTests`, 50 s on CPU torch), and the artifact came back as a view URI with `video/mp4`,
bytes staying behind the URI.
The measured find: **0.36.0 files the MP4 under the collection named `images`**, beside an `animated`
array of bare booleans — so the tolerant any-array-with-a-filename walk is load-bearing on measurement
(a name-keyed walk misses every video; one assuming file objects chokes on the flags), and the subfolder
field was exercised too (`video/` prefix). The 2026-09-16 Wan/LTX candidate survey stays in git history
with the item; it answers a question the library turned out never to ask.

- GEN-VERIFY-COMFY, the VIDEO half → measured; the item and its Part 33 caveat both close, leaving fal as
  the one unmeasured backend, blocked on an account.

## Part 265 — the pairing audit: a rename decides its prose half at rename time

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 263, opened and closed the same day. `check-docs`
now fails when a `retiredApiNames` entry has names no hand-written `retiredTerms` rule matches and no
`proseExempt: '<why>'` (reason required; a dead exemption fails too). Six guard tests; the field's
contract is the registry header's; the gate's story is `docs/GATES.md` §check-docs.
**The rejected route is the finding**: auto-DERIVING prose rules from the names was built first and
measured at 1,861 hits — record narration, vocabulary retired on one seam and live on others
(`EmbedAsync`), ordinary words (`dialect`) — the cry-wolf shape, refused. Baseline names are contextual;
prose is placeless; only a human writes the narrow rule, and the audit makes forgetting that loud.
**First run caught two real gaps**: D159/D160's renames were unpaired exactly as D157's had been. Triage:
prose rules added for the dialect/HTTP renames (35 record lines annotated; one REAL defect — the design
record's live amendment still named `ICliProviderDialect` — reworded), two existing rules widened
(`GenerationCandidateSpec`, `GenerationProbeResult`), and ten entries exempted with measured reasons
(pre-3.0 sweeps whose bare-name fallout was ~35 record sites and zero live-tier defects each).

- Pair `retiredApiNames` with `retiredTerms`, or gate the pairing → gated (the audit), with
  `proseExempt` as the designed exception; registries triaged to green.

## Part 266 — GEN6: streaming TTS, and the chunk shape is MEASURED — data-then-terminal fits

✅ done 2026-09-19 — **Outcome:** closes `TASKS.md` Part 33's GEN6, the same day the owner ruled the
LOCAL branch measures first (piper; a hosted vendor's wire stays worth measuring when an account exists —
the ruling sequences, it does not exclude). `PiperProvider` + `AddPiperProvider` ship in
`Lyntai.Generation`: raw PCM streams through the media stream door as it is synthesised, chunks typed
`audio/pcm;rate=…;bits=16;channels=1;endian=little` with the rate read from the voice's own config
(`audio/L16` deliberately refused — RFC 2586 is big-endian, piper emits little-endian), and
`GenerateAsync` is the same stream buffered. The question only a real engine could settle is measured
(`PiperLiveTests`, 4 s against piper 1.8.0 + lessac-medium): a real synthesis arrived as SEVERAL chunks
before one terminal — data-then-terminal FITS, because per-chunk `MediaType` carries what a raw wire
cannot, and the terminal's `Seconds` derives from the bytes that streamed. Both default argv spellings
confirmed against the engine's own help before any synthesis ran.
The seam underneath is **D165**: `IProcessRunner.StreamBytesAsync`, the binary stream the line-shaped
member could not be (0x0A is data, not framing), served from ONE core with the read swapped, its default
body refusing loudly because binary cannot degrade through a string-typed stdout.

- GEN6 — streaming audio (TTS) → shipped and measured; the platform half was D67, the backend half is
  this Part, and `docs/ROADMAP.md` moves the planned entry to done.

## Part 269 — recalled memory is marked, and cannot forge the grade (2026-09-21)

✅ done 2026-09-21 — **Outcome:** closes `TASKS.md` Part 267's one non-measurement item. Two halves, and the
second was a DEFECT rather than the hardening the item anticipated. Marking: `MemoryPromptComposer` heads
its section `## Recalled facts (<task> — may be stale or partial)` instead of asserting learned fact —
`MemoryComposition`'s engine-backed path already marked its associative section, so this brought the two
composers into line rather than inventing a convention. Containment: both composers rendered an item as
`- {content}`, so content carrying its own newlines escaped the bullet and wrote raw markdown into the
prompt, `## Known facts (authoritative)` included — content claiming the grade the renderer alone states.
`MemoryLine.Flatten` (internal) now runs on both grades in `MemoryComposition.Render` and in
`MemoryPromptComposer`. The reasoning, the two rejected alternatives (escaping; a delimited block) and the
refused `retiredTerms` entry are **D166**.

**What the item got wrong, for the next reader:** it described the gap as present-tense across the
subsystem, and half of it was already shipped — the engine path marks. The measurement-free half turned out
to be reachable through `MemoryComposition.Render`, a PUBLIC seam documented for callers supplying their own
items, so a BYO retrieval was exposed even where an engine's own `MemoryHeadline.Derive` had flattened.

- Recalled memory enters the prompt unmarked

## Part 270 — the free verification alternative, measured and refuted (2026-09-21)

✅ done 2026-09-21 — **Outcome:** a REFUTATION, and it closes the branch rather than improving it. The
field's model-free verification (a claim persists only after two independent sources and three separated
re-assertions — Ombre-Brain's write gate) was measured BEFORE being built: one corpus-analysis mode,
`memory-longmemeval --corroborate`, no arms and no ingestion. The signal does not exist on the workload
this subsystem makes its supersession claim on — paired cells a coin, similarity distributions of the two
facts indistinguishable, the model-free detector finding zero witnesses on 65 of 70 questions, and the
persistence gate at the field's own constants refusing the CURRENT answer 64% of the time. The numbers and
their caveats: `docs/memory-measurements.md` §Counting witnesses. The refusal and its revival trigger (a
corpus with measured re-assertion density): **D167**.

**Ratio, as `task-lifecycle.md` §A MEASUREMENT task requires:** ~170 instrument lines against 0 in `src/`,
two runs (oracle, then haystack to confirm on the corpus of record), stopped at the first decisive table.
The session's `src/` change is unrelated to the arm: the run's first crash exposed that **D153** step 4 had
left every sweep's single-text embed path broken at runtime for three days — fixed in the bench doubles,
logged in `docs/FIXES.md` (2026-09-21) and as a `pitfalls.md` §Refactoring trap.

- Verification is priced at a model call, and the free alternative is untested

## Part 271 — offline graph consolidation, measured and refuted (2026-09-23)

✅ done 2026-09-23 — **Outcome:** a REFUTATION; no consolidation seam and no `Lyntai.Jobs` handler. One
bench mode, `memory-consolidation`, ingests the drift sweep's entity fixture through the REAL engine and
scores an offline pass's proposals against same-entity ground truth. No pre-registered detector cleared the
bar in either language; the one row that did (English, cosine 0.45, post-hoc) is below the write floor and
is a knob by construction. The table and its caveats: `docs/memory-measurements.md` §REFUTED: an offline
consolidation pass. The refusal and its revival trigger (a MODEL-driven pass over a window): **D168**.

**What the item and its plan got wrong, for the next reader:** the plan's headroom gate used the PERFECT
annotator, whose headroom is zero by construction, and `MemoryCorpus`, whose cluster shares a template a
similarity pass links through — and both ignored that the write path already links by similarity. Recorded
in the plan's own deviation note and in `.claude/knowledge/pitfalls.md`.

**Ratio, as `task-lifecycle.md` §A MEASUREMENT task requires:** ~290 instrument lines against 0 in `src/`,
two runs (the decisive one, then a repeat carrying the post-hoc thresholds), stopped there.

- Nothing runs offline over the graph, so two memories that never co-occurred never link

## Part 273 — affect as a memory axis, measured and refuted (2026-09-23)

✅ done 2026-09-23 — **Outcome:** a REFUTATION; no affect policy, retention multiplier or seed source ships.
One corpus-analysis mode, `memory-affect`, rates every LoCoMo turn for arousal (a 4B model and the NRC-VAD
lexicon) and asks whether evidence turns stand out: 0.474 within length quartiles against a pre-registered
0.60, and the raw 0.544 is length. The table and its caveats: `docs/memory-measurements.md` §REFUTED:
arousal does not predict. The refusal, why both mechanisms stay expressible through existing seams, and the
revival trigger (a workload whose relevance is OBSERVED to track affect): **D169**.

**What the plan got wrong, for the next reader:** its oracle stage re-measured `memory-importance` (a perfect
importance signal redistributes) on fixtures whose author would decide the answer. The plan's deviation note
has the reasoning; the length confound it would have missed is in `.claude/knowledge/pitfalls.md`.

**This closes the Ombre-Brain comparison** (the backlog's Part 267) in full: Parts 269, 270, 271 and 273 here.

**Ratio, as `task-lifecycle.md` §A MEASUREMENT task requires:** ~270 instrument lines against 0 in `src/`,
one run (20 minutes of rating, cached), stopped there.

- Affect is absent as an axis

## Part 275 — a Claude agent session announces its session once, not per thinking tick (2026-09-23)

✅ done 2026-09-23 — **Outcome:** `StreamJsonAgentReader` yielded `SessionStarted` for every `system` line
carrying a `session_id`, and current `claude` builds follow `system/init` with a `system/thinking_tokens`
progress event per thinking update — so a consumer persisting the stream stored one session start per tick.
The reader now announces an id when it is NEW. The per-incident record is `docs/FIXES.md` (2026-09-23); the
release line is `CHANGELOG.md` §Unreleased.

**What the item got wrong, for the next reader:** it prescribed "`system/init` only". Keyed on the subtype,
the fix would have silenced two existing session tests that feed a bare `system` line with no subtype, so
the rule is keyed on the id instead — which also still reports a genuinely new one. `rate_limit_event`
stays unsurfaced, now with a comment saying why: surfacing it needs a new `AgentStreamEvent`, a
public-surface decision nobody has asked for.

- Yield `SessionStarted` for `system/init` only

## Part 276 — the LLM judge can be told to read an entry's content (2026-09-23)

✅ done 2026-09-23 — **Outcome:** `LlmVerificationOptions.ContentChars` (default `0`, today's prompt) shows
the judge up to that many characters of `Content ?? Headline` per candidate, cut at a word through
`MemoryHeadline.Derive`. Every candidate now renders as ONE numbered line in both modes — the default path
had the defect too: an authored headline carrying a newline started a line the judge read as a note of its
own. Why content alone and bounded, and why the default waits for a priced run: **D170**; the consumer
guidance is `docs/memory.md`'s verification section; the release lines are `CHANGELOG.md` §Unreleased.

**What the item did not anticipate:** the one-line rule was not only a content-mode concern, so it is a
`### Fixed` line as well as an `### Added` one. The adopter's workaround decorator can go when it picks up
the next release.

- A POLICY-level opt-in for the LLM judge to read `Content ?? Headline`

## Part 277 — `Lyntai.Storage.FileSystem`: storage as files a person can read (2026-09-23)

✅ done 2026-09-23 — **Outcome:** a new package serving key-value, prompt versions, conversations, task
memory and curated memory as one Markdown record per file, each domain on the SAME cross-backend contract
suites as SQLite (98 facts) plus restart, format and wiring tests the suites cannot express. Public surface:
`UseFileSystemStorage` and `FileSystemStorageOptions`, nothing else. The shape, the roster and every rejected
alternative: **D171**; the measurement that decided it: `docs/memory-measurements.md` §A file-per-record store
cannot SCAN; consumer line: `CHANGELOG.md` §Unreleased. The graph store is the new `TASKS.md` Part 278.

**What the item and its plan got wrong, for the next reader:** the roster's first reason for skipping jobs,
counters and the cache ("no compare-and-set") dissolved once the measurement forced single ownership, so the
stated reason is value; the plan's EAGER wiring guard misread **D150**, whose guard exists for helpers
registering stores over tables nothing created; and the plan's reversible name encoder was unnecessary once
the header holds the exact string.

- `Lyntai.Storage.FileSystem` — one record per file, directories as the index

## Part 279 — the next release's pre-release review, and the regular wide check (2026-09-23)

✅ done 2026-09-23 — **Outcome:** the bump is **minor**, and neither D166 entry is Breaking — rendered text is
output, and a CHANGELOG entry outranks a pushed `!` (**D161**'s new paragraph); the release notes now defer to
the CHANGELOG and drop gate repairs (`docs/FIXES.md`). Code review of `v3.2.0..HEAD -- src/` found seven real
defects before they shipped — five where `Lyntai.Storage.FileSystem` wrote over, resurrected or duplicated a
person's file or lost a recall to a failed access-time write, two in Core (`\v` and FS/GS/RS escaped D166's
one-line rule; the judge rendered empty content) — all fixed test-first (`docs/FIXES.md`, **D171**'s new
paragraph, two `pitfalls.md` traps). Security review: nothing at the bar. `consumer-smoke` now round-trips a
key through file storage from the packed bundle; `verify` with Docker up and `doctor` are green.
<br>**The wide check:** GEN7's structural blocker is REFUTED — ComfyUI's core renders a mesh — so it is
startable; fal and the aggregators stay blocked on accounts, FSRS-B on the owner's review-log export; neither
watch item recurred. No dependency is vulnerable; the outdated ones are a ruling nobody has taken
(`docs/task-archive.md` Part 280). Every live suite with a model on this machine passed, GPU and CPU both; the docs sweep's
findings were fixed; `storage-scan` and `memory-sweep` ran clean.

**Declined, so nobody re-raises them:** sharing the file stores' filters with InMemory (the contract suites are
the dedup mechanism — `storage.md`); a lone surrogate THROWING on a file write (loud, where SQLite stores
U+FFFD silently); the fsync per LRU touch (a cost, not a defect); flattening the judge's question (the asker's
text, not recalled content); a longer `RecordName` hash (a collision needs a second preimage).

- Review `v3.2.0..HEAD` for release
- The regular wide check

## Part 280 — dependency currency: the fifteen outdated packages, bumped (2026-09-23)

✅ done 2026-09-23 — **Outcome:** the owner ruled the outdated set fixed, so all fifteen moved to current,
including the MAJOR `ModelContextProtocol.Core` 1.4.1 → 2.2.0 and the test-only `xunit.runner.visualstudio`
4.0 over this repository's xUnit v2 tests. No source change was needed: clean build, `src/` warning-free, the
bundle closure unchanged, the full suite unchanged, and the live MCP suite green against the reference server.
The `SSH.NET` test pin met its own removal condition — Testcontainers 4.15 requires the fixed 2026.0.0 — and
is gone. The rule and its evidence bar: **D172**; the consumer line, Breaking because the SDK is on the
surface: `CHANGELOG.md` §Unreleased.
<br>**Not re-measured:** the bundle's published size — the MCP assembly grew 81 KB, so `docs/AOT.md`'s
3.2 MB is a figure from before this and file storage both. The live `claude`-CLI MCP test stays unrun: it
spends real tokens, and `McpToolHostTests` already drives the host with the 2.x client.

- Rule on the outdated dependencies, starting with `ModelContextProtocol.Core` 1.4.1 → 2.x

## Part 281 — FSRS-B closed without a fit: no usage log exists, and no benchmark can stand in (2026-09-23)

✅ done 2026-09-23 — **Outcome:** `TASKS.md` Part 56's last item, closed by the owner's ruling. Its blocker
had read "the owner's deployment holds logged reviews" since 2026-09-19; the owner corrected it — there is
no deployment database. The replacement chosen, a benchmark REPLAY, was refuted by arithmetic before any run:
under the shipped rank fusion retrievability votes by rank, `(1 + f·age/S)^Decay` orders entries by `age/S`
whatever `Decay` is, and the reinforcement that the other constants act through is exactly what the field
benches reset per question. `DsrOptions` keeps FSRS's published values (**D49**); the reopen trigger is in
**D51**, and the trap in `.claude/knowledge/pitfalls.md`.
<br>**What the item carried wrong, for the next reader:** a reported fact that was never checked, and a
premise worth keeping in view — `Verified` judges a RETURNED entry, while a lapse is a relevant one NOT
returned, so even a real log fits relevance before it fits forgetting.

- FSRS-B — parameter FITTING, not published defaults

## Part 282 — the file-system backend serves the memory engine's graph store (2026-09-24)

✅ done 2026-09-24 — **Outcome:** `UseFileSystemStorage` now serves `IMemoryGraphStore` — one readable
Markdown file per memory under `graph/<engine>/<task>/<scope>/`, the engine's machine state append-only in
`graph/<engine>/state/` — so `AddMemoryEngine` over file storage alone is a graph engine over files. Both
in-process graph stores run one internal plan/apply core, `MemoryGraphState`, with no public member changed.
The store is on `MemoryGraphStoreCoverageTests`' roster, so the whole contract runs on it, beside restart tests
(`FileSystemGraphRestartTests`) and the journal's own (`GraphJournalTests`). The layout, the shared core and
the rejected alternatives: **D174**; the measurement that chose the layout: `docs/memory-measurements.md`
§A recall writes back to the file graph store (`storage-scan --writes`, a new tracked arm); the trap: a
line kind picked by a property name, `pitfalls.md` §Storage; consumer line: `CHANGELOG.md` §Unreleased.

- Serve `IMemoryGraphStore` from files

## Part 283 — what the file graph store's review routed to the backlog (2026-09-24)

✅ done 2026-09-24 — **Outcome:** the four follow-ups the whole-branch review of Part 282 filed. A journal's
unterminated tail is now kept when it parses and otherwise set aside in `<journal>.torn` before the cut, so a
person's unfinished line is never lost (**D174** states the rule); a journal sweeps its own leftover `.tmp`, as
`FileSystemRoot` always promised. `FileSystemSkipLoggingTests` pins the "logged" in "skipped, logged" for every
file domain and the journal's four events, `FileSystemGraphRestartTests` restarts between one engine compacting
and the other to catch a misrouted cross-engine edge, and the last "three backends" graph claims say every.

- The journal's torn-tail cut can discard a person's edit
- No test observes that a SKIP is logged, in any file domain
- No restart or compaction test exercises a cross-engine edge
- Prose the fix wave's re-review found still untrue of the tree

## Part 285 — a write-time embed that fails is silent, and the embedding route cannot be asked about (2026-09-24)

✅ done 2026-09-24 — **Outcome:** `IMemoryEngine.RememberAsync` returns a `MemoryWriteResult` — the `Reference` plus
`Ran`, the tiers that took the write — so a write stored without its vector is observable (**D175**; Breaking in
`CHANGELOG.md`; reading it per engine kind: `docs/memory.md` §Know whether a write kept its vector). The graph
engine now indexes the vector before its similarity links and even when its neighbour search fails, so neither
costs it (`docs/FIXES.md` 2026-09-24). The readiness probe was NOT built: it is
**D175**'s deferred option with its trigger. Pinned by `MemoryWriteResultTests`.

- Make a write stored WITHOUT a vector observable
- Let a consumer ask whether the engine can embed right now — closed into **D175** as an option with a trigger

## Part 284 — a live model override reaches a provider it was never written for (2026-09-24)

✅ done 2026-09-24 — **Outcome:** live routing moves a ROUTE, a provider and its model together:
`lyntai.route.<consumer>` = `provider:model[, …]`, read by `IModelRoutingStore.GetRouteAsync` and used by
`TextRouter` in place of the given candidates on both doors; the model-only override is retired. The tool loop's
two synchronous probes became one async `GetCapabilitiesAsync` answering for the backend the route will serve,
with a router warning as its backstop, and the response cache keys on a route only when one exists. The rule,
the rejected shapes and when each warning fires: **D176**; the upgrade: `CHANGELOG.md` §Unreleased. The FIRST
build — a per-provider model map, `ModelOverrides` (commit e3d546df, never released) — was superseded the same
day: it fixed the wrong-model case but could not move the provider live. Pinned by `LiveModelRoutingTests`.

- Scope a live model override to what it was written for — neither filed shape: the override became a route

## Part 287 — an adopting application's reranker screen found small-window backends rejecting or cutting long input (2026-09-24)

✅ done 2026-09-24 — **Outcome:** the adopter's screen and bench are recorded (`docs/memory-measurements.md` §5,
`rerank-screen-adopter-b10549` and `rerank-bench-adopter-zh-en-240`; `docs/model-tasks.md` §3.2): modern-bert
loads on b10549, a 132,584,000 B multilingual reranker screens correct, and xVITA ranks by word overlap.
llama.cpp's over-context rejection classifies `ContextWindowExceeded`, and a verification failure that will
repeat logs at Warning (`docs/FIXES.md` 2026-09-24). An over-long input to a small-window backend can be
SEGMENTED — one public `InputSegmentation` record on the HTTP, Ollama and ONNX providers, pieces combined by the
best score or `VectorMath.WeightedMeanDirection`, every default the prior behaviour (**D177**). The first ruling
was "segment, never cut", and an ONNX build forced it (14dc33d8, never released) before the owner made it a
configured capability. `rerank-screen` gained English and Chinese overlap traps and reads a decisive [0, 1] pair
as probabilities (`.claude/knowledge/pitfalls.md`).

- Record the adopter's screen and bench
- llama.cpp's over-context rejection reads as a HOST fault
- A scoring backend's failed answer is logged only at Debug
- No input bound for a small-window HTTP reranker or embedder
- The ONNX provider CUTS an over-long input silently — made configurable, not forced
- `rerank-screen` passes a model that ranks by word overlap
- `rerank-screen`'s logit-scale check misflags a probability-output reranker
- The Ollama-native embed path cannot segment

## Part 286 — what the live-route review found outside its scope (2026-09-24)

✅ done 2026-09-24 — **Outcome:** a text candidate naming a registered non-text backend is refused where a
CONFIGURED list is first resolved and skipped per call in a run-time list, the router answering `Unsupported`
when nothing left serves text (**D178**); a bridge fills empty capability fields with its text defaults, and a
custom provider declaring no kind is told to declare Text. **D67 is now GATED**: `DecoratedInterfaceTests` fails a
default body on a member of an interface the library decorates, with a ratcheted allowance for three whose
fallback is correct, and asserts README's decorated-interface table names exactly the set it discovers.
`IMemoryRetrievabilityPolicy.DerivedGrade` lost its default body (Breaking in `CHANGELOG.md`), and each member a
BYO implementer might not know how to answer carries an "Implementing it" note.

- A configured text candidate naming a NON-text backend is still called
- Gate "no default body on a member of an interface the library decorates"

## Part 288 — the OpenAI-shaped wire drops `TextReasoning.Suppress` (2026-09-24)

✅ done 2026-09-24 — **Outcome:** `HttpModelOptions.SuppressReasoningFields` holds JSON merged into a chat
request only when the call asks `Suppress` — e.g. `{"chat_template_kwargs":{"enable_thinking":false}}` for
llama-server serving a Qwen3 template; the library knows no vendor's spelling and ships no default, a member the
wire itself sets is refused in any letter case, and a merge never overwrites (**D179**; recipe in
`docs/memory.md` §6). Reported by an adopting application whose small Qwen judges thought on every verification
call (1.3–17.5 s, and a 300 s timeout, against 50–350 ms with reasoning off). Every OpenAI-shaped preset gained
an options-action overload, so `AddLlamaProvider(id, o => …)` reaches any `HttpModelOptions` knob. When this
ships, the adopter can drop its server-side `reasoning = off` preset.

- Express `TextReasoning.Suppress` on the OpenAI-shaped wire

## Part 289 — segmentation, completed against an adopting application's own build (2026-09-24)

✅ done 2026-09-25 — **Outcome:** **D177** gained what the adopter's own build had and it lacked. On a `Score`
registration `MaxInputChars` is the PAIR window, the query keeping at most (1 − `MinDocumentShare`) of it, cut once
per call; the HTTP/Ollama character bound counts after NFKC, cutting between text elements, else at a code point,
so a document always keeps room; and `InputSegmentation.MaxPiecesPerInput` caps an input's pieces, first to tail
(a per-call cap is rejected: a call's total is already inputs × the cap). The adopter's cut-vs-segmented figures
are `docs/memory-measurements.md` §5, `rerank-segmented-adopter-long-notes`, and D177 names the best-piece
rule's one cost and that segmenting multiplies a call's work. **An adopting application ships an app-side
segmenting score-provider decorator: tell it when D177 releases, so it can measure the library's against its own
and remove its copy.**

- A reranker's window holds the QUERY too, so the HTTP bound must count it
- Measure a piece's length after NFKC normalisation
- A per-input piece cap on `InputSegmentation`
- Record the adopter's cut-vs-segmented measurements

## Part 291 — GEN7's mesh stage: the ComfyUI provider takes a mesh and produces Model3d (2026-09-25)

✅ done 2026-09-25 — **Outcome:** closes `TASKS.md` Part 33's GEN7 item (the Part stays open for its fal
item). MEASURED first against the local ComfyUI 0.36.0 with a hand-written cube GLB and no 3D model: a GLB
uploads into `input/3d`, `Load3DAdvanced` runs headless, a mesh output is filed under the history collection
`3d`, and `RenderMesh` rasterises it server-side. Then built (**D180**): an `input-path` option binds an input
into the caller's graph (uploaded; refused, never dropped, when it has no field); `SupportsInputs` is declared
again; `Model3d` joined the default `Produces`; the shared media-type table learned `glb`/`gltf`/`obj`/`stl`. A
URI input is fetched from any server but hardened — ComfyUI's credentials never leave its own origin, redirects
included, and the fetch is size- and time-capped — and a refusal of the request itself carries the new
`QueuedOperation.Verdict` (`Unsupported`), so routing advances without benching a healthy server. The live
two-stage chain (mesh → mesh → rendered image) is `ComfyUiLiveTests`' durable instrument; that the in-memory
runner cannot drive a queued stage is `docs/task-archive.md` Part 292.

- GEN7 — pipelines (3d → image → video): the mesh stage

## Part 292 — what building GEN7's mesh stage found: ComfyUI execution errors, and pipelines on queued backends (2026-09-25)

✅ done 2026-09-25 — **Outcome:** a ComfyUI run that fails DURING execution now polls as Failed with the node
and its message — measured on 0.36.0 (`status_str = "error"` plus an `execution_error` event), the server's
traceback and paths never copied (`docs/FIXES.md` 2026-09-25). And a pipeline now reaches a QUEUED backend
through a durable job (**D181**): `GenerationPipelineJobHandler` runs ordered stages over `Lyntai.Jobs`, the door
following the caller's candidate order with cross-door fallback when a door is exhausted uncommitted; a stage's
input is the single artifact or the one matching `InputMediaType`; each result is checkpointed before delivery
so a sink failure never re-renders or re-bills; every stage is delivered tagged with its index; and
`MediaResponse.ProviderId` says which backend served an inline stage. `RunPipelineAsync` stays the inline form.
The live GEN7 mesh chain now runs through the job.

- A ComfyUI run that fails DURING execution polls as "Running" until the deadline
- A pipeline cannot reach a QUEUED backend

## Part 295 — a full review of code, tests, tooling and docs, and what it fixed (2026-09-25)

✅ done 2026-09-25 — **Outcome:** closes `TASKS.md` Part 293 on the owner's terms (all four areas, autonomous
commits, breaks allowed under **D161**, fal kept). Thirteen read-only passes found about 340 verified defects,
fixed on fourteen branches in three waves; every merge was re-verified on master. Headline bugs: the
`AddMemory()` chat never recalled its own turns; two SQL wirings in one container cross-wired; a claude
resume token could be read as a CLI flag; queue backends re-bought a possibly-delivered render; the text router
asked Complete-only backends to stream. About sixty vacuous tests now fail under a named mutation, 34 job-store
facts run on Postgres, and test scratch no longer leaks. Records: `pitfalls.md` 3,355 → ~1,860 lines, README
1,740 → 898 (generation moved to `docs/generation.md`), `CLAUDE.md` 299 → ~190; `docs/memory.md` is the
memory contract (D164). What changed for a consumer is `CHANGELOG.md` `## Unreleased`; the choices are
D182–D189 plus amendments; the incidents are `docs/FIXES.md` 2026-09-25. fal is documented as never called,
with a free Hugging Face verification route; the vendor survey is D189. The trio moved 4629 / 4670 → 4926 /
4967 (41 skipped), each step reconciled to a branch's own added and removed tests. **What went wrong on the
way:** agent worktrees start at a stale commit and must be fast-forwarded first; a usage limit stopped five
branches mid-run (resumed from their worktrees); merges interacted — an ambiguous cref, an escape token that
had to move to its own line, two branches each writing a shared fake — and only `verify` on master caught them.
Declined: memory policy options stay `Action<T>` (the library-wide `Add*` shape); `sql-storage.md` became an
index rather than deleted. Left open: what became `docs/task-archive.md` Part 318.

- A full review of code AND docs, and fix what it finds

## Part 296 — the post-3.3.0 documentation sweep (2026-09-26)

✅ done 2026-09-26 — **Outcome:** every maintained document checked against the released tree by five
read-only audits, each finding re-verified against its declaration before it was applied. Release state:
`CLAUDE.md`'s Released line, the ROADMAP's v3.3.0 row, and the INDEX's Shipped-in column (eleven rows, six
of them stale since 3.2.0). The rest were corrections across README, the package descriptions, three XML docs,
`docs/generation.md`, `docs/memory.md`, `docs/model-tasks.md`, `docs/AOT.md`, `docs/GATES.md`, the
contributor how-tos (D186/D187 storage wiring, D178 declared doors) and `TASKS.md`; the consumer-visible half
is `CHANGELOG.md`, the reusable trap `pitfalls.md` (a sample can compile and still misuse a parameter).
Declined: a `retiredTerms` rule for `Lyntai.Storage.InMemory`, which is still a live namespace (D173).
Left for a ruling: `AddBridgeProvider` accepts a `Produces` it can never serve, silently.

- A deep doc cleanup/update after the 3.3.0 release

## Part 297 — an unreachable local media server is a DOWN host (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes `docs/task-archive.md` Part 318's decision-only item on the owner's ruling:
`Failed`. `Automatic1111Provider` reported a refused connection `NotConfigured` (blameless, never benched)
while ComfyUI and every HTTP text backend reported `Failed`; it now agrees, and only a missing `BaseUrl` is
`NotConfigured`. The rule and the refused blameless alternative are in **D31**; the consumer-visible change is
`CHANGELOG.md`'s Changed entry. The two tests that pinned the split were inverted — the dropped-mid-render
test now tells the two failures apart by their detail, since the verdict no longer does.

- An unreachable LOCAL media server: `NotConfigured` or `Failed`?

## Part 300 — the consuming-app survey, and what 3.4.0 shipped from it (2026-09-26)

✅ done 2026-09-26 — **Outcome:** read the four applications that consume the library for what each works
around, then shipped the needs with value in 3.4.0: an HTTP backend's `ProbeAsync` asks its server
(`/v1/models`, `/api/tags`; `ProviderProbeResult.Models`), `MemorySources.Annotation` (D175's trigger met), and
per-request CLI tools (**D190**: `CliToolRequest`, `McpToolHostOptions.ToolsByConsumer` with a `"default"` tier)
— beside the bridge refusing a non-text `Produces` (D147, Breaking) and `docs/task-archive.md` Part 297. D190 went
through a spec, a plan and a fresh final review, whose three Important findings were fixed before release.
Filed rather than built: `TASKS.md` Part 298 (the apps' other needs) and what became `docs/task-archive.md`
Part 315 (D190's deferred minors).
Also: `nuget-unlist`'s bare `--api-key` prompts with typing hidden, and `Lyntai.Storage.InMemory` is unlisted.

- The consuming-app survey and the 3.4.0 additions

## Part 302 — a derived headline is cut near its cap in a spaceless script (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the first item of `docs/task-archive.md` Part 310. `MemoryHeadline.Derive` takes a
space only in the cap's latter half, else cuts at the last text-element boundary, never inside a surrogate
pair — so the graph engine's derived headline and the judge's `ContentChars` note of a Chinese entry no longer
collapse to a leading date. The mechanism is `docs/FIXES.md` 2026-09-26; the consumer-visible line is
`CHANGELOG.md`'s Fixed entry. Sentence ends were deliberately not added as boundaries: the headline's
refusal to split on sentences stands.

- Cut a derived headline or a judge note where the text allows, not at its last space however early

## Part 303 — an annotator that did not answer leaves `MemorySources.Annotation` off (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the second item of `docs/task-archive.md` Part 310. `MemoryAnnotation.Unanswered`
(`Answered: false`) is apart from `None`, an answer about nothing; `LlmMemoryAnnotationPolicy` returns it on
every failure path, an unparseable reply included, and the graph engine records nothing it carries and leaves
the flag off. The choice, and the rejected redefinition of `None`, are **D175**'s amendment; the mechanism is
`docs/FIXES.md` 2026-09-26; `docs/memory.md` §Know whether a write kept its vector and the enum's own doc now
say what a BYO annotator must return on a failure.

- Let the shipped LLM annotator say it did not answer, so `MemorySources.Annotation` sees a failure

## Part 304 — a graph write that lost its vector can skip its annotation (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the third item of `docs/task-archive.md` Part 310. `GraphMemoryEngine.RememberAsync`
embeds before it annotates, and `GraphMemoryOptions.SkipAnnotationWithoutVector` (off by default) skips the
annotation of a write owed a vector — an embedder declared, a vector store wired, `SimilarityK` above zero —
that got none, so a rebuild retrying on a missing `Similarity` pays the annotator once. Why an engine option
rather than the readiness probe or a `MemoryWrite` field is **D175**'s amendment; the rebuild recipe is
`docs/memory.md` §Know whether a write kept its vector. A vector the index refuses after a good embed is not
foreseen, and a skipped write loses the annotator's grade suggestion, as a failed annotation does.

- Let a graph write skip its annotation when its vector fails — D175's deferred trigger, with its cost

## Part 305 — a rerank request can narrow its piece cap (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the fourth item of `docs/task-archive.md` Part 310. `ScoreRequest.MaxPiecesPerInput`
(an init property) narrows the registration's `InputSegmentation.MaxPiecesPerInput` for one call and never
widens it, by the one rule `InputSegmentation.MaxPiecesFor`; the HTTP reranker and the ONNX cross-encoder honour
it wherever they segment. Why a per-request per-input cap where **D177** had refused a per-call total, and why
no piece-counting API (the cap already bounds a call from above), are D177's amendment. The adopter's own
segmenting decorator can now set the cap instead of segmenting a second time.

- Let a deployment choose a segmented rerank call's pieces per REQUEST

## Part 306 — a reranker document's pieces are bounded apart from its query (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the fifth item of `docs/task-archive.md` Part 310. `InputSegmentation.MaxDocumentPiece`
bounds a reranker pair's document pieces in the provider's window unit, each taking the smaller of it and what
the window leaves beside the query — over HTTP in characters, on the ONNX cross-encoder in tokens, segmenting or
truncating. The rule is **D177**'s amendment. It is read only where a window is set, so a deployment whose
reranker declares none sets `MaxInputChars` generously to use it.

- Bound a reranker document's pieces independently of the query

## Part 307 — llama.cpp's physical-batch refusal is `ContextWindowExceeded` (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the sixth item of `docs/task-archive.md` Part 310. `ProviderVerdictClassifier`'s
context pattern matches "physical batch size", so llama-server's HTTP 500 for an input past its batch advances
without a dead-host penalty on the rerank and vector transports, as the 400 already did. "Too large to process"
alone was left unmatched on purpose. The mechanism is `docs/FIXES.md` 2026-09-26; the consumer-visible line is
`CHANGELOG.md`'s Fixed entry.

- Classify llama.cpp's physical-batch refusal as `ContextWindowExceeded`

## Part 308 — leftover keys under an app's own model-only prefix are warned of (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the seventh item of `docs/task-archive.md` Part 310. `LyntaiOptions.ModelOnlyKeyPrefixes`
(default `lyntai.model.`) reaches `KeyValueModelRoutingStore.ModelOnlyKeyPrefixes`, and **D176**'s warn-once lists
each namespace and names, in one warning, every one still holding a key outside the route prefix — so overrides
under a namespace an app's 3.2 prefix option pointed at no longer go inert unannounced. A retry after a failed
listing repeats no warning, since it warns only once every listing succeeded.

- Warn about leftover keys under a model-key prefix of the app's own

## Part 309 — a server refusing `SuppressReasoningFields` is warned of (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the eighth item of `docs/task-archive.md` Part 310. The HTTP chat engine
logs one Warning per registration when a call carrying the configured members is answered with a 4xx the
classifier leaves `Failed`, naming the option and quoting the server, on both doors — the wire says which option
it added (`IHttpChatWire.ConfiguredFieldsOption`) and the failed call carries its status. A startup probe was
refused (**D179**'s amendment): it would spend a generation on every start. `docs/memory.md`'s judge recipe and
the option's XML doc say so.

- Say when a server refuses the configured `SuppressReasoningFields`

## Part 310 — what an adopter's 3.2.0 → 3.4.0 upgrade found (2026-09-26)

✅ done 2026-09-26 — **Outcome:** the backlog's Part 301, closed in one session as eight commits, one archive
Part each: 302 (headline cut in a spaceless script), 303 (`MemoryAnnotation.Unanswered`), 304
(`SkipAnnotationWithoutVector`), 305 (`ScoreRequest.MaxPiecesPerInput`), 306 (`MaxDocumentPiece`), 307 (the
physical-batch refusal), 308 (`ModelOnlyKeyPrefixes`) and 309 (the refused-fields warning). Reported by an
adopting application planning its upgrade; the upstream fixes for all six of its earlier workarounds had shipped
in 3.3.0. Its evidence about the CLI tool host went into `docs/task-archive.md` Part 314's recipe instead.

- What an adopter's 3.2.0 → 3.4.0 upgrade found

## Part 311 — `ToolsByConsumer` is read as it was checked (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the first item of `docs/task-archive.md` Part 315. `McpToolHostProvisioner` copies
the map when it is built, so every spawn reads what the construction check saw; a null list is refused beside an
unknown name, and each refusal names the consumer key that held it. The option's XML doc says so, and
`CHANGELOG.md`'s Fixed entry is the consumer-visible line.

- Snapshot `ToolsByConsumer` when the provisioner is built, and name the consumer in the refusal

## Part 312 — the `ToolsByConsumer` refusal is pinned through the builder (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the second item of `docs/task-archive.md` Part 315.
`CliToolProvisionerResolutionTests.A_bad_ToolsByConsumer_name_fails_the_provider_set_when_first_built_not_the_container`
drives `AddMcpToolHost(connector, o => o.ToolsByConsumer[…])` with a CLI provider and pins where the refusal
lands: the first enumeration of the providers, not `BuildServiceProvider`. It passed on arrival — the behaviour
was right and unstated — so the change is the statement, in `AddMcpToolHost`'s and the option's XML docs.

- Pin the refusal through the builder, and say when it fires

## Part 313 — two test gaps in the CLI tool seam (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the third item of `docs/task-archive.md` Part 315, tests only.
`CliToolRequestTests.A_provisioner_that_predates_the_request_still_runs_on_a_stream` drives the request-blind
member through `StreamAsync` as its twin already did through `CompleteAsync`, and
`McpToolHostSelectionTests.A_list_whose_every_name_is_unknown_is_refused_rather_than_read_as_empty` pins that a
list naming no registered tool is refused rather than hosting nothing. Both passed on arrival.

- Two test gaps in the CLI tool seam

## Part 314 — a compiled deny-by-default `ToolsByConsumer` recipe in README (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the fourth item of `docs/task-archive.md` Part 315. README's MCP section
carries a compiled recipe — `ToolsByConsumer["default"] = []` and one consumer listed — and says why a map matters
even to an app whose own calls alone use tools: the library's model seams spawn the CLI under `"memory"`
(annotation, verification) and `"scoring"` (the LLM scorers), so with no map each hosts every registered tool.
The evidence was an adopter's upgrade from 3.2.0 (`docs/task-archive.md` Part 310). `CLAUDE.md`'s sample
baseline moves to 55/55.

- A one-line `ToolsByConsumer` recipe in README's MCP section

## Part 315 — what D190's review deferred (2026-09-26)

✅ done 2026-09-26 — **Outcome:** the backlog's Part 299 — four Minor findings of the per-request CLI tools
review (**D190**) — closed as four commits: 311 (the map read as it was checked), 312 (the refusal pinned through
the builder, and where it fires stated), 313 (two test gaps) and 314 (the README recipe).

- What D190's review deferred

## Part 316 — the vector-store, verification and annotation contracts get an abstract Facts base (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the first item of `docs/task-archive.md` Part 318, tests only.
`VectorStoreContractFacts`, `MemoryVerificationPolicyContractFacts` and `MemoryAnnotationPolicyContractFacts` sit
beside their contracts, one `[Fact]` per contract method, so a fact added to a contract runs on every derived
implementation by construction. InMemory and SQLite vector stores (`SqliteVectorStoreContractTests`, split out of
`SqliteGovernanceStoreTests`), both shipped verifiers and the shipped annotator derive; Postgres keeps its named
`[SkippableFact]` delegators, which `PostgresContractCoverageTests` already holds. The test count is unchanged;
the verifier's "ids were shown" fixture now names an ordinal past the list, so that fact exerts pressure.

- Give the vector-store, verification and annotation contracts an abstract Facts base

## Part 317 — test comments state the rule, not the history (2026-09-26)

✅ done 2026-09-26 — **Outcome:** closes the second item of `docs/task-archive.md` Part 318, comments only. A
reading pass over every test file (four parallel passes, one rubric) cut work-log provenance — finding dates,
review and plan tags, "archive Part N" birth certificates, pre-3.0 version framing — and restated what a
narration explained as the present-tense rule and mechanism it pins; about 230 files, code byte-identical. It
also corrected comments that had gone stale (a traversal "not task-scoped", write-once metadata, a renamed
class). Five comment allowances ratcheted down; the one lesson that was cut, a seam deletion orphaning its
fixture, is now a `pitfalls.md` trap. Left in place: measurements that live only in a comment
(`MemoryClusterEdgeFormationTests`, `MemorySalienceInversionTests`) and a few traps stated only in their tests.

- Sweep test comments for history narration that carries no tag or date

## Part 318 — what the full review left open (2026-09-25)

✅ done 2026-09-26 — **Outcome:** the backlog's Part 294 — what the full review (`docs/task-archive.md` Part 295)
deliberately left undone — closed: the A1111 down-host ruling (Part 297), the contract Facts bases (Part 316) and
the test comment sweep (Part 317).

- What the full review left open

## Part 319 — SentencePiece tokenization for the ONNX provider (2026-09-26)

✅ done 2026-09-26 — **Outcome:** `TASKS.md` Part 298's first item. D122's trigger fired and **D191** decided it:
an owned, public `Lyntai.Text.SentencePieceTokenizer` reads the Unigram pipeline a `tokenizer.json` declares and
refuses any other component by name; `OnnxProvider` loads it when a directory has no `vocab.txt`, framing rows in
the model's own layout (XLM-R's `<s> q </s></s> d </s>`, every segment 0). `WordPieceEncoding` became
`TokenEncoding` (`### Breaking`). Pinned against HF `tokenizers` and C++ `sentencepiece` by the committed fixture
`devtools/onnx/spm-fixture.py` generates, and live against the C++ port and both multilingual exports. It also
fixed a latent window two positions past a RoBERTa-family position table (`docs/FIXES.md`). The ruling it did NOT
take is `TASKS.md` Part 320; a quantized graph's figures moving between runtimes is a `pitfalls.md` trap. Spec:
`local/superpowers/specs/2026-09-26-sentencepiece-tokenizer-design.md`.

- SentencePiece tokenization for the ONNX provider — D122's trigger has fired

## Part 321 — run-time job schedules, and job progress as a message code (2026-09-26)

✅ done 2026-09-26 — **Outcome:** two of `TASKS.md` Part 298's items, decided in **D192**. `IJobScheduleStore`
(list/get/set/remove) holds schedules added at run time; `JobScheduler` lists it every tick after the build-time
ones, and `KeyValueJobScheduleStore` (`AddJobScheduleStore()`) ships it over the key-value store. The scheduler now
records each schedule's trigger and re-anchors one whose cron or interval changed. `JobMessage` carries a status
line's `Text` with a `Code` and `Arguments`, reported through `JobContext.ReportStageAsync`/`ReportStepAsync(JobMessage)`
and two REQUIRED `IJobStore` members (`### Breaking`), the stage's detail in the new `stage_detail` column
(`M202609262244`); the generation job engine reports `GenerationJobMessages` codes. The design review collapsed a
planned read-only `*Source` seam into the one store interface. Spec:
`local/superpowers/specs/2026-09-26-job-schedules-and-messages-design.md`.

- Schedules added at run time, persisted
- Job progress as a message code plus arguments

## Part 322 — run-time text providers, and tracing every front-door call (2026-09-27)

✅ done 2026-09-27 — **Outcome:** two of `TASKS.md` Part 298's items, decided in **D193**.
`UseTextProviderRegistry()` registers `ITextProviderRegistry` (`Register`/`Unregister`/`SetDefaultCandidates`),
whose immutable snapshot the DEFAULT `TextRouter` reads once per call through a new internal lookup constructor,
so the governance on the default client covers a registered provider; providers are built through the provider
pool at `Register` and benched on their `ProviderKey`. `AddTextCallTracing()` folds a decorator at slot 30 that
records one `"llm"` trace step per call and runs the deterministic scorers after the reply, fail-open;
`TextCallTracing.Into(recorder)` groups a run of calls. The design review renamed a planned `ITextProviderSet`.
Spec: `local/superpowers/specs/2026-09-26-text-provider-set-and-call-tracing-design.md`.

- Edit the text provider set at run time
- Trace and score front-door calls without a wrapper

## Part 323 — vector read-back, filtered search, and re-embedding a graph in place (2026-09-27)

✅ done 2026-09-27 — **Outcome:** the last three of `TASKS.md` Part 298's items, decided in **D194**, which closes
that Part. `IReadableVectorStore.GetAsync` reads stored entries back bit-identical on all three shipped stores;
`IVectorStore` gains a default-bodied filtered `SearchAsync` (`VectorSearchFilter`, an id set in or out) the shipped
stores override in SQL. `IReindexableMemory.ReindexAsync` re-embeds a task's graph memory in place, writing only
vectors, under a lock the engine's `ForgetAsync`/`PruneAsync` now share so a pass never undoes a removal. The owner
chose an id set over metadata and read-by-id over an embed cache. Spec:
`local/superpowers/specs/2026-09-27-vector-read-filter-and-reindex-design.md`.

- Change the embedder without rebuilding the graph
- Read a stored vector back by id, or cache embeddings on the vector call
- Filtered nearest-neighbour search

## Part 325 — a forget racing a graph write (2026-09-27)

✅ done 2026-09-27 — **Outcome:** `TASKS.md` Part 324's one item, which surfaced from the review of
`docs/task-archive.md` Part 323. A graph write now indexes its vector under the removal lock D194 added, after
re-reading that its node survived (`GraphMemoryEngine.IndexUnlessRemovedAsync`), so a `ForgetAsync` landing
between the upsert and the index no longer leaves the forgotten content in the similarity index (**D90**). The
guarantee is per engine instance, and a write's index step now queues behind removals and behind other writes.
Mechanism, the reader-writer alternative that was declined, and the four mutation checks: `docs/FIXES.md`,
2026-09-27. The contract sentence is in `docs/memory.md` §9, "Delete things, deliberately".

- A forget racing a write can leave the write's vector behind

## Part 326 — honouring `sentence_bert_config.json`'s `max_seq_length` (2026-09-27)

✅ done 2026-09-27 — **Outcome:** `TASKS.md` Part 320's one item, ruled under the owner's delegation as **D195**:
honoured. `SentenceTransformerConfig` now narrows the ONNX window to `max_seq_length` as it already did to
`model_max_length`, the smaller one winning and never widening: 256 for all-MiniLM-L6-v2 and 128 for
paraphrase-multilingual-MiniLM-L12-v2, both 512 before. `OnnxProviderOptions.MaxTokens = 512` keeps the old window.
Six `SentenceTransformerConfigTests` cases; the two live tests pinning 512 now pin each export's declaration, and
the 19 ONNX live tests pass against the local models. The local all-MiniLM-L6-v2 copy lacked the file, and the
published export ships it.

- Honour `sentence_bert_config.json`'s `max_seq_length`?

## Part 328 — a real video model through the ComfyUI backend (2026-09-27)

✅ done 2026-09-27 — **Outcome:** `TASKS.md` Part 327's one item, the owner's request; a YES, with no library
change. Wan 2.2 TI2V-5B, run through `ComfyUiProvider` against a local server on the 12 GB laptop GPU, landed a
`video/mp4` view URI from text (131 s cold, weights loading) and from a PNG uploaded through the `first-frame`
role's `input-path` (50 s warm), each 25 frames at 24 fps. The decoded first frame of the image run IS the
uploaded start frame, which the assertions alone could not show. Pinned as
`ComfyUiLiveTests.A_real_video_model_renders_through_the_provider_from_text_and_from_a_first_frame`, gated on
`LYNTAI_COMFYUI_WAN_MODEL`; the workflow is ComfyUI's own `video_wan2_2_5B_ti2v` template, shrunk.
`docs/generation.md` §2 says so. `TASKS.md` Part 33's fal item is untouched: its subject is fal's wire.

- Run Wan 2.2 TI2V-5B through `ComfyUiProvider`, text-to-video and image-to-video

## Part 334 — a BYO runner answers the availability probe (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 331's second item, from an adopter. `IProcessRunner` gains
`CommandExists(string)`, default-bodied `true`, and `CliProviderEngine.IsAvailable` asks the runner instead of
type-testing for `ProcessRunner`, which answers through an explicit implementation of its static probe. So a
local decorator that forwards it keeps a missing CLI skipped by the router, and a runner that does not answer
stays optimistic as before. **D22** now carries the rule and the two rejected shapes. Three
`CliProviderEngineTests` cases: a forwarding decorator over the shipped runner, the RESOLVED exe as the question,
and a non-answering runner that stays optimistic.

- Say why a BYO runner loses the availability check, or let the runner answer it

## Part 335 — a spawn's environment can REMOVE a variable (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 331's first item, from an adopter; with `docs/task-archive.md`
Part 334 it closes that Part. A null value in `environment` removes a variable the host process holds, and the
values are annotated `string?` on every seam that carries them — `IProcessRunner`, `CliProviderEngine`, both CLI
providers and sessions, their registrations — with `ProcessRunner.Start` removing explicitly. **Measured first,
and it changed what the work was**: .NET already omits a null-valued `ProcessStartInfo.Environment` entry from the
child, and the codex merge already copied nulls, so both new tests passed on the old code at runtime; the defect
was the CONTRACT, whose types forbade the null and whose docs never said. The cost is CS8620 for a caller passing
`string` values and CS8614 for a BYO runner declaring them (`CHANGELOG.md`). **D22** holds the rule and the
rejected wrapper type and removal list. Pinned by `ProcessRunnerTests` (removed, set, empty, with a positive
control) and the codex merge.

- Let a spawn's environment REMOVE a variable, not only set one

## Part 336 — a one-shot claude call's disallowed tools, per consumer (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 330's one item, from an adopter whose agent runs deny
`PowerShell` and `Monitor` while its scorer, memory-judge and rephrase calls could not. `ClaudeCliBackend` gains
`CompletionByConsumer` (copied and null-checked on init) mapping a consumer to a new `ClaudeCompletionOptions`,
tiered consumer → `"default"` → none, whose `DisallowedTools` `ClaudeArgs.Build` unions after `AskUserQuestion`.
It rides the backend as codex's `SandboxMode` does, through new `AddClaudeCliProvider(backend, …)` and
`ClaudeCliProvider(runner, options, backend, …)` overloads; the positional forms delegate to them. The rule is a
paragraph of **D190**; `README.md` §CLI backends carries the sample. Eight `ClaudeCompletionOptionsTests`, the
byte-identical argv among them; the agent path is untouched.

- Let a caller narrow a one-shot CLI call's disallowed tools per consumer, as D190 did for the tool host

## Part 337 — which settings sources a claude spawn loads (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 332's one item, from an adopter composing
`--setting-sources project --strict-mcp-config` into its command variable. `ClaudeAgentOptions` and
`ClaudeCompletionOptions` gain `SettingSources` and `StrictMcpConfig`, emitted through one `ClaudeArgs.AddScope`,
so the adopter can drop its command composition. **Measured on claude 2.1.285 at 0 tokens** (scratch config dir, a
blocking `UserPromptSubmit` hook): an empty list is accepted and loads no source, and an unknown name exits 1
("Invalid setting source") before any turn — so the library refuses only an entry the CLI would misread, and
leaves names to the CLI. The rule is a paragraph of **D190**; `README.md` §CLI backends names the pair.

- Add a `--setting-sources` seam and a `--strict-mcp-config` switch to `ClaudeAgentOptions` (and the one-shot path)

## Part 338 — a settings file for the one-shot claude path (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 333's first item, from an adopter that measured
`disableSkillShellExecution` and a blanked `apiKeyHelper` as load-bearing on every call. `ClaudeCompletionOptions`
gains `SettingsPath`, emitted as `--settings` beside the per-consumer flags `docs/task-archive.md` Parts 336 and 337
added, so the adopter hands its one-shot calls the file it already generates for its agent runs. No new
measurement: the adopter's own (a command-line file outranks the project and local scopes, and applies under every
`--setting-sources` value) is what the XML doc states. **D190** names it; `README.md` §CLI backends says what it is for.

- Let a caller hand the one-shot CLI path a settings file, per consumer, as the agent path already can

## Part 339 — the neutral cwd is the process's own directory (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 333's second item, closing the Part. `NeutralWorkingDirectory`
is a per-process `lyntai-cli-<hex>` directory under temp, ensured before every spawn and removed at exit, where
it was the shared temp directory itself. **The item's premise was half wrong, and a measurement said so first**
(claude 2.1.285, 0 tokens): `CLAUDE.md` walks up from the cwd and project settings do not, so the directory closes
the SETTINGS half, and the instructions half the item credited to it is closed by `SettingSources` without
`project` (`docs/task-archive.md` Part 337). **D196** holds the rule and the rejected option override and
per-call directory; the trap and the 0-token method are in `pitfalls.md`; design §6 carries a dated amendment.
Three `CliProviderEngineTests`.

- Spawn one-shot calls from a directory the library owns, not the shared temp directory itself

## Part 340 — a rerank reports the tokens its wire counted (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 329's second item, from an adopter pacing its reranker by
measured time. `HttpRerankTransport` reads `usage.prompt_tokens` into `ScoreResponse.Usage` — null, never zero,
where the wire says nothing (a new nullable `WireJson.Int64`) — so the governed router bills it to the request's
consumer and a pace divides a call's time by what was actually sent. The per-input piece count the item left as
design was NOT shipped: the adopter's llama.cpp reports usage, so it waits on a trigger in **D163**. Six
`HttpRerankTransportTests` cases, one routing the shipped transport through the governed factory into a tracker.

- Let a segmented rerank call REPORT what it sent, so a deployment timing its calls can count them

## Part 341 — an adopter's within-run measurement of D177 against its own segmentation (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 329's first item, closing the Part; a record, not a change.
`docs/memory-measurements.md` §5 gains `rerank-d177-vs-adopter-segmentation` beside
`rerank-segmented-adopter-long-notes`, `ships=no`: BGE found@8 201 → 171 against the adopter's own windows, so its
pre-registered rule keeps its decorator. The result carries the configuration, the link-dynamics reading AS a
reading, the placement reading as REFUTED by the adopter's boundary-window rerun, and the limits. D177's known
limits are unchanged and claim no placement advantage. `docs/task-archive.md` Part 289 names the decorator to
remove; this result says why it stayed.

- Record an adopter's within-run measurement of D177's segmentation against its own

## Part 343 — a hosted one-shot claude call is handed ONE settings file (2026-09-30)

✅ done 2026-09-30 — **Outcome:** `TASKS.md` Part 342's one item, from an adopter whose hosted one-shot calls lost
their `SettingsPath`: the CLI applies only the LAST `--settings`, and the tool host's allow-list followed the
consumer's. `ClaudeCliBackend` now merges the consumer's file into the host's per-call file through a new internal
`ClaudeSettingsJson` and hands that one; a file it cannot read as one JSON object goes last, unchanged, for the CLI to
judge. The item's first suggestion shipped, from the backend rather than the connector, which cannot see the
per-consumer map. **D190** holds the rule and the rejected shapes, `docs/FIXES.md` (2026-09-30) the incident with the
re-measurement, `pitfalls.md` the trap and its 0-token probe. Ten `ClaudeCompletionOptionsTests` cases. The adopter's
decorator can go.

- Hand a hosted one-shot claude call ONE settings file, holding the consumer's settings and the tool host's allow-list

## Part 344 — the GitHub and NuGet presence: a landing README, the guide, and the agent-facing files (2026-10-22)

✅ done 2026-10-22 — **Outcome:** an owner's request to make the library findable — by search, on nuget.org, and by
coding agents writing against it. README became the landing page every package ships (pitch, quickstart, feature
and backend maps, packages, status, agent rules, absolute links) and its 910-line reference moved VERBATIM to
`docs/guide.md`; `llms.txt` and `context7.json` were added, and every package gained an icon, release notes and
its own tags. Two gate halves came with it: `check-links` resolves this repository's absolute URLs and every
`#anchor`, and `check-docs` scans the agent files and holds their rules equal to README's. **D197** holds the
rule and the rejected shapes, `docs/GATES.md` §check-links the URL half, `pitfalls.md` the relative-link trap.
D158's one deliberate "OpenAI-compatible" README mention had already been lost; it is back, in §Backends.

- Update the GitHub presence (docs, topics) for search and publicity, so other agents building apps can see Lyntai

## Part 349 — RV1: a forget is complete across engine instances, not only within one (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the first item of the competitive review's backlog (`TASKS.md` Part 345). A graph
engine's `ForgetAsync` now sweeps the similarity index again after deleting the nodes, and every vector upsert — a
write's index step and a re-embed's write-back — re-reads its node and retracts the vector if it is gone, so a
second process over the same store can no longer leave a forgotten entry's content readable as a vector payload.
The review proposed a persistent tombstone or generation fence; the sweep-and-re-read closes the same window with no
schema change, and **D198** records that choice and its cost (one entry read per indexed write). The trail is
`docs/FIXES.md` 2026-10-24; `docs/memory.md` §5 states the new guarantee.

- RV1 — a forget closes its window across PROCESSES, not only within one engine instance

## Part 350 — RV2: a declared vector space keeps two embedders' vectors apart (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the second item of the competitive review's backlog (`TASKS.md` Part 345).
`UseVectorSpace(id)` wraps the registered vector store (`VectorSpaceStore`, keeping exactly the optional halves
the store has); each collection is stamped with the space that first wrote it, a write or read-back across spaces
throws, a search finds nothing and warns, and `ReindexAsync` re-stamps a collection only after a clean pass. The
review proposed a versioned shadow index with an atomic cutover; **D194** had refused the shadow space, so this
ships the identity half only, and **D199** records why the stamp lives in the vector store and why an unstamped
collection is adopted. `docs/memory.md` §Re-embed carries the usage. A resumable re-embed remains unbuilt.

- RV2 — a stored vector says which vector space wrote it, and recall refuses a mismatch

## Part 351 — RV3: `verify`'s test step records what it EXECUTED, and a skipped Postgres leg fails (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the third item of the competitive review's backlog (`TASKS.md` Part 345).
`dev.mjs test` emits a trx and reduces it (`devtools/scripts/_test-evidence.mjs`) to
a gitignored `summary.json` — the trio plus every skip bucketed by reason — and fails when a Postgres
fact skipped unless the run sets `LYNTAI_ALLOW_POSTGRES_SKIP=1`, so a Docker-down run no longer reads green.
The leg is identified by the `Postgres/Docker unavailable` prefix `PostgresFixture.InitError` now carries, held
by a guard test over the test sources. The xUnit trio is still re-measured by hand: the summary records it,
nothing compares it with `CLAUDE.md`. `docs/GATES.md` §test is the gate; the trx `Counters` trap is in `pitfalls.md`.

- RV3 — `verify` writes what its test step EXECUTED, so a skipped Postgres leg cannot read green

## Part 352 — RV4: a host can deny a consumer's CLI and MCP tools by default (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the fourth item of the competitive review's backlog (`TASKS.md` Part 345). The
MCP half already existed: `McpToolHostOptions.ToolsByConsumer["default"] = []` denies every unlisted consumer, and
tests pinned it. The gap was the one-shot claude call's BUILT-IN tools, which `DisallowedTools` could only deny by
name. `ClaudeCompletionOptions.Tools` renders `--tools` as an allow-list, `[]` leaving none while a hosted call's MCP
tools still reach it. **D190** records the choice and the measurement; `docs/guide.md` shows deny-by-default in both
maps. No default changed: flipping either map's no-entry tier is a Breaking ruling left to the owner.

- RV4 — a host can deny CLI and MCP tools by default, so a `memory` or `scoring` call gets none

## Part 353 — RV5: a recall can EXPLAIN itself, per candidate (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the fifth item of the competitive review's backlog (`TASKS.md` Part 346).
`MemoryQuery.Explain` (init-only, default off) makes a graph engine attach `MemoryRecall.Candidates`: per
candidate its seed-channel ranks, hop, policy score, position, verifier verdict and a `MemoryCandidateOutcome`
— returned, floored, cut by the limit, filtered by the verifier, cut by the budget — read off the sets the
recall already built, so nothing it returns, reinforces or logs moves. A blend concatenates its members' lists
and re-reports its own cut. **D200** records why a per-query flag on the same recall beat a separate method and
a log trace; `docs/memory.md` §See why an entry was not returned carries the usage. Lexical, semantic and
curated engines leave it null.

- RV5 — a recall can EXPLAIN itself: per-candidate channel, rank, hop, score and why it was cut

## Part 354 — RV6: a composition reports what it left out, and why (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the sixth item of the competitive review's backlog (`TASKS.md` Part 346).
`MemoryComposition.RenderWithManifest` returns `Render`'s text byte for byte beside one `MemoryCompositionEntry`
per item, in the caller's order: its section, a `MemoryCompositionOutcome` — rendered, cut by the budget, or a
duplicate of a line already rendered, the only two cuts the renderer makes — and the CHARACTERS its line costs
against the budget. `Render` is now that method's `.Text`, so the two cannot diverge, and the in-band
authoritative omission line is unchanged. **D201** records why it is a second door with its own enum rather
than a value on D200's `MemoryCandidateOutcome`; `docs/memory.md` §Compose a prompt from your own retrieval
carries the usage. `ComposeAsync` and `IPromptComposer` are untouched.

- RV6 — a composition reports what it left out, and why

## Part 355 — RV7: the wiring check is data a host reads, and a graph store reports its size (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the seventh item of the competitive review's backlog (`TASKS.md` Part 346).
`MemoryWiringReport`, a container service registered with the first `AddMemoryEngine`, carries each **D85**
finding as a `MemoryWiringFinding` — its `MemoryWiringProblem`, the engine it is about, the logged sentence —
while the factory's Warning log and `StrictWiring()` failure are unchanged. `ICountableMemoryGraphStore`, which
all four shipped stores implement and two new contract facts pin on each, counts entries, authoritative entries,
links and distinct subjects per engine, task and scope; `GraphMemoryEngine.CountAsync` adds `Buried`, the
associative entries its retrievability puts below the floor, and answers `null` over a store that cannot count.
**D202** records why the findings are a service, the count is optional and burial is the engine's;
`docs/memory.md` §Check how a memory is wired, and how much it holds carries the usage. No `--fix`, by design.

- RV7 — the memory wiring check is data a host can read, and a store can report its own size

## Part 356 — RV8: every wired memory bench writes one result shape, and two runs compare paired (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the eighth item of the competitive review's backlog (`TASKS.md` Part 346).
`bench/Lyntai.Benchmarks/BenchResults.cs` writes one JSONL row per arm × question — bench, metric, arm, a
dataset-stable question id, hit (`null` = undecidable, never a miss), optional score and latency, a
configuration hash over the arguments and `LYNTAI_*` environment, run time and commit — into
`devtools/_bench-results/`. Wired: `memory-locomo` (`--retrieval`, `--shots`, QA; the id is `conv:qa-index`)
and `memory-longmemeval` (default and `--extract`). `node devtools/dev.mjs bench-compare` pairs two files and
prints hit rates, discordant counts and McNemar exact, refusing a metric, question-set or configuration
mismatch; its test pins it to two published `BenchStats.McNemarExact` figures. `docs/GATES.md` §`memory-*` is
the usage; the other sweeps, the ad-hoc `--dump` files and LongMemEval's temporal modes are not wired.

- RV8 — every memory bench writes one result shape, and two runs compare paired

## Part 357 — RV9: a curated entry carries a revision, and an update can refuse a stale one (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the ninth item of the competitive review's backlog (`TASKS.md` Part 346).
`CuratedMemory.Revision` is 1 when an entry is added and advances on every write; the optional
`IRevisionedCuratedMemoryStore` adds an `UpdateAsync(id, expectedRevision, …)` overload whose
`CuratedUpdateOutcome` tells `Updated` from `NotFound`, `Stale` and `Refused`, checked and written in one atomic
step — the SQL `WHERE` carries the revision, and the in-process stores check under their lock. All four shipped
stores implement it, and three new contract facts pin it on each, a race of eight writers on one revision among
them. One additive migration, `M202610241721_CuratedRevision` (`NOT NULL DEFAULT 1`), on SQLite and Postgres, and
`CuratedRevisionMigrationTests` pins that an entry written before it reads revision 1. **D203** records why the
check is an optional capability and why 0 means untracked. It landed additive, NOT held for the major: no stored
row or consumer call has to change.

- RV9 — a curated fact carries a revision, and an update can refuse a stale one

## Part 358 — RV10: curated memory is exported and imported as scoped, versioned JSONL (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the tenth item of the competitive review's backlog (`TASKS.md` Part 346).
`IPortableMemory` (`ExportAsync` / `ImportAsync`), an optional capability beside `IPrunableMemory`, is implemented
by `CuratedMemoryEngine`; the blend fans the export out and routes an import by each line's `engine`. Both verbs
name a task with no default. An import writes under the task and scope it names, through the store's dedup
identity, so a second import adds nothing and an entry the target holds is never overwritten; a malformed or
newer-version line refuses the whole file before any write. `MemoryPortabilityTests` pins scoping, a SQLite →
InMemory/FileSystem round trip, idempotence, retargeting and refusal. **D204** records the format, the scope rule,
the no-vectors rule and the honest limit — a file taken before a forget brings the content back; `docs/memory.md`
§Carry a memory to another store is the schema and usage. The graph half is `TASKS.md` RV25: it needs a store
write that keeps decay state, which `UpsertAsync` does not.

- RV10 — memory can be EXPORTED and IMPORTED in a portable form, scoped and never resurrecting

## Part 359 — RV11: a request can refuse to have its schema or tools degraded (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the first item of the competitive review's governed-calls group (`TASKS.md`
Part 347). `TextRequest.RequireNativeSupport` (opt-in, default unchanged) makes `TextRouter.SelectLive` skip a
candidate whose `ProviderCapabilities` declare no `SupportsStructuredOutput` (new) for a schema, or no native tool
calls for tools — the streaming flag on a stream — as a capability gap whose reason joins the skipped list; all
skipped answers `Unsupported`. HTTP and Ollama chat declare it; the CLIs and LLamaSharp do not. The response cache
folds the flag in only when set. `TextRouterNativeSupportTests` and `StructuredOutputPostureTests` pin it; **D205**
records why it is per request and opt-in.

- RV11 — a schema- or tool-bearing request skips a candidate that cannot honour it

## Part 360 — RV12: a usage budget can be a hard cap, by reserving before a call (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the second item of the competitive review's governed-calls group (`TASKS.md`
Part 347). The optional `IReservingUsageTracker` (`ReserveAsync` / `ReconcileAsync`, judged by
`UsageCaps.ExceededBy`) is implemented by the in-memory, SQLite and Postgres trackers — atomic on both databases,
migration `M202610241822_UsageReservation` adding `lyntai_usage_reservation`. `BudgetGate` reserves when a tracker
can and `BudgetOptions.ReserveCostUsd` / `ReserveTokens` is set, and settles in a `finally`, so a failed, cancelled
or abandoned call releases its hold; the text door, the router's governance and the inline and streaming media doors
use it. `UsageReservationContract` (all three backends) and `UsageReservationBudgetTests` pin it; **D206** records
why it is optional and opted into by the hold.

- RV12 — a budget can RESERVE before a call and reconcile after, for a host that needs a hard cap

## Part 361 — RV13: the front door opens one span per call, carrying the consumer (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the third item of the competitive review's governed-calls group (`TASKS.md`
Part 347). The internal `CallSpanTextClient` wraps refusal screening in the shared front-door fold, so every text
client, default and named, completion and stream, opens one `lyntai.call` span tagged `lyntai.consumer`, and every
`chat {model}` attempt span nests under it; `ProviderRouter<,>.CallAsync` opens the same span for embeds, reranks
and application kinds. The span carries the verdict the caller got, ends with a stream however it ends, and records
no body. The media doors are not covered. `CallSpanTests` pins it; **D207** records why it opens outermost and
carries no `gen_ai.*` tag.

- RV13 — the front door opens ONE span per call, carrying the consumer, and attempts nest under it

## Part 362 — RV14: the response cache can be partitioned by consumer, opt-in (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the fourth item of the competitive review's governed-calls group (`TASKS.md`
Part 347). `CacheOptions.PartitionByConsumer` (default false) makes the front door store and read under
`ResponseCacheKey.ForConsumer`, the `For` key prefixed with the lower-cased consumer, so two consumers never share
an entry on any backend; every backend is untouched because the prefix rides on the key. `For` and the default are
unchanged, pinned by the existing key value and a test that the stored key IS `For` with the option off.
`ResponseCacheTests` pins it; **D208** records why a prefix, opt-in, rather than a hashed component or a custom store.

- RV14 — the response cache can be partitioned by consumer, opt-in; the key excludes `Consumer` on purpose, which
  is right for one trust domain and a cross-consumer leak for two

## Part 363 — RV15: a graph memory pins its embedder the way verification pins its reranker (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the fifth item of the competitive review's governed-calls group (`TASKS.md`
Part 347). `GraphMemoryOptions.VectorProviderId` narrows a graph engine's embedding to one backend on all three
paths — write, semantic-seed query (via `MemorySeedRequest.VectorProviderId`) and `ReindexAsync` — so a pinned
embed never fails over to another model, which a declared vector space cannot see. A mis-pin throws at
composition, as **D148**'s does; a pin with no vector store is `MemoryWiringProblem.PinnedVectorProviderWithoutIndex`.
`docs/model-tasks.md` no longer says memory embedding is never batched: the re-embed is (**D194**).
`VectorProviderPinTests` pins it; **D209** records why per engine and why no fallback.

- RV15 — a memory engine can pin its EMBEDDER the way verification pins its reranker

## Part 364 — RV16: a tool call can be approved before it runs, on every door (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the sixth item of the competitive review's governed-calls group (`TASKS.md`
Part 347). `IToolApprover`, a DI collection registered with `AddToolApprover`, is consulted inside
`ToolInvocation.InvokeGatedAsync` — the flow the native and prompt tool loop and the hosted MCP endpoint already
shared — after the guard's argument gate and only for a tool that exists. Every approver must approve; a refusal
or a throwing approver is `GatedToolResult.Denied`, an error observation carrying the reason, and the loop goes
on. The MCP host puts calls under the consumer whose CLI call stood it up. `ToolApprovalTests` pins it on all three
transports and through DI; **D210** records why a collection inside the shared flow, all-must-approve and fail
closed; `docs/guide.md` §Tool-calling carries the usage.

- RV16 — a tool call can be APPROVED before it runs, through one seam every transport consults

## Part 365 — RV17: a reader can tell when to use Lyntai and when not to, and start from a scenario (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the seventh item of the competitive review's governed-calls group (`TASKS.md`
Part 347). `docs/guide.md` §When to use Lyntai, and when not to says where the library fits and where
Microsoft Agent Framework, LiteLLM or a memory service (Mem0, Zep) is the better choice, stating what the tree
lacks: no Agent Framework or MEAI adapter (**D146**), no gateway, no fact extraction and no valid time (**D90**).
§Start from a scenario adds three compiled programs (routed text with a fallback and a hard token cap,
long-term memory for an assistant, tool calling with approval), which `check-samples` counts. The scenarios are
fenced blocks rather than `samples/` projects: they are compiled by an existing gate and enter no registry.
README and `llms.txt` link to both.

- RV17 — a reader can tell when to use Lyntai and when not to, and start from a scenario

## Part 366 — RV21: every storage contract runs on every backend structurally, Postgres included (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the eighth item of the competitive review's governed-calls group (`TASKS.md`
Part 347). Each `*ContractFacts` base now derives `StoreContractSuite<T>` and runs its contract through one
`[ContractFacts]` theory; the twelve Postgres suites in `PostgresContractTests` derive the same bases, replacing
157 hand-written delegators, and `PostgresContractCoverageTests`' source scan gave way to
`StoreContractCoverageTests`. Five facts excused on the shared container now run there, cleared first as
`[Unscoped]`; all passed, so no backend bug. SQLite's bm25 exclusion is an `[ExcludesFact]`. **D211** records why.

- RV21 — every storage contract runs on Postgres STRUCTURALLY, not through hand-kept delegators

## Part 367 — RV22: a handler that succeeded before its completion was lost is redelivered (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the ninth item of the competitive review's governed-calls group (`TASKS.md`
Part 347). Test-only: the runner already redelivers, so no `src/` defect. `ClaimThrowingJobStore` became
`Faulting`, a forwarding `DispatchProxy` that throws from any member a test names. Two `JobRunnerTests` pin both
windows: `CompleteAsync` alone throwing requeues the job through the fenced `FailAsync` and the next claim runs
the handler again; every outcome write throwing leaves it `Running` until its lease lapses, then it is
re-claimed and run again. `IJobHandler`'s idempotency paragraph now names a lost completion as a redelivery.

- RV22 — a handler that succeeded before its completion was lost is redelivered

## Part 368 — RV24: an interrupted re-embed resumes where it stopped (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the tenth item of the competitive review's governed-calls group (`TASKS.md`
Part 347). `GraphMemoryEngine.ReindexAsync` goes in entry-id order and, under a declared vector space, replaces
each collection's stamp with a MOVING mark (`VectorSpaceStore.MarkMovingAsync`) carrying the id through which it is
re-embedded; a rerun into the same space skips those entries, counted in the new `MemoryReindexResult.Resumed`.
It also closed a hole RV2 left unshipped: releasing the stamp let the pass's first write re-claim the collection,
so an interrupted pass left it stamped with two models inside; a moving collection is now searched by neither
space and written only by its target. No migration: the mark lives in the stamp. **D212** records the choice;
`docs/memory.md` §Re-embed the usage; seven `MemoryReindexTests` facts pin it.

- RV24 — a re-embed can resume where an interrupted one stopped

## Part 369 — RV25: a graph memory is exported and imported with its decay state and links (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the last item of the competitive review's memory group (`TASKS.md` Part 346, now
retired). `GraphMemoryEngine` implements `IPortableMemory` over the optional `IPortableMemoryGraphStore` — an export
read, a node insert that keeps stability, difficulty, recall count, signals, provenance, grade and subjects, and a
link insert — which all four shipped stores implement; `graph` and `link` lines carry each age relative to the
engine's head, re-anchored on import through `MemoryGraphAnchor` without advancing the target. A held identity is
never refreshed, a re-import writes nothing, and a link to an entry outside the file is counted in
`MemoryImportResult.LinksDropped`. Three contract facts run on every backend; `GraphMemoryPortabilityTests` pins the
round trip, burial and recall. No migration. **D213** records the choices; `docs/memory.md` §Carry a memory to
another store the schema.

- RV25 — a GRAPH memory can be exported and imported through `IPortableMemory`, decay state and links included

## Part 370 — RV23: recall measured in three layers, candidate → ranked → answered, on two corpora (2026-10-24)

✅ done 2026-10-24 — **Outcome:** the last item of the competitive review's governed-calls group (`TASKS.md`
Part 347, now retired). `--layers` on `memory-locomo` and `memory-longmemeval` (`RecallLayers.cs`) scores per
question whether gold evidence was a candidate of an `Explain` recall (**D200**), on the reader's page, and
answered right, into one RV8 result file. One run per corpus, YES and NO pre-registered. LoCoMo is a YES —
ranking loses most at the shipped defaults; LongMemEval knowledge-update a refutation — reading does. No default
moved: the arm that recovers LoCoMo's ranking loss costs LongMemEval, and a reranker is a model, not a default.
`docs/memory.md` §What it costs you NOT to use a judge carries the recommendation; the figures are
`docs/memory-measurements.md` §5, `layers-locomo-lyntai-n200` and `layers-lme-ku-lyntai-haystack-n70`.

- RV23 — measure recall in three layers, candidate → ranked → answered, on two corpora

## Part 371 — LANES — Lyntai declares its lanes, and a guard holds every tracked file to them (2026-10-24)

✅ done 2026-10-24 — **Outcome:** `daoris.lanes.json` declares seven lanes (`records` the steward, `memory`,
`storage`, `inference`, `generation`, `platform`, `tools`) and four laneless groups; `check-lanes` in `verify`
refuses a file in no lane, a file both owned and laneless, a glob that matches nothing and a malformed map
(`docs/GATES.md` §check-lanes). `.gitattributes` union-merges the four append-only records. No backlog item;
nothing a consumer sees, so no changelog line. **D214** records the choices.

- LANES — declare the lanes, gate the map, union-merge the append-only records

## Part 372 — RV19: valid time on a memory write, and explicit supersession (2026-10-25)

✅ done 2026-10-25 — **Outcome:** the owner reopened **D106**. `MemoryWrite.ValidFrom`, `ValidTo` and
`Supersedes` state when a fact held and what it replaces; `MemoryQuery.Validity` reads current (the default),
as of an instant, or history, applied to the gathered page. A supersession ends an entry without deleting,
burying or reinforcing it, and nothing is inferred from text. Stores hold it through the optional
`ITemporalMemoryGraphStore` (all four shipped stores, one additive migration per SQL backend); graph export
uses format version 2 only for timed lines. An independent review's three findings landed in `05f1d8be`.
**D215** records the choices; `docs/memory.md` §Say when a fact held, and what it replaced the usage. Lane
session, quest `#3b08b75bf2b7`, lanes `memory+storage`.

- RV19 — valid-time on a memory write, so a fact can be SUPERSEDED rather than buried or deleted

## Part 373 — RV18: the `IChatClient` composition, tested both ways, and no adapter to rebuild (2026-10-25)

✅ done 2026-10-25 — **Outcome:** the owner approved "yes if needed"; the assessment found no general gap a
package would close. `docs/extensions-ai.md` composes an `IChatClient` into Lyntai through `AddBridgeProvider`
and Lyntai out as one through a consumer-owned class, both copied from source the suite runs and held to it by
`RecipeDocTests`. The bridge's missing provider timeout was a real gap and is fixed (`docs/FIXES.md`,
2026-10-25). Nothing in `src/` gains MEAI. **D216** records the choice and its reconsider triggers. Lane
session, quest `#dc16098144ca`, lanes `inference+platform`.

- RV18 — assess and, if needed, build an Agent Framework / `Microsoft.Extensions.AI` adapter

## Part 374 — RV20: an LLM-extracted profile on valid time, measured and refused (2026-10-25)

✅ done 2026-10-25 — **Outcome:** a refutation, by the rule registered before the first run (`62250b42`).
`memory-longmemeval --profile --haystack` scored a 4B-extracted profile on RV19's valid time beside the raw turns
against raw memory with decay: no significant gain at the answer, and the same facts without valid time did as
well. The binding failure is attribute identity — a revised value rarely landed under its predecessor's key.
Nothing ships; the bench gains `--profile`, `--writer-url`/`--writer-model` and `--identity-only`. **D217**
records the refusal and its re-open triggers; `docs/memory-measurements.md` §5 `profile-valid-time-haystack-4b`
the figures and the strong-extractor run not taken; `docs/memory.md` the recommendation. Lane session, quest
`#1eac4b856e06`, lanes `memory+platform`.

- RV20 — assess and, if needed, rebuild LLM fact extraction and a user profile

## Part 378 — RV26, VN1 and AG9: the three owner rulings of the vNext fold (2026-10-28)

✅ done 2026-10-28 — **Outcome:** **RV26 YES**, the owner's own ruling (**D220**): a model-free profile is built
through VN2, a prototype on its winner held to RV27's Track A, and a package only through VN1's gate, with no
type in Core. **VN1 YES within a bound** (**D221**): D25 gains the whole promotion gate as its second reason, one
version train and every D70 obligation standing, nothing moves now. **AG9 YES within a bound** (**D222**): an
optional, host-enabled, version-validated, bounded usage reading with its side effects declared, unknown on any
failure. VN1 and AG9 were decided by the coordinating parent session on the owner's delegation, with an
independent read of these records by Codex, which read VN1 and AG9 as yes within a bound and RV26 as NO, on the
ground the owner overruled. RV26 and VN1 left `TASKS.md`; AG9 stayed in Part 376 as a build row after AG1 to AG3; VN2 became
startable with two added questions, RV27 and a new RV28 wait on it. Quest `#9e96d5bef23e`, lane `records`.

- RV26 — a schema-first user profile, read with no search and no model call
- VN1 — does D25 gain a second reason for a package?
- AG9 — may a door read an account's usage through the vendor's own server? (the ruling; the row stays open)

## Part 379 — a real record set far larger than the library's own, and what it found (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `memory-corpus` measured the engines on 11,112 chunks of real records (795
questions, six kinds, one English corpus). The shipped ranking loses the answer on an archive that does not age;
the original text outranks an amending one; ending a whole document by link cut an amendment's own recall from 66%
to 14%; an embedder adds little to word matching there (`docs/memory-measurements.md` §5, six `corpus-*` results).
Two cost fixes landed with tests and no behaviour change: the SQLite vector store's single-pass search (recall p50
1,461 to 515 ms) and the in-memory store's bounded top-k that copies the vector it is given, and one transaction
per batch of edges in the SQLite graph store (linked ingest 516 s to 210 s). The recipe is `docs/memory.md` §9;
**D223** keeps it a recipe; the three open costs are `TASKS.md` Part 380; the amendment evidence is what **D220**
hands VN2. Lane session, quest `#3a3744941b80`, lane `memory`; the storage fixes are outside it and were flagged.

- Test Lyntai's long-term memory against a real corpus far larger than its own, and improve what it finds

## Part 381 — AG2: the agent event stream completed with a plan and a usage reading (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `e79c415c` (merged `f82058af`). The stream gains `PlanUpdated` (the agent's whole
plan as it now stands) and `UsageReading` (nullable counts, a unit, a scope of turn or cumulative, and the time the
library read it), so a count a door never reports is unknown and not 0. Both CLI readers fold recorded captures into
the same shape; `UsageLive` and `UsageFinal` are unchanged, and the baseline diff is additive only. Codex's
`todo_list` is now a plan and no longer surfaces as a tool step. `SessionEnded` says it ends the turn, the
conversation being the resume token. The decision is **D219**; the surface is in `docs/guide.md` §CLI-agent session.
Lane session, lanes `platform` + `inference`.

- AG2 — the event stream completed

## Part 382 — AG1: a failed agent turn says what failed, its kind, its restriction and its delivery (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `44c8d45b` (merged `6da869df`). `SessionEnded.Failure` is an `AgentFailure`: a kind
(limit, access, transient, fatal), an optional restriction (cause, subject, recovery), a delivery (never sent, taken,
uncertain) and what decided it. Each door reads its own failure fields before a sentence; the sentences stay in
`ProviderVerdictClassifier`, and the kinds map onto the existing verdicts and add none. **A change a user sees:**
"You've hit your usage limit" and a spend cap now read as `RateLimited` (`CHANGELOG.md`). The Claude captures are
source-derived, not recorded. The reading is `docs/guide.md` §CLI-agent session and `.agents/knowledge/llm-and-router.md`.
Lane session, lanes `platform` + `inference`.

- AG1 — failure kinds, restriction facts and delivery on the two existing doors

## Part 383 — VN2: profile ownership, a projection over curated memory (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `e60b57a7` (merged `743ee9bc`). The comparison ran one scenario set on a projection
over curated memory and a claim ledger, over the SQLite and file stores, with the partial amendment and the
second-authority cases **D220** added; the projection wins, recorded as **D224**. Both passed every deterministic
scenario and read the real records exactly; they split on two writers correcting one claim (20 of 20 single winners
against the ledger leaving the refused claim live). No public type, package or default changed: both options are
test-only code (`tests/Lyntai.Tests/Memory/Prototype/`). The proposal is `docs/vnext-modular-capabilities.md` §6 and
the measurements `docs/memory-measurements.md` §5. It opened RV27 and RV28. Lane session, lane `memory`.

- VN2 — profile ownership: a projection over curated memory, or a claim ledger

## Part 384 — AG3: the provider description, registry and conformance theory (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `b6ad51ec` (merged `00812737`). `AgentProviderDescriptor`, `IAgentProvider`,
`AgentProviderRegistry` (an unknown id throws and names what exists), an `AgentProvider` wrapper that refuses an
`Unsupported` option before a spawn, and `LyntaiBuilder.AddAgentProvider`. One theory holds every registered
provider to every ability, an unmeasured one `Unknown`. **Readings the session left:** the keyed Codex session still
logs and spawns with `DisallowedTools` where the provider refuses it (`CodexAgentSessionTests.cs:517`,
`docs/guide.md`), kept so no consumer changed; Codex resume is `Measured`, every other claim `Declared`, Codex plan
events `Unknown`; accounts are left out of the descriptor for AG5; no `IAgentFailureReader` was built, the two doors
reading their failure in their own readers. Lane session, lanes `platform` + `inference`.

- AG3 — the provider description, registry and conformance theory

## Part 385 — AG4: a bounded retry decorator (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `cacde2fa` (merged `c245bac4`). `RetryingAgentSession`, `AgentRetryOptions` and
`LyntaiBuilder.AddAgentRetry`, off unless registered. It retries AG1's `Transient` kind only, by its delivery: never
sent resends, taken resumes with a continue word, uncertain is not retried. **The public defaults are now frozen
(D70):** 2 retries, a 2 s first wait doubling to 30 s, no jitter, the continue word `continue`. Proof is under a fake
clock, with two mutations each turning a test red. Lane session, lane `platform`.

- AG4 — a bounded retry decorator

## Part 386 — AG5: an account reaching a door (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `47103cf4` (merged `90d4c37a`). `AgentSessionOptions.Account` is an `AgentAccount`
(`Provider`, `Name`, `Home`: three strings and nothing that could carry a credential). Each CLI door maps it to its own
configuration-home variable for that turn only (`CLAUDE_CONFIG_DIR`, `CODEX_HOME`), and the description states the new
`accounts` ability with an `AgentAccountMapping`. Refused before any spawn: another provider's account, a door that
states `accounts` unsupported, and a blank name or a blank or control-character home. A test pins that the home is
byte-identical and a sentinel secret in it appears in no event, log, argv or stdin. **Readings the session left:** the
other-provider refusal sits in `AgentProvider`, not the raw sessions, which do not know the id they were registered
under, so a keyed session maps whatever it is handed; `Home` is checked neither for existence nor for being absolute,
because the runner seam may place the child elsewhere (**D20**); a host's own `IAgentProvider` that does not state
`accounts` is not caught by the provider's constructor, and its `Unknown` default lets an account through. The reading
is `docs/guide.md` §CLI-agent session. Lane session, lane `inference`.

- AG5 — an account reaching a door

## Part 387 — RV27 Track A: the profile gate, 42 cases in 9 buckets (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `f917a4b4` and `ac36838c` (merged `f36b3265`). The cases, five projections with one
deliberate flaw each, and `node devtools/dev.mjs memory-profile` (no model; RV8 rows, metric `case-pass`, one arm per
projection and bucket, paired by `bench-compare`) are in `tests/Lyntai.Tests/Memory/Prototype/`; `ProfileTrackATests`
runs them in `verify`. Each broken projection fails the bucket it should and every bucket is failed by one. The gate
passed VN2's projection 40 of 42 and found a defect, fixed in two lines (a correction took any row id as its
predecessor, so a handle read under one subject ended another's claim), and two gaps it declared by ratchet: an import
that dedups on (kind, content) and a replayed event delivered to four writers at once. RV28 closed both. The numbers
are `docs/archive/memory-measurements-retired.md` `profile-track-a-gate`. **Track B stays unbuilt and is not a row**: it is the
extractor option **D220** keeps behind **D217**'s trigger, which the ruling does not meet. Cases left out need that
extractor (negation, third-party and reported speech, a one-off request against a standing preference) or a seam the
projection lacks (conflicting scopes, a provider fault). **The review's second round closed around it** (the Part
that held RV27 and RV28 left the backlog with them): GAP-119 shipped as RV19 (**D215**); GAP-116/117/122 were RV20's
build, refused on measurement (**D217**); GAP-120 is covered by `ClientName`, `ProviderId` and `VectorProviderId`
(**D209**); GAP-123 is refused by **D167** and **D168** and reopens only on a new measurement. Nothing user-visible
changed. Lane session, lane `memory`.

- RV27 — the profile and ingestion benchmark (GAP-125: the review's P01–P16 cases)

## Part 388 — AG7: a transcript and a brief that travel (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `c10306fc` (merged `3168873d`). In `Lyntai.Core`: `AgentTranscriptRecorder` and the
`RecordingAgentSession` decorator fold a turn into an `AgentTranscript`; `AgentBriefComposer.Brief` makes a bounded
brief with no model, no memory engine and no clock (`Brief`, not `Compose`, which `check-api-vocabulary` retires on the
frozen surface); `AgentHandover.Decide` resumes only for the same provider, door and account with a stated `resume`
and otherwise names why it starts fresh. The bound is `AgentBriefOptions.MaxCharacters` (6000, `AddAgentBrief`), in
Unicode characters, cut in a fixed order and whole-or-nothing (**D228**). Every agent line is quoted behind `> `, so an
agent's claim cannot pose as the host's words. Proof: golden English and Chinese briefs, the order asserted at every
bound, hostile agent text, the decision over every door, and an IL scan finding no memory type. **Readings:** host
facts are cuttable and `SystemPrompt` counts as the host's words; `RecordingAgentSession` is built by hand, not
DI-wrapped like `AddAgentRetry`, because a transcript belongs to one conversation. Lane session, lane `platform`.

- AG7 — a transcript and a brief that travel

## Part 389 — AG6: the account pool and its restriction reducer (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `03a17e96` (merged `0e04f314`). `AgentAccountPool` (`PickAsync` once per turn,
`ReportAsync` with the turn's end), the pure `AgentPoolReducer`, `AgentPoolOptions`, `IAgentAccountPolicy` (an ordered
walk ships; no second implementation) and `IAgentAllowanceSource`, with `AddAgentAccountPool`. A hold per scope and
cause, every covering hold permitting; a failure holds its own restriction; a stated reset or a `ClearAsync(id,
revision)` buys one leased attempt, not free passage; older evidence never undoes a newer failure; state is one
key-value entry per hold, process-only without a store. The rules and what they rejected are **D227**. Two processes
sharing one pool are out of scope, stated on the type and in the guide. 37 tests under a fake clock. **Readings:** a
bare 429 is `Rate` with unknown recovery and holds its seat until the host clears it or sets `UnknownProbeAfter`; no
door supplies an allowance today, found by `is` over the registered providers as **D203** does for capabilities;
`ReportReadingAsync` takes primitives, so AG9's reading froze no shape. Lane session, lane `platform`.

- AG6 — the account pool and its restriction reducer

## Part 390 — RV28: the profile prototype passes Track A 42 of 42 (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `f84cc43d` (merged `39833655`). `ProfileOverCurated` on **D224**'s winner, still
test-only under `tests/Lyntai.Tests/Memory/Prototype/` (no profile type in Core, **D218**), passes RV27's Track A 42 of
42 on SQLite and files with no declared gap left: an import that finds a claim by id, so a value a field held twice
comes back twice, and writers that agree on the lowest row as the survivor of one event. The replay case now counts
stored entries as well as history. **D224**'s accepted costs are proved on both stores: a crash between a correction's
two writes fails closed and completes once on redelivery, and an entry edited in place or added by hand is reported
and never read. The authority is the entry, and a partial amendment leaves every other claim equal down to its
revision. The result is `docs/memory-measurements.md` §5 `profile-prototype-rv28`, which supersedes
`profile-track-a-gate` (`docs/archive/memory-measurements-retired.md`). **D224 needs no amendment**: its re-open condition did not occur. The limits it could carry
(the checksum does not cover a rename or the end and successor a correction writes; a racing writer can hold a handle
to a copy a peer removed) are in that entry. A package still waits on **D221**'s gate. Nothing user-visible changed.
Lane session, lane `memory`.

- RV28 — a model-free schema-first profile prototype on VN2's winner

## Part 391 — AG8: an ACP door and its stand-in (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `d26224e1` (merged `b522a04b`). `AddAcpAgentSession` registers an agent speaking
the Agent Client Protocol as its own keyed session and provider, one door `acp` (**D225**), through
`IProcessRunner.ExchangeLinesAsync`, a live-stdin member added for it (**D226**). A turn is `initialize`, `session/new`
and `session/prompt`; `session/resume` or `session/load` follows what the agent states; a permission request is
rejected, allowed once or cancelled by the access mode; failures read into AG1's kinds. The stand-in is
`devtools/scripts/acp-stub.mjs`; 72 tests, two named live skips. Real captures are only codex-acp 2.1.1's `initialize`
and its logged-out `session/new`; every other shape is source-derived and labelled so. **Two traps:** codex-acp exits
at startup when its home does not exist, which `AgentAccount.Home`'s "the agent creates a missing home" holds for
claude only, and a failed codex turn ends a clean `end_turn` unless the client declares the typed-failure capability
(`.agents/knowledge/pitfalls.md` §Second doors). Resume is `Unknown`, source `Negotiated`: only `initialize` can say.
No claude or codex preset ships (`generic-library.md`). Lane session, lanes `inference` + `tools`.

- AG8 — an ACP door and its stand-in

## Part 392 — AG9: an optional usage reading through the vendor's own server (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `8a9ebaf8` (merged `c49b131d`). `IAgentUsageSource.ReadAllowanceAsync` returns an
`AgentAllowanceReading` (windows with use, length and reset, a plan, a time, a derived `HasRoom`) or an unknown with a
reason from `AgentAllowanceUnknown`; both CLI doors' providers are the source. Off unless `AddAgentUsageReading`;
nothing in the library calls it, and a test pins that (**D222**). A read asks the binary `--version` with no home set
and starts the server only for a validated version (claude 2.1.296, codex-cli 0.160.0), under the account home in a
fresh empty working directory, ending the process tree on every path. The `usage-reading` claim declares its side
effects (`AgentSideEffects`), observed on a start under an empty home. Validation rests on the sibling's evidence
notes, so the claim is `Declared`; the installed versions (claude 2.1.312, codex-cli 0.163.0-alpha.10.2) read
`version-not-validated`. Four named live skips (`LYNTAI_LIVE_AGENT_USAGE`). **The reading does not feed AG6's pool**:
the host wires `HasRoom` into `ReportReadingAsync` in one line (**D227**). The answer carries no relation between
accounts, so it is no `IAgentAllowanceSource` either. Lane session, lanes `platform` + `inference`.

- AG9 — an optional usage reading through the vendor's own server

## Part 393 — A binary vector column for the SQLite vector store (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `bd4bb887` (on master as `ebeb0fe8`, merged `54e6430e`). `M202610281422_VectorBlob` adds a
nullable `lyntai_vector.vector_blob` (little-endian floats) and fills it in C# a page at a time; a search scores the blob
and a row with none is read from its text as before. SQLite only: the Postgres store keeps pgvector's column in a table it
creates itself, so a fresh database applies 17 migrations on each (`.agents/knowledge/storage.md`). The JSON text is
still written beside the blob (**D229**). Scores are bit-identical (`SqliteVectorBlobTests`; `VectorStoreContract` and
`SqliteVectorStoreScanTests` unchanged). Recall p50 on a rebuilt 11,163-chunk corpus fell 1,256 to 339 ms, every hit rate
identical, at 64.8 to 88.6 MiB on disk and 48 to 63 s of ingest (`corpus-vector-blob-before-after`). The scan is still 339
ms against 29 ms in memory; the blob sits after the text in the row, the likely remaining cost, not measured. Lane
storage.

- A binary vector column for the SQLite vector store

## Part 394 — The keyword store's count cap sorts the whole scope on every write (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `76285665` (merged `1152dca4`). `MemoryEviction.CapEvictSql` keeps its signature and
counts the scope, then deletes only the excess, so a scope at or under its cap computes zero and reads nothing; the
survivors are `MemoryEviction.Survivors`' (`MemoryCapEvictionTests`, 400 random scopes). No migration, no default
changed. `CountCap(int.MaxValue)` ingests 11,163 writes in 111 s against `Manual`'s 114 s in the same run (596 s before),
so a cap no scope reaches costs what `Manual` does (`corpus-cap-evict-before-after`). **Finding, not a row:** the default
500 cap did not change beyond the machine's spread (198 to 203 s); a scope at its cap deletes one entry per write, and that
delete with its trigram index entries (about 5 of the 5.6 ms an eviction took) is its whole remaining cost, which no
choice of row changes. **The Postgres leg of the memory-store contract has not run** (Docker down) and the statement is
shared with `PostgresMemoryStore`: it stays open as a blocked item under `TASKS.md` Part 380. Lane storage.

- The keyword store's count cap sorts the whole scope on every write

## Part 395 — The bridge's stream-timeout test fails under the parallel `verify` run (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `4e540af7` (on master as `964b1971`, merged `2932d85c`). The test measured the machine
(five real 100 ms delays under a real 250 ms window), and a first widening still failed once in twenty full runs because a
stalled process starves the chunk's timer and the guard's alike. `InactivityClock` gains an internal constructor on a
`TimeProvider`; `BridgeProvider` takes the container's when the application registered one, as `AgentAccountPool` does, and
keeps the cancellation source's timer otherwise. The test registers `ManualTimeProvider` and runs in no real time; it goes
red when the clock bounds the whole stream. Cause, fix and the twenty runs are `docs/FIXES.md` 2026-10-28. **One run in the
twenty failed another test**, `ProcessRunnerTests.Stream_lines_absolute_max_caps_a_chatty_child_that_never_stalls`: it is
the startable row left in `TASKS.md` Part 99. Lane inference.

- The bridge's stream-timeout test fails under the parallel `verify` run and passes alone

## Part 396 — The `ProcessRunnerTests` chatty-child tests race node's cold start against a fixed real 2 s ceiling (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `bc42e79e` (merged `c2865883`). `ProcessRunner` gains an internal `CeilingClock` (system
time by default) that only the absolute `maxDuration` ceiling is armed on, in `RunAsync` and the streaming core; the
inactivity window, the kill, the public surface and the defaults do not move. Both chatty-child tests drive that clock
after the child has demonstrably spoken and assert no elapsed real time; they go red with the ceiling disabled, and twenty
full serial `test` runs had no failure. Cause, fix and verification are `docs/FIXES.md` 2026-10-28. No user-visible
change and no decision. The `InputSegmenterTests` NFKC-linearity note stays open as a watch item in `TASKS.md` Part 99.
Lane inference.

- The `ProcessRunnerTests` chatty-child tests race node's cold start against a fixed real 2 s ceiling

## Part 397 — Postgres graph store: one transaction for a batch of edges and touches (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `8586cd8a` (merged `a4f61d83`). `PostgresMemoryGraphStore` runs `LinkManyAsync`, `LinkAsync`,
the public `TouchAsync` and a write-back's touches and edges as one transaction each, the review log outside it and last as
`IMemoryGraphStore` requires, so a batch failing partway leaves none of its statements. Two new Postgres tests go red on the
old store (`A_batch_of_edges_that_fails_partway_commits_none_of_them`,
`A_write_back_whose_edge_fails_leaves_its_touches_unapplied`); the shared graph-store contract runs unchanged. A linked write
fell about 54 to 18 ms and a write-back about 137 to 33 ms, medians over several thousand entries on a wide machine spread
(`corpus-pg-graph-commit-before-after`, `PostgresGraphWriteSweep`). Cause, fix and verification are `docs/FIXES.md`
2026-10-28. The SQLite store's standalone `TouchAsync` is still not one transaction, and the Postgres locks now last to
commit: both closed afterwards, as `docs/task-archive.md` Parts 399 and 400. Lane storage.

- Postgres graph store: one transaction for a batch of edges and touches

## Part 398 — The count cap's shared statement, run on Postgres (2026-10-28)

✅ done 2026-10-28 — **Outcome:** no code changed. With Docker up and `LYNTAI_ALLOW_POSTGRES_SKIP` unset, the full `verify` at
`a4f61d83` ran `PostgresMemoryStoreContract`'s facts, the count cap's among them, against a real container: 6181 passed /
6236 total, 55 skipped, none of them on the Postgres leg. `MemoryEviction.CapEvictSql` (`76285665`) therefore gives the same
survivors on Postgres as `MemoryEviction.Survivors`, and needs no per-dialect copy (`storage.md`, D187). The
`CountCap(int.MaxValue)` timing in Part 394 was measured on SQLite and is not claimed for Postgres. Lane storage.

- The count cap's shared statement, run on Postgres

## Part 399 — The SQLite graph store's standalone `TouchAsync` as one transaction (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `246c684e` (merged `9231b278`). The public `SqliteMemoryGraphStore.TouchAsync` opens one
transaction, runs the batch in it and commits once, as `LinkManyAsync`, `LinkAsync` and `WriteBackAsync` already did; the
statement, the private overload and the public surface do not move.
`SqliteMemoryGraphStoreTests.A_batch_of_touches_that_fails_partway_applies_none_of_them` failed on the old store and passes;
`MemoryGraphStoreContract` runs unchanged. Cause, fix and verification are `docs/FIXES.md` 2026-10-28 (the SQLite
`TouchAsync` entry). Lane storage.

- The SQLite graph store's standalone `TouchAsync` as one transaction

## Part 400 — Concurrent write-backs and batches on Postgres do not deadlock (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `8dd1054f` (on master as `b2a029a0`, merged `d6e35c22`). The row said "a reading from review";
it reproduced: two write-backs, and two `LinkManyAsync` batches, over the same 40 nodes in opposite orders deadlocked
(`40P01`) at round 1 on the old store. `PostgresMemoryGraphStore` now writes touches by node id and edges by
`from_id, to_id, kind` (a symmetric edge expanded before the sort, the sort stable), so the rows written do not change; two
concurrent tests fail on the unordered store and pass, and a third pins the rows. The deadlock came in with `8586cd8a`
(Part 397), which is not yet released. Cause, fix and verification are `docs/FIXES.md` 2026-10-28 (the concurrent
write-backs entry). Lane storage.

- Concurrent write-backs and batches on Postgres do not deadlock

## Part 402 — The Automatic1111 and OpenAI-images backends measured against a local server (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `66413563` (merged `9aa5a87c`), the owner's request, not a backlog row. stable-diffusion.cpp's
`sd-server` serves both APIs, and `Automatic1111LiveTests` (3, gated on `LYNTAI_A1111_URL`) and `OpenAiImageLiveTests` (3,
gated on `LYNTAI_OPENAI_IMAGE_URL`) passed against it; no mapping was wrong, so no provider behaviour changed. The docs now
say what was measured and that the server is neither the WebUI nor OpenAI (`docs/generation.md` §2): it ignores
`sampler_name` and lists only its one loaded model in `sd-models`, so the probe's "loaded" reading is proven only where the
two coincide. The six tests are six named skips in the baseline. **D69** is amended for what this measured. Lane generation.

- The Automatic1111 and OpenAI-images backends measured against a local server

## Part 403 — A newer local model on the GPU behind the live suites (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `21de4e6a` (on master as `94079b87`, merged `ea0c1336`). Z-Image-Turbo (Apache-2.0) renders
through the provider as it is, behind one new live test, `ComfyUiLiveTests.A_real_current_image_model_renders_through_the_provider_cold_then_warm`,
gated on `LYNTAI_COMFYUI_ZIMAGE_MODEL` and a named new skip in the baseline; no provider option was needed (37 to 44 s cold,
7 to 14 s warm at 512², 8 steps, about 9.1 GB of VRAM). **Not proved, and why:** `LocalDiffusionProvider` and the `sd-server`
behind `Automatic1111Provider` stay on SD 1.5 — stable-diffusion.cpp `656a135` accepts the three files and recognises Z-Image,
then aborts loading the installed fp8-mixed Qwen3-4B text encoder; that half closed as `docs/task-archive.md` Part 405. The
measurements and the engine's assert are `docs/generation.md` §2. Lane generation.

- A newer local model on the GPU behind the live suites

## Part 404 — A checkpoint and LoRAs per request (2026-10-28)

✅ done 2026-10-28 — **Outcome:** `88b82ad8` and `0f35d6a6` (on master as `6ff28e74` and `449b4f69`, merged `82e7efeb`). A
`MediaRequest` names a checkpoint, LoRAs with weights, a negative prompt, a seed, steps, CFG, a sampler and a scheduler;
each backend declares which it honours in `ProviderCapabilities.Parameters`, the router skips one that does not, and the
three local backends refuse the rest before any call (`D231`). Proved live on the GPU: checkpoint switching on sd-cli (SD 1.5
and SDXL base) and ComfyUI (SD 1.5 and Z-Image-Turbo), `sd-server`'s refusal standing for the one it cannot do, and the LCM
LoRA's few-step effect on all three; eight new named skips. The API baselines gained 34 lines and lost none. The mappings
and the measurements are `docs/generation.md` §5, *Parameters*. **Left open:** the hosted backends and Piper declare nothing,
so a direct call to one ignores a named checkpoint (`TASKS.md` Part 33). Lane generation.

- A checkpoint and LoRAs per request

## Part 405 — The two stable-diffusion.cpp backends on Z-Image-Turbo (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `8ea8519e` (on master as `305e5df9`, merged `bb79fd75`). With the bf16 Qwen3-4B encoder the
owner installed, Z-Image-Turbo renders through `sd-cli` (`LocalDiffusionLiveTests.Z_Image_Turbo_renders_through_the_provider_with_the_bf16_encoder`)
and through the `sd-server`'s Automatic1111 API (`Automatic1111LiveTests.Z_Image_Turbo_renders_through_the_server_cold_then_warm`),
each a named new skip in the baseline; the fp8-mixed encoder is the one the engine aborts on. No provider option was added:
`ArgvFlags` plus `ExtraArgs` carry the argv, and a unit test pins it. **Minutes, not seconds, and why:** 250 to 262 s an image
through `sd-cli` (a fresh process per call, so every render reloads the weights) and 388 s cold, 169 s warm through the
server, at 512², 8 steps, because the engine keeps its 19.6 GB of weights in RAM and streams them through a 12 GB card;
ComfyUI renders the same model in 37 to 44 s cold and 7 to 14 s warm (Part 403). The measurements and the argv are
`docs/generation.md` §2. Lane generation.

- The two stable-diffusion.cpp backends on Z-Image-Turbo

## Part 406 — fal's request path for a sub-path model (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `c49d0128` (merged `1dc57d52`). `FalOptions.RequestPaths` sets, per model as submitted,
the path a sub-path model is polled, fetched and cancelled under; a model not listed keeps the owner-and-app default, pinned
byte for byte for two-, three-, four- and one-segment models. It is a setting, not read from the submit answer: a resumed job
holds only `"{model}#{requestId}"` and no run has shown `status_url`, `response_url` or `cancel_url` (`docs/DECISIONS.md`
D232). **The live confirmation still waits with GEN-VERIFY-FAL**, so the default stays fal's documentation read and
`RequestPaths` is the host's correction if fal addresses a sub-path model differently. The API baseline gained one line and
lost none. Lane generation.

- fal's request path for a sub-path model

## Part 407 — `MediaRequest.Options` values reach fal as strings (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `b48c6bd0` (merged `1dc57d52`). `FalOptions.JsonFields` names the `Options` keys sent to fal
as raw JSON, so an object- or array-valued field can be sent; every other option is still a string and the type of
`MediaRequest.Options` is unchanged. A listed key whose value is not valid JSON is refused as `Unsupported` before any call,
naming the key. A name list was chosen over a marker prefix inside the value (`docs/DECISIONS.md` D232). **No object-valued
field has yet reached fal**: the check waits with GEN-VERIFY-FAL. The API baseline gained one line and lost none. Lane
generation.

- `MediaRequest.Options` values reach fal as strings

## Part 408 — A hosted backend refuses a media parameter it does not declare (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `7a8fb56d` (merged `1dc57d52`). `OpenAiImageProvider`, `FalProvider` and `PiperProvider`
answer `Unsupported` before any call to a request naming a parameter they do not declare, through the `ParameterRefusal` the
three local backends use, so a direct caller no longer gets a plausible image that ignored the checkpoint (`docs/DECISIONS.md`
D231). A contract fact, `GenerationProviderContract.A_handed_parameter_is_honoured_or_refused`, runs over all six shipped
backends and failed on exactly those three before the fix; a new `MediaParameters` name needs a probe in it. No parameter was
declared on any of them: that stays a separate step, its mapping measured (**D69**). The API baselines lost no line. Lane
generation.

- A hosted backend refuses a media parameter it does not declare

## Part 409 — `SqliteCuratedMemoryStoreTests.Dedup_race` disposes a connection another caller is still using (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `3d9f0b14` (on master as `a98330c4`, merged `9909d889`). **The item's reading, that a pooled handle
returns inside a transaction, is REFUTED:** a probe forcing five failures inside a transaction left every handle clean. The cause
is `Microsoft.Data.Sqlite`'s pool, which can hand one handle to two concurrent renters while it grows, and that one race yields all
three recorded failures (the disposed `SQLitePCL.sqlite3` and the two `cannot start a transaction within a transaction`).
`SqliteConnectionFactory` now rents through one process-wide lock; `SqliteConnectionPoolHandoffTests` holds the stress test (3 of 200
rounds shared on the unfixed factory, 0 of 1,000 after) and the clean-return theory. The incident is `docs/FIXES.md` (2026-10-29)
and the trap `.agents/knowledge/pitfalls.md` §Storage. **Limit:** a rent from outside the factory on the same connection string
is not covered. **Open, and the owner's:** whether to report the race to the driver's maintainers; nothing was filed. **The other
`TASKS.md` Part 99 watch items are not this race**, and each now says why. Lane storage.
<br>**2026-10-29, later:** the race is dotnet/efcore#39008, already reported and fixed upstream in 10.0.13, so it is **not to be
reported**, which closes the open question above. `b78224e9` (on master as `7b468a1e`, merged `2c87cab0`) moves
`Microsoft.Data.Sqlite` to 10.0.14; the factory's rent lock is kept, with its evidence in `docs/FIXES.md`.

- `SqliteCuratedMemoryStoreTests.Dedup_race` disposes a connection another caller is still using

## Part 410 — GEN-VERIFY-FAL: fal's queue measured past its door, on an image model (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `2ec106c1` (merged `ded642e0`). The first run (2026-10-28) stopped at the door: two submits
under `Key` auth, both refused `403` for an exhausted balance, so only the host, the auth scheme and the refusal's body shape
were measured. **The second run, on a funded account, used 3 of its 4 allowed submits:** a render of `fal-ai/flux/schnell` at
512x512 (about US$0.003 by fal's list price; fal reports no cost, so no billed figure exists), a request whose input cannot be
downloaded, and a re-run of that test after its assertions changed. **Confirmed:** `Key` auth; `request_id`, `status`, `url` and
`content_type`; `IN_QUEUE` (seen on the submit answer only) and `COMPLETED`; owner-and-app addressing for a sub-path model (the
full path answers `405`); no cost field; `status_url`, `response_url` and `cancel_url` present and under owner-and-app. **Found:** a
failed input download is accepted, polls `COMPLETED` with no `error` field and fails at the result fetch with `422` and a detail
list, so `ErrorField` never fires on it and the fetch reports the failure; no provider change, only `ErrorField`'s docs. Four
`FalProviderTests` replay the recorded answers and `FalLiveTests` asserts the failure shape. No API change. **Still unmeasured,
and now the narrowed row in `TASKS.md` Part 33:** `IN_PROGRESS`, `queue_position` on a status read, a failure fal puts on the
status document, a video model, cancel, an object-valued field (`JsonFields`), what a failed request bills, and the Hugging Face
route. The run and its answers are `docs/generation.md` §3; the decisions it touches are D69 and D232. Lane generation.

- GEN-VERIFY-FAL, fal's queue measured past its door

## Part 411 — The example image-workflow pipeline (2026-10-29)

✅ done 2026-10-29 — **Outcome:** `9b270b06` (on master as `14cc1edd`, merged `f7d04875`). `samples/Lyntai.ImagePipeline` drives
`ComfyUiProvider` through five API-format templates (setup, variation, compose from style, subject and pose references,
inpaint, upscale) of **D230**; every step writes a recipe and a replay compares decoded pixels, because ComfyUI's PNG embeds the
run's own workflow text, so bytes differ and pixels do not (the compose replay was identical in every run). **No library
change:** every field goes in through the existing options and request fields, and the API baselines are untouched. Measured on
ComfyUI 0.36.0 and a 12 GB card, SDXL base at 1024² and 25 steps: a warm step 17 to 86 s and the compose 147 to 263 s
(`docs/generation.md` §12). 21 unit tests in `ImagePipelineTests`, and six live-gated tests in `ImagePipelineLiveTests`, each a
named skip without `LYNTAI_COMFYUI_URL` and `LYNTAI_COMFYUI_SDXL_CHECKPOINT`. **Its three candidate rows were not filed**: the
sample ran with no library change, so none shows a need, and its two stances are recorded on **D230**. Its session saw
`AgentUsageProcessTests` fail three times on a loaded machine (`TASKS.md` Part 99). Lane generation.

- The example image-workflow pipeline

## Part 413 — GEN-VERIFY-FAL: the status, cancel, video and object-valued lines (2026-10-29)

✅ done 2026-10-29 — **Outcome:** a third funded run answered six of the eight lines `TASKS.md` Part 33 left, **each YES and no
default corrected**. `IN_PROGRESS` is `202` and maps to `Running`; `queue_position` is on the `IN_QUEUE` status read (`202`, a
number) and absent from `IN_PROGRESS`; a cancel is `202 CANCELLATION_REQUESTED` and lands on a queued render only, a finished one
answering `400 ALREADY_COMPLETED`; a video model (`fal-ai/ltx-video`, a flat $0.02, one request) addresses and reads like an
image model, its result `{"video":{"url","content_type":"video/mp4",…}}`; an object-valued `image_size` through `JsonFields`
rendered 512×384, and the same value as a string polls `COMPLETED` and fails at the fetch with `422`. **Found:** a cancel that
lands polls `COMPLETED` carrying `error` and `error_type` `client_cancelled`, the first failure fal put on the status document, so
`ErrorField` fires and the poll says `Failed` where `Cancelled` might be expected (documented, no change). **Left open:** what a
failed request bills (the key cannot read the balance, and the dashboard wants the owner's sign-in) and the Hugging Face route (no
`hf_` token). **Spend:** about 85 image submits at $0.003 and the one video at $0.02, at most US$0.28 by list price against the
US$1.50 bound. Five replay tests in `FalProviderTests`, four live tests in `FalLiveTests` (the video one behind `FAL_LIVE_VIDEO=1`);
the answers are `docs/generation.md` §3. Lane generation.

- GEN-VERIFY-FAL: the status, cancel, video and object-valued lines

## Part 414 — GEN-VERIFY-FAL: what a failed request bills, read with a billing key (2026-10-30)

✅ done 2026-10-30 — **Outcome:** a request that fails at the model or lands as a cancel **bills nothing**, a cancel that does
not land bills the render in full, and **no `FalProvider` default changes**. fal's per-request `billing-events` (a billing-scope
key; the generation key answers `403`) and the balance agree: 160 submits on `fal-ai/flux/schnell` and its `redux` sibling,
91 renders at US$0.003 summing to US$0.273, a balance of 9.75 to 9.48. A model failure writes an event of quantity zero (19 and 5
requests), a landed cancel writes none (45), and an event is visible within seconds. **Found:** a second cancel form, `200
{"status":"OK"}` before a worker takes the request, which `CancelAsync` reports `Cancelled` while the poll says `Succeeded` and the
fetch `499`; 36 of the 45 landed cancels were this form. **Spend:** about US$0.27 billed, at most US$0.60 by list price against the
US$1.00 bound. One replay test in `FalProviderTests`, one live test in `FalLiveTests` behind `FAL_ADMIN_KEY` (a new named skip);
the table, the timing and the limits are `docs/generation.md` §3. **Left open:** the Hugging Face route (`TASKS.md` Part 33).
Lane generation.

- GEN-VERIFY-FAL: what a failed request bills

## Part 415 — AG20: one account across an agent's doors (2026-10-29)

✅ done 2026-10-29 — **Outcome:** **D234** amends **D225** where it re-opened. Each door stays its own provider and
names an `Agent` (`agent:` on `AddClaudeCliAgentSession`, `AddCodexCliAgentSession` and `AddAcpAgentSession`, or the
descriptor's own member); an `AgentAccount.Provider` is that key, the pool files the account's holds under it, and a
limit, a cool-off, a clear and a probe lease on it reach every door, while an endpoint stays one provider's. Doors of one
agent must read the home through one variable: the registry refuses a set that does not when it is built, and
`AddAgentProvider(descriptor, factory)` refuses it at the call in either order. **No persisted key moved**: an account
filed under its provider's id writes the scope strings it always wrote. Proof: `AgentAccountAcrossDoorsTests`, 16 tests, one
account picked through the CLI and the ACP door and read off each child's spawn, the hold seen by both, and the refusals;
six of them fail when the account scope is keyed by provider. The same session wrote **D235** (how a host builds against
unreleased rows) and the build order in the study's §7. Lanes `inference` + `platform`.

- AG20 — one account across a CLI door and an ACP door of the same agent: an identity in the pool?

## Part 418 — MC9: the expand tool stays inside the task its host pinned (2026-10-30)

✅ done 2026-10-30 — **Outcome:** the cause was wider than the tool, so the engine holds the check. `ITaskExpandableMemory`
(`ExpandInTaskAsync`, optional, beside the frozen `IExpandableMemory`) is implemented by `GraphMemoryEngine`, which refuses a
node of another task before it reads or reinforces anything, and by the blend, which refuses where the owning member cannot
say its task. `<engine>_expand` resolves the task at call time (`MemoryToolScope`) and answers an error the model can read,
the same for a missing entry and one of another task. A BYO engine implementing only `IExpandableMemory` now gets an error
from the tool: disclosed under `### Breaking` in `CHANGELOG.md`. Proof: three `MemoryToolsTests` cases (another task refused
with no reinforcement, a turn's pinned task followed, an engine that cannot say its task expands nothing); a pitfall entry;
the `Lyntai.Core` baseline moved by the interface and its two members. Lane `memory`.

- MC9 — the expand tool stays inside the task its host pinned

## Part 419 — MC1: an entry is ended by reference, with a reason (2026-10-30)

✅ done 2026-10-30 — **Outcome:** `IEndableMemory.EndAsync` (graph engine and blend) over the optional
`IEndableMemoryGraphStore`, implemented by all four stores; `MemoryValidity.EndedReason`, `GraphNode.Revision` and
`MemoryItem.Revision` read it back. The expected state became an **opaque revision** (amended **D241**): one
conditional statement on SQL, the lock on the in-memory and file stores, advanced by a changing write, a supersession
and an end and by no recall. A migration on SQLite and Postgres adds `ended_reason` and `revision`; the portable line
carries the reason. Proof: four store facts on each of four stores (including 6 racing ends landing once), ten engine
and blend cases (refusals, a rewrite under a reviewer, a retry after the successor was stored, a failed end), schema and
API baselines moved. **Measured:** accumulated ends crowd current entries out of the candidate window (0 of 5 at 100
ended), recorded as `ended-entries-crowd-page-n4` in `docs/archive/memory-measurements-retired.md` and filed as `TASKS.md` MC10. Lanes `memory` + `storage`.

- MC1 — an entry is ended by reference, with a reason

## Part 420 — MC4: two live entries that may disagree are marked by their writer (2026-10-30)

✅ done 2026-10-30 — **Outcome:** `MemoryWrite.Disputes` and `Amends` plus `IRelatableMemory.RelateAsync` (graph engine and blend);
a recall returns `MemoryItem.Relations` only where the other end is in the same reading, the tools and a rendered memory say it
in fixed words as the writer's assertion. First step read: an edge is keyed (from, to, kind) in all four stores, so no relation
column; the missing piece was a read of an edge's kind, added as the optional `ITypedLinkMemoryGraphStore.LinksAmongAsync` (SQL on
both dialects, in-memory, files). Proof: one store fact on four stores, eight engine cases (both ends read, later `RelateAsync`
and its repeat, gone once an end ended, co-activation and prune leave it, refusals, a store that cannot read a typed link, the
blend, the tool and the line). **Measured, by construction and pinned:** 30 claims, 5 stated disputes, 35 of 35 returned and
exactly 5 relations, so no false dispute and no unaffected claim lost. Lane `memory`.

- MC4 — two live entries that may disagree are marked by their writer

## Part 421 — MC6: an approver seam on what a write tool would supersede or end (2026-10-30)

✅ done 2026-10-30 — **Outcome:** `IMemoryChangeApprover` (in `IToolApprover`'s shape, a DI collection, first refusal decides, a
throw or null refuses) and `MemoryChangeGate`, which MC2's tools will call: `EndAsync` and `SupersedeAsync`, each target carrying
the revision its proposer read, applied through `EndAsync` with it. No approver means nothing ends and a successor lands live and
unlinked; a stale revision returns `Changed` with the one found. **Reading:** the model reads a revision off the recall render and
passes it back, so the gate needs no read of the claim and reinforces nothing. Proof: `MemoryChangeGateTests` (8: no approver, a
denial, a throwing and a null approver, an approval and what the approver sees, a stale revision then a fresh one and a retry that
finds the same successor, a reference the host did not issue, no shipped approver, the container). Lane `memory`.

- MC6 — an approver seam on what a write tool would supersede or end

## Part 422 — MC2: an agent writes and ends what it remembers, through tools the host registered (2026-10-30)

✅ done 2026-10-30 — **Outcome:** `AddMemoryWriteTools(name, taskKey, scope, prefix?, options?)` registers `<prefix>_remember` and
`<prefix>_end` and nothing else; `AddMemoryTools` is unchanged. The task comes from `MemoryToolScope`, a write is always
associative with no grade argument, and `MemoryWriteToolOptions` carries the stamp, the content bound, a model-named scope (off) and
the `mayUpdate` limit (10). `supersedes` and `_end` call `MemoryChangeGate`, which gained an optional successor and instant so
`_end` can name `by` and `at`. **Reading:** `_end` and `supersedes` take the `revision` the model read off the recall render, so the
tools need no extra read and reinforce nothing. Proof: `MemoryWriteToolsTests` (7: no write without the registration and no task or
grade in the schemas, a stamped associative write with `mayUpdate`, the turn's task and the content bound, relations applying
alone and a bad ref read as an error, no approver, an approved supersession and end read back under History with their reasons, a
stale revision and a second successor and a foreign ref). Lane `memory`.

- MC2 — an agent writes and ends what it remembers, through tools the host registered

## Part 423 — MC5: a stored fact can be re-checked by its host, and a failed check ends it (2026-10-30)

✅ done 2026-10-30 — **Outcome:** `MemoryWrite.Recheck` (opaque, bounded at `MemoryLimits.MaxRecheckChars`), `IConfirmableMemory` (`ConfirmAsync`,
`DueAsync`) over the optional `IConfirmableMemoryGraphStore : IEndableMemoryGraphStore` on all four stores, `MemoryItem.Recheck` and
`ConfirmedAt`, a migration on SQLite and Postgres (`recheck`, `confirmed_at`), both on the portable line. `Held` is a forward-only stamp that
advances the revision and moves no decay state; `Failed` ends through MC1's call at the confirmation instant with the note as its reason; a
run that did not finish calls nothing and records nothing. The due read decides liveness in its own statement, so its limit counts only
current entries. Proof: two store facts on four stores, nine engine and blend cases (including a guard that the confirmation code names no
process or network type). **Declined with its reason, as a reading:** the `_confirm` tool the row allowed when MC2 was built. `Held` is the host's
exit status and never a model's reading (**D241**), and a failed claim a model can already propose through `_end` and the approver. Lanes
`memory` + `storage`.

- MC5 — a stored fact can be re-checked by its host, and a failed check ends it

## Part 424 — MC11: a caller's operation key on every memory write, with a receipt (2026-10-31)

✅ done 2026-10-31 — **Outcome:** `MemoryWrite.OperationKey`, `MemoryEnding.OperationKey` and `IKeyedMemory` (`RelateKeyedAsync`, `ConfirmKeyedAsync`,
`ReceiptAsync`, `HoldsReceipts`) over the optional `IKeyedMemoryGraphStore : IConfirmableMemoryGraphStore, ITypedLinkMemoryGraphStore` on all four stores;
`MemoryReceipt` (kind, reference, revision after, `Created`/`Refreshed`/`Applied`, expiry, `Replayed`), `MemoryKeyConflictException`,
`GraphMemoryOptions.ReceiptRetention` (thirty days). One migration adds `lyntai_memory_receipt` on SQLite and Postgres (receipt rows cascade with
their entry); the in-process store keeps receipts in the change that is the effect, the file store as the last line of the effect's journal append.
The SQL stores share one runner (`GraphReceiptSql`: purge first, which also takes SQLite's write lock, then replay, effect, receipt). **Readings:** a
receipt is written only for a call that took effect, and a keyed remember states no `Supersedes`/`Disputes`/`Amends` (**D242** "As built"). Proof: 11
store facts on four stores including Postgres live (a repeated remember leaves one revision step and no position moved, a repeated relation adds no
weight, a repeated confirmation stamps once, a repeated end answers `AlreadyEnded` on the revision it was reviewed on, a reused key refused, a landing
on another writer's content `Refreshed`, an expired receipt purged and its key new, racing repeats landing once, removal taking the receipt),
ten engine and blend cases, three file-store restart cases, both schema goldens and the `ApiSurface` baselines. A trap hit and filed:
`.agents/knowledge/pitfalls.md` (a journal line kind's discriminator against another kind's data field). Lanes `memory` + `storage`.

- MC11 — a caller's operation key on every memory write, with a receipt

## Part 425 — MC12: a supersession that applies as one change (2026-10-31)

✅ done 2026-10-31 — **Outcome:** `ISupersedingMemory.SupersedeAsync(MemorySupersession)` over the optional `ISupersedingMemoryGraphStore :
IKeyedMemoryGraphStore` (`SupersedeWithAsync`) on all four stores: the successor is stored and every predecessor ended with the reason, each guarded by
the revision read, or nothing changes and `MemorySupersessionResult.Predecessors` says per entry `Unmoved`, `Changed` (with the revision found),
`Refused` or `Missing`. The in-process store plans the whole change and applies it under its lock; the SQL stores run it in one transaction through
`GraphSupersedeSql`; the **file store commits it as ONE journal line** (`{"commit":[…]}` holding the successor, every end and the receipt) after the
successor's file, and a restart finishes a predecessor's memory file the line already committed. A key makes it one receipt and a repeat answers `Applied`
naming the successor. The engine shares a remember's embed, annotation and derived steps through `PrepareAsync`, and the blend sends the call to the
member that holds the predecessors. `MemoryChangeGate`'s store-first path and un-keyed `Supersedes` are unchanged (a test pins it). Proof: five store
facts on four stores (all predecessors ended, one stale revision stores nothing and the position does not move, a keyed repeat, the refusals, racing
repeats), nine engine and blend cases including a failed index write leaving it applied, three file-store crash cases (torn line leaves neither, a
committed line finishes the file, an unwritable file does not undo it), and the baselines. Lanes `memory` + `storage`.

- MC12 — a supersession that applies as one change

## Part 426 — MC7: a read-only view of the owner's task, as a blend member (2026-10-31)

✅ done 2026-10-31 — **Outcome:** `IViewableMemory.ViewOf(taskKey, check)` (graph engine and blend; `HoldsView` false and a throwing `ViewOf`
where no member holds one) returns an `IMemoryView` whose type has no write: `RecallAsync`, `ExpandAsync`, `RevisionOfAsync`. It is the engine's own
recall and expansion with the write-back switched off (`GraphMemoryEngine` took a `learn` flag on both paths), so no store changed. Results are
`MemoryViewItem`s: the `MemoryItem` (reference, revision, relations, validity), the source task and a `MemoryStanding`. `IMemoryViewCheck` is asked
about the expanded reference before the store is read. `CompositeMemoryEngine.Views` / `MemoryEngineBuilder.UseView` recall beside the members and route
an expansion by `MemoryRef.Engine`; a write naming a view's reference throws. What it chose, in `docs/memory.md` §9 (its own type rather
than a member; the check names the expanded reference only; `ExpandInTaskAsync` reaches a view for its own task). Proof: one store fact on the stores run here (SQLite, file, in-process: reads move nothing the owner holds),
twelve engine and blend cases (no write path by reflection, nothing moved by recall, expansion and revision with a control that does move,
source task and standing, a refused expansion reading nothing through a call-recording store, the owner's end read at the next recall, writes
refused through the blend, `UseView` from the container), the baseline. The Postgres leg of that fact was not run (Docker down). Lane `memory`.

- MC7 — a read-only view of the owner's task, as a blend member

## Part 428 — VP1 and VP2: the profile's costs on Postgres, and a fixture as data (2026-11-01)

✅ done 2026-11-01 — **Outcome:** **VP1**: `ProfilePrototypeTests` takes Postgres as a fourth store (`ProfileBackends`, `ProfilePostgresSites`: one
database cut from a migrated template per site, shared with `ProfileTrackAPostgresTests`), skipping with the Docker-down reason; all 19 facts held on
the first run, so there is no finding about the store. **VP2**: a fixture is `Fixtures/<name>.profile.json` (a schema, ordered steps, the reads
expected after each), replayed through `ProfileOverCurated` by `ProfileFixtureReplay` on all four revisioned stores; a mismatch is the step, the
field and the two values, a `list` or `prose` field is reported as not fitting and written nowhere, and a schema violation is a mismatch. The format
is in `docs/vnext-modular-capabilities.md` §8; `person-reference` is a shape demonstration and no document counts it as an application. Lane `memory`.

- VP1 — the profile's costs hold on Postgres, the one store the contract suites have not run them on
- VP2 — an application's fixture is data, and the contract suite replays it
## Part 429 — AG11: the ACP door carries a model, or ends the turn (2026-11-01)

✅ done 2026-11-01 — **Outcome:** **D243**. `AgentAbilities.Model` (`Supported`, `Declared` on both CLI doors; `Unknown`, `Negotiated` on the ACP door) and
`AcpAgentReader`'s model step between `session/new` (`load`, `resume`) and `session/prompt`: the model option found by `category` (`AcpModelOption`), set by
`session/set_config_option`, the prompt sent only when the agent took it. An agent that states no model option, answers the set with an error, or answers
another value of its own list ends the turn `Unsupported`, `option-unsupported`, `NeverSent`, with no `SessionStarted` and a diagnostic naming its words and
what it offers. **What the row got wrong:** it said a model "the agent did not offer" is refused; Daoris's measured record shows `claude-agent-acp` accepts a
full id its list does not name, so the list never judges and the agent's answer does. Proof: 13 `acp-stub.mjs` and scripted cases in `AcpAgentSessionTests`
(shapes SOURCE-DERIVED from Daoris's record, none captured here), the conformance theory over the ability, the descriptor tests and the `ApiSurface`
baseline. Not established: a refusal on a real turn, and the older `models` list. Lanes `inference` + `platform`.

- AG11 — the ACP door carries `AgentSessionOptions.Model`, or refuses it

## Part 430 — AG12: a refused model is a hold the pool keeps against one seat (2026-11-01)

✅ done 2026-11-01 — **Outcome:** **D243**. A refused model is `Fatal` with `AgentRestriction(Unknown, Model, OwnerAction)`, read from the claude CLI's
`model_not_found` category and its recorded sentence (`ProviderVerdictClassifier`'s `sentence:model-refused`), from `claude-agent-acp`'s `errorKind`, and
from the ACP door's own refusals; `StreamJsonFailure.Merge` now prefers, among equally severe fields, the one that carries a restriction, so the category
outranks the bare 404 beside it. No enum member and no duration; the pool needed no change. **Readings:** the codex CLI door states no field and no
sentence was recorded, so its refusal stays a plain `Fatal`; an ACP agent with no model option holds the model seat too (a hold names no door, **D234**).
Proof: the sentence tables held both ways (the recorded sentence and two near ones), Daoris's recorded claude frames, an ACP `errorKind` case, and
`AgentAccountPoolTests`: the seat skipped for that model, the same account serving another, `ClearAsync` freeing it. Lanes `platform` + `inference`.

- AG12 — a refused model is a hold the pool can keep against one seat

## Part 431 — VP3: Daoris declined to be the first application, for now (2026-11-01)

✅ closed 2026-11-01, declined, nothing built — **Outcome:** Daoris answered the row by quest: under its own D191, with two makers' reads, it does not count
as the first application today, because each repository fact it reads already has one declared home and its memory coordinator cites those records rather
than ingesting them. The row's contract (a fixture replayed through `ProfileFixtureTests`) was never exercised, and the contract did not change. The
answer, its re-open condition and the evidence Daoris would send are in `docs/vnext-modular-capabilities.md` §8; Wave 1's gate waits on another
application, and no backlog row holds it, because its trigger has not occurred. Lane `memory`.

- VP3 — Daoris's repository-facts fixture

## Part 432 — AG10: the Claude CLI door keeps a subagent's lines apart (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `ToolCall` and `ToolResult` gain an init member `ParentCallId`, and `StreamJsonAgentReader` reads `parent_tool_use_id`: a line
carrying it yields its calls and results with the spawning call's id and moves nothing the session owns (no `PlanUpdated`, `UsageLive`, fallback text, error
field or remembered model). **What the row left open, read here:** a subagent's `stream_event` text and thinking deltas are dropped, because a `TextDelta` has no
parent to name and would otherwise join the session's answer text; a nested subagent's line carries its immediate spawner as the wire gives it. Proof: seven
`StreamJsonAgentReaderTests` over a SOURCE-DERIVED fixture in the shape of Daoris's capture (an ASYNCHRONOUS, un-nested, successful subagent; a synchronous, a
nested and a failed one were not seen), every existing reader test unchanged, and the `ApiSurface` baseline moved from the emitted `.actual`. Lane `inference`.

- AG10 — the Claude CLI door keeps a subagent's lines apart from the session's

## Part 433 — AG18: background work started and ended, as events (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AgentTaskStarted` (a task id, the agent's own `task_type` word, a description, the starting call) and `AgentTaskEnded` (the id,
the agent's status word) join the closed `AgentStreamEvent` hierarchy, and `StreamJsonAgentReader` routes every `system` line whose subtype starts `task_` to its
own reader before `ReadSystem`, so a task line announces no session and moves nothing the session owns. **What the row left open, read here:** the end is the
`task_notification` alone, because `task_updated` is a patch that precedes it with a status of its own and reading both ends a task twice; `task_progress` and
`background_tasks_changed` yield nothing; a task still open at the result is ended by a notification AFTER the one `SessionEnded`, which `CliAgentLoop` already
allows (an event, never a second terminal). Proof: eight `StreamJsonAgentReaderTests` over a SOURCE-DERIVED fixture in the shape of Daoris's capture (two
backgrounded commands, one open at the result, and a `local_agent` start), one `CliAgentLoopTests` case through the Claude session, the closed-hierarchy test, and
the `ApiSurface` baseline moved from the emitted `.actual`. Not seen there: a synchronous subagent, a failed task, a `task_updated` with no notification after
it. Lane `inference`.

- AG18 — background work started and ended, as events
## Part 434 — AG13: an HTTP response's own facts read as an `AgentFailure` (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `ProviderVerdictClassifier.ReadHttpFailure(status, headers, body, time)` is a pure public reader returning an `AgentFailure`, or
null for a 2xx whose body has no top-level `error` member. A 429 is a limit whose recovery is `RetryNotBefore` from `Retry-After` (seconds or an HTTP date, else the
envelope's own stated wait, else `Unknown`); a 402, a credit code or a credit sentence is a `Credit` limit needing an owner whatever the status or header says;
401 and 403 or an access code are `Access`; 529, 408 and 5xx are `Transient`, on the model when the envelope names its capacity. **What the row left open, read
here:** a numeric envelope `code` is never taken for a status (`TASKS.md` Part 75 holds that unmeasured), so an in-band `{"code":429}` over words no entry reads is
`Fatal`; a context-window sentence on a 500 is `Fatal`, not transient; `FromHttpFailure` and the routers calling it are unchanged. Proof:
`HttpFailureReaderTests`, SOURCE-DERIVED OpenAI-, Anthropic- and OpenRouter-style envelopes held both ways, including a completion whose text quotes a limit; the
`ApiSurface` baseline moved from the emitted `.actual`. Lane `inference`.

- AG13 — an HTTP response's own facts are read as an `AgentFailure`
## Part 435 — AG14: an HTTP door, `IToolLoop` as an agent provider (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AddHttpAgentSession(id, configure, httpClient)` (`Lyntai.Providers.Basic`, no new package, **D233**) registers a keyed `IAgentSession` and
an `IAgentProvider` with one door, `"http"`, kind `AgentDoorKinds.Http`; each turn builds a fresh provider and `ToolLoop` over the one pinned endpoint, so nothing falls
over and the retry budget stays `RetryingAgentSession`'s. The chat engine reports each exchange's status, `Retry-After` and body to an internal `HttpExchanges`, which
`ReadHttpFailure` reads into `SessionEnded.Failure`. **What the row left open, read here:** `read-only-gate` is `Supported` by offering a read-only turn no tool (a write turn
the registered ones less `DisallowedTools`), since the default policy is read-only and `Unsupported` would refuse every default turn; `model` is `Unknown`, the id being
the request's field and the endpoint's to honour; `NeverSent` is a connection that provably never opened (`NeverReachedTheBackend`'s set), `Taken` any response, an error
status included, `Uncertain` a tool that ran or a request that may have left unanswered; a cancelled call propagates and is no failure; the evidence line sits on the
`read-only-gate` claim, there being no door-level field. Proof: `HttpAgentSessionTests` over a scripted handler (SOURCE-DERIVED OpenAI-shaped bodies and streams, 429 with and
without `Retry-After`, 402, 401, 503, an in-band error buffered and streamed), the conformance theory with the HTTP door registered, and the `ApiSurface` baselines moved
from the emitted `.actual`. Lanes `platform` and `inference`.

- AG14 — an HTTP door: `IToolLoop` as an agent provider

## Part 436 — AG17: an account that is a key, and the variables a provider reads (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AgentAccount.Home` is optional and `AgentAccount.Environment` carries the entries a host supplies for the turn; `AgentAccountMapping`
gains `Variables` (the home variable first, then the others the provider reads), declared by the claude door (`ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`,
`CLAUDE_CODE_OAUTH_TOKEN`, `ANTHROPIC_BASE_URL`) and the codex door (`OPENAI_API_KEY`, `CODEX_API_KEY`) from the programs' documentation, and by `AddAcpAgentSession(accountVariables:)`.
`AgentAccounts.TryMap` refuses, as `account-invalid` before a spawn, an entry outside the set, the home variable given as an entry, a value with a control character, and an
account with neither a home nor an entry; every message names a variable and no value. **What the row left open, read here:** an empty value is allowed and set empty (a gateway
that takes its key in one variable blanks another that way); `ToString` lists the entry names only (a record's own would print each value); two listings of one account
must carry the same entries; a usage read of a key account is `account-refused`; the pool needed no change because it files an account by provider and name. The variable
lists are declared, not measured. Proof: `AgentAccountTests` (both CLI doors; a sentinel absent from events, logs, argv, the pool's store and every `ToString`), `AcpAgentSessionTests`,
`AgentUsageSourceTests`, and the `ApiSurface` baselines moved from the emitted `.actual`. Lanes `inference` and `platform`.

- AG17 — an account that is a key, and the variables a provider reads

## Part 437 — AG15: an ACP extension seam (2026-11-01)

✅ done 2026-11-01 — **Outcome:** the extensions of the two agents the ACP door knew, read inline for every agent, are now three shipped `IAcpExtensionReader`s (`AcpExtensionReaders.Claude`, `.Codex`,
`.AirSessionFailure`; `.Default` is all three), and `AddAcpAgentSession(extensions:)` and `AcpAgentSession`'s constructor take the set a door reads. A reader answers three questions with a
default of nothing: an update's extension (events, and a failure held until the turn fails), an error (an `AgentFailure`), and a prompt answer's end (a failure stated on a turn ended
normally). The door keeps the protocol's own reads: the sign-in code, the stop reasons, the model option. **Read here, where the row left it open:** the public name is not
"dialect" (**D159** retired the word from the public surface); a set is per registration, not a DI collection, because two agents' doors read different keys; a held failure is replaced by the
same reader's next reading and a null reading clears nothing, which is how the AIR warning that replaces an earlier error and an `allowed` frame that does not both keep their old behaviour;
a reader's `SessionStarted` or `SessionEnded` is dropped, so a turn still ends once; a reader's JSON shape fault loses its own reading only. No decision was recorded: no alternative
the study left open constrains later work. Proof: every `AcpAgentSessionTests` case unchanged; `AcpExtensionReaderTests` with a STAND-IN agent whose keys no shipped reader knows (read by its
registered reader, nothing from the shipped set), narrowing, an empty set, held and cleared failures, a normally-ended failed turn, and two doors in one container; the `ApiSurface` baseline
moved from the emitted `.actual`. Lane `inference`.

- AG15 — an ACP dialect seam
## Part 438 — MC10: a scope dense in ended entries still returns its current ones (2026-11-01)

✅ done 2026-11-01 — **Outcome:** the engine, not the stores, repairs it (**D241**). `GatherAsync` re-seeds a source with a window four times larger, up to the new
`GraphMemoryOptions.WidenedCandidateLimit` (default 1000, 0 off), when that source filled its window, the reading dropped some of what it returned and fewer than the asked
count were admitted; a scope with no ended entries never asks twice and `History` never widens. Candidates are ranked among the entries the reading admits, so an ended entry
no longer shifts a current one's rank; an ended entry is still gathered and walked through. **What the row left open, read here:** it took the engine-side form because a
store-side one is a new member on four stores' seed SQL and an optional interface for a BYO store, for what a loop in `Lyntai.Core` does with no store change; the hop
expansion keeps the original window. Proof: `MemoryGraphStoreContract.A_scope_dense_in_ended_entries_still_returns_its_current_ones` on all four stores (5/5 at N = 100 and 500,
`History` still 10, option at 0 reproduces the loss), recorded as `ended-entries-widened-n4` in `docs/memory-measurements.md` §5; the `ApiSurface` baselines moved from the
emitted `.actual`. Lane `memory`.

- MC10 — a scope dense in ended entries still returns its current ones

## Part 439 — AG19: an ACP permission request the host can answer (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AddAcpAgentSession(permissionApprover:)` and `AcpAgentSession`'s constructor take an `IAcpPermissionApprover`, asked each `session/request_permission` of a
write turn with the agent's `toolCall` JSON and its options; it answers `Approve`, `Deny` or `Choose(optionId)`. The new ability `permission-requests` (`AgentAbilities.PermissionRequests`, in `All`)
is `Supported` on a door registered with one and `Unsupported` on every other door, the three shipped ones included. With none registered the door is unchanged. **Read here, where the row
left it open:** a read-only turn is never asked, because `read-only-gate` is a promise a host's callback must not weaken; `Approve` is the `allow_once` option only and never an `allow_always`
(naming one is `Choose`'s, the host's own act); the row's "turn's inactivity clock" is HALF of that window, because the runner's clock is the child's silence and a silent agent waiting
on a person never resets it, so a refusal written at the full window would reach a process the same clock is killing; the response is written once, by whichever of the approver, that
half-window, the caller's cancel (the protocol's `cancelled`) or the turn's end takes the held request first, and an approver that throws, answers null or names an option not offered
refuses. The approver runs off the reading loop. No decision was recorded: no alternative the study left open constrains later work. Proof: `AcpPermissionApproverTests` against the
stand-in agent with SOURCE-DERIVED frames (answered allow, answered deny, a named option, one not offered, throws and null, a person who takes a moment, never answered with a late
answer dropped, cancelled turn answered `cancelled` once, read-only never asked, no approver unchanged, the ability on both registrations); `AgentProviderConformanceTests` states the
new ability on every door; the `ApiSurface` baselines moved from the emitted `.actual`. Lane `inference`.

- AG19 — an ACP permission request the host can answer
## Part 440 — MC3: the candidate list's similarity basis, measured (2026-11-01)

✅ done 2026-11-01 — **Outcome:** a NO, recorded as a refutation, and nothing in `src/` or `docs/memory.md` moved (the row said a NO changes nothing). On the same 70 pairs an embedder
(`nomic-embed-text-v1.5` Q8_0, its own `llama-server`) does not raise the true-predecessor rate at any k: the combined list reads 8 / 36 / 57 of 70 at k = 1 / 4 / 10 against the lexical
8 / 38 / 62, which the same run re-measured to the integer. The engine lists every similarity-flagged entry first and the embedder fills the window, so lexical hits it ranks lower are
pushed out. Detail, the diagnostics and what is not held (one embedder, no prefix, one corpus): `update-candidates-similarity-haystack-n70` in `docs/memory-measurements.md` §5. The
scratch harness was rebuilt from the `knowledge-update` loading and deleted again, so the figure is reproducible from the entry's arm description only. Ratio: no line added to
`src/` or the bench project. Lane `memory`.

- MC3 — measure the candidate list's similarity basis

## Part 441 — AG21: the usage exchange writes each request after the answer it depends on (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `IUsageDialect.Requests` became `Steps` (`UsageStep(Writes, IsAnswerTo)`, internal, so no baseline moved), plus `FailureOf` for an error answer to a step before the
last. `CliUsageSource.ExchangeAsync` writes step one, and each next step only once the answer to the one before has arrived; Codex's `initialized` notification is written with the usage
request, not awaited. An error answer ends the read as unknown with the server ended (`not-signed-in` where Codex's message says so, else `unrecognised-answer`; Claude's refusal is
`unrecognised-answer`, since no capture shows one that says signed out). A line pushed between answers is kept and read past. **Read here:** `IsAnswer` stays on the dialect as the last
step's answer, which the existing dialect tests call, and the single-step stand-in dialect in `AgentUsageProcessTests` keeps both of its lines in one step. Proof:
`AgentUsageProcessTests` gained a `node` stand-in that exits when the second request arrives before the first's answer was written, and one that answers the first with an error and logs
what it receives (only `one`); `AgentUsageDialectTests` holds the steps and `FailureOf` on each dialect. No decision recorded: **D238** states it. Lane `inference`.

- AG21 — the usage exchange writes each request after the answer it depends on

## Part 442 — AG22: where the usage server runs and what it is told of its client (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AgentUsageReadingOptions` gained `WorkingDirectory` (`Func<AgentAccount, string?>`), `ClientName` and `ClientVersion` (defaults `lyntai` and `1`, refused at `AddAgentUsageReading` when empty, over 64
characters or holding a control character); the `ApiSurface` baseline moved from the emitted `.actual`, no `### Breaking`. `CliUsageSource` runs the server in the named folder (created when absent, never removed or
emptied) or else the fresh one it removes; a path not fully qualified, with a control character, or from a function that throws is `account-refused` before any spawn, the version probe included. `IUsageDialect.Steps`
became `StepsFor(clientName, clientVersion)` (internal): Codex writes `initialize` through a `Utf8JsonWriter`, Claude's control request carries no client and ignores both. **Read here:** a throwing
`WorkingDirectory` function reads `account-refused` (the row says nothing of one), and `docs/guide.md` states the folder is a project to the vendor. Proof: `AgentUsageProcessTests` runs the shipped runner against a
`node` codex-shaped stand-in that logs its working directory and the `initialize` line (named folder reached and left, default folder removed, a quote and a newline intact on one line);
`AgentUsageSourceTests` and `AgentUsageDialectTests` hold the refusals, the registration bounds and the Claude request unchanged. No decision recorded: **D238** states it. Lanes `inference` + `platform`.

- AG22 — the host names where the usage server runs and what it is told of its client

## Part 443 — AG23: an allowance reading carries what the server stated (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AgentAllowanceWindow.UsedPercent` became `double?` with `UsedStep` and `Scope` (init properties, so the four-argument constructor stays); `AgentAllowanceLimit` is new, and `AgentAllowanceReading` gained
`Limits` and `LimitId`; the `ApiSurface` baseline moved from the emitted `.actual`, no `### Breaking`. `WireJson.Percent` reads a use as written and its step from the raw digits. Both dialects keep a window that states a use or a reset and
leave out one that states neither; the Claude reader adds `seven_day_<scope>` windows after its two and `rate_limits.limits[]` rows (kind required, severity never read); the Codex reader adds the `rateLimitsByLimitId` limits other than
`rateLimits.limitId` as scoped windows. `HasRoom` reads `Scope` null only. A present value that does not read (a use outside 0 to 100 or not a number, a malformed reset, a limit row without a kind, a scoped window of the wrong
type, a Codex window with a use or a reset and no length) is still `unrecognised-answer`. **Read here:** with no own `limitId` stated the other Codex limits are not read, since the own entry cannot be told apart and would
repeat; a reading with no own window at all has `HasRoom` null. **Not established:** the shape of a scoped row and of a second Codex limit on a signed-in account; `ClaudeScopedWeekFull_2_1_296` and `CodexSecondLimit_0_160_0` are
SOURCE-DERIVED and a capture of the real answer should replace them. Proof: `AgentUsageDialectTests` holds each case beside a malformed value. No decision recorded: **D237** states it. Lanes `platform` + `inference`.

- AG23 — an allowance reading carries what the server stated

## Part 444 — AG24: a host's policy for a version the library has not validated (2026-11-02)

✅ done 2026-11-02 — **Outcome:** `IAgentUsageVersionPolicy` (`ProbesVersion`, `ShouldStart(AgentUsageVersionQuery)`), the query record (provider, account, version, validated), `AgentUsageVersionPolicies.ValidatedOnly` and `.AnyVersion`, `AgentUsageReadingOptions.VersionPolicy` (default `ValidatedOnly`, null refused at `AddAgentUsageReading`) and `AgentAllowanceReading.Version` / `VersionValidated`; the `ApiSurface` baseline moved from the emitted `.actual`, additions only, no `### Breaking`. `CliUsageSource` lost its test-only `requireValidatedVersion` flag: the policy decides whether the binary is probed and whether the server starts, and a policy that throws reads `version-not-validated` with the exception type logged. The descriptor is untouched, and the dialects' recognition is untouched, so an unrecognised answer is `unrecognised-answer` under `AnyVersion`. **Read here:** a version that cannot be read is `version-unreadable` and the policy is not asked, so `AnyVersion` is the way to start on a binary that prints none; a refusal after a probe still carries the version it read; under `AnyVersion` both version fields are null. Proof: `AgentUsageSourceTests` holds each case on both doors; the stand-in tests in `AgentUsageProcessTests` and the live gate tests now state their policy. No decision recorded: **D236** states it. Lanes `platform` + `inference`.

- AG24 — a host's policy for a version the library has not validated

## Part 445 — AG16: the event-stream rules, held by one theory (2026-11-01)

✅ done 2026-11-01 — **Outcome:** `AgentStreamConformanceTests` is the second theory over the registry `AgentProviderConformanceTests` already walks: every registered (provider, door) against nine `StreamCase`s from one source
(`StreamRules`, with each door's wire as one `DoorScript`): one terminal with the first standing, a failed terminal typed where the door states `typed-failures`, delivery `NeverSent` / `Taken` / `Uncertain` by what the turn had shown, a
tool's limit sentence never read as the turn's, and a cancel that ends in no terminal. A provider with no script fails rather than passes, and a host's own provider is held by registering it and adding its script, with no rule edited.
Proof: `DialectStandIn` has a wire of its own and one plantable flaw per rule (`StandInFlaw`), each shown failing its case while the flawless stand-in passes under an id the registry never saw. The captures are SOURCE-DERIVED from the
lines the doors' own tests pin. Landed in `08b41270`; the row stayed open in `TASKS.md` until this move. Nothing shipped in `src/`, so no baseline moved. Lanes `platform` + `tools`.

- AG16 — the event-stream rules, held by one theory

## Part 447 — AG43: a hold's identity is never reused, and a report resolves only a lease it still owns (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentPoolReducer` works on a `PoolState` (the holds and, per removed id, the highest revision it reached): `Hold` continues from that revision, so a clear naming an older one matches nothing, and `Succeed` removes a hold only while the reporting pick's token still owns its lease. `AgentAccountPool` writes the retained revisions as one record beside the holds (`lyntai:agent-pool:<name>:revisions`) before it writes the holds, and reads it back on load; a record that does not read is skipped with a warning, as a hold is. Nothing public changed and no baseline moved. **Read here:** `Unlease` already acted by token, so that half of the row's contract needed no change and a test now pins it; a removed hold now leaves one key (the revisions record) where `The_store_holds_one_key_per_hold…` used to expect none, and that fact was rewritten, the only existing test touched. The defect is in `docs/FIXES.md` (2026-11-07). No decision recorded: **D247** states it. Lane `platform`.

- AG43 — a hold's identity is never reused, and a report resolves only a lease it still owns

## Part 448 — AG25, AG26, AG27: a permission mode, an effort and plugin folders are carried by the CLI doors, or refused (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentSessionOptions` gained `PermissionMode`, `Effort` and `PluginDirectories`, and `AgentAbilities` the abilities `permission-mode`, `effort` and `plugins` (in `All`, and in `Needed` when set), so every door and the conformance stand-in states three more. The Claude door renders `--permission-mode`, `--effort` and `--plugin-dir` per entry, and `ClaudeAgentArgs.TryBuild` gained a refusal subtype so a word it does not carry, a mode beside `SkipAllPermissions` and a relative or control-character folder end the turn before a spawn as `option-unsupported`, naming the set; a named mode skips the `acceptEdits` mapping and the read-only write-tool denial, and the deny lists stand. The Codex door and `CodexAgentSession` (which refuses rather than drops, unlike `DisallowedTools`), the protocol door and the HTTP door state all three `Unsupported`; `AgentPick.Apply` sets `Effort` from the choice. **Measured:** `claude --help` 2.1.319 lists the modes `acceptEdits`, `auto`, `bypassPermissions`, `manual`, `dontAsk`, `plan` and the levels `low` to `max`; it does not say `bypassPermissions` equals `--dangerously-skip-permissions`, so no equality is claimed. **Not measured:** codex is not installed on this machine, so its `Unsupported` claims say no flag was measured, not that none exists; the protocol door's flips to `Unknown`, `Negotiated` with AG28. Baseline moved, additions only. No decision recorded: **D244** states it. Lanes `platform` + `inference`.

- AG25 — a permission mode is carried by the CLI doors, or refused
- AG26 — an effort is carried by the CLI doors, or refused
- AG27 — plugin folders are handed to the Claude door, or refused

## Part 449 — AG37: a prompt's delivery is what its turn showed after the write (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `CliAgentLoop` stamps delivery from a `TurnWatch`: a session start counts only on a door that announces it after the write (`announcesBeforeWrite` is true for the protocol door), the agent's own answer to the prompt counts too (`AcpAgentReader.PromptAnswered`, an error included), and an event that says nothing of the prompt is never counted, which is where AG36's offers and AG42's allowance report join. `SessionEnded.Turn` is a new `AgentTurnEvidence` (`Written`, `Shown` as `AgentShownKind`s in first-shown order), set on every terminal; `AgentDelivery` and `RetryingAgentSession` are untouched, and a protocol turn that stalls after the open now resends instead of resuming (tested). **Read here:** `Written` is null on the CLI doors, which hand the prompt to the child at its spawn and have no write to watch, and on the protocol door it is a wrapper around the runner's stdin sequence (`PromptWriteWatch`: a frame is written when the runner asks for the next), true also once the agent has answered; `Shown` carries a `Task` kind beyond the row's six, because task events already counted toward `Taken`. The one existing fact that changed is `DIE_EARLY` (`Taken` to `NeverSent`), the row's own case. Baseline moved, additions only. No decision recorded: **D248** states it. Lanes `inference` + `platform`.

- AG37 — a prompt's delivery is what its turn showed after the write

## Part 450 — AG35: a session start says whether the agent announced it (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `SessionStarted.Announced` (an init property, default true). `StreamJsonAgentReader` sets it true for a `system` frame whose subtype is `init`, or the first frame when it names none (an emitter that sets no subtype), and false for a later frame that only carries a new id; the protocol door and the Codex thread start are true. Still one start per id. Proof: `StreamJsonAgentReaderTests` (an `init`, then a `thinking_tokens` tick with a changed id: true, false), `CodexAgentSessionTests` and `AcpAgentSessionTests`. Baseline moved, additions only. No decision recorded: **D245** states it. Lane `inference`.

- AG35 — a session start says whether the agent announced it

## Part 451 — AG34: the protocol door states the context figures its updates report (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `ContextReading(UsedTokens, WindowTokens, MeasuredAt)`, a new `AgentStreamEvent` yielded for a `usage_update` frame that carries `used`, `size` or both; a figure not sent, or not a number, is null, and a frame with neither is no event. `AcpAgentReader` reads it beside the existing usage readings; the loop counts it as the `Usage` kind of a turn's `Turn.Shown`. The proof is `AcpAgentSessionTests` over SOURCE-DERIVED frames (both figures, one each, neither, a malformed one); the old fact that expected a `usage_update` to be no event now leaves it out. **Not done:** captures from both measured agents are not recorded in this tree, so the frames are the shape the existing stand-in and the guide already state, not a capture of each agent. `The_hierarchy_is_exactly_the_known_sealed_events` names the new type. Baseline moved, additions only. No decision recorded: **D245** states it. Lane `inference`.

- AG34 — the protocol door states the context figures its updates report

## Part 452 — AG30: a child's words carry the call that spawned it, and its life is written down (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `TextDelta.ParentCallId` and `Thinking.ParentCallId` (init, null on the session's own); `StreamJsonAgentReader.ReadAssistant` yields, for a message carrying a `parent_tool_use_id`, one `TextDelta` per non-empty `text` block and one `Thinking` per `thinking` block in block order with its tool calls, and still no plan, usage tick, model, error or fallback text; the session's own message still yields neither (its words stream as deltas). `docs/guide.md` states the child's start (its first event with a parent) and end (the `AgentTaskEnded` of the task opened for that call, else the call's `ToolResult`). Proof: `StreamJsonAgentReaderTests` over the existing SOURCE-DERIVED AG10 shapes plus a thinking block, and a synchronous child with no task. **Not seen:** a nested child (`parent_tool_use_id` naming another child's call) is read the same way and is not captured. Baseline moved, additions only. No decision recorded: **D245** states it. Lane `inference`.

- AG30 — a child's words carry the call that spawned it, and its life is written down

## Part 453 — AG31: the protocol door keeps a child's stamped lines apart (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AcpAgentReader` reads `_meta.claudeCode.parentToolUseId` (`ParentOf`) on a `tool_call`, a `tool_call_update` and an `agent_message_chunk` or `agent_thought_chunk`, and sets `ParentCallId` on the `ToolCall`, `ToolResult`, `TextDelta` or `Thinking` it yields; a stamped chunk is left out of the session's `FinalText`, and nothing else of the session's moves. Proof: `A_stamped_childs_calls_and_words_carry_the_parent_and_the_sessions_own_do_not`, a SOURCE-DERIVED capture held both ways (the stamp's shape is Daoris's record of `claude-agent-acp`, and no real capture of a stamped child is in this tree). No baseline moved. No decision recorded: **D245** states it. Lane `inference`.

- AG31 — the protocol door keeps a child's stamped lines apart

## Part 454 — AG32: an unread frame leaves a bounded trace (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `SessionEnded.Unread` (`AgentUnreadFrame`: `Type`, `Subtype`, `Count`, `Sample`), filled by each door's reader through `UnreadFrames` (16 entries, 512 characters, a surrogate pair never split, the count exact) and stamped on every terminal by `CliAgentLoop` (a new `unread` parameter). What counts as unread is each reader's own: Claude, a `type` with no case and a streamed event outside the message envelope; Codex, an envelope type outside the named ones and the known notices (a tool step is read by elimination, so an unknown item type is never unread); the protocol door, a request that is not a permission request, a notification that is not a session update, and an update of a kind with no case or with a guard that did not match (an image chunk). **Read here:** the known envelope words (`message_start`, `turn.started`, `available_commands_update` and their kind) are taken as read, or every turn would list them. Proof: `StreamJsonAgentReaderTests` (three unknown kinds and a flood of one), `CodexAgentSessionTests`, `AcpAgentSessionTests`, and a clean stream on each leaving it empty. Baseline moved, additions only. No decision recorded: **D245** states it. Lane `inference`.

- AG32 — an unread frame leaves a bounded trace

## Part 455 — AG33: the Claude door states a turn's own report, denials and usage by model (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentToolDenied(Tool, CallId, Reason)` and `AgentModelUsage(Models, MeasuredAt)` with `AgentModelUsageEntry` rows (tokens, `ContextWindow`, `IsSessionModel`), new `AgentStreamEvent`s yielded by `StreamJsonAgentReader.ReadResult` after the usage readings and before the terminal; the reason is read from a `reason` field where the denial carries one, else null, and a denial naming no tool is skipped. `UsageFinal.Model` is untouched and `costUSD` is not read. Proof: `StreamJsonAgentReaderTests` over SOURCE-DERIVED `result` frames with one model and with three (the session's marked), a denial with and without a reason, and a result with neither. **Not established:** the real field that carries a denial's reason (none is recorded here, so `reason` is the guess the row allows and is null in every captured shape); the shapes are Daoris's records, not a capture. The door's `Turn.Shown` does not count these events, which arrive with the result. Baseline moved, additions only. No decision recorded: **D245** states it. Lane `inference`.

- AG33 — the Claude door states a turn's own report: denials and usage by model

## Part 456 — AG28: the protocol door carries a permission mode and an effort (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AcpAgentReader` sets, after the open and before the prompt, the model (as before), then a mode (`session/set_mode`, the id checked against the open's `modes.availableModes`) and an effort (`session/set_config_option` on the option of category `thought_level`), through a queue of steps instead of the model's single one; each answer decides, a refusal ends the turn `option-unsupported` before the prompt, and a limit or a sign-in an agent states there is that and not a refusal. The door's two claims are `Unknown`, `Negotiated`. Proof: `AcpAgentSessionTests` over SOURCE-DERIVED opens (set and taken, already current and not re-set, set and refused, an id the open does not offer, no modes, no effort option, a refused effort). **Not established:** the category word `thought_level` is the ACP schema's, and no real agent's open is recorded here, so a real capture should replace the invented ids; an unlisted effort value is left to the agent as an unlisted model id is. No baseline moved. No decision recorded: **D244** states it. Lane `inference`.

- AG28 — the protocol door carries a permission mode and an effort

## Part 457 — AG29: a turn's own variables (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentSessionOptions.Environment` (`IReadOnlyDictionary<string, string?>`, empty by default) and the ability `environment` (in `All`, and in `Needed` when non-empty). The Claude, Codex and protocol sessions check it (`AgentAccounts.TryCheckTurn`, subtype `environment-invalid`) and layer the child's environment as registration, then the turn's (`MergeTurn`, a null carried as a removal), then on Codex the MCP bearer variables, then the account's. `AgentSessionOptions` gained a `PrintMembers` that prints the names of `Environment` and no value, as `AgentAccount` does. The HTTP door and the stand-in state it `Unsupported`; the three process doors `Supported`. Proof: tests on each process door that a turn's variable reaches the child, a null is carried as a removal, and the account's home wins; `ToString` lists no value; a bad name or value is refused before a spawn without naming the value; and the conformance theory over every door. Baseline moved, additions only. **Read here:** the turn's variables sit beneath the Codex door's MCP bearer variables too, since those are what make the rendered argv mean what it says. No decision recorded: **D244** states it. Lanes `platform` + `inference`.

- AG29 — a turn's own variables

## Part 458 — AG36: the protocol door states what the open offered (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentOffers(Options, Modes, CurrentModeId, Truncated)` with `AgentOfferedOption` and `AgentOfferedMode`, read from the open's `configOptions` and `modes` by `AcpOffers` (25 entries per list, the bound the model refusal's diagnostic already keeps) and yielded by `AcpAgentReader` right after the session id is known, so a turn refused on a model, a mode or an effort still delivers it. The loop's delivery watch maps it to no kind, so a turn that dies after it reads `NeverSent` with nothing shown. Proof: `AcpAgentSessionTests` over SOURCE-DERIVED opens (the offers before the start, a model-refused turn still delivering them and reading `NeverSent`, the bound, an open that offers nothing). **Read here:** an open that offers neither an option nor a mode yields no event, rather than an empty one; the existing protocol-door facts that expected a refused turn's single terminal or the start as the first event now skip the offers. Captures from both measured agents are not recorded in this tree. Baseline moved, additions only. No decision recorded: **D245** states it. Lane `inference`.

- AG36 — the protocol door states what the open offered

## Part 459 — AG42: every allowance report is an event (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentAllowanceReport(Status, Window, LimitScope, IsUsingOverage, OverageResetsAt)`, yielded by `StreamJsonAgentReader` for every `rate_limit_info` (`StreamJsonFailure.ReadReport`, which also serves the protocol door's Claude extension reader). `AcpUpdateReading` gained `KeepsFailure` so an extension that reports an allowed frame says nothing of the failure it holds and clears none. The turn's failure reading is unchanged (the rejected frame is still kept and read), and the loop's delivery watch maps the event to no kind. **Not established:** the frame's use figure (a `utilization`-like field) has no scale recorded here, so the window's `UsedPercent` is null and no use is carried, which is one half of what the row's proof names (a frame with a use and no reset); the overage and credit state beyond `isUsingOverage` and `overageResetsAt` (no `overageStatus` or credit-balance field is recorded here either). The shapes are the field names the rejected-frame tests already carry, SOURCE-DERIVED, not captures. Baseline moved, additions only. No decision recorded: **D246** states it. Lanes `platform` + `inference`.

- AG42 — every allowance report is an event

## Part 460 — AG42, the rest: an allowance report's use and its overage state (2026-11-07)

✅ done 2026-11-07 — **Outcome:** the use half was blocked on data a consumer then supplied: a recorded frame (claude 2.1.287) whose `utilization` is a fraction from 0 to 1, inside `unifiedWindows` by window. `StreamJsonFailure.ReadReport` now fills the named window's `UsedPercent` and `UsedStep` (the window's own entry, else the report's own `utilization`; out of range or not a number is left out and the report kept), and takes the window's reset from its entry when the report states none. `AgentAllowanceReport` gained the init properties `OverageStatus` and `OverageDisabledReason`, as written; credit state stays `IsUsingOverage`. **Not established:** the report's other windows (the frame also states the weekly use) are not carried, only the named one; the top-level `utilization` is read as the same scale on the consumer's reading of the vendor's declared type, no capture shows it. Baseline moved, additions only. No decision: **D246** states it. Lanes `platform` + `inference`.

- AG42, the rest — an allowance report's use and its overage and credit state

## Part 461 — AG40: why a person must act, and what kind of access failed (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `RestrictionRecovery.Reason` (`OwnerActionReason`: refill, sign in, grant, configure, unknown), set only from a field: Claude's `billing_error` and an HTTP 402 or a named credit code are a refill, a `model_not_found` category and the protocol door's own model refusals a configuration change, and the same refusal or credit read from a sentence leaves it unknown. The pool stores it with the hold (an optional `reason` key; a hold stored without one, or with a word this build lacks, reads as none said). `AgentFailure.AccessReadings` (`AgentAccessReadings(ByField, ByWords)`, each an `AccessReason` of sign-in again, credential refused or null) keeps what a field and the words each said with no winner, and `Kind` stays what the fields decided. The fields that state one: ACP's `-32000` (a sign-in again), a 401 or codex's `unauthorized` (a refused credential); no Claude category and no 403 states which, so those read null. **Read here:** the words reading exists only where the sentence reads as an access failure at all (`authentication required`, `/login`, `invalid key`, `401 unauthorized`), so a sign-in worded as neither is null; the sentence tables are not public. Proof: `ClaudeAgentFailureTests`, `AcpAgentSessionTests`, `HttpFailureReaderTests`, `AgentAccountPoolTests`. Baseline moved, additions only. No decision: **D246** states it. Lanes `platform` + `inference`.

- AG40 — why a person must act, and what kind of access failed

## Part 462 — AG41: a limit names its window and a stated reset keeps its parts (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentRestriction.Window` and `Scope` (a rejected Claude frame's `rateLimitType` and `limitScope`, kept through the sentence merge), and `RestrictionRecovery.Stated`, a `StatedRecoveryParts` (`StatedTimeShape` moment, date and time, weekday and time, time of day, wait; date, weekday, time, zone with `ZoneNamed`, wait) that `StatedRecovery.Read` now fills beside its resolution; a named zone the machine lacks returns `Unknown` with the parts instead of null, a `Retry-After` states its wait or moment, and a frame's reset is a moment. `ClaudeAgentSession` and `CodexAgentSession` gained a second constructor taking a `TimeProvider`, which `AddClaudeCliAgentSession` and `AddCodexCliAgentSession` fill from the container; the first constructors stand, so no caller is broken. **Read here:** the parts carry a time as written, not a resolution, so a Moment has no zone; the pool does not store `Window`, `Scope` or `Stated` with its hold (a host keeps what it needs from the failure, and the snapshot of AG44 is the place a stored hold would carry them). **Not established:** a Codex limit's window and scope, which no recorded sentence names. Proof: `AgentFailureSentenceTests`, `ClaudeAgentFailureTests`, `CodexAgentFailureTests`, `AcpAgentSessionTests`, `HttpAgentSessionTests`. Baseline moved, additions only. No decision: **D246** states it. Lanes `platform` + `inference`.

- AG41 — a limit names its window and a stated reset keeps its parts

## Part 463 — AG44: the restriction rules are public over a snapshot the host stores (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AgentPoolReducer` public with `AgentPoolSnapshot` (holds as `AgentHoldEntry` rows plus the retired revisions, built through `Create`), `AgentPoolStep<T>`, `AgentPoolTiming`, `AgentLease`, `AgentSeatAdmission`, `AgentSeatTaken`, `AgentPoolEvidence` and `AgentHoldRequest`; operations `Observe` (a scope and restriction, or a failure), `Admit`, `TakeSeat`, `Succeed`, `Abandon`, `Clear`, `Discharge`, and the scope keys, `Covering`, `Phase`, `ReleaseTime`, `HoldOf`. `AgentAccountPool` is built on them: a pick is `Admit` per seat then `TakeSeat` for the chosen one, a reading is `Discharge` of each hold in the account's and allowance's scope answering `ResetAt` and `RetryNotBefore`, and the stored format is unchanged, so every existing pool test stands untouched. Proof: `AgentPoolReducerTests` (a stale revision, a seat scope for an account hold, another account's key, an older measurement, an unanswered kind, each discharging nothing; a lease report by a token that lost it ignored; a recreated hold continuing from its retired revision; a JSON round trip of the holds and retired revisions). **Read here:** the evidence's subject key is the hold's own scope key, so "wrong scope" and "other subject" are two mismatches of one comparison; the snapshot refuses an id listed twice and a revision below 1, and a stored hold that would be refused is skipped and logged as an unreadable one is; `TakeSeat` re-admits against the snapshot it is handed, so a stale admission cannot commit. **Not established:** a host store with two writers, which D227 leaves to the host. Baseline moved, additions only. No decision: **D247** states it. Lane `platform`.

- AG44 — the restriction rules are public over a snapshot the host stores

## Part 464 — AG45: a host's line reader runs under the CLI turn's rules (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `ICliAgentLineReader` (`Lyntai.Agents`: `Read` a line to events, `ReadEnd(exitCode)` to a terminal or none, `Unread` defaulting to none) and `CliAgentTurn.RunAsync` (`Lyntai.Providers.Basic`), over the loop every CLI door shares. `CliAgentLoop` is told the end through one delegate: a clean end asks the reader with 0 and a non-zero exit asks it with `ProcessRunException.ExitCode` before the fault terminal is built, so the reader's terminal outranks the fault's default and a stream ended with no terminal is fatal only when the reader yielded none. The reader is still told after a terminal and its answer is ignored, and it is not told of a stall, a cancellation or a program that would not start. The Claude and Codex readers implement the interface (their `ReadEnd` is null: each states its own ending), so the doors run through the same path and every existing door test stands untouched. Proof: `CliAgentTurnTests` (a plain-line program exiting 0 ended by the reader, exiting 0 and not ended, exiting 2 ended by the reader and left to the default, printing a terminal and then more, a late non-zero exit, delivery stamped, a stall, the spawn). **Read here:** `CliAgentTurn` is a public static, as the loop is, not a registered service; the protocol door's loop is unchanged (its agent ends the turn). **Not established:** a reader that throws, which the contract forbids and the turn does not catch. Baselines moved, additions only. No decision: **D249** states it. Lane `inference`.

- AG45 — a host's line reader runs under the CLI turn's rules

## Part 465 — AG38: a permission request waits for the person when the host says so (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `AcpPermissionWait` (`HalfTheWindow`, the default; `AsLongAsApproverHolds`) on `AddAcpAgentSession` and `AcpAgentSession`, and on `IProcessRunner` the optional `CanPauseInactivity` (default false) with an `ExchangeLinesAsync` overload over an `InactivityPause` (default: not supported). `ProcessRunner` honours it in the one core every streamed run shares: the window is armed only while a read is pending and no hold is open, a hold opening or closing re-arms from the state as it is then (repeating until the pause reads the same before and after the arm, so two threads cannot leave the clock running under a hold), and the maximum duration and the caller's cancel are untouched. The reader holds the pause for each request the approver holds and releases it however the request ends; the request's own window is infinite under the option. Proof: `AcpPermissionApproverTests` against the stub agent and the shipped runner (a 3 s window and a 5 s hold goes on; the same hold without the option is refused at half the window; a cancelled turn answers `cancelled`; a runner that cannot be told, and no approver, refuse; the door states what a request does), `ProcessRunnerTests` (a held pause keeps a silent `node` child past its window and the release starts the window again; without a hold the same silence ends it; a hold does not outlive the caller's cancel). **Read here:** "refuses the option at registration" is read as refused when the session is first built from the container, since the runner is resolved there and may be replaced after `AddAcpAgentSession` ran; a direct construction refuses in its constructor. **Not established:** a runner other than the shipped one honouring the pause. Baselines moved, additions only. No decision: **D248** states it. Lanes `inference` + `platform`.

- AG38 — a permission request waits for the person when the host says so

## Part 466 — AG39: a run kept across turns, the design (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `docs/agent-provider-daoris-study.md` §11 reads Daoris's recorded measurements into a table of five doors by nine capabilities, each Supported, Unsupported or Unknown with its evidence kind (REAL, SOURCE-DERIVED or none), says what a YES and a NO do to the library, and states the shape: an optional `IAgentRunProvider` opening an `IAgentRun` beside an unchanged `IAgentSession`, a word mid-turn folding the earlier turn, a stop, a held request, an open, a replayed frame and a woken turn each stated. **D251** records the choice (built first for the Claude protocol door, `Unknown` where no record shows it, a quiet bound with no default) and what it rejected; the rows filed are AG46 to AG48 in `TASKS.md` Part 446. **Not established:** whether any CLI door accepts input mid-turn, whether Codex's steering takes a word, a stop with background work running, a request held for minutes, and dsh beyond one scripted prompt. Two of Daoris's own records contradict their text and the table follows the record (§11.1). No code. Lanes `platform` + `inference`.

- AG39 — a run kept across turns: the design

## Part 467 — four differences Daoris's driven sessions see on the Claude door (2026-11-07)

✅ done 2026-11-07 — **Outcome:** the Claude door yields an `AgentLoaded` event from the init frame, reads an own assistant message's words when no delta streamed them, ends a clean exit with no `result` frame as `Ok` (subtype `no-result-frame`) unless an own tool call was never answered or the message was an API error, and carries `default` (measured accepted by 2.1.319, unlisted by `--help`). **D252** records the choices and what they rejected; the guide and changelog state the behaviour. Proof: `StreamJsonAgentReaderTests` and `ClaudeAgentSessionTerminalTests` for each, `ClaudeAgentSessionTests` for the mode, the `Lyntai.Core` baseline moved by two additions. Lane `inference`.

- the four differences, as asked

## Part 468 — a message id on an agent's words through the Claude door (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `TextDelta.MessageId` carries the stream-json `message.id` of the frame that said the words: a streamed delta takes its `message_start`'s id, a whole message (a subagent's too) its own, null where the frame states none and on every other door. Proof: three `StreamJsonAgentReaderTests`; the `Lyntai.Core` baseline moved by one addition. No decision: an optional init property beside `ParentCallId`, with no alternative that constrains later work. Lane `inference`.

- the message id, as asked

## Part 469 — AG46: a kept run on the Claude protocol door (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `IAgentRunProvider` (an optional interface found by type test) opens an `IAgentRun` on a door whose registration names `AcpKeptRun.ClaudeAgentAcp`: one process, one `initialize` and one `session/new`, then `SendAsync` per turn, each the one-turn stream with one `SessionEnded` (the open's `AgentOffers` and `SessionStarted` lead the first). `StopAsync` sends `session/cancel` and kills the process if the agent does not answer within the door's grace; `DisposeAsync` closes stdin; a failed open, a refusal before a spawn and a runner that cannot pause its window are each a run already over with the typed failure in `Ended`. The process's inactivity window counts only while a sent turn runs (held paused otherwise through the existing `InactivityPause`). The six abilities (`kept-run`, `queued-words`, `keeping-stop`, `model-reask`, `replay-told`, `repeatable-open`) join `AgentAbilities.All`, stated on every door as the study's table says. Proof: `AcpAgentRunTests` against an agent scripted from Daoris's recorded frames (SOURCE-DERIVED), the conformance theory over the new claims, and a mutation of the stop path read red. **Read here:** the first turn carries the open's events; a busy run refuses a word until AG47 takes one, though the Claude door already states `queued-words`. No decision beyond **D251**. Lanes `platform` + `inference`.

- AG46 — a kept run: its type, the open, a turn and a stop, on the Claude protocol door

## Part 470 — AG47: a word taken mid-turn, and when a run refuses one (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `SendAsync` on a busy run whose door states `queued-words` `Supported` sends a second prompt. An earlier prompt answered `end_turn` with no usage or every count 0 while a later one is out ends `Ok` with subtype `folded` (`AgentRunSubtypes.Folded`), its usage events the zeros the agent sent, and the later turn owns every update after that answer; an earlier prompt that did work and ended before the word was taken is an ordinary `Ok` turn. `StopAsync` returns false and sends nothing while a word is on its way, since the adapter keeps queued words on a cancel and drops their output (read from source, the steer note §3). `SendAsync` is refused as a turn (`run-request-held`, `NeverSent`) while a permission request is held, decided and sent under the reader's one lock. Proof: `AcpAgentRunTests` over frames scripted from the steer note (the earlier prompt answered with zero usage at the next step, SOURCE-DERIVED), the not-a-fold case, a stop with a word on its way, and the held-request refusal; a mutation that inverted the fold test read four red. **Read here:** a fold is told by the answer (end_turn, no work, a later prompt out), never by the order of words, since the wire states nothing else; a word and a held request together are refused rather than offered as `Unknown`, as **D251** says. No decision beyond **D251**. Lanes `platform` + `inference`.

- AG47 — a word taken mid-turn, and when a run refuses one

## Part 471 — AG48: the turn a task wakes, and background work read until it ends (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `IAgentRun.WokenTurns` yields each turn the agent starts with no prompt out (its first word, thought, plan or call, or a permission request), as an `AgentRunTurn` of origin `Woken`. It ends only by `AgentRunOptions.WokenTurnQuiet` (a new option on `OpenRunAsync`, no default) of silence with subtype `quiet`, and silence is not counted while a call it made is open or a request is held; the agent's autonomous `usage_update` is a `ContextReading` and ends nothing, and a woken turn still open at the run's end is cut failed. `SendAsync` is refused (`run-woken-turn`, `NeverSent`) while one runs. A run asks for AIR's `asyncTasks` at `initialize` (a one-turn door does not), and its frames are `AgentTaskStarted` and `AgentTaskEnded` (each differing ending is an event, the last is the ending). A task event seen while no turn runs begins the next turn to start, a woken one included. Proof: `AcpAgentRunTests` over frames scripted from Daoris's console-streams note and BGWAIT2 entry (SOURCE-DERIVED): the stopped-then-completed pair arriving between turns and leading the woken turn, no bound never ending one, the quiet on a `ManualTimeProvider`, a call open holding the quiet, a request beginning a turn, and the one-turn door reading the same frames as unread. **Read here:** the end of a woken turn is the host's bound alone, **D251** rejecting the adapter's autonomous usage frame as one the record only infers; a task's ending goes to the next turn to begin rather than holding an earlier turn's stream open. Lanes `platform` + `inference`.

- AG48 — the turn a task wakes, and background work read until it ends

## Part 472 — a child's start and end, and a task's output file, through the layer (2026-11-07)

✅ done 2026-11-07 — **Outcome:** a subagent is still the `AgentTaskStarted` of Kind `local_agent` and its `AgentTaskEnded` (no child event, **D245**), now stating the lineage the Claude frame states: `AgentTaskStarted` gains `ParentTaskId`, `Depth` and `SubagentType`, and `AgentTaskEnded` the `CallId` (its frame's, else its start's), on the Claude door and on a kept run (spawn's `toolCallId` only). The new `AgentTaskOutputFile` event names a task's output file once per task and path, from `output_file` or `outputFilePath` only; the library reads no file. **D253** records the choice and what it rejected. Proof: `StreamJsonAgentReaderTests` (parent, depth, type, the call carried to the end, the file once before the end, none from a start that already named it) and `AcpAgentRunTests` (spawn, progress and state frames); the `Lyntai.Core` baseline moved by the new members. **Read here:** the protocol door's `subagent_spawned` never arrives (nothing declares it), and a synchronous child with no task is still the call's `ToolResult`. Lane `inference`.

- the child's start and end and the streams beside, as asked

## Part 473 — The NFKC-linearity and usage-process flakes, and the nine-test watch (2026-11-07)

✅ done 2026-11-07 — **Outcome:** two of the three watched `TASKS.md` Part 99 rows had a cause in their own test, and both are fixed; the third stays a watch. `Counting_NFKC_is_LINEAR_in_the_length_of_the_text` counts bytes allocated by its own thread (least of three per size, bound 8) instead of timing two runs, and `A_server_that_never_answers_is_ended_with_its_children_when_the_time_runs_out` drives `ProcessRunner.CeilingClock` past the 3 s window once the stand-in has written its pids (the Part 396 shape). Measured margins, the reproductions and the mutation checks are `docs/FIXES.md` 2026-11-07. The nine-test row did not reproduce in 24 runs beside load and stays `watch`. No source change, no decision. Lane platform.

- The NFKC-linearity test fails under the full parallel run
- The usage-process never-answers test fails under the full parallel run

## Part 474 — a design review of the agent layer built on 2026-11-07, and the five defects of it that were certain and small (2026-11-07)

✅ done 2026-11-07 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred), so the piece taken was a design review: three read-only reviews of the pool and failure core, the kept run and the ACP frame readers, each finding read against the code before it was filed. Five were certain and closed with a test each: a store write that failed was never repeated (the pool now resyncs the store on the next commit), a pick that could not start its report was lost (it is settled once the gate is held), a pick whose commit failed leaked its lease, `RecordingAgentSession` threw on an event after the terminal, and an ACP `error` that was not an object read as success. Two shape faults of the frame reader joined them: a `tool_call`, `tool_call_update` or `plan` update without its member is unread rather than dropped or taken for an empty plan. The rest is `TASKS.md` Part 475 (seven startable rows, one `decision-only`). `docs/FIXES.md` 2026-11-07 has the causes. No decision, no public member. Lanes `inference` and `platform`.

- the pool's store, settle and lease defects; the recorder after the terminal; the ACP shape faults

## Part 477 — the startable rows of the agent-layer review and of the documents' read (2026-11-07)

✅ done 2026-11-07 — **Outcome:** `TASKS.md` Part 475's seven startable rows and Part 476's four, each with a test. A kept ACP run notes an unknown request or notification on the turn that runs (an unplaced update waits for the next turn, and the idle state is cleared), its end closes the reader so each held approver token is cancelled, a task event seen before a prompt no longer reads as the prompt answered (`Taken` → `NeverSent`), a line nests to 512 levels, an unread kind is cut to 128 characters and the auth code is spelled invariantly. The pool reads an unknown `cause`, `subject` or `recovery` word as Unknown so the hold still holds (the unreadable-hold choice: a record that is no hold at all is still skipped with a warning, since nothing says what it covers), stores `Window` and `Scope`, skips a blank or repeated id, and `AttemptLease`, `UnknownProbeAfter` (3650 days) and `WokenTurnQuiet` (49 days) have an upper limit. `AgentTranscriptRecorder` ignores a subagent's events and an unannounced start. A prune and a touch spare an entry that states an end (a successor, a `ValidTo` or an end with a reason, whether or not its instant has come) on every store; `docs/memory.md` §7 and §9 say so. `check-links` reads `.agents/`; the 58 code and tooling files that named `.claude/knowledge/` name `.agents/knowledge/` (the archive and released changelog keep their wording); `ParameterRefusal`'s doc names all six backends and `new-package.mjs`'s comment says the registries are LF. Left open: the `decision-only` row of `TASKS.md` Part 475. Lanes `inference`, `platform`, `memory`, `storage`, `generation`.

- a kept run drops what it cannot place; a run's end holds a permission request; task events before a prompt; the pool's unreadable hold; the unbounded bounds; the transcript recorder's subagent words; `UnreadFrames`
- a prune and a reinforcement reach an ended entry; `check-links` and `.agents/`; the dead `.claude/knowledge/` pointers; two untrue comments

## Part 478 — dependency currency: the quarterly refresh `docs/ROADMAP.md` names (2026-11-07)

✅ done 2026-11-07 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (an `hf_` token, real aggregators, two reviewers' labels, a recurrence and a ruling are each still absent), so the piece taken was the roadmap's standing dependency refresh, ruled by **D172**. `dotnet list package --outdated` found fifteen behind and all fifteen moved, in four commits each green under `verify` with the test baseline unmoved: the `Microsoft.Extensions` band, `Microsoft.Extensions.AI`, `ProtectedData` and the test tooling; ONNX Runtime 1.31.1; `ModelContextProtocol.Core` 2.4.0; `LLamaSharp` 0.30.0. No source change was needed. The live MCP suite passed against the reference server, and the two `LlamaSharpProviderLiveTests` passed against a local model on a CPU backend added to the test project for that run and reverted. Not run: the live `claude`-CLI MCP test, which spends real tokens. The consumer line is in `CHANGELOG.md` §Unreleased. Lane `platform`.

- the fifteen pins; the two live suites that exercise the native and the protocol bumps

## Part 479 — a design review of the memory-currency layer built 2026-10-30 to 11-01, and the three of its defects that were certain and small (2026-11-07)

✅ done 2026-11-07 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY`, no aggregator, no labels, the nine tests unrecurred, no ruling), and the roadmap's open lines are each behind a ruling, so the piece taken was a design review of what MC1 to MC12 built: three read-only reviews (the relational receipt and supersession runners; the file and in-process stores; the engine, gate, write tools and view), each finding read against the code before it was filed. Three were certain and small, and closed with a test: a keyed end or confirmation that lost a race on Postgres answered `Changed` with no receipt (`GraphReceiptSql` now looks for the winner's receipt once more after an effect that reports none), a refused supersession on the relational stores reported an unmoved predecessor at the revision its rolled-back end would have written, and the write tools' refusal for another task's entry named that task's key and read unlike a missing entry. `docs/FIXES.md` 2026-11-07 has the causes. The rest is `TASKS.md` Part 479: five startable rows (a keyed retry that validates before it replays, a refused supersession moving the age policy, the file store's receipt-before-effect crash windows, a few relational edges, the unbounded tool inputs) and four that need a ruling (what a model may state through the remember tool, an ended successor, what the approver is shown, which clock a receipt expires by). No decision, no public member. Lanes `memory` and `storage`.

- the Postgres keyed-race loser; the unmoved predecessor's revision; the cross-task refusal message

## Part 480 — the startable rows of the memory-currency review (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred), and the roadmap's open lines are each behind a ruling, so the piece taken was `TASKS.md` Part 479's five startable rows, each read against the code again and closed with a test that failed before. A keyed relation, end, confirmation or supersession answers its receipt before it checks the entries, so a retry after an endpoint ended or a predecessor or successor was removed replays rather than throws (a relation's only while its target is held); a stale supersession is judged before the embed and the age tick; the file store appends a keyed refresh's receipt after its memory file and applies an effect already on disk when the receipt append fails; the relational, in-process and file stores refuse an empty or repeated predecessor list and read the successor among them as `Refused`; a `ReceiptRetention` beyond the clock never expires instead of overflowing; the view's check also guards `RevisionOfAsync`; a blend's due sweep skips a graph member that cannot confirm; the write tools bound `headline`, `reason` and `evidence` by `MaxContentChars` and each ref list by the new `MaxRefs`. Three comments and docs said what the code did not (`GraphSupersedeSql`, `SupersedeWithAsync`, `IEndableMemoryGraphStore` on a same-content rewrite) and now do. Left open as `decision-only` in `TASKS.md` Part 479: the crash window of a keyed end's receipt, the neighbours a view's check does not see, and a future `at` on an end. `docs/FIXES.md` 2026-11-08 has the causes. One public member (`MemoryWriteToolOptions.MaxRefs`). Lanes `memory` and `storage`.

- a keyed retry meets a changed world; a refused supersession and the age policy; the file store's receipt order and a lost append
- the relational and in-process supersession edges; the retention overflow; the view check and the due sweep; the tool bounds

## Part 481 — a design review of the Claude stream-json door and the agent core, and what it filed (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred, no ruling), and the roadmap's open lines are each behind a ruling, so the piece taken was a design review of the agent code the two earlier reviews (Parts 474 and 479's neighbours) did not read: two read-only reviews of the Claude stream-json door and of the shared core with the Codex and HTTP doors, each finding read against the code before it was filed. The result is `TASKS.md` Part 481: five startable rows (an out-of-range rate-limit timestamp throws out of the reader, a `system` frame before `init` loses the announced start, an unrepresentable cost loses the terminal, the HTTP terminal carries no `Turn`, the retry layer's second terminal and empty token) and five that need a ruling (the HTTP engine's hidden resend, a rejected limit never cleared, a wrapped session never disposed, a resume repeating the system prompt, Codex's joined `FinalText`). No code in this Part. Lanes `inference` and `platform`.

- the two reviews; the ten rows

## Part 482 — the startable rows of the Claude-door and agent-core review (2026-11-08)

✅ done 2026-11-08 — **Outcome:** `TASKS.md` Part 481's five startable rows, each with a test that failed before. A Unix-seconds stamp past the range of a date (an epoch in milliseconds) reads as no time on the Claude rate-limit frames, rejected or allowed, and on the protocol door's shared rejection reader, where it threw out of `Read` and ended the turn with no terminal; a `system` frame that names the session ahead of `init` no longer leaves the stream with no announced start; a `total_cost_usd` too large for a double reads as no cost. **The row's claim that it lost the terminal was refuted**: on this runtime `GetDouble` returns infinity rather than throwing, so the terminal was kept and the cost reported as `∞` (the provider parser's `Usage.CostUsd`); the agent reader's `UsageFinal` carries no cost. The HTTP door's terminal states `Turn` (`Written` null, the kinds shown) on a success and a failure; `RetryingAgentSession` drops any terminal after the first and reads an empty `ResumeToken` as no conversation. `docs/FIXES.md` 2026-11-08 has the causes. Left open as `decision-only`: the HTTP engine's resend, a rejection never cleared, a wrapped session never disposed, a resume repeating the system prompt, Codex's joined `FinalText`. No decision, no public member. Lanes `inference` and `platform`.

- an out-of-range timestamp; the announced start after a hook frame; an unrepresentable cost
- the HTTP terminal's `Turn`; the retry layer's second terminal and empty token

## Part 483 — a design review of the durable jobs, the file and in-memory storage, and the Codex door with the process runner, and the seventeen defects of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred) and every open row waits on a ruling, so the piece taken was a design review of three areas no earlier review read: three read-only reviews (`Lyntai.Core/Jobs` and the job stores; `Lyntai.Storage.Basic` outside the graph store; the Codex exec door and `ProcessRunner`), each finding read against the code before it was filed, and every fix written test-first with the test failing before. **Jobs:** one failed read ended the cancel poll for the rest of a job; a store's own timeout (an `OperationCanceledException` that is not the caller's) ended the poll and the slot heartbeat; a handler's outcome was written with the already-cancelled shutdown token, so a completed job stayed `Running` and was redelivered; a cron that never occurs warned on every tick; a schedule list the timeout gave up on was never cancelled; the in-memory job store kept the caller's stage arguments; and `Feb 29` was not found across 2100. **Storage:** a vector listing matched nothing for a prefix holding a character past U+FFFF on SQLite and Postgres; the in-memory usage total drifted off zero after every consumer was reset; the in-memory score aggregate named a scorer by first save where the SQL stores take the greatest; the file backend refused a thread id for good after one cut-short first write, left a temporary file for text it could not encode, kept a prompt revision whose save failed, and showed a hand-made copy of a curated or memory file twice. **Codex and processes:** a login Codex could not refresh read as `Fatal` where it is a sign-in; a `declined` command item read as a successful step; and `where.exe` answered a PATH lookup from the working directory. The rest is `TASKS.md` Parts 483 to 485: eighteen rows, every one `decision-only` (partition FIFO under a retry, a missing handler, interval drift, a cancel with a thrown exception, an unreachable cron at registration, a shadowed schedule's keys; an id reissued by the file backend, a lone surrogate, key order past U+FFFF, a non-finite vector, a non-positive cache cap; a `.cmd` launcher's argv, MCP `env` in argv, the bearer's variable name, a stderr limit read `Fatal`, a grandchild holding a pipe, a faulting stdin producer, the inactivity window). `docs/FIXES.md` 2026-11-08 has the causes. The Codex refresh sentences were read from Codex's source, not captured here, and so was `declined`; neither is a measurement. No decision, no public member. Lanes `platform`, `storage` and `inference`.

- the three reviews; the eighteen rows
- the job runner and scheduler fixes; the file and in-memory backends' fixes
- the vector prefix, the usage total and the score name, on every backend that reads them
- the Codex sign-in sentences, the declined item and the PATH lookup

## Part 484 — a design review of the front door, the router, the cache and the budget, the secrets, the MCP bridge and the scorers, and the SQL adapters, and the faults of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred) and every earlier open row waits on a ruling, so the piece taken was a design review of three areas no earlier review read: three read-only reviews (`Lyntai.Core/Inference` outside the agent layer, with the guards and their wiring; the secrets, the MCP bridge and host, the scorers, the prompts and the text routines; `Lyntai.Storage.Sqlite` and `.Postgres` outside the memory graph, read against each other and against the in-memory reference). Each finding was read against the code, and every fix is written test-first with the test failing before. **Front door:** a cache whose store threw replaced a billed reply with its exception on a write and failed the call on a read; a provider torn down by the caller's cancel threw something other than the cancel and the router struck the host and called the next candidate (complete and stream); a cooldown that lapsed unseen swallowed the next failure; a rate-limit permit was taken for a caller already cancelled; an empty model keyed apart from an absent one; a `TimeSpan.MaxValue` TTL or reservation lifetime overflowed. **MCP and cortex:** the hosted MCP door answered a failed, blocked or denied call as a success; `McpEndpoint` and `AgentMcpServer` printed the bearer token; the host threw on a second dispose; an unnamed judge winner read as a tie; a constant series that is not exactly representable reported a correlation; a stored envelope could name billions of KDF iterations. The rest is `TASKS.md` Parts 486 to 488: twenty-one rows, eleven startable (the embed, rerank and media routers' cancel, the environment's out-of-range seconds, a tracker that governs without `AddUsageBudget`, an embedded resource in a tool result, a malformed argument string, the Postgres score name, trace saves, a trace read, SQLite's id list and term count, a trace `seq` width) and the rest needing a ruling. `docs/FIXES.md` 2026-11-08 has the causes. No decision; no public member (the two `ToString` overrides and the envelope ceiling are private). **Not run:** the Postgres leg of the new TTL fact, unless Docker was up; the review's claims about pgvector, SQLite's limits and Npgsql are from memory. Lanes `inference`, `tools`, `platform` and `storage`.

- the three reviews; the twenty-one rows
- the cache, router, tracker, limiter, key and expiry fixes
- the hosted MCP error flag, the token printing, the host's dispose, the pairwise winner, the correlation and the envelope ceiling

## Part 485 — the startable rows of the front-door review: the embed, rerank and media routers' cancel, the environment's seconds, and the tracker a budget owns (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred), so the piece taken was the startable rows of `TASKS.md` Part 486, each with a test that failed before. The generic router (embed, rerank) and the media router's generate, submit and stream attempts rethrow a caller's cancel when a torn-down transport throws something else, and take no permit for a caller already gone, as `TextRouter` does since Part 484; a submit that the cancel tore down is no longer an inconclusive submission. `LyntaiOptions` reads every duration knob through one bounded reader, so a value past a `TimeSpan` or a non-finite one is ignored like a malformed one instead of an `OverflowException` out of `AddLyntai`. The generic routers read their tracker by the key `AddUsageBudget` registers, so a ledger a storage package registers no longer refuses an embed under `LYNTAI_BUDGET_MAX_TOKENS` while text is not. `docs/FIXES.md` 2026-11-08 has the causes. Left open: the two `decision-only` rows of `TASKS.md` Part 486 (a cache hit's `Usage`, a stream's dropped usage). No decision, no public member. Lane `inference`.

- the three router cancels; the bounded duration reader; the budget's keyed tracker

## Part 486 — the startable rows of the MCP-bridge review: a tool result's text resources and links, and a malformed argument string (2026-11-08)

✅ done 2026-11-08 — **Outcome:** `TASKS.md` Part 487's two startable rows, each with a test that failed before. `McpToolset.ToText` reads the text of every text block and embedded text resource and names every resource link, in order; it used to read text blocks alone, so a file-read tool's resource became the literal `[resource content]` and, beside any text block, was dropped. An argument string that is not a JSON object (a truncated one, an array, prose) answers an `error:` observation and the remote tool does not run, where it ran with its defaults; blank, `null` and `{}` still call it with none. The loop's own parse was not the cover the row wondered about: `ToolLoop` hands the string through unparsed. A blob, an image and an audio block stay a placeholder, and that half is now a `decision-only` row in `TASKS.md` Part 487. `docs/FIXES.md` 2026-11-08 has the cause. No decision, no public member. Lane `tools`.

- the text resource and link; the refused argument string

## Part 487 — the startable rows of the SQL-adapter review: the Postgres score name, trace saves and reads, SQLite's id list and term count (2026-11-08)

✅ done 2026-11-08 — **Outcome:** Docker was down at the start of the session and was started (the repository's rule), so the Postgres legs ran. `TASKS.md` Part 488's five startable rows, each read against the engine and closed with a fact that failed before. **Measured, as the rows asked:** the bundled SQLite refuses an expression nested past 1000 (a clause of 1500 terms fails with `Expression tree is too large (maximum depth 1000)`) and refuses 33,000 bound variables (`too many SQL variables`), where both rows said "believed". The SQLite memory store sends an id list as one JSON parameter, so a size-budget eviction and an access touch of 33,000 ids complete where the first threw after the new entry was stored and the second was skipped silently; a query yields at most `SearchTerms.MaxTerms` (256) terms, the leading ones, on every backend. Postgres takes the scorer name with `MAX(… COLLATE "C")`, and a trace save and a score batch take a per-session advisory lock, so concurrent saves of one session no longer fail `23505` and two batches in opposite order no longer deadlock (`40P01`). A trace read is one transaction on both SQL backends, so a re-save between its two reads no longer pairs the old header with the new steps. The `seq` width row was not startable and is `decision-only` in `TASKS.md` Part 488: the widening rewrites and locks the trace-step table for a value nobody has written, and the alternative narrows SQLite. `docs/FIXES.md` 2026-11-08 has the causes. No decision, no public member (`MaxTerms` is internal). Lane `storage`.

- the Postgres name collation, the per-session locks, the trace read's transaction
- SQLite's JSON id list and the 256-term bound

## Part 488 — a design review of the HTTP and Ollama providers, the local inference backends and the generation platform, and the faults of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred) and every earlier open row waits on a ruling, so the piece taken was a design review of three areas no earlier review read: three read-only reviews (`Lyntai.Providers.Basic/Http` and `Ollama`; `Lyntai.Providers.Onnx`, `LlamaSharp`, `Model2Vec`, `Text`, `Diagnostics` and `Prompts`; `Lyntai.Generation` and `Lyntai.Core/Generation`), each finding read against the code before it was filed, and every fix written test-first with the test failing before. **HTTP:** an Azure host whose name starts with `openai` skipped the `/openai/v1` surface because the check read the host; a whitespace key sent `Authorization: Bearer ` and read a 401 as `AuthFailed`; an embedding or rerank registration with no `BaseUrl` threw `UriFormatException` while the container resolved providers where its documentation says it reports itself unavailable; a streamed error body read swallowed the caller's cancel into a verdict; a replayed Ollama tool call with non-object arguments went out as that value. **ONNX and Model2Vec:** a pooling head accepted a graph with no token axis and threw `IndexOutOfRangeException` on every call, and a graph the head refused kept its session, and so its file, open; a truncated safetensors file threw `EndOfStreamException`. **Generation:** a request budget past a `CancellationTokenSource`'s range threw out of every HTTP backend's fail-safe call; sd-cli was handed relative paths that its binary-directory spawn resolved elsewhere, and a side near `int.MaxValue` wrapped to the floor; a piper run with no audio reported one empty artifact; a malformed init media type was a `Failed` strike on the host; a ComfyUI or fal operation id from a model could address another route. The rest is `TASKS.md` Parts 489 to 491: twenty rows, one startable (the LlamaSharp weights leak and dispose-under-generation, whose test needs a model and a backend package) and the rest needing a ruling. `docs/FIXES.md` 2026-11-08 has the causes. The review's claims about OpenAI's reasoning models, Ollama's mid-stream errors and the reference `model2vec` are from memory or the upstream source, not run here; **not run:** the live ONNX, LlamaSharp, fal and ComfyUI suites. No decision; no public member. Lanes `inference` and `generation`.

- the three reviews; the twenty rows
- the Azure path, blank key, empty `BaseUrl`, streamed-error cancel and Ollama arguments fixes
- the pooling head's rank, the ONNX session and the safetensors truncation
- the deadline range, sd-cli paths and size, piper's empty run, the init media type and the operation ids

## Part 489 — a design review of the memory engine core, the memory graph and vector stores, and the tool loop with the guards and the composition root, and the faults of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token or `FAL_KEY` in the environment, no aggregator, no labels, the nine tests unrecurred), every earlier open row waits on a ruling, and the one startable row (the LlamaSharp weights leak) needs a model and a backend package the test project does not hold, so the piece taken was a design review of three areas no earlier review read: three read-only reviews (`Lyntai.Core/Memory` outside the currency layer; the graph and vector stores of the three storage packages, read against each other; the chat and tool side of `Lyntai.Core/Agents`, the guards, the cortex and `AddLyntai`'s wiring), each finding read against the code before it was fixed or filed, and every fix written test-first with the test failing before. **Tool loop and wiring:** an approver and a guard saw the model's spelling of a tool's name where the registry folds case, so a refusal keyed on `write_file` missed `WRITE_FILE`; a null tool result crashed the loop; `UseVectorSpace` threw on a keyed store and promoted a scoped one to a singleton; a retried JSON call reported the second shot's usage alone; a curated kind carrying a newline forged a heading. **Memory:** a judge that rejected every candidate reported `Answered = null` (alone and through a blend); a failing fetch in the semantic or subject seed source lost the whole recall; `Buried` counted ended entries. **Storage:** SQLite's graph delete and neighbour reads failed past its variable limit; a node's subjects were replaced in two autocommits on both SQL stores (measured to interleave on both); an imported age past the range threw or wrapped a mark. The rest is `TASKS.md` Parts 492 to 494: seventeen rows, every one `decision-only`. `docs/FIXES.md` 2026-11-08 has the causes. The review's claims for the rows are from reading, not run. No decision; no public member. Lanes `platform`, `memory` and `storage`.

- the three reviews; the seventeen rows
- the approver's tool name, the null result, the vector-space registration, the JSON retry's usage and the curated kind
- the abstention signal, the seed sources' fetch and the buried count
- SQLite's id lists, the subject replace and the anchored age

## Part 495 — the rulings on `TASKS.md` Parts 492 to 494's rows that could be built: the memory core's nine, two of the stores', three of the tool loop's (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four blockers were re-checked first (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; the roadmap holds nothing startable), so the piece taken was the seventeen `decision-only` rows the review filed. Fourteen got a ruling written as **D255** and built test-first: the whole of `TASKS.md` Part 492, a spaced term's floor in code points, an all-non-finite signal bag read as no opinion on the in-memory store, `AddVectorToolSelector` refused without an embedder, a thrown turn closing the loop span with an error status, and two documentation rulings (`ChatResult.Blocked`, a streamed text's gate). Three stay open and name why: a vector collection emptied keeps its space stamp (`IVectorStore` has no count to tell it is empty), a keyed link across engines (SQL both SQL stores share, wanting the Postgres suite, Docker was down) and a per-turn call cap (a new public option). **Behaviour changes a host can see:** a blend now throws a member's `KeyNotFoundException` or `ArgumentException`; the graph engine refuses a blank write, a prune floor outside 0 to 1 and a negative span; a zero character budget keeps the first item; `AddLyntai` refuses `AddVectorToolSelector` with no embedder. Lanes `memory`, `storage` and `platform`.

- the nine memory-core rows (D255)
- the term floor and the signal bag
- the selector's registration, the loop span and the two documented limits

## Part 496 — `TASKS.md` Part 490's one startable row: the LlamaSharp weights leak and dispose under a generation (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; Docker down), every row of `TASKS.md` Parts 492 to 494 waits on a ruling and the roadmap holds nothing startable, so the piece taken was the one startable row. The model it needed is a named public download (SmolLM2 135M Q8, kept under the ignored `devtools/_models`) and the CPU backend package was in the local cache, so the live suite ran for the first time here. `LlamaSharpProvider` builds the weights into a local and disposes them if the executor throws; `Dispose` waits on the generation gate and no longer disposes it, and a call after it answers `Failed`. **Measured:** the live completion and a dispose raised mid-stream pass; a `ContextSize` of `int.MaxValue / 2` aborts the test host natively, so the executor-build throw the row named was never reproduced and that half is from reading (`docs/FIXES.md`), and the abort is a new `decision-only` row in `TASKS.md` Part 490. The backend reference was added for the run and reverted; the live tests still skip without `LYNTAI_LLAMA_MODEL`. `docs/FIXES.md` 2026-11-08 has the cause. No decision; no public member.

- the weights built into a local, `Dispose` on the gate, a disposed call's verdict
- the live dispose-during-generation test and a model-free after-dispose test

## Part 497 — a design review of the one-shot CLI providers, the usage source and the hand-over brief, and the faults of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; Docker down), every row of `TASKS.md` Parts 493 and 494 waits on a ruling that adds a public member or wants the Postgres suite, and the roadmap holds nothing startable, so the piece taken was a design review of the one area no earlier review read: two read-only reviews (`CliProviderEngine` with the Claude one-shot provider; the Codex one-shot provider with the usage source, the builders and the hand-over brief), each finding read against the code, and every fix written test-first with the test failing before. **Fixed:** a subagent's assistant text was a one-shot call's answer; `AgentBriefComposer.Brief` threw on a lone high surrogate; a negated `codex login status` sentence read as signed in; an offset-less Claude reset stamp read in the host's zone; a usage reading ignored the container's `TimeProvider`. The rest is `TASKS.md` Part 495: eleven rows, ten `decision-only` and one blocked on a Unix run. The review's claims for the rows are from reading, not run. `docs/FIXES.md` 2026-11-08 has the causes. No decision; no public member. Lanes `inference` and `platform`.

- the two reviews; the eleven rows
- the subagent line, the surrogate cut, the signed-in marker, the offset-less stamp and the usage clock

## Part 498 — `TASKS.md` Part 494's last row: a per-turn call cap for the native tool loop (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; Docker down), `TASKS.md` Part 492 was already closed and the roadmap holds nothing startable, so the piece taken was the one row of Part 494. Ruled and built test-first as **D256**: `LyntaiOptions.ToolLoopMaxCallsPerTurn` (default 32, below 1 no cap, `LYNTAI_TOOL_LOOP_MAX_CALLS_PER_TURN`); a native turn runs its first N calls and answers the rest with an `error: not run` observation, so every call id keeps a result. **A host sees:** a model that sent more than 32 calls in one turn now has the rest refused. The two rows of `TASKS.md` Part 493 stay open: they want the Postgres suite (Docker was down) or an `IVectorStore` member. One new public property. Lane `platform`.

- the option, its environment variable and the loop's cap (D256)
- the four tests: cap, steps, no cap below 1, default and environment

## Part 499 — four of `TASKS.md` Part 495's rows: an error line, an empty failure, a stdout-only exit and a file-URI MCP server (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; Docker down), Parts 492 and 494 were already closed and the roadmap holds nothing startable, so the piece taken was the rows of Part 495 where the evidence leaned one way. Ruled and built test-first as **D257**: the Claude parser reads an assistant line carrying `error` as `Other`; the engine counts any `Failure` event as a failure on both paths; a non-zero exit with empty stderr quotes the stdout tail; `AgentMcpServers` refuses a URL that is not http or https. **A host sees:** an `Http` MCP server given a path now ends the turn `mcp-server-invalid`, and a login prompt is no longer streamed as an answer. The classification half of the stdout row stays open. Not run: the Postgres leg (Docker down), and no real CLI. Lanes `inference` and `platform`.

- the parser, the engine's failure message and stdout tail, the URL scheme (D257)
- the five tests: error line, empty failure on both paths, stdout tail, four refused URLs

## Part 500 — `TASKS.md` Part 489's negative usage count (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; Docker down), Parts 492 and 494 were already closed, and Part 493's two rows want the Postgres suite or an `IVectorStore` member, so the piece taken was the one row of the review backlog where the evidence leaned one way: ruled and built test-first as **D258**, in `WireJson` alone, so every wire reader gets it. **A host sees:** a negative token count reads as 0 (or absent where absence is the answer) and a negative cost as absent, so a tracker's recorded spend never falls. The accept-loop row of Part 487 and the non-finite request number of Part 489 were read and left: the first cannot be induced and the second moves where three callers build a payload. Not run: the Postgres leg (Docker down). Lane `inference`.

- `WireJson.Long`, `Int64` and `Finite` (D258)
- the five tests in `WireNumberToleranceTests`: HTTP, Claude result, agent final usage, Codex envelope, a nullable count

## Part 501 — `TASKS.md` Part 493's emptied vector collection (2026-11-08)

✅ done 2026-11-08 — **Outcome:** the four `TASKS.md` blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; Docker down), Parts 492 and 494 were already closed and the roadmap holds nothing startable. Part 493's first row was filed as wanting an `IVectorStore` member; it needs none: the engine's prune already holds the scope's survivors, so it drops a collection no survivor lives in, which also removes the stamp. Ruled and built test-first as **D259**. **A host sees:** after a prune empties a scope, a changed declared vector space indexes that scope again instead of storing its entries with no vector. Part 493's keyed-link row stays open: it wants the Postgres suite. Not run: the Postgres leg (Docker down). Lane `memory`.

- `GraphVectorProjection.RemoveAsync` and both prune paths of `GraphMemoryEngine` (D259)
- the four cases in `VectorSpaceTests`: an emptied scope releases its space, and a scope left an entry keeps it, each on the derivable and the store path

## Part 502 — `TASKS.md` Part 493's keyed link across engines (2026-11-08)

✅ done 2026-11-08 — **Outcome:** Part 493's last row waited on a Postgres run; Docker was started and the Postgres leg ran. The row's premise was half wrong: the in-memory store did not refuse, it reported `false` with no receipt but still applied the edge. Ruled and built test-first as **D260**, on the keyed path only: a first attempt at every link path broke `FileSystemGraphRestartTests`, which pins a deliberate cross-engine edge in the file backend's journal, so the un-keyed statement stays engine-blind (D260 says when that re-opens). **A host sees:** a keyed link between two engines' entries writes no edge and no receipt on every store. Part 493 closes with it. Lane `storage`.

- `MemoryGraphSql.StrengthenEdgeWithinEngine`, both SQL `LinkKeyedAsync` paths, and `MemoryGraphState.PlanLinkKeyed` (D260)
- the fact `A_keyed_link_across_engines_writes_no_edge_and_no_receipt`, run on all four backends

## Part 503 — a design review of the curated and legacy memory stores, the migrations and the guard scripts, and the faults of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** `TASKS.md` Parts 492 to 494 were already closed (archive Parts 495, 498, 501 and 502), the four blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred) and every other open row waits on a ruling, so the piece taken was a design review of three areas no earlier review read: three read-only reviews (the curated and legacy memory stores with their search helpers across four backends; the migrations, connection factories and the file backend's write safety; the `devtools` guard scripts, for the false pass), each finding read against the code before it was fixed or filed, and every fix written test-first. **Guards:** six could pass without checking, and the hook was committed non-executable (`docs/FIXES.md` 2026-11-08 has the list). **Stores:** a Postgres curated update wrote a stale field back over a concurrent edit; a Postgres recall or search of two-character words returned only the row holding the phrase; the in-memory and file stores ordered curated kinds by UTF-16 unit; SQLite's curated composition threw past 32,766 scopes; the file backend deleted a person's `.tmp` file; `LazyMigratingConnectionFactory.OpenAsync` threw instead of faulting. The Postgres graph store's seed had the same pass-1 defect (found when `verify` ran its fact) and is fixed with the rest. The rest is `TASKS.md` Parts 496 and 497: fifteen rows, all `decision-only`. **Run with Docker up** (0 skipped). **Not run:** two migrators racing and the `:memory:` row, which are from reading. No decision; no public member. Lanes `storage` and `platform`.

- the three reviews; the fifteen rows
- the six guards and the hook mode
- the Postgres row lock and wide first pass, the UTF-8 kind order, the SQLite scope array, the file stray filter and the faulting async open

## Part 504 — a design review of the streaming, rate-limit and tracing decorators with the memory policies, of the tests, and of the consuming documents, and the faults of them that were certain and small (2026-11-08)

✅ done 2026-11-08 — **Outcome:** `TASKS.md` Parts 492 to 494 were already closed and every open row waits on a ruling or a blocker none of which cleared (no `hf_` token or `FAL_KEY`, no aggregator, no labels, the nine tests unrecurred; Docker was down and was started), so the piece taken was a review of three areas no earlier review read: the streaming, rate-limit and tracing decorators with the memory ranking, salience, interference, modulation and forgetting policies; the test suite for a test that can pass without checking (the guard review found six such passes in scripts, the tests had never been read the same way); and the consuming guides and samples for a claim the code no longer keeps, which no gate reads. Each finding was read against the code before it was fixed or filed. **Code:** an emoji inside a CJK run was cut into lone surrogates by the search terms; a NaN salience from one policy erased another's real one; a NaN or tiny rate threw out of the limiter after taking a permit and a NaN left the bucket NaN; one failed resolution turned call tracing off (`docs/FIXES.md` 2026-11-08; each test failed with the source reverted). **Tests:** a kept-run turn's origin was asserted on the first turn twice, a cancellation test could not see a dead-host strike, two prune facts counted rather than deleted, a cap and a budget were never told apart, a vector test passed on a zero-length vector, and others (the diff names them). **Documents:** eleven prose claims corrected in `docs/guide.md` and `docs/generation.md` (a deadline the two subprocess backends ignore, a pre-registered `ITextClient` that throws, a stale LLamaSharp backend version, a codex `Subtype`, the bridge refusing at registration, a vault falling back to memory, and an env key left out), one stale XML doc and one sample comment. The rest is `TASKS.md` Part 498: three startable rows and six `decision-only`. **Run with Docker up.** The review's claims for the rows are from reading, not run. No decision; no public member. Lanes `inference`, `memory`, `platform` and `storage`.

- the three reviews; the nine rows
- the code fixes and their reverted-source proof
- the hardened tests and the corrected documents

## Part 505 — `TASKS.md` Part 498's three startable rows: the composed retention factor, a traced stream's scope and the tests that could pass unchecked (2026-11-08)

✅ done 2026-11-08 — **Outcome:** `TASKS.md` Parts 492 to 494 were already closed (archive Parts 495, 498, 501 and 502) and the four blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred), so the piece taken was the three startable rows the last review filed. **Code** (`docs/FIXES.md` 2026-11-08, each test failed first): `ModulatedRetrievability` clamps the composed factor to `[1, declared product]`; a throwing salience composition costs the write's signals, not the write; a traced stream reads its scope when called, which needed `CallSpanTextClient` to call the inner stream when it is called rather than at the first read. **Tests:** thirteen named tests judged one by one; eight gained a count, a control or a second value (a link line that exists, a reindex count, a positive limit, a recall that returned something, a shared store with a written-to engine, the span's events and the streamed door, a succeeding tool and an allowed guard and a failed job, the review row's one non-curve column), `ProviderConsumerTagTests` reads the constants by reflection, and three were renamed to say what they hold (`The_two_confirmation_source_files_name_no_process_or_network_type`, `The_key_is_a_digest_that_carries_no_input_text_a_secret_included`, `A_healthy_primary_stream_is_served_and_the_fallback_is_never_touched`). The mutation of each was judged by reading its production line, not run; the fixes' tests were run against the reverted source. No decision; no public member. Lanes `inference`, `memory`.

- the composed-factor clamp and the salience composition's isolation
- the stream scope captured at the call, in the tracing decorator and the call span
- the thirteen tests

## Part 506 — a design review of the scoring and prompt layer, the conversation stores, the tokenizers, the memory's portable format and the non-library surface, and the faults of them that were certain and small (2026-11-09)

✅ done 2026-11-09 — **Outcome:** `TASKS.md` Parts 492 to 494 were already closed (archive Parts 495, 498, 501 and 502), the four blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred) and every other open row waits on a ruling, so the piece taken was a review of areas no earlier review read: three read-only reviews (the Cortex, prompt registry, chat orchestrator, conversation and trace stores; the tokenizers, the portable memory format, the blend and the seeding, annotation and verification policies; and the samples, the bundle, the READMEs, `docs/memory.md`, `docs/AOT.md` and the e2e scripts against the code, which found little), each finding read against the code before it was fixed or filed. **Code** (`docs/FIXES.md` 2026-11-09, each test failed with the source reversed): a non-finite score is skipped before the store; `JudgeAgreement` refuses a bin count below 1; the verifier and annotator answer no opinion for a list with no usable element; a graph line's `createdAt` of the wrong kind is refused; WordPiece splits on U+2028 and U+2029; `JsonExtract` reads a lone surrogate as unreadable; `MemorySubject` tests a word boundary by rune. **Documents:** the scoring service's doc names the one throw that surfaces, the image-pipeline sample's run block exports its variables and lists `--checkpoint` and `--replay`, the bundle's AOT row names its references' status, a stale "new metapackage" comment and an e2e label that claimed more than its regex. The rest is `TASKS.md` Part 499: six startable rows and eleven `decision-only`. A suspected `1e999` judge reply throwing was refuted (it clamps); its rows are pins. The review's claims for the rows are from reading, not run. No decision; no public member. Lanes `inference`, `memory`, `platform`.

- the three reviews; the seventeen rows
- the seven code fixes and their reverted-source proof
- the documents corrected

## Part 507 — `TASKS.md` Part 499's six startable rows: a walk's later fault, a blend's view recall, a graph import's wrong-typed field, an import's line numbers, a trace offset and the chat orchestrator's untested branches (2026-11-09)

✅ done 2026-11-09 — **Outcome:** the blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; every other open row waits on a ruling), so the piece taken was the six startable rows `docs/task-archive.md` Part 506 filed. **Code** (`docs/FIXES.md` 2026-11-09, each test failed first): `MemoryWalk` rethrows a caller mistake at every step; `CompositeMemoryView.RecallAsync` fails open per view; `MemoryPortableFormat.OptionalString` refuses a wrong-typed `kind`, `endedReason` or `recheck`; a blend's import pads each member's lines to their own numbers; `TraceService` floors `OffsetMs` at 0 (a `Stopwatch` was refused, because the injectable clock is the test seam); `PromptRegistry` names the version it rejected. **Tests and one refactor:** five `ChatOrchestrator` branches (gate-1b and output-gate `Replace`, `Remember=false`, no task key, a non-Ok verdict) and the pairwise comparer's observe-both claim gained tests, each judged by reversing its production line; the in-memory conversation store keeps messages per thread instead of scanning all of them. **Docker was down**, so the Postgres leg did not run. No decision; no public member. Lanes `memory`, `platform`, `storage`.

- the six code fixes and their reverted-source proof
- the orchestrator and pairwise tests
- the per-thread message lists

## Part 508 — a design review of the provider pools, the media router and the embedding routing, and the faults of them that were certain and small (2026-11-09)

✅ done 2026-11-09 — **Outcome:** the blockers were re-checked first and none had cleared (no `hf_` token, no aggregator, no labels, the nine tests unrecurred; every other open row waits on a ruling, and the roadmap holds nothing startable), so the piece taken was a review of the one area no earlier review read: two read-only reviews (the pools, admission and process helpers; the structured-output extension, the media routers and the embedding routing), each finding read against the code before it was fixed or filed. **Code** (`docs/FIXES.md` 2026-11-09, each test failed with the source reversed): `BoundedProviderPool` reads `TimeSpan.MaxValue` and `Timeout.InfiniteTimeSpan` as never; a media stream's pre-commit terminal chunk with no data falls over; the media router fails a null or empty `Ok` response; a spend settles with no token (`BudgetAdmission.SettleAsync` lost its `ct`); a stated date at the calendar's edge is unreadable, not a throw; `EmbedAsync` checks the vector count; an empty attachment `Uri` is none; a pool disposes an instance it refused. The rest is `TASKS.md` Part 500: eleven rows, ten `decision-only` and one startable. The review's other claims were read and left: `ExtractObject` committing to its first brace is already a row (`TASKS.md` Part 487). **Docker was started** and the Postgres leg ran. No decision; no public member (`SettleAsync` is internal). Lanes `inference`, `platform`.

- the two reviews; the eleven rows
- the eight fixes and their reverted-source proof

## Part 509 — `TASKS.md` Part 500's one startable row: a credential temp file left behind by a failed write (2026-11-09)

✅ done 2026-11-09 — **Outcome:** the blockers were re-checked first and none had cleared; every other open row waits on a ruling and `docs/ROADMAP.md` holds nothing startable (each step is behind a ruling), so the piece taken was the one startable row. `OwnerOnlyTempFile.Write` now deletes the partial file and rethrows when the write fails; an internal overload taking the encoding lets the test fail the write with a strict UTF-8 encoding rather than an OS trick (`docs/FIXES.md` 2026-11-09, the test failed with the `catch` removed). No decision; no public member. Lane `platform`.

- the one fix and its reverted-source proof

## Part 510 — `TASKS.md` Part 484's five storage rulings: a reissued id, a lone surrogate, key order past U+FFFF, a non-finite vector and a cache cap of 0 (2026-11-09)

✅ done 2026-11-09 — **Outcome:** the five rows waited on a ruling, and the steward ruled each under the owner's delegation while the owner is away (the owner may reverse them): **D261** a persisted `next-id` mark for the file backend's curated and memory ids; **D262** a lone surrogate stored as U+FFFD, as SQLite stores it; **D263** key order by UTF-8 bytes, in process as in SQL; **D264** a non-finite vector component refused at every `UpsertAsync`; **D265** a cache `MaxEntries` of 0 or less stores nothing. Each premise held in the code. Each change has a test that failed before it: the restart tests for D261, one contract fact per domain for D262 and for D263/D264, the cache tests for D265 (the in-memory one already passed, by accident). SQLite already agreed on D262, D263 and D264. The Postgres leg did not run (Docker was down), so its rows of those facts skipped.
<br>**What stays:** the scrub covers the key-value, conversation, prompt, curated and memory stores; the graph, score, trace, job, cache, usage and vector stores hold a lone surrogate as given. `LYNTAI_CACHE_MAX_ENTRIES` still ignores a non-positive value. The row on the revision guard in `TASKS.md` Part 496's list closed with D261. Lane `storage`.

- the five changes and their tests (`FileSystemRestartTests`, the five store contracts, `VectorStoreContract`, `ChatThreadsPageTests`, `ResponseCacheTests`)
## Part 511 — the steward's rulings on `TASKS.md` Parts 485 and 490's inference choices, built (2026-11-09)

✅ done 2026-11-09 — **Outcome:** twelve of the thirteen rulings were built, each with its test failing first (or the logic switched off for the proof), and the thirteenth is documentation. They are **the steward's, under the owner's delegation to develop while away, and the owner may reverse them**; `docs/DECISIONS.md` **D266** to **D270** record each with the side it rejected. **Process runner (D266):** a `.cmd`/`.bat` launcher is refused an argument `cmd.exe` would re-parse; a grandchild holding the pipes is given 2 s of silence after the child exits, then the tree is killed (reproduced, and `KillTree` reaches the grandchild of an exited parent); a throwing stdin producer closes stdin, kills the tree and is rethrown. **Codex door (D267):** `env_vars` by name with the values in the child's environment (`codex mcp get` read it back on codex-cli 0.167.0, no turn spent), a refusal for a name the door owns or two servers valued differently, the bearer variable `LYNTAI_MCP_TOKEN_<NAME>`, a stderr limit as `Limit`. **Agent doors (D268):** `LyntaiOptions.AgentTimeout`, 15 minutes. **Local inference (D269, D270):** Onnx refuses an explicit unsupported pooling or module, RoBERTa-family exports give up `pad_token_id + 1` positions, a pass is at most 128 rows, segmented vectors and `ContextSize` documented, Model2Vec counts only rows read. **Left open, the owner's:** the real-Codex timing of a quiet step (`TASKS.md` Part 485), the `ContextSize` refusal and `[UNK]` averaging (`TASKS.md` Part 490). Public surface: `LyntaiOptions.AgentTimeout` and `ResolveAgentTimeout` added; `docs/FIXES.md` 2026-11-09; `CHANGELOG.md` under `### Breaking` for the three refusals. Lanes `inference`, `platform`.

- the three code commits and their tests
- D266 to D270, the changelog and fix-log entries

## Part 512 — the steward's rulings on `TASKS.md` Part 500's ten rows, built (2026-11-09)

✅ done 2026-11-09 — **Outcome:** all ten rows' premises held against the code, and each ruling was built; they are **the steward's, under the owner's delegation to develop while away, and the owner may reverse them**. `docs/DECISIONS.md` **D271** to **D280** record each with the side it rejected, and D271 names the closest call: another host may bill for a render the first would have accepted. **Media router:** a submit throw that never reached the backend advances and is rethrown only when none accepted; the stream door has its span and strikes a failure after data; `BudgetedMediaRouter` settles a stream on the terminal chunk; a `MediaInput` URI is stored as `AbsoluteUri`. **Pool and admission:** the idle-stamp promise documented with a pointer to admission, a monotonic default clock, a zero or negative `IdleTimeout` documented as no reuse, a factory- or type-registered options object composed onto. **Helpers:** the cancellation precondition of `FromThrownSubmit` documented, and `InactivityPause` isolates each subscriber's fault. Nine tests failed first; the zero-timeout, `TaskCanceledException` and relative-URI tests pin behaviour that already held (`docs/FIXES.md` 2026-11-09, the media router entry).
<br>**What stays the owner's:** a lease on `IProviderPool` and a `TimeProvider` constructor, each a new public member.

- the three code commits and their tests
- D271 to D280, the changelog and fix-log entries

## Part 513 — the steward's rulings on `TASKS.md` Part 499's twelve decision rows: scoring, prompts, enrichers, traces, tokenizers, the portable format, the blend, verification and seeding (2026-11-09)

✅ done 2026-11-09 — **Outcome:** twelve rows waited on a ruling and the steward ruled each under the owner's delegation while the owner is away (the owner may reverse them); `docs/DECISIONS.md` **D281** to **D292** record each with the side it rejected. **Built, test failing first:** a score outside 0 to 1 skipped (D281); `JudgeAgreement` refusing a non-finite score (D283); every enricher running before the fault is rethrown (D285); a corrupt `tokenizer_config.json` keeping the defaults and a corrupt `tokenizer.json` as `InvalidDataException` (D287); a graph export refusing a non-finite number before it writes, an import taking an empty scope or headline (D288); `EndorseCount` of 0 or less as no opinion with a warning (D291); a semantic seed filtering before it takes (D292). **Kept and pinned or reworded:** a throwing `Applies` stays surfaced (D282); an override layer's failure renders the default (D284); the per-step ordinal fallback (D286); `MemoryContentKey` over UTF-8 (D289); a blend's `Limit` over the authoritative tier (D290). **A premise that did not hold:** the lone-surrogate half of the export row (the JSON writer already writes U+FFFD, so only a test was added). Lane `memory`, with `records` and `platform`.
<br>**What stays:** a nullable `ExactAgreementRate`, new interface members for a delete or a metadata change, and a stricter `EndorseCount` range are the owner's. A caller's own cancel still ends the enricher pass at once, since it is not a fault.

- the code commits and their tests, one per ruling
- D281 to D292, the changelog and fix-log entries

## Part 514 — the steward's rulings on `TASKS.md` Part 496's eight rows: the migration lock, recall staging, the written row, the subject index, `:memory:`, the prompt-save window, NULL keys and the backup doc (2026-11-09)

✅ done 2026-11-09 — **Outcome:** eight rows waited on a ruling and the steward ruled each under the owner's delegation while the owner is away (the owner may reverse them); `docs/DECISIONS.md` **D293** to **D300** record each with the side it rejected. **Built:** a per-database lock around both migration runners and `PostgresVectorStore`'s `CREATE EXTENSION` (D293); the in-memory and file stores recalling in two passes as the SQL stores do (D294); a write never evicting the row it stored, through new `MemoryEviction` overloads and `RETURNING id` (D295); a SQLite index on `lyntai_memory_subject(node_id)` (D296); `:memory:` refused by the factory, `UseSqliteStorage` and the runner (D297); a null response-cache key or graph engine refused before SQL (D299). **Documented and pinned:** the prompt-save window with a cut test (D298), and `DbPath` as no backup (D300). **Premises that held:** every row's. **A premise narrowed:** of the six NULL-key columns, four were already guarded or store-generated, so the guard is on two. **Seen failing before the fix:** the four-runner SQLite migration test (D293), the two-pass contract fact on the in-memory and file stores (D294), the written-row tests on the in-memory, file and SQLite stores (D295), the `:memory:` tests (D297) and the two NULL-key facts (D299); the `node_id` plan was read as `SCAN lyntai_memory_subject` with SQLite directly, and its test passes with the index (D296). **Pin what already held:** the prompt-save cut test (D298, no behaviour moved). **Not run:** every Postgres leg (Docker was down, so the Postgres plan for D296 was not read, and the two-runner, vector-store, written-row and NULL-key tests there skipped).
<br>**What stays the owner's:** the Postgres `(key, value)` index against a `md5(value)` one (`TASKS.md` Part 496's remaining row, with what each side costs), a shared-cache named SQLite database, the six-table key rebuild, and a checkpoint member on the factory.

- the code commits and their tests, one per ruling
- D293 to D300, the changelog entry
## Part 515 — the steward's rulings on `TASKS.md` Parts 497 and 498's eleven rows: the guard scripts, search terms, stored stability, burst state, metadata cells, an abandoned stream and two options maps (2026-11-09)

✅ done 2026-11-09 — **Outcome:** eleven rows waited on a ruling and the steward ruled each under the owner's delegation while the owner is away (the owner may reverse them); `docs/DECISIONS.md` **D309** to **D311** record each with the side it rejected. **Built, test failing first:** a tracked file deleted from disk leaving the gates' file list (D301); the prose gates reading `/* */` and JSDoc lines (D302); a trx result outside passed, failed and skipped failing the run (D303); `check-options` scanning structs (D304); `check-backlog` reading `> **HANDOVER` and an indented `- [ ]` (D305); a spaced word losing the punctuation at its ends, one contract fact per store family on every backend (D306); the engine flooring stored stability (D307); `BurstDampenedAgePolicy` evicting an engine a window old (D308); an abandoned stream of a cancelled caller recording on its own bounded token (D310). **Kept and pinned or documented:** a malformed metadata cell failing the read, a test per SQL backend (D309); `PerConsumer` set before the first call (D311), documentation only, no test. Lanes `platform`, `memory`, `inference` and `storage`.
<br>**Recall (D306):** `memory-language` over the same 5 arms, 7 shapes and 30 seeds, with every other change in and only `SearchTerms` swapped, printed identical miss and pollution figures before and after (only the wall clock moved). The corpus carries no edge punctuation, so this shows no recall lost and not a gain; the gain is the contract facts. **Not run:** the Postgres legs (Docker was down; `LYNTAI_ALLOW_POSTGRES_SKIP=1`).
<br>**What stays:** a bound on a burst's length and a copy-on-write `PerConsumer` are the owner's; spaceless-script runs keep their edge punctuation.

- the code commits and their tests, one per ruling
- D301 to D311, the changelog entry
## Part 516 — the steward's rulings on `TASKS.md` Parts 475, 483 and 487: the kept run, the durable jobs, the MCP bridge and the scorers (2026-11-09)

✅ done 2026-11-09 — **Outcome:** ten rows waited on a ruling (Part 475's one row held four) and the steward ruled each under the owner's delegation while the owner is away (the owner may reverse them); `docs/DECISIONS.md` **D312** to **D323** record each with the side it rejected. **Built, test failing first:** a word after `StopAsync` refused `Busy` with no prompt frame (D312); a forced dispose ending `run-disposed` with the kill in `Diagnostic` (D313); a reading never lifting a `RetryNotBefore` hold (D314); an interval counting from its due slot (D316); a cancel answered by another exception ending `Cancelled` (D317); a cron that never occurs refused at registration, the shipped store and the stored-schedule skip (D318); `RemoveAsync` keeping a shadowing schedule's next run (D319); each non-text MCP block described with media type and size (D320); the accept loop surviving an `HttpListenerException` through a static seam (D321); a judge off 0 to 1 or not finite unscored (D322); `TryParseObject` and `TryReadObject` trying up to eight braces (D323). **Documented:** a missing handler keeps `Failed`, with the mixed-fleet replay in `JobRunner` and the guide (D315). **Also fixed, no decision:** the woken-turn quiet timer reads `WokenQuietLeft` inside `_timerGate`, so a stale reading cannot be set after a newer one; a race, with no test, since no seam holds the two calls apart. Lanes `inference`, `platform` and `tools`.
<br>**A premise narrowed:** `1e999` did not throw (`GetDouble` returned infinity and the old test pinned it clamped to 1.0), so D322 changed a clamp, not an exception. The `JobSchedulerTests` facts that hand a Feb 30 cron to the scheduler directly still hold, as the backstop for a schedule that skipped registration; the new facts cover registration, the store and a stored schedule. **Not run:** Docker was down, so every Postgres leg skipped (`LYNTAI_ALLOW_POSTGRES_SKIP=1`).
<br>**What stays the owner's:** `TASKS.md` Part 483's partition FIFO (a shared claim predicate and a migration), and bytes or a resolvable link for an MCP image or blob (a multimodal observation shape, `TASKS.md` Part 487).

- the code commits and their tests, one per part
- D312 to D323, the changelog entry

## Part 517 — the steward's rulings on `TASKS.md` Parts 488, 489, 491 and 495, and Part 481's Codex row: SQLite LIKE, the Postgres append, vectors, the HTTP wires, generation jobs and the agent hand-over (2026-11-09)

✅ done 2026-11-09 — **Outcome:** sixteen rulings, **the steward's under the owner's delegation while the owner is away (the owner may reverse them)**; `docs/DECISIONS.md` **D324** to **D339** record each with the side it rejected. **Built, test failing first on the SQLite, in-memory and process-free legs:** SQLite's `LIKE` fallback folding Unicode through `lyntai_fold` (D324); an empty vector refused and a NUL in a query split (D326); an OpenAI `refusal` Refused on both wires (D327); an error after content with no terminator ending Error (D328); a non-finite temperature Unsupported and a scheme-only `BaseUrl` refused at registration (D329); a buffered answer to a stream read (D331); a base ending in any version segment gaining no `/v1` (D332); a `Timeout` or `RateLimited` fetch retrying the job (D333); `generate_backends` listing media providers only (D334); ComfyUI `temp` previews yielding to a saved output (D335); assistant messages separated by a blank line in a streamed Claude answer and in Codex's `FinalText` (D336); a flag-shaped argument prompt Unsupported, tool calls and results rendered with ids and an attachment warning (D337); a hand-over resuming only over its own newest turn (D338); the recorder keeping only the host's request (D339). **Built, Postgres leg not run (Docker was down):** the per-thread advisory lock on a conversation append (D325), whose eight-appender fact passed on SQLite and in memory. **Documented only:** a reasoning model's `max_tokens` and `temperature` (D330).
<br>**What stays the owner's:** a `MaxTokensField` option and a use-verbatim base URL flag (new public members), a NUL in stored text, `TASKS.md` Part 491's ComfyUI-restart row (a new option), and the Codex one-shot provider's agreement with its agent door on message separators.

- the code commits and their tests, one per Part
- D324 to D339, the changelog entry

## Part 518 — Daoris's third request to the agent layer: a held conversation, Codex's sandbox and effort, an account's sign-in and the child-session claim (2026-11-12)

✅ done 2026-11-12 — **Outcome:** four of Daoris's needs built, test failing first, and the rest answered in `docs/agent-provider-daoris-study.md` §12. **Built:** A-LQ20, `AgentFailure.Conflict` set from `codex-acp`'s `data.reason` `thread_active_writer` with the kind staying `Fatal` (**D340**); A-LQ22, the Codex exec door's `PermissionMode` as a sandbox word and `Effort` as `-c model_reasoning_effort`, **the approval half declined** (**D341**); A-LQ23, `IAgentAuthSource` on the CLI providers, status and sign-in under an account's home with a login's lines handed over while it waits, **ports declined as the host's** (**D342**); A-LQ24, the `child-sessions` ability `Unsupported` on every door with the reading to rely on stated, and a test that the door never declares the extension (**D343**). The abilities `sign-in` and `child-sessions` are new on every door.
<br>**What stays open (`TASKS.md` Part 518):** AG49 steering on a kept run, AG50 a kept run on `codex-acp` and dsh (blocked on Daoris's records), AG51 a Claude CLI kept run, AG52 child sessions as a host's option, and a device-code flag. Part 481's rejected-limit row still waits for the recorded frames. **The release (A-LQ1)** is prepared and the owner's to cut: no version is named and nothing is stamped (**D19**).

- the code commits and their tests, one per need
- D340 to D343, the changelog entry

## Part 519 — a provider-neutral session context in `Lyntai.Agents`: typed entries, a rendering port with Resume and Prompt, a bounded head (2026-11-14)

✅ done 2026-11-14 — **Outcome:** a host's request, built with the tests written beside the code and two mutations (the cut order, the read-back's supersede) shown to turn them red. `SessionContext` (typed entries, supersede by id, nothing deleted), `ContextHeadComposer` (the bounded head generalising `AgentBriefComposer`, with files for the rest), `IContextRendering` and `StandardContextRendering` (Resume under `AgentHandover.Decide`, Prompt, Seed refused, `ReadBack`), and `HandoverFraming.HostRequest` seeing through both composed prompts, and, after the person's correction that Seed is the main path, the Seed form: `IConversationSeedWriter`, the neutral `SeedConversation`, and `SeedWriterConformance.Check`, held by a stand-in JSON-lines format with five writers that each break the contract one way. **D344.**
<br>**What stays open:** each vendor's writer (Claude Code, Codex, a DeepSeek harness), whose `Supported` claim needs a test that resumes a written conversation on the real agent, which the library cannot run; and any `AddLyntai` registration: a rendering is built per provider by the host.

- `tests/Lyntai.Tests/Agents/SessionContextTests.cs`, `ContextHeadComposerTests.cs`, `ContextRenderingTests.cs`, `ConversationSeedTests.cs`
- D344, the changelog entry

## Part 520 — a device-code sign-in, A-LQ23's remainder (`TASKS.md` Part 518's last row) (2026-11-15)

✅ done 2026-11-15 — **Outcome:** `ProviderLoginRequest.DeviceCode`, an init property, sends `codex login --device-auth` on the Codex
provider and its agent door and is refused before a spawn on the Claude ones, test failing first. The flags were read, no turn spent:
`claude auth login --help` (2.1.325) lists `--claudeai`, `--console`, `--email` and `--sso`; codex 0.169.0's binary carries
`codex login --device-auth` in its own usage text, read from its strings because running the downloaded binary was not allowed here.
**The row's "only if both name one" was overruled** (**D345**): `Sso` and `Email` are already one program's fields.

- `tests/Lyntai.Tests/Providers/CodexCliProviderTests.cs`, `ClaudeCliAuthTests.cs`, `tests/Lyntai.Tests/Agents/AgentAuthSourceTests.cs`
- D345, the changelog entry

## Part 521 — the Claude CLI's refused key is in band: `TASKS.md` Part 495's empty-stderr row closed as unreachable, and the blocked rows re-checked (2026-11-15)

✅ done 2026-11-15 — **Outcome: a refutation, nothing to build.** Recorded on 2.1.325 with an invalid key and an empty config home
(nothing spent): the refusal is an assistant line flagged `error: authentication_failed` and an `is_error` result with
`api_error_status` 401 under subtype `success`, on stdout, with stderr EMPTY and exit 1. The provider always runs stream-json, and both
the one-shot provider (buffered and streamed) and the agent door already read it `AuthFailed` from the fields, so the row's "a line on
stdout outside stream-json" does not occur; the capture is now a test. A second probe (one haiku turn, `--max-turns 1`, $0.006) showed
`error_max_turns` paired with `is_error: true`, which makes Part 495's subtype row defence rather than repair.
<br>**Re-checked, still blocked:** the Hugging Face route and the aggregators (no token or key here, the owner keeps both), MC8 (a
person's labels and bar), AG50 and Part 481's limit row (Daoris: nothing recorded, every captured frame `allowed`), and Part 485,
moved from decision-only to blocked because what it waits on is an account with room, which Codex's is not.

- `tests/Lyntai.Tests/Providers/ClaudeRecordedAuthFailureTests.cs`

## Part 522 — AG52, a child agent as a session of its own on the host's option (A-LQ24's second half) (2026-11-15)

✅ done 2026-11-15 — **Outcome:** `AddAcpAgentSession(childSessions: AcpChildSessions.ClaudeAgentAcp)` declares AIR's
`nativeSubagentSessions`; `subagent_spawned`, a child's updates under its own session id and `subagent_state_update` read as
`ChildSessionStarted`, `ChildSessionUpdate` and `ChildSessionEnded`, on a turn and on a kept run, and the door states
`child-sessions` supported for claude-agent-acp 0.79.0 (**D346**). The fixtures are the frames of a host's console2 probe, read
from its recording (ids and field names as recorded, paths cut), and the routing tests were seen red with the routing disabled.
The default is unchanged (**D343**). The guide's sign-in paragraph, stale since Part 520, now names the device-code flag.

- `tests/Lyntai.Tests/Providers/AcpAgentRunTests.cs` (§AG52)
- D346, the changelog entry

## Part 523 — AG49, a steer on a kept run (A-LQ18) (2026-11-15)

✅ done 2026-11-15 — **Outcome:** `IAgentRunSteering` on the protocol door's run sends `_session/steering` with
`idleBehavior: promptRequired` where the open states `_meta.steering.supported`, and answers `Injected`, `PromptRequired`,
`StartedNewTurn`, `Refused` or `Failed` (**D347**). The ruling the row asked for first: a turn the agent begins with the words is a
woken turn. The fixtures follow a host's steer note (claude-agent-acp 0.84.0's open and `injected` answer recorded, the idle answers
read from its source), and the tests went red with the open's offer ignored. The door's `steering` claim follows the kept-run
registration. Codex's steer is recorded (STEER3) but its run is not (AG50), so it is offered nowhere.

- `tests/Lyntai.Tests/Providers/AcpAgentRunTests.cs` (§AG49)
- D347, the changelog entry

## Part 524 — `TASKS.md` Part 481's disposal and system-prompt rows, ruled with Fable and built (2026-11-15)

✅ done 2026-11-15 — **Outcome:** two decision-only rows ruled by the session with a Fable 5.2 design agent, as the owner asked, and
built test first by a builder agent in its own worktree. `AgentRetryRegistration` builds a factory- or type-registered inner through a
private container-tracked holder, so it is disposed with its provider or scope and an instance stays the host's (**D348**).
`AgentSessionOptions.ContinuesTurn` marks a `Taken` resume, and the Codex exec and protocol doors leave a system prompt the resumed
conversation holds out of it, beside a token only (**D349**). No released member changed: the retry layer is unreleased.

- `tests/Lyntai.Tests/Agents/RetryingAgentSessionTests.cs`; the Codex, protocol and Claude door tests (`A_continuation_…`)
- D348, D349, the changelog entry amended

## Part 525 — usage on failure, the HTTP options, the HTTP door's one request and the error subtype: `TASKS.md` Parts 481, 486, 489 and 495 (2026-11-15)

✅ done 2026-11-15 — **Outcome:** six decision-only rows ruled with a Fable design agent and built test first in a builder's worktree.
A reply's `Usage` is what was billed whatever the verdict: a failed CLI reply and an `Error` chunk carry it, the router sums the
attempts it fell over from, a cache hit carries none and the budget records a failed stream (**D350**, Part 486 and Part 495's first
row). `HttpModelOptions.MaxTokensField` and `AppendVersionSegment`, defaulting to today's bytes (**D351**, Part 489). The HTTP agent
door sends each request once (**D352**, Part 481's first row). A stream-json `result` whose `subtype` begins with `error` fails
(**D353**, Part 495's second row), with the recorded 2.1.325 max-turns line as a fixture beside the synthetic ones.
<br>**Left open:** the HTTP chat engine's own failure paths, which still drop the usage they read (`TASKS.md` Part 486).

- the inference, HTTP, CLI-engine and stream-json tests named in the commit
- D350 to D353, the changelog entries

## Part 526 — `TASKS.md` Part 487: MCP images, a secret bound to its name, and the master key created once (2026-11-15)

✅ done 2026-11-15 — **Outcome:** the Part's three decision-only rows ruled with a Fable design agent and built test first in a
builder's worktree, the Postgres leg run. An MCP image block reaches the model on the host's opt-in through `IAttachmentTool`,
beside its **D320** line (**D354**). A secret is bound to its name for new writes, old blobs read, with `RebindAsync` and
`RefuseUnboundSecrets` to finish the move (**D355**). `IConditionalKeyValueStore.SetIfAbsentAsync` on every shipped store makes
two processes agree on one master key (**D356**). The Part is empty and leaves the backlog.

- `tests/Lyntai.Tests/Tools/McpToolsTests.cs`, `ToolLoopTests`, `SecretVaultTests`, `SecretKeyEnvelopeTests`, `KeyValueStoreContract`
- D354 to D356, the changelog entries

## Part 527 — `TASKS.md` Parts 483, 488 and 496: a partition's FIFO, the trace ordinal, a NUL in stored text and a large curated value (2026-11-15)

✅ done 2026-11-15 — **Outcome:** four decision-only rows ruled with a Fable design agent and built test first in a builder's worktree,
the Postgres leg run. A retrying or polling job keeps its partition's place through `queued_at` (**D357**,
`M202611151000_JobQueuedAt`). A trace `Sequence` outside `int` is refused on every backend (**D358**). A NUL is U+FFFD on every
backend, `Utf8Text` now shared by the SQL stores, which also fixed five Postgres lone-surrogate facts red since 2026-11-09 (**D359**).
Postgres indexes a curated metadata value by its first 256 characters (**D360**, `M202611151010_CuratedMetaPrefixIndex`). The merge
added the scrub to the parallel builder's `SetIfAbsentAsync`, red first. The three Parts are empty and leave the backlog.

- `JobStoreContract`, `TraceStoreContract`, the five store contracts' `A_NUL_is_stored_as_U_FFFD`, `CuratedMemoryStoreContract`
- D357 to D360, the changelog entries; `.agents/knowledge/storage.md` §Migrations counts

## Part 528 — `TASKS.md` Part 479's seven memory-currency rows, ruled and built (2026-11-15)

✅ done 2026-11-15 — **Outcome:** the seven decision-only rows ruled with a Fable design agent and built test first in a builder's
worktree, the Postgres legs run. A write tool's remember keeps a held entry's grade and states no valid time unless the host allows it
(**D361**); an ended entry stays ended (**D362**); the approver sees the successor, the instant and the write, and a model states no
future `at` (**D363**); the file store journals a keyed receipt first and drops, at load, one whose effect never landed (**D364**); a
view's check gates the named reference only (**D365**); a receipt expires by the engine's clock (**D366**). All of it amends unreleased
entries, so nothing is `### Breaking`. Two findings of the build are new rows in `TASKS.md` Part 479.

- `MemoryWriteToolsTests`, `MemoryChangeGateTests`, `FileSystemGraphRestartTests`, `MemoryViewTests`, the graph store contract
- D361 to D366, the changelog entries amended

## Part 529 — `TASKS.md` Part 490's two rows and Part 495's folder mode: checked first, then built (2026-11-15)

✅ done 2026-11-15 — **Outcome:** each row's premise checked before its build, by a builder in its own worktree. The reference
`model2vec` drops the unknown token before pooling (read at `v0.10.0` and `main`), so `Model2VecProvider` does too, with an opt-out
(**D367**). A LlamaSharp probe on SmolLM2-135M showed the weights load at any size and the process dies inside `InferAsync`, so a
`ContextSize` past the trained context is refused between the two (**D368**, reversing **D270**'s half; D270's re-open line, misplaced
under D280, moved home). The usage read's fresh folder is owner-only off Windows, its test seen red then green on Linux in Docker
(`docs/FIXES.md` 2026-11-15). Two findings are new rows: the reference's 512-token truncation (Part 490) and two lifetime facts that
fail on Linux (Part 495).

- `Model2VecProviderTests`, `LlamaSharpProviderLiveTests`, `AgentUsageSourceTests`
- D367, D368, the changelog entries, the fix entry

## Part 530 — `TASKS.md` Part 491: a ComfyUI run lost to a restart, a render cancelled by the host, a render billed once (2026-11-15)

✅ done 2026-11-15 — **Outcome:** the Part's three decision-only rows ruled with a Fable design agent and built test first in a
builder's worktree, against a real ComfyUI 0.36.0 once (its `/queue` shape, the per-id delete and `prompt_id` interrupt read there)
and the Postgres leg. A run in neither queue nor history is `Failed`, and `MaxPollDuration` bounds a stage on the host's choice
(**D369**). `GenerationJobCancellation.CancelAsync` asks the backend after the job, and ComfyUI's cancel reaches only its own id
(**D370**). `IIdempotentUsageTracker` bills a queued render once per operation (**D371**, `M202611151020_UsageRecordKey`); the merge
reconciled its migration count with Part 527's (23 on each backend). The Part is empty and leaves the backlog.

- `ComfyUiProviderTests`, `ComfyUiLiveTests`, `GenerationJobCancellationTests`, `GenerationRenderJobEngineTests`, `IdempotentUsageContract`
- D369 to D371, the changelog entries

## Part 531 — `TASKS.md` Part 486: the HTTP chat engine's own failures carry the usage they read (2026-11-15)

✅ done 2026-11-15 — **Outcome:** **D350** now holds on the HTTP provider too. Every failed reply and `Error` terminal `HttpChatEngine`
produces carries the usage its wire read (the streamed content-filter and refusal, the **D328** in-band break, tool-call, zero-content
and transport-break terminals, and the buffered in-band, empty-body and after-resend failures), and the buffered resend's reply adds
both attempts through a private helper that copies Core's internal `TextUsage.Sum` rule rather than widen the frozen surface for one
caller. Ten cases, each red on its usage assertion first. The Part is empty and leaves the backlog.

- `tests/Lyntai.Tests/Providers/HttpModelProviderTests.cs`, `HttpAgentSessionTests.cs`
- the changelog entry amended (**D350**)

## Part 532 — the three rows the 2026-11-15 builds found: a held entry's metadata, an unreadable instant, the reference's cut (2026-11-15)

✅ done 2026-11-15 — **Outcome:** `TASKS.md` Part 479's two rows and Part 490's row, ruled with a Fable design agent and built test
first in a builder's worktree, the Postgres leg run. `<prefix>_remember` stamps a new entry only (`MemoryWrite.KeepStoredMetadata`,
**D372**); the write tools refuse an unreadable `validFrom`, `validTo` or `at`, naming the field (**D373**); `Model2VecProvider` cuts a
text as the reference does, characters then tokens then the unknown id, with `EmbedWholeText` to opt out (**D374**, Breaking), read
from `model2vec/model.py` at `v0.10.0` and pinned by a potion-base-8M live test. The builder corrected the design's premise that the
unknown token is dropped before the cut. Parts 479 and 490 are empty and leave the backlog.

- `MemoryWriteToolsTests`, `MemoryReceiptTests`, the graph store contract, `Model2VecProviderTests`, `Model2VecProviderLiveTests`
- D372 to D374, the changelog entries

## Part 533 — AG51, a kept run on the Claude CLI with stdin held (A-LQ21) (2026-11-15)

✅ done 2026-11-15 — **Outcome:** designed first, as the row asked, by a Fable design agent from Daoris's stream-json note and its
STEER3 measurements, then built test first in a builder's worktree (**D375**). `ClaudeCliAgentRun` keeps one
`claude -p --input-format stream-json` process across turns through `ClaudeCliAgentProvider`, deriving from the now-unsealed internal
`CliAgentProvider`; `StreamJsonAgentReader` gained a kept mode and reads an interrupted result as `cancelled`
(`AgentRunSubtypes.Cancelled`, the one new public member); the door-neutral run pieces moved to `KeptRuns`. `kept-run` and
`keeping-stop` are supported (claude 2.1.281) and `queued-words` unknown, because STEER3 shows a word folding into a tool step but
becoming the next turn after a streaming step; the record that would re-open it is AG53. The merge also fixed a race in
`A_stop_with_a_word_on_its_way_sends_nothing` two builders saw (`docs/FIXES.md` 2026-11-15).

- `tests/Lyntai.Tests/Providers/ClaudeCliAgentRunTests.cs`, seven `StreamJsonAgentReaderTests`
- D375, the changelog entry

## Part 534 — `TASKS.md` Part 495: the usage-process lifetime facts that failed on Linux (2026-11-15)

✅ done 2026-11-15 — **Outcome:** a real defect, found in Docker with logging: a killed live-stdin run closed the child's stdin before
the tree kill, so a server that ends on EOF exited first and its children, reparented to init, escaped the Unix tree kill; Windows hid
it only through node. `ProcessRunner` now holds stdin open while a kill is in progress (bounded at 2 s), red first on Windows and on
Linux (`docs/FIXES.md` 2026-11-15, the trap in `.agents/knowledge/pitfalls.md`). Two test corrections ride with it. Two other Linux
failures (a self-exited parent's detached grandchild) are the new `TASKS.md` Part 495 row.

- `tests/Lyntai.Tests/Processes/ProcessRunnerTests.cs`, `tests/Lyntai.Tests/Agents/AgentUsageProcessTests.cs`
- the fix entry and the trap

## Part 535 — `TASKS.md` Part 495: the two process-runner grandchild facts that failed on Linux (2026-11-15)

- [x] **Two process-runner grandchild facts fail on Linux.** `ProcessRunnerTests.A_buffered_run_returns_when_a_grandchild_keeps_the_pipes_open_after_the_child_exited`
  and its streamed twin fail in `mcr.microsoft.com/dotnet/sdk:10.0` before and after the stdin-order fix (`docs/FIXES.md` 2026-11-15): a detached grandchild whose parent
  exited by itself is reparented to init, beyond the tree kill (`.agents/knowledge/pitfalls.md`, the Unix tree-kill trap). Green on Windows. First step: decide whether the
  runner should end such a grandchild (a process group or session kill on Unix) or the test asserts what Windows alone can promise; `AssertGrandchildGone` has the same
  zombie-blind probe the usage tests had.

✅ done 2026-11-15 — **Outcome:** ruled with a Fable design agent (**D376**): the tests assert what Windows alone can promise, and the
runner adds no Unix reach. A container log showed the child sharing the host's group and session and the `detached` grandchild leading
its own, so no group or session kill would reach it. A Windows probe that skipped the kill left the grandchild running, so the remaining
assertion tests the runner. No product code changed: `IProcessRunner` and `ProcessRunner` now say what the tree is, and the zombie-aware
probe moved into the shared `ChildProcesses` helper. Both facts pass on Linux and Windows. Part 495 is empty and leaves the backlog.

- `tests/Lyntai.Tests/Processes/ProcessRunnerTests.cs`, `tests/Lyntai.Tests/Fakes/ChildProcesses.cs`, `AgentUsageProcessTests`
- D376, the trap's added line
## Part 536 — Daoris's request `DOCDIET1`: a graph recall that finds by identifier, scores a hit, returns the passage and bounds an entry (2026-11-12)

Daoris measured plain files against Lyntai's memory as the home of a repository's history on 36 questions (by identifier 11 of 14 against 4 of 14, by words 17 of 22 against 4, about 2 KB an answer against 9.6 KB) and asked for four things. Built, each off until asked for: an identifier channel that pins (D377), `MemoryItem.Score` (D378), `MemoryDetail.Matching` with `MemoryItem.Span` (D379), and `GraphMemoryOptions.MaxContentChars` with `MemoryChunks.Split` (D380).
<br>**Not measured:** the 36 questions are Daoris's and were not run here; the tests pin the behaviour on small corpora, so whether the top hit by identifier and by words reaches what files gave is Daoris's to measure on a release. Ranking by words was not changed beyond the score and the passage.
<br>**Not done:** an engine that splits at write (D380), a semantic hit's score (D378), and the Postgres legs, which are shared code with the SQLite ones and were not run where Docker was down.
<br>**Merged 2026-11-15:** built on its own branch and merged after `docs/task-archive.md` Parts 519 to 535 had landed, so its decisions and Part were renumbered from D344 to D347 and Part 519; the Postgres legs ran in the merge's `verify`.

- the code commit and `tests/Lyntai.Tests/Memory/MemoryExactRecallTests.cs`
- D377 to D380, `docs/memory.md` §Find an entry by its identifier, the changelog entry

## Part 539 — an adopter's CJK recall exam: channels per engine, a source's own value, a whole CJK cue (2026-11-29)

✅ done 2026-11-29 — **Outcome:** an adopter's five requests, all built and now verified. R5 releases the SQLite file when the
store is disposed (`docs/FIXES.md`, 2026-11-28); R1 and R2 let an engine choose its seed channels (**D381**); R3 carries the value a
channel ranked by on its rank (**D382**); R4 reaches a long CJK cue to its end (**D383**). The full `verify` that closes them ran at
`e4f81f8d` with Part 540 on top. The adopter's numbers are theirs and were not re-run here.

- Run the full `verify` over R1 to R5, re-attest the baseline in `CLAUDE.md`, then archive this Part.

## Part 540 — one store read through lenses: the build (2026-11-29)

✅ done 2026-11-29 — **Outcome:** built on branch `memory-lenses` and verified there (full `verify` green at `e4f81f8d`, the baseline
`CLAUDE.md` now attests). One write feeds two lenses, `lookup` and `wander`; every layer is a replaceable seam — typed edge kinds,
traversal, reach on walked items, one expansion record, plural linking policies with sequence, thread and declared links,
re-linking — plus four default-off options and the tools and composer on lenses. A fresh whole-branch review found five Important
issues and the null-metadata write it raised was a sixth; all six were fixed with tests. The choices are **D384**–**D396**; the measuring
stays open as `TASKS.md` Part 538.

- Built on branch `memory-lenses`; verify, then archive with Part 537.

## Part 542 — the lens work's review minors, and a reached entry's links of its own kind (2026-11-29)

✅ done 2026-11-29 — **Outcome:** a declared link now holds or fails the write, as a relation does; a refresh that keeps its stored
metadata is threaded by what is stored, and a null thread value joins no thread; tests pin racing writes on SQLite, the empty lens
name through every door and `wander` over an older release's untyped edge; the docs on the linking seam and re-linking say what the
code does. The lookup tool still finds its similarity through the channel named `semantic`, since a rank carries no channel kind.
D2 is **D397**: every store fills `GraphNeighbour.KindDegree` and a traversal policy reads it as `MemoryTraversalEdge.ToKindDegree`,
no default moved. D4 stays open as `TASKS.md` Part 541.

- The review's deferred minors.
- D2: the reached entry's links of the kind it was reached by, on the traversal edge.

## Part 543 — Dreaming over a host's own store (2026-12-17)

✅ done 2026-12-17 — **Outcome:** `samples/Lyntai.Dreaming` keeps a reviewed generation in a revision-checked
catalogue row (D398). The host calls are in `docs/memory.md`. Recall fell on held-out incident symptoms
(`docs/memory-measurements.md` §5, `dream-passages-fixes-n48`). The recipe remains opt-in.

- Read raw and curated records, propose cited rules, duplicate merges and topic pages, and support undo.
- Measure original evidence reached before and after approval.

## Part 544 — Dreaming on a strong model (2026-12-17)

✅ done 2026-12-17 — **Outcome:** The incident bench can select a CLI provider. The Codex run exposed
reply-order links and repetitive topics (`docs/FIXES.md`). The fresh run after both fixes still fell
short of D398. See `docs/memory-measurements.md` §5, `dream-astra-episodes-fixes-n48`.

- Compare a strong model with the 7B run on the same incidents and budgets. Fix demonstrated defects and repeat.

## Part 545 — Dreaming with refinements and associations (2026-12-17)

✅ done 2026-12-17 — **Outcome:** The recipe keeps searchable originals, supports evidence-backed revisions
and offers a resumable destructive fold. See D398, `docs/memory.md` and the four-arm agent comparison
in `docs/memory-measurements.md` §5.

- Refine experience, connect related entries, and measure what an agent can answer for its reading budget.

## Part 546 — Dreaming with separate retrieval budgets (2026-12-17)

✅ done 2026-12-17 — **Outcome:** `DreamAsync` groups without embeddings, checks claims and checks each
folded source's rationale. The new reading preserved original pages but missed the answer density target.
See D398 and `docs/memory-measurements.md` §5, `dream-separate-agent-locomo-n300`.

- Preserve original lookup and walk slots, label additions separately and repeat the answering-agent and incident comparisons.

## Part 547 — Dreaming with substitution (2026-12-17)

✅ done 2026-12-17 — **Outcome:** Both lenses substitute checked refinements and open their citations.
Answer reach improved, but the reader missed D398's density threshold. See `docs/memory-measurements.md`
§5, `dream-substitution-agent-locomo-n300` and `dream-substitution-reach-locomo-n300`.

- Substitute refinements for the originals they cover and measure answer reachability within the reader's budget.

## Part 548 — Dreaming with ranked refinements and intuitions (2026-12-17)

✅ done 2026-12-17 — **Outcome** The combined reading gained 67 correct answers and 45.4% in supported
claim density. See D398 and `docs/memory-measurements.md` §5, `dream-ranked-agent-locomo-n300`
and `dream-ranked-reach-locomo-n300`.

- Rank refinements on the starting page, retain dated intuitions, and measure answer quality and reach against the earlier readings.

## Part 549 — Dreaming with intuition review (2026-12-18)

✅ done 2026-12-18 — **Outcome** The journal records corrections, schedules dependent summaries
for another dream and counts outcomes over time. The reader passed the repeatability test.
The natural speaker error survived correct attribution in the refinement. See D398 and
`docs/memory-measurements.md` §5, `dream-review-agent-locomo-n300` and `dream-speaker-pullback-locomo`.

- Correct wrong intuitions, test a speaker mix-up and stabilize the comparison before using a larger memory.

## Part 550 — the memory record reads as current performance (2026-12-20)

✅ done 2026-12-20 — **Outcome:** never a `TASKS.md` item; asked for directly. The head of
`docs/memory-measurements.md` now compares every Dreaming generator and thinking level in one result-free table,
each row against the originals its run paired it with (the sequence replay and Grok rows have none) and linked to its
section. The nine sections whose every result was superseded or retracted moved verbatim to
`docs/archive/memory-measurements-retired.md`, which `check-measurements` now reads with the record (D400); inbound
citations, including fourteen a review found still pointing at the record, and
positional references were repointed to the archive, by result id where one exists. A fix pass after two reviews
corrected the table and the record's own errors the readers found: the Dreaming rows run at non-default limits now
read `ships=no`, and superseded or overtaken claims carry caveats rather than new numbers.

- One performance table for every dream generator, and an archive for what is superseded.

## Part 551 — the documents: true today, said once, easy to find (2026-12-20)

✅ done 2026-12-20 — **Outcome:** never a `TASKS.md` item; asked for directly. A pass over two readers' findings,
each checked against the tree first, and a fix pass after two reviews. Sentences the code no longer bore out are
corrected across the guides, the knowledge tier and the records; a rule restated in several places keeps one owner
and the copies point. The guide's agent-session part is `docs/agent-sessions.md`, the dreaming how-to is
`samples/Lyntai.Dreaming/README.md`, and the router has a table for the archive. A finished document now moves to
the tracked `docs/archive/` beside D400's, exempt from the prose gates by its banner and still link-checked
(**D401**); `docs/archive/memory-currency-proposal.md` is the first. What moved where is `docs/documents.md`.

- Correct what is no longer true, say each rule once, route every document, archive what is superseded.

## Part 553 — The memory engine's code-reading fix pass (2026-12-20)

✅ done 2026-12-20 — **Outcome:** Of eighteen findings two readers made by reading the engine, sixteen were reproduced by a
failing test and fixed (keyed-write links, the derivable prune, the authoritative reserve, the fused page and `Answered`, re-linking
without an embedder, a retried import's successors, self-links, the semantic and subject seeds, the walk's task, subject linking's
cap, the scoring verifier's blank query, an import's reason without an end, provenance bit 63, a blend's update candidates), and four
doc sentences were corrected. Two reviews of that pass found the keyed replay restamping links and the prune's window moved, not
narrowed; a second round fixed both, the keyed supersession's links, Postgres's microsecond end on an import retry and `Explain`'s
positions, and re-filed the changelog under D161. Two stopped for a ruling: routing a `Supersedes` remember through
`SupersedeWithAsync`, and whether an authoritative entry takes co-recall edges. Each fix's cause and test: `docs/FIXES.md`, 2026-12-20.

- Fix, tests first, what in `Lyntai.Memory*` can lose memory or give a wrong recall.
## Part 552 — memory stores: what could lose or corrupt memory, or give wrong recall (2026-12-20)

✅ done 2026-12-20 — **Outcome:** Of twelve findings two readers made on the storage backends, ten were reproduced
by a failing test or fixed as stated: the SQLite full-text seed's merge, the file store's write order (D402), metadata
held by reference, non-finite advances and signals (D403), Postgres's metadata trigger on a NUL character (folded
into its unreleased migration), the BYO SQLite factory's doc, and a dead member. The keyed end's receipt-first order stays under D364,
and the totals read outside a write's transaction could not be shown deterministically; non-finite edge weights, touch
values, initial stability and an import's values are left open (D403). A second pass after two reviews found no sound
order that makes a file store refresh whole without a journal format change, so D402 states what a crash leaves. Each fix
is in `docs/FIXES.md` dated 2026-12-20.

- Fix, tests first, the store findings: the SQLite seed, the file store's commit, metadata copies, non-finite values,
  the Postgres trigger, the totals race, the BYO factory, dead code.
## Part 556 — graph stores: the revision rule, a conditional delete, an atomic `Supersedes` remember (2026-12-20)

✅ done 2026-12-20 — **Outcome:** The steward's three contract changes, built tests first on all four stores. SQLite and Postgres
move a revision only on a real change (D409). A conditional delete removes an entry only while it reads as judged, and the
derivable prune uses it (D410): the pre-check found that a touch of the entry, a link from it that connects and a remember
elsewhere move no revision yet change what the prune judges, so the guard compares the whole reading rather than the revision
alone. A remember with `Supersedes` goes through `SupersedeWithAsync`, which now takes no reason and an unjudged predecessor (D411).
A fix pass on two readers' findings made the SQL keyed replay of a reasonless supersession answer `Ended`, locked Postgres's delete
`NOWAIT` (no deadlock with a writer), restored the refusal's named cause, folded the changelog into the unreleased Added entries
and banner-amended D372. Each fix: `docs/FIXES.md`, 2026-12-20.

- The revision moves only on a real change; delete conditionally on the entry as judged; route a `Supersedes` remember through the
  store's one-change call.

## Part 555 — the graph stores: a keyed end or confirmation commits after its effect, and one rule for every non-finite number (2026-12-20)

✅ done 2026-12-20 — **Outcome:** Two steward rulings on what `docs/task-archive.md` Part 552 left open, built tests first. The file
store's keyed end and confirmation now write the memory file, then one journal line holding the effect and the receipt, with a new
`confirmed` line, and a journal in D364's receipt-first shape still loads (D407). Every graph store reads a non-finite edge weight as 1
and a non-finite difficulty as the neutral 5, the values a write stating neither gets (D408). Stopped for a ruling: a non-finite
stability (`InitialStability`, a touch's, a review row's, an import's), which has no absent case to fall back on, and the healing of
a value the SQL stores already hold (D408). A fix pass on two readers' findings closed a stray journal line's receipt-without-effect
path, a compaction that dropped a `ValidTo`-only end, and a review row's difficulty; moved the journal to schema 2; and stubbed
D364 and banner-amended D402 and D403. Each fix's cause and test: `docs/FIXES.md`, 2026-12-20.

- Carry out the steward's two rulings on D402's and D403's open clauses, tests first.
## Part 554 — what a memory recall answers: a non-positive `Limit`, `Scope`, authoritative entries (2026-12-20)

✅ done 2026-12-20 — **Outcome:** never a `TASKS.md` item; three steward rulings carried out. A `Limit` of zero or less now
returns no items on every engine, a blend and its view, held by one engine-contract fact every engine inherits (**D404**; the
cause and tests in `docs/FIXES.md`, 2026-12-20; the changelog line under Breaking, since it names a call-site edit, D161). Two
rulings are documents only: a graph recall's `Scope` narrows its seeds while hops follow edges anywhere in the task, the other
engines filtering by it (**D405**), and an authoritative entry takes recalled-together edges like any other, under a judge only
when endorsed (**D406**); each said once in `docs/memory.md` and the first in the `MemoryQuery.Scope` doc, both pinned by
`MemoryRecallReachTests`. A review pass added the blend's view, the `MemoryViewQuery` docs and the judged arm.

- Make every engine agree on a non-positive `Limit`, and say what `Scope` and an authoritative entry's edges mean.
