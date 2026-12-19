# Design records — index

The per-version design records (specs and plans) are **not tracked**. They live in the gitignored
`local/superpowers/{specs,plans}/`, and this file is the tracked list of the ones worth finding again.

**It is NOT a complete inventory.** A row earns its place by a CONCLUSION worth reaching — the rightmost
column is the point of the file — so a missing row is not a missing record. Nothing gates the gap: the paths
are under `local/`, which `check-links` skips by design.

## Why they are not in the repository

A spec and a plan describe *one version's* work and stop being true the moment it ships. Keeping every one
of them tracked meant the documentation grew by two files per feature forever, and a reader scanning `docs/`
could not tell which files described the library and which described a finished day. The maintained records
are small and fixed in number — the contract, the decisions, the changelog, the backlog and its archive —
and every one of them is *current* by design.

**The trade-off, stated plainly:** a fresh clone does not carry these files, and `check-docs` no longer gates
them (it scans tracked files only). Treat them as a working record, not a contract.

**Only one record is recoverable from git history**: a record is in history only if it was once tracked
and later moved out of `docs/`, and just one ever was — the 2026-08-09 measurement below, whose content is at
the commit before its removal:

```
git show "$(git rev-list -n1 HEAD -- local/superpowers/records/2026-08-09-memory-policy-measurement.md)^:local/superpowers/records/2026-08-09-memory-policy-measurement.md"
```

Every record written under **Adding one** goes straight into `local/` and is therefore in no history at all:
it exists on the machine that wrote it and nowhere else. That is the intended design — it is also the reason
the **Conclusions live in** column is not paperwork. A conclusion left only in one of these is one disk away
from gone, and no `git show` will bring it back.

