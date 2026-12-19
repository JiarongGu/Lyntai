# Lyntai — the documents

Every document a session may need, what kind it is, and whether it still stands. Read at a task's start.
A document not listed here is one no session will find. When a document and a later decision disagree,
the decision wins, and the row says so. The knowledge documents are listed in `.agents/INDEX.md`,
generated, and are not repeated here.

**Kinds.** A *contract* is what a part is and must keep being; it is built against. A *method* is how
something gets built. A *study* is input to a decision, read for its reasoning. *Evidence* is what was
measured, and it stays a record of that moment. A *record* is append-only and read by lookup.

| Document | Kind | For | Where it stands |
|---|---|---|---|
| `docs/2026-07-17-lyntai-design.md` | contract | the design contract — semantics; the API baselines own shape: read the section you touch | current, amended by the decisions it cites |
| `tests/Lyntai.Tests/Api/Baselines/` | contract | the frozen public surface, one file per assembly | current |
| `docs/memory.md` | contract | the memory CONTRACT, headed by the five invariants no gate holds | current |
| `docs/memory-measurements.md` | evidence | the memory EVIDENCE, behind a generated results index whose `ships` and status columns are the two things read wrongly here (D114); its head compares every Dreaming generator in one table | each result a record of its run |
| `docs/agent-provider-layer.md` | study | the agent-provider layer: the evidence, the placement, the contract and the rows (D219; the rows are closed in `docs/task-archive.md`) | proposal; AG1 to AG9 built |
| `docs/agent-provider-daoris-study.md` | study | the layer read against Daoris's accepted provider design, every row of it answered; the general gaps AG10 to AG20 are all built and archived (AG20 as D234 and `docs/task-archive.md` Part 415, AG11 and AG12 as D243 and Parts 429 and 430, AG10, AG18, AG13, AG14, AG17 and AG15 in Parts 432 to 437, AG19 in Part 439 and AG16 in Part 445), the ruling for the HTTP door is D233, §9 is how a host consumes the layer before a release (D235), §10 answers Daoris's second request, A-LQ3 to A-LQ17, by D244 to D249 and AG25 to AG45 (`docs/task-archive.md` Parts 447 to 465), and §11 designs the run kept across turns (D251) as AG46 to AG48 (Parts 469 to 471), and §12 answers Daoris's third request, A-LQ18 to A-LQ24 (D340 to D343, Part 518) | proposal; read for its reasoning; every row it files, AG10 to AG49, AG51 and AG52, is built, and AG50 and AG53 are open: their state is `TASKS.md` Part 518's roster |
| `docs/memory-currency-study.md` | study | Daoris's requests LQ16 to LQ20 read against the memory engine: ending an entry by reference, write tools for an agent, candidates a write is shown, a writer's relation between entries, and a host's re-check; the rulings are D239 and D240 and the rows MC1 to MC5, which D241 amends and extends to MC9 | proposal; read for its reasoning; MC1 to MC5 are built (`docs/task-archive.md` Parts 419, 420, 422, 423 and 440), D241 orders and amends it, and D361 and D372 change what a tool write may state |
| `docs/memory-currency-synthesis.md` | study | the synthesis of the two sealed proposals on memory a model-driven knowledge system keeps current: each of the brief's five questions answered once, each difference chosen with its reason and its rejection; the ruling is D241 and the rows MC1 to MC9 | proposal; round 1, built except MC8, which is open in `TASKS.md` Part 417 |
| `docs/vnext-modular-capabilities.md` | study | the vNext RFC mapped item by item against what exists, and where the records win (D218) | proposal folded; the rulings are D220 and D221, VN2 is answered by D224, RV27's Track A and RV28 are built (`docs/task-archive.md` Parts 387 and 390), and what remains is Track B, behind D217's trigger, and a profile package, behind D221's gate (§8) |
| `docs/model-tasks.md` | study | every model-backed seam by the SHAPE of the question it asks | current |
| `docs/deployment-shapes.md` | study | the same evidence cut by the shape of the deployment | current |
| `docs/glossary.md` | contract | the namespace map and the vocabulary a rename must keep | current |
| `README.md` | contract | the landing page every package ships, linked ABSOLUTELY (D197) | current |
| `docs/AOT.md` | contract | trimming and Native AOT status, per package | current |
| `docs/guide.md` | method | the consuming story | current |
| `docs/agent-sessions.md` | method | an external agent running its own tool loop through `IAgentSession`: the CLI, protocol and HTTP doors, accounts, retries, pools and the usage reading | current |
| `docs/generation.md` | method | the media generation guide | current |
| `samples/Lyntai.ImagePipeline/README.md` | method | how a host runs the image-pipeline sample; `docs/generation.md` says what it stands on (D230) | current |
| `samples/Lyntai.Dreaming/README.md` | method | the dreaming recipe: lookup, wander and dream over one store, review, approval and withdrawal (D398, D399) | current |
| `llms.txt` | contract | the index of these documents written for language models; its agent rules equal README's (D197) | current |
| `docs/extensions-ai.md` | method | composing with `Microsoft.Extensions.AI` and Agent Framework: the two recipes the suite runs, and what they do not carry | current |
| `docs/GATES.md` | method | what each gate is for and the numbers it holds | current |
| `.claude/templates/rule-template.md` | method | the template a new rule or knowledge document is copied from | current |
| `daoris.lanes.json` | method | the lanes work is dispatched by, the paths each owns, and what is laneless on purpose (D214); `check-lanes` holds it to the tree | current |
| `docs/DECISIONS.md` | record | the rationale log, present tense, contiguous `D1..Dn`; read §How to read it and its generated index | current |
| `TASKS.md` | record | the OPEN backlog, whose generated roster is the live work: read it, never a copy kept elsewhere | current |
| `docs/task-archive.md` | record | the closed backlog, one Part per task | current |
| `docs/FIXES.md` | record | the fix log | current |
| `CHANGELOG.md` | record | per-release detail | current |
| `docs/ROADMAP.md` | record | one line per version | current |
| `docs/superpowers/INDEX.md` | record | the tracked list of specs and plans, whose records live untracked in `local/superpowers/` | current |
| `docs/AGENTS.md` | method | this folder's room: its conventions, traps and checks (`docs/CLAUDE.md` imports it) | current |

## The archive

Evidence nobody needs to understand the library today moves to `docs/archive/`: a retired measurement under
**D400**, a finished document from which no open row executes under **D401**. Each file opens with a banner
saying it is superseded, kept as evidence, and where its conclusions live; `check-links` reads every file here,
and the banner exempts it from the retired-term, count and sample checks.

| Document | Kind | For | Where it stands |
|---|---|---|---|
| `docs/archive/memory-measurements-retired.md` | evidence | the memory record's sections whose every result is superseded or retracted, moved whole and still listed in its index (D400) | superseded or retracted, kept as evidence |
| `docs/archive/memory-currency-proposal.md` | study | Lyntai's sealed round-1 proposal on memory a model-driven knowledge system keeps current: the retirement channel, what a model does alone, memory shared across repositories, records as memory, and the order | archive: sealed round 1, settled by the synthesis (**D241**); the rows it names are built except MC8 (`TASKS.md` Part 417), which runs from the synthesis |
