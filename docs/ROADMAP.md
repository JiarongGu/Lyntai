# Lyntai — Roadmap

> One line per shipped version, then what is still open. The detail is `CHANGELOG.md`, the reasoning
> `docs/DECISIONS.md`; versioning and its one relaxation are **D16**, **D18** and **D70**. A per-version
> design record, where one exists, is indexed in `docs/superpowers/INDEX.md`.

## Shipped

| Version | What it added |
|---|---|
| v0.1–v0.31 | **the pre-1.0 line.** The substrate and fallback router; three storage backends; the §9 platform kit (in-process local inference, the agentic tool loop, native tool-calling, MCP, durable jobs with priorities/cron/cancellation, guards); observability, response caching, usage budgeting, rate limiting; semantic + curated memory; recoverable secrets and app-owned storage. **Every 0.x version is unlisted on nuget.org (D44)**, so none is resolvable by a consumer and none carries the SemVer promise, which begins at 1.0. |
| **v1.0.0** (2026-07-28) | **the API freeze** — SemVer 2.0 from here, gated by `ApiSurfaceTests` (D16, amended by D18) |
| v1.1–v1.2.2 | CLI tool-hosting generalized; turn-free backend probe/auth + pinned self-install |
| v2.0.1 (2026-08-04) | the generation platform + a coherent package graph (D24–D25; 2.0.0 is burned — D23) |
| v2.1.0 (2026-08-04) | the generation backends registerable in one line each, and named factories where a constructor could be silently transposed (D28; `docs/task-archive.md` Part 36) |
| v2.2.0 (2026-08-05) | the provider-lifetime seam (D30) and a second agent-session backend (D35) |
| v2.3.0 (2026-08-05) | the pre-release whole-library review — shipped separately only because 2.2.0 was cut from the pushed branch without it (D18, D37; the push-before-release lesson is in pitfalls.md) |
| v2.4.0 (2026-08-05) | app-owned MCP servers on either CLI agent session (D38) |
| **v2.5.0** (2026-08-08) | **long-term memory** — named engines, decay measured in interference, burial rather than deletion (D39–D41) |
| **v3.0.0** (2026-08-17) | **the memory retention model, then the pre-freeze sweep that followed it.** Memory (D45–D66): seven `IMemory*Policy` domains, FSRS as the only shipped curve, RRF the ranking default, a recall that no longer lengthens a half-life, an authoritative fact that takes a slot within the limit, six pre-release migrations folded into one. Everything else (D67–D82): the generation stream door, streaming tool calls, the cross-process job cap, the forget/prune split, the generation router as a trust boundary, every generation backend registered by configure callback, the naming sweep — and `Lyntai.Generation`'s SemVer exemption **withdrawn**, so no package is exempt |
| v3.0.1 (2026-08-21) | **five memory seams two adopting applications had to work around**, all one shape — a registration that resolves and can never run (D83–D86): the composition renderer reachable without an engine, per-entry grades for a curated catalog that mixes provenance, fan-out writes so a blend's second member is not silently empty, a wiring check for a member or policy nothing can reach, and a scope-optional semantic recall. Additive throughout |
| v3.0.2 (2026-08-21) | the adopting applications' next round, same shape as 3.0.1 — a seam that resolves and cannot run |
| v3.1.0 (2026-08-23) | three more adopter reports (D87, D88): a named client that states its own candidates, subject seeding readable at recall, and salience no longer voting on ranking by default |
| **v3.2.0** (2026-09-19) | **the design-closure window** (D159–D165): the wire is a provider and "dialect" leaves the vocabulary, one wallet reaching every attributable kind, the design record's gate exemption narrowed to its seeds, and a BINARY process stream. The generation backends stopped being documented-not-measured — `sd-cli`, ComfyUI (image and video) and a streaming piper TTS backend all measured against real engines — leaving fal's wire the only unmeasured one |
| **v3.3.0** (2026-09-25) | **storage you can read, and ONE owner where there were two** (D166–D189): a file backend in `Lyntai.Storage.Basic`, which replaces `Lyntai.Storage.InMemory` (D171, D173, D174); a chat reads and writes its memory through one seam, and a remember reports what it wrote (D175, D188); live routing moves a whole route, provider and model (D176); a generation pipeline runs as a durable job behind one media-spend gate, with ComfyUI taking inputs and producing 3D (D180, D181, D185); one owner per decorator slot, and one shared source for the SQL adapters' plumbing (D182, D186, D187). Corroboration as verification, offline consolidation and affect were measured and refused (D167–D169) |
| **v3.4.0** (2026-09-25) | **what the consuming apps showed** (D190): a CLI spawn's tools chosen per consumer by configuration, deny-by-default included; an HTTP backend's probe asks its server and lists its models; a graph write reports whether it kept its subjects (D175); a bridge refuses a kind its delegates cannot serve (D147, Breaking); a stopped Automatic1111 WebUI is a down host (D31) |
| **v3.5.0** (2026-09-26) | **what the consuming apps work around** (D191–D194): SentencePiece tokenization for the XLM-R family's ONNX exports (D191, Breaking: the encoding both tokenizers return is renamed `TokenEncoding`); schedules added at run time and job progress as a message code (D192, Breaking: two required `IJobStore` members); text providers registered at run time behind the governed client, and a trace step per front-door call (D193); a stored vector read back by id, filtered nearest-neighbour search, and a graph memory re-embedded in place (D194) |
| **v3.5.1** (2026-09-26) | **removal completeness and the reference window**: a forget racing a graph write no longer leaves the write's vector behind (D90); a sentence-transformers ONNX export is windowed at its own `max_seq_length` (D195); a graph store never reissues an id, now stated and pinned on every backend |
| **v3.5.2** (2026-09-30) | **CLI spawns a host can scope**: a one-shot claude call takes its disallowed tools, settings file, setting sources and strict MCP config per consumer (D190); a null environment value removes an inherited variable, and a runner answers the availability probe itself (D22); completions run in a directory the process owns (D196); an HTTP rerank reports the tokens its server counted (D163) |
| **v3.5.3** (2026-09-30) | **one settings file per hosted call**: a one-shot claude call the tool host serves keeps its consumer's settings file, merged into the host's allow-list, since the CLI applies only the last `--settings` (D190) |