**When a design record still matters after
its version ships, its conclusion belongs in a maintained document**, not in the record: an interface or a
semantic goes in `docs/2026-07-17-lyntai-design.md` (the memory subsystem's in `docs/memory.md`), a decision and its reasoning in `docs/DECISIONS.md`, a
reusable trap in `.agents/knowledge/pitfalls.md`, and the per-task history in `docs/task-archive.md`.

## What exists

_A MEASUREMENT RECORD is listed here too: what was measured on one day is the same kind of thing as a spec
— true about that day, not about the library. Those sit in `local/superpowers/records/`._

| Date | Topic | Shipped in | Spec | Plan | Conclusions live in |
|---|---|---|---|---|---|
| 2026-11-28 | One graph store written once and read through named lenses (`lookup`, `wander`): replaceable linking policies, typed edges read per kind with their origin, reach on walked items, re-linking, and default-off hub corrections; the owner's design, a code map and a 23-task plan (`local/superpowers/specs/2026-11-28-one-write-two-reads-design.md`, `local/superpowers/plans/2026-11-28-one-write-two-reads.md`) | unreleased | ✓ | ✓ | **D384**–**D396**; `docs/task-archive.md` Part 540; `docs/memory.md` §One store, two lenses and §Re-link after changing configuration; its measuring, `TASKS.md` Part 538 |
| 2026-11-15 | Every open backlog item at once: rulings on the decision-only rows drafted by Fable design agents and reviewed by the session, the build order across builders' worktrees, and the AG51 design (a kept run on the Claude CLI) with three rulings beside it | unreleased | ✓ (AG51 and three rulings) | ✓ (the rulings and their order) | **D345**–**D376** (each ruling and the side it rejected) · `docs/task-archive.md` Parts 520–535 · `docs/FIXES.md` 2026-11-15 · `pitfalls.md` (the Unix tree kill reaches only children of a living parent) |
| 2026-10-24 | An external competitive review (Graphiti, Mem0, Letta, Mastra, Agent Framework, LiteLLM, the OpenAI Agents SDK) and its proposed roadmap — an evaluation, not a design; every proposal was audited against the tree before anything was filed | not a release; every task it filed is closed | ✓ | ✓ (every review id mapped to its task and disposition; one sub-agent session per task) | `docs/task-archive.md` Parts 349–374 (what survived the audit, built or refused) · `docs/task-archive.md` Part 387 (the second round, §22–32: memory intelligence and a user profile; its Track A gate, with RV28 in Part 390) |
| 2026-09-27 | Vector read-back, filtered search and re-embedding a graph in place — design (an optional read interface, an id-set filter with a default body, a re-embed serialized against removals, chosen over metadata, an embed cache and a shadow vector space) and its four-task plan | 3.5.0 | ✓ | ✓ | **D194** (the rules and the rejected shapes) · `docs/task-archive.md` Part 323 |
| 2026-09-26 | Run-time text providers and front-door call tracing — design (a registry snapshot the DEFAULT router reads, chosen over a governed client per edit; tracing as a front-door decorator at slot 30, deterministic scorers by default) and its four-task plan | 3.5.0 | ✓ | ✓ | **D193** (the rules and the rejected shapes) · `docs/task-archive.md` Part 322 |
| 2026-09-26 | Run-time job schedules and coded job messages — design (a schedule store over the key-value store, one read/write interface; a `JobMessage` whose store members are required) and its seven-task plan | 3.5.0 | ✓ | ✓ | **D192** (the rules and the rejected shapes) · `docs/task-archive.md` Part 321 |
| 2026-09-26 | SentencePiece tokenization for the ONNX provider — design (an owned Unigram tokenizer read from `tokenizer.json`, chosen over `Microsoft.ML.Tokenizers`, which reads only the `.model` two candidates do not ship) and its ten-task plan | 3.5.0 | ✓ | ✓ | **D191** (the rule, the rejected dependency, typed specials stay text) · `docs/task-archive.md` Part 319 · `docs/FIXES.md` (the RoBERTa-family window) · `pitfalls.md` (a quantized graph cannot carry a pinned figure) |
| 2026-09-26 | Per-request CLI tools — design (a request-aware provisioner seam taking a `CliToolRequest`, and a per-consumer tool map on the MCP host, chosen over a request field that would change meaning across a fallback) and its three-task plan | 3.4.0 | ✓ | ✓ | **D190** (the rule and the three rejected shapes) |
| 2026-09-24 | Live routing moves a ROUTE, not half of one — design (the consumer's live override becomes a `provider:model[, …]` route; amended by the owner's ruling that the tool-loop probe follow it) and its two-task plan. It superseded the Part's first build, a per-provider model map never released | 3.3.0 | ✓ | ✓ | **D176** (the rule, the rejected shapes, the probe's rejected snapshot, when each warning fires) · `docs/task-archive.md` Part 284 · `CHANGELOG.md` (the upgrade actions: its two **D176** Breaking entries) |
| 2026-09-24 | A remember reports what the write did — design (the write side of `MemoryRecall.Ran`, chosen over an additive opt-in flag) and its two-task plan. Shipped `MemoryWriteResult` and the graph engine's vector-before-links order | 3.3.0 | ✓ | ✓ | **D175** (the rule, the rejected alternatives, the known limits, the deferred readiness probe's trigger) · `docs/task-archive.md` Part 285 |
| 2026-09-23 | The file-system graph store — design (the journal layout, chosen on a measurement; one in-process core for both stores) and its seven-task plan. Shipped the memory engine's store as files | 3.3.0 | ✓ | ✓ | **D174** (the layout, the shared core, the rejected alternatives) · `docs/task-archive.md` Part 282 · `docs/memory-measurements.md` §5 (`storage-writes-recall-writeback`) · `pitfalls.md` (a line kind picked by a property name misparses a DATA field) |
| 2026-09-23 | The 3.3.0 release: pre-release review of `v3.2.0..HEAD` and the regular wide check — a session plan | 3.3.0 — executed 2026-09-23 | — | ✓ | `docs/task-archive.md` Part 279; the two rulings in **D161**; the file rule in **D171**; `docs/FIXES.md` 2026-09-23 (two entries); the dependency ruling, **D172** (`docs/task-archive.md` Part 280) |
| 2026-09-21 | Offline graph consolidation — the measurement (does an offline pass find edges write-time annotation missed?). **Nothing shipped: refuted**, and the plan's own fixture and baseline were wrong — its deviation note says why | not shipped | — | ✓ | **D168** · `docs/task-archive.md` Part 271 · `docs/memory-measurements.md` §5 (`consolidation-offline-pass`) · two `pitfalls.md` instances (a headroom measured beside a PERFECT component; a templated cluster hands a similarity rule its answer) |
| 2026-09-21 | Affect as a memory axis — the measurement (oracle ceiling first, real annotator second). **Nothing shipped: refuted**, and not by the route planned — the oracle stage re-measured `memory-importance`, so the run asked whether arousal PREDICTS relevance instead | not shipped | — | ✓ | **D169** · `docs/task-archive.md` Part 273 · `docs/memory-measurements.md` §5 (`affect-arousal-predicts-evidence`) · `pitfalls.md` (a per-item predictor must be scored within LENGTH) |
| 2026-09-21 | `Lyntai.Storage.FileSystem` — roster-first implementation plan. Shipped five domains; the scan measurement overturned the plan's roster reasoning and its eager guard | 3.3.0 | — | ✓ | **D171** (the shape, the roster, both REJECTED shapes) · `docs/task-archive.md` Part 277 · `docs/memory-measurements.md` §5 (`storage-scan-recall-cost`) · the graph store is `docs/task-archive.md` Part 282 |
| 2026-09-17 | The namespace restructure: one home for calling a backend | 3.2.0 | ✓ | — | **D154** · **D156** · `docs/task-archive.md` Parts 246–250 and 252 · the reusable half is `.agents/knowledge/pitfalls.md` §Refactoring & namespace moves (a prefix says where a type was BORN; check the MIGRATIONS before setting a rename's scope) |
| 2026-09-17 | The provider seam: one interface per SIGNATURE over a generic routed base, so a consuming app can define its own kind | 3.2.0 | ✓ | — | **D153** · **D155**, which closed the half D153 left open · the measured finding it rests on: routing quality varied by KIND — vector had no cooldown or admission, score had no fallback at all · `docs/task-archive.md` Part 251 |
| 2026-09-11 | ONE model serving MANY seams, priced against one per seam (`memory-contention`) | 3.2.0 | ✓ | ✓ | `docs/task-archive.md` Part 190 · `docs/memory-measurements.md` §5 (`contention-mixed-recall-quiet-rerank`) · `pitfalls.md` (router mode is a SUPERVISOR; `--embedding`/`--reranking` are process-wide; a port check must test LISTENING; a bare `HttpClient` leaves proxy resolution on) |
| 2026-09-11 | What `VerdictCombination` costs a READER (`memory-locomo --verdict`) — the backlog predicted a null and the run refuted it | 3.2.0 | ✓ | ✓ | `docs/task-archive.md` Part 191 · `docs/memory-measurements.md` §5 (two rows, partition and `+enginefuse`) · `docs/FIXES.md` (a bench printed a hardcoded caveat about its own output) |
| 2026-08-27 | The gist tier — design, then the support RULE, then a field-research pass. **Nothing shipped: refuted as scoped** | not shipped | 3 records | — | **D94** · **D106** · `docs/memory-measurements.md` §5 (three sweeps + the field survey) · `docs/task-archive.md` Parts 104, 108, 153 |
| 2026-08-26 | The "superhuman memory" proposal — assessment, then Phase 1 and Phase 2 | 3.2.0 | ✓ | ✓ | **D90** · design §5.7.0 · `docs/memory.md` §7 · `docs/FIXES.md` (two entries) · `pitfalls.md` (§Second doors, §Environment, CLI) · `windows-machine.md` · `docs/task-archive.md` Parts 97, 98, 100 · `TASKS.md` Part 99 |
| 2026-08-26 | Graph-engine COST at 1k / 10k / 100k (`memory-scale`, the §7 blind spot) — plus a `--repeat 5` run that settled the read-vs-write-back split the single-cell run could not | 3.2.0 | — | 2 records | `docs/memory.md` §7 · `docs/task-archive.md` Part 97 |
| 2026-08-09 | Ranking × forgetting policy measurement (the D49 falsification pass) | 3.0.0 | — | record | **D49** · `docs/memory-measurements.md` §5 · `docs/task-archive.md` Parts 54–56, and 281 for the last item the backlog held there |
| 2026-08-08 | The memory subsystem design PAGE (a published snapshot, not a spec) | 2.5.0 | — | record | design §5.7 · `docs/memory.md` · D39–D42 · `docs/task-archive.md` Parts 46–52 |
| 2026-08-08 | Named memory-engine seam (MEM1) | 2.5.0 | ✓ | ✓ | design §5.7 · D39 · `docs/task-archive.md` Part 46 |
| 2026-08-08 | Graph memory engine (MEM2) | 2.5.0 | ✓ | ✓ | design §5.7 · D40–D41 · `docs/task-archive.md` Parts 47–52 |
| 2026-08-08 | Graph memory on SQLite + Postgres (MEM2b) | 2.5.0 | — | ✓ | `.agents/knowledge/storage.md` · `docs/task-archive.md` Part 48 |
| 2026-08-05 | Provider pool / lifetime seam | 2.2.0 | ✓ | ✓ | D30 · `docs/task-archive.md` Part 37 |
| 2026-08-04 | The media generation platform (Plan 1 of 7) — the last document to leave `docs/` | 2.0.1 | — | ✓ | **D24**/**D25** · design §6 · `docs/task-archive.md` Parts 32–33 · `docs/guide.md` §Generation · `TASKS.md` Part 33 (GEN-VERIFY-FAL, the one item left, which carries the CURRENT framing) |
| 2026-08-04 | The 2.0.1 package restructure | 2.0.1 | — | ✓ | design §3 amendment · D25–D27 · `docs/task-archive.md` Part 32 |
| 2026-07-28 | 1.0 readiness | 1.0.0 | ✓ | ✓ | `docs/ROADMAP.md` (the v1.0.0 row) · D16 |
| 2026-07-27 | Curated memory metadata catalog | 0.31.0 | ✓ | — | CHANGELOG 0.31.0 · archive |
| 2026-07-19 | Agent-session surface | 0.28.5 | ✓ | — | D35 · archive · CHANGELOG 0.28.5 |

**Nothing is still tracked but the contract.** `docs/2026-07-17-lyntai-design.md` is maintained state and
never moves; `docs/` otherwise holds only what `docs/documents.md` lists, each with where it stands.

**A "still live" note is a claim with an expiry date, like a blocker** (`task-lifecycle.md`) — and it
expires the same silent way, because nothing fails when the live half quietly dies (**D149**: the generation
plan sat here six weeks on one, and none of its three "live" items still executed from it). Re-read it; do
not re-assert it.

## Adding one

Add a row when the work ships, and only once the **Conclusions live in** column is true: a row that cannot
fill it is a sign the work has not been recorded anywhere durable. Where the spec and plan go is
`.claude/rules/repo-mechanics.md` §Documents have the same lifecycle as tasks.

## Archiving one that is still in `docs/`

The rule — both conditions, the banner naming where its conclusions live, then repoint every inbound
reference (`check-links` gates the last step) — is `.claude/rules/repo-mechanics.md` §Documents have the same
lifecycle as tasks; the reasoning is `docs/DECISIONS.md` **D43**, and since **D401** a tracked document moves to
the tracked `docs/archive/` with no row here; the column is for a record already in `local/`. Repoint to where the file is now: pointing at where it is beats pointing at where it used to be.