## Open

- **fal's wire format** is measured on its own queue for an image and a video model; what a failed request bills is too (nothing); the Hugging Face route is not (`TASKS.md`).
- **Server/host/launcher + auto-update** stays out of scope for good: a host is an application's concern,
  and the library stays host-free (design §9).

## Sequenced — not open work, each behind a ruling

_One line per step, because a roadmap entry is not a task: nothing below can start until the ruling it names
(`docs/vnext-modular-capabilities.md`, **D218**). A step that becomes startable is filed in `TASKS.md` then._

- **The agent-provider layer** (**D219**) is built: the failure policy, the event stream, the registry, the retry,
  the account, the pool, the brief, an ACP door and the optional usage reading, nine rows closed in
  `docs/task-archive.md` Parts 381 to 392. What a host asked of it since and is still open is `TASKS.md` Part 518.
- **Wave 0 of the vNext RFC** is ruled: RV26 yes (**D220**) and VN1 yes within a bound (**D221**). VN2 chose the
  projection over curated memory (**D224**), and RV27's Track A and RV28 are built on it.
- **Wave 1, a model-free schema-first profile**: the prototype passes RV27's Track A 42 of 42 (test-only code,
  `docs/memory-measurements.md` §5 `profile-prototype-rv28`), and a package follows only through D25's promotion gate,
  which is not passed: `docs/vnext-modular-capabilities.md` §8 says clause by clause what is missing.
- **Wave 2, extraction that picks from a consumer's attribute schema or abstains**, after Wave 1 and only on
  **D217**'s trigger.
- **Wave 3, context sources over the existing composer**. Dreaming remains an opt-in host recipe (**D398**).
  [Dreaming at a glance](memory-measurements.md#dreaming-at-a-glance--every-generator-as-one-performance-test)
  reads every dream generator against its own session's originals.
  An Agent Framework package waits for a second consumer of the mapping (**D216**).
- **Wave 4, shared memory across agents**, when a second host needs a shared scope; orchestration stays the host's.

## Standing maintenance policies

- **OTel GenAI semconv watch**: the conventions are experimental and moved to a standalone repo, so pin
  nothing and follow the spec.
- **Dependency refresh**: quarterly `Directory.Packages.props` review; the provider-stub keeps every test and
  e2e run at zero real tokens.
