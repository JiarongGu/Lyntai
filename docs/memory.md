# Long-term memory — the contract, and how to configure it

> **Maintained state, and the memory CONTRACT** (`docs/DECISIONS.md` **D164**): the semantics a change must
> keep, stated as the code is TODAY. `docs/2026-07-17-lyntai-design.md` §5.7 is the seed this grew from and
> is history; where the two disagree, this page is right. The reasoning behind each choice is
> `docs/DECISIONS.md` from **D39** on — its generated index names each; the evidence is
> `docs/memory-measurements.md` §5; the per-task history is `docs/task-archive.md`.

## What it is not

**Long-term memory is the subsystem most often reasoned about wrongly.** `IMemoryEngine` (named engines,
**D39**) is not the three older surfaces (`IMemoryStore`, `ISemanticMemory`, `ICuratedMemoryStore`): it
decays by INTERFERENCE, never a clock (**D40**), BURIES rather than deletes (**D41**), and a recall is an
n-shot WALK over headlines, not a top-k (**D100**, **D102**), so a one-shot metric measures the wrong mode.
Its contract, headed by the five invariants no gate holds, is this document; every figure is
`docs/memory-measurements.md` §5.

## The invariants no gate holds

Each is a rule a change can break silently. A gate or a test holds the rest of this page's promises; these
five nothing checks, so read them before touching `Lyntai.Memory*`, an `IMemory*Policy` or a store's graph
members.

1. **A seam is SINGULAR or PLURAL by whether its implementations read the same aspect** (**D48**) — age,
   salience and retention are plural and each owns a **composition policy**; the engine composes nothing.
2. **Age is DERIVED, not stored** — nodes carry primitives (encoding ordinal, cumulative characters,
   timestamp) and each policy projects its own view. **Except `BurstDampenedAgePolicy`**
   (`MemoryAgeKind.Accumulating`), the shipped default — the only `Accumulating` policy, whose AGE itself is
   path-dependent. (`ElapsedAgePolicy` also keeps per-engine write-time state, but its age is a pure
   projection, which is what `Derivable` actually claims.)
3. **Each entry records WHICH policy computed its state** (`MemoryProvenance` flags), so "never computed"
   is distinguishable from "zero".
4. **All three age axes speak one unit** (**D52**) — an edge carries the same primitives a node does, so
   `StrengthAge` is swap-safe and `GraphMemoryOptions.EdgeHalfLife` is denominated in whatever the policies
   count, never in time.
5. **`IMemoryGraphStore` is the largest contract in the library.** A BYO store reads
   `.agents/knowledge/extending-lyntai.md` §Add a storage backend before starting one — which one member
   takes a default body and what it silently costs, and `WriteBackAsync`'s ORDER.

## 1. What it is

A **graph memory engine**: entries are written as nodes, connected by edges, decayed by interference, and
recalled as a cheap index of one-line headlines that a caller can choose to expand.

It is **one of four memory surfaces** and replaces none of them. `IMemoryStore` (keyword), `ICuratedMemoryStore`
(curated facts) and `ISemanticMemory` (vector) are unchanged and co-exist with it.

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .AddMemoryEngine("project", e => e.UseGraph()));
```

## 2. Named engines carry independent configuration

Engines are resolved by name through `IMemoryEngineFactory`, modelled on `IHttpClientFactory` (**D39**).
**Each name carries its own complete configuration set** — options, forgetting curve, ranking policy,
annotator and verifier — so two engines in one application can behave entirely differently:

<!-- compile-given: IMemoryEngineFactory factory = null!; -->
```csharp
services.AddLyntai(cfg => cfg
    .AddMemoryEngine("chat", e => e.UseGraph(
        new GraphMemoryOptions { ReinforceOn = MemoryReinforcementActs.All }))
    .AddMemoryEngine("archive", e => e.UseGraph(
        new GraphMemoryOptions { ReinforceOn = MemoryReinforcementActs.None },
        ranking: new MultiplicativeRankingPolicy())));

var chat = factory.Get("chat/graph");
```

A factory that named instances while sharing one option set would be a factory in spelling only, and the
failure would be silent, so it is asserted:
`GraphMemoryWiringTests.Two_named_engines_carry_independent_option_sets`.

Anything not named per engine falls back to the container registration, and anything not registered falls
back to the shipped default. That three-step resolution holds for every seam `UseGraph` can name; the age,
retention and salience policies are a property of the deployment and resolve from the container only.

## 2b. Is this part of the LLM cycle, or a generic store? — lifetime and scoping

**It is a generic store, and the LLM-cycle binding is a thin layer at the edge.** That answer is what makes
one registration design serve both uses, and it is worth stating because the two purposes would otherwise
imply different lifetimes.

**Everything is a SINGLETON.** `IMemoryEngine` and `IMemoryEngineFactory` are registered with
`AddSingleton`; so is every policy. Nothing in this subsystem is scoped or transient, and an application
using scoped DI does not need to change that.

**The conversation is a PARAMETER, not construction state.** `MemoryQuery` carries `TaskKey` and `Scope` per
call, so one engine instance serves every conversation in the process. That is the whole reason a singleton
is sufficient: the engine holds no per-conversation state to be scoped.

```
generic use          engine.RecallAsync(new MemoryQuery(taskKey, scope, …))   ← task named at the call site
LLM-cycle use        MemoryToolScope.Use(taskKey)  →  the tools read it        ← task ambient for the turn
```

**The one place the two genuinely differ is TOOLS**, and `MemoryToolScope` is the seam for it. A tool is
registered once and lives as a singleton, but the task a conversation belongs to changes per turn — a chat
application has one task per conversation. `AddMemoryTools` binds a DEFAULT at registration, and
`MemoryToolScope.Use` overrides it for the duration of a turn:

<!-- compile-given: string conversationId = null!; System.Threading.Tasks.Task<string> RunTurnAsync() => null!; -->
```csharp
// the tools registered by AddMemoryTools now read this conversation's task,
// for this turn only — restored on dispose, so nesting behaves
using (MemoryToolScope.Use(taskKey: $"chat/{conversationId}"))
{
    var reply = await RunTurnAsync();
}
```

It is backed by `AsyncLocal`, so **concurrent turns in one process cannot read each other's scope** — which
is the property that lets a singleton tool serve a per-conversation task safely. In a request pipeline, set
it once per request; the ambient value flows with the async context and is restored when the handle is
disposed.

**What follows for you:**

| you are doing | what to register | how the task is named |
|---|---|---|
| a store the application reads and writes directly | `AddMemoryEngine(...)` | per call, in `MemoryQuery` |
| memory the MODEL searches during a turn | `AddMemoryEngine(...)` + `AddMemoryTools(...)` | `MemoryToolScope.Use` per turn |
| memory the CHAT composes its prompt from | `AddMemoryEngine(...)` + `UseMemoryComposer(...)` | per turn, by the orchestrator |
| any of these, in one process | the same registrations | each independently |

There is no scoped variant to choose, which is deliberate: a scoped engine would mean a per-request store
handle, and the store is the thing that must NOT be per-request.

**The chat's binding is ONE seam with a read half and a write half.** `IPromptComposer.ComposeAsync` builds
the prompt from memory and `RememberAsync` writes each exchange back to where `ComposeAsync` will read it, so
a chat can never recall from one store while remembering into another. `UseMemoryComposer("x")` backs both
halves with the named engine; without it the default composer is an engine blending whichever of the keyword
store and semantic memory the container holds, keyword first, every write fanned out to both. The tools
`AddMemoryTools` registers only read; writing is the separate `AddMemoryWriteTools` (§9).

## 3. What the engine is FOR

The objectives are **lexicographic** — earlier lines are never traded for later ones (the seed, and the
argument for each line: `docs/2026-07-17-lyntai-design.md` §5.7.0):

1. **Never lose an authoritative fact.** The only objective with *no acceptable failure rate*.
2. **Return the relevant material** (miss rate).
3. **Do not return junk** (pollution rate).
4. **Keep the first load cheap.** Headlines, not content; one bounded query; no background job; everything
   computed at read time. A change that improves (2) by returning MORE, or by scanning more, has not
   improved anything — which is why §4's "headlines, then expand" shape is a constraint and not a style.

Objective (1) is why `MemoryGrade.Authoritative` exists, and why it behaves the way §6 describes.

**Four absolutes sit above the list** (**D90**) — pass/fail conditions on a change, not lines to trade: an
explicit deletion COMPLETES, reaching every projection; decay buries, and only an explicit caller act
deletes; nothing is silently overwritten and no conflict is hidden; current and historical facts resolve by
time in any feature offering a temporal answer. **The last two bind the engine wherever a write states valid
time** (*Say when a fact held, and what it replaced*, §9): a write that states none is untimed, valid at every
instant, and neither can fail on it. What a write may state is the writer's explicit claim — the engine never
infers one, never picks between two entries valid at once, and ends an entry only because a caller named it.

**What an optimization may not spend:** a sweeper or background job (decay is computed when read); more
than one embed and one bounded candidate query per recall (the one case that asks again is the widened
re-seed of §9, *Say when a fact held*, and only where ended entries fill a window); a deletion no caller asked for (`ForgetAsync` is
a withdrawal that must be complete, `PruneAsync` best-effort capacity management, **D72**); `Stability`'s
unit, the position delta at which retrievability is `0.5`; and any PERMANENT change driven by the engine's
own retrieval decisions, which banks the ranker's errors (**D54**; the effects are separable through
`GraphMemoryOptions.Reinforcement`, **D57**).

## 4. How a recall actually works

```
query
  ↓  SeedAsync            lexical candidates from the store (FTS/trigram/substring)
  ↓  subject seeding      entries indexed under a SUBJECT the query names (needs an annotator)
  ↓  traversal            walk edges up to `Hops`, gathering neighbours
  ↓  validity reading     entries the query's reading does not admit leave the candidate set (§9)
  ↓  IMemoryRankingPolicy score and order the candidates
  ↓  authoritative reserve exact facts are split off and take slots WITHIN the limit
  ↓  verification         (opt-in) a model promotes what actually ANSWERED, over the ordinary rest
  ↓  Take(limit)          the ordinary page, then the reserved exact facts
  ↓  reinforcement        age reset and/or stability growth on what survived
```

That is ONE step. What it returns is an index of headlines, and the intended read is a walk that expands
from them (§9, Walk outward from a recall), so a one-shot metric measures the wrong mode.

Two properties of that pipeline are easy to get wrong and are worth stating:

- **Candidate seeding is LEXICAL by default.** Without `AddMemorySemanticSeeds` registered, the vector store
  is consulted at *write* time only — novelty for salience, and similarity linking — so an embedder cannot
  reach a fact whose wording shares nothing with the query. Measured with a real embedding model against
  paraphrase cues: **0 of 3**, identical to no embedder — pinned by `LlmSemanticRecallLiveTests`, which runs
  whenever a live model is configured. Registering the semantic seed source
  (`SemanticSeedOptions.K`) embeds the query and joins its nearest entries to the candidate set, carrying
  their cosine as `Relevance`; the paraphrases then become reachable. **Reachable is not the same as
  returned** — see below.
- **Registering an embedder changes recall even with the semantic seed unregistered, and it is a TRADE
  rather than a cost.** Both write-time mechanisms were measured separately (`node devtools/dev.mjs memory-enrichment`,
  a real model), and they behave differently enough that a single verdict would mislead:
  **similarity linking is a redistribution** — it cuts misses on entries that cluster with others
  (topical material, an attribute cluster reached by its subject) and it badly hurts the rare-but-critical
  entry that clusters with nothing, because the edges it adds pull traversal toward the crowd, so an aggregate
  looks small only because the two cancel. The per-category figures of that 2026-08-15 run were never recorded
  with their model and sample size, so none is quoted here; re-run `memory-enrichment` for numbers. **Novelty feeding salience is a broad, shallow cost** that only turns
  positive when there is a lot of noise to discriminate against.
  <br>So the question to ask of your own corpus is not "is an embedder worth it" but **"is my important
  material clustered or isolated?"** If the facts that matter most are the ones nothing else resembles, the
  linking half is working against you, and the similarity linking policy is the knob: raise its floor
  (`AddMemorySimilarityLinking(new SimilarityLinkingOptions { MinSimilarity = … })`), or leave it out
  (`UseGraph(linking: sp => sp.GetServices<IMemoryLinkingPolicy>().Where(p => p is not SimilarityLinkingPolicy))`),
  which keeps novelty, indexing and `SalienceContext.SimilarCount` while writing no similarity edge at all (**D393**).
- **A SUBJECT is readable, not just writable.** `AddMemoryAnnotation` records what each fact is *about*;
  a recall matches its query against the handles in use and seeds the entries recorded under whichever ones
  it names, so a query for `配偶` reaches the fact whose text says `太太`. **On by default**
  (`SubjectSeedOptions.K` — `AddMemoryEngine` registers this channel unconditionally, `AddMemorySubjectSeeds`
  only configures it), unlike the semantic seed, which `AddMemorySemanticSeeds` must register — a subject
  exists only because an annotator was registered and paid for, so reading it back needs no second opt-in.
  Matching is per-script: a handle in a space-writing script needs a
  word boundary (`pairbond` must not match `repairbonded`), one in a spaceless script matches as a
  substring. Seeded entries are ordinary candidates — ranked, limited, and not appended past the page.
- **Reinforcement follows the verdict, the review log follows the recall.** What gets touched and what gets
  logged are deliberately different sets — see §7.
- **A call can read through a LENS** (**D391**): `MemoryQuery.Lens`, `MemoryExpansion.Lens`, `MemoryWalkOptions.Lens`. A lens
  names the channels, ranking, traversal, hops and learning of one reading of the same store; no lens is everything above.
  `lookup` is the library — its channels only, no hops, ranked by the channels alone, and it changes nothing it reads; `wander`
  returns the hits and expands along every edge kind but `resembles`, learning only from what a caller chose to open. Every
  item a traversal reached carries `Reach` — how many steps from which hit, and the last edge's source and kind (**D389**).

## Measurements — moved to `docs/memory-measurements.md`

**Every measured figure lives in [`docs/memory-measurements.md`](memory-measurements.md) §5, behind a
generated results index** (`docs/DECISIONS.md` **D114**); a figure quoted below names its result id. Cite
it with its filename, never a bare `§5`, which no gate can check — and the gap at 5 in this file's
numbering is deliberate, because renumbering makes an existing `§` citation resolve silently to the wrong
section.

## 6. Configuration reference

### Recall shape

| option | default | what it does |
|---|---|---|
| `DefaultLimit` | 10 | entries a recall returns |
| `Hops` | 2 | edge-traversal depth |
| `CandidateMultiplier` | 4 | candidates fetched per returned slot |
| `WidenedCandidateLimit` | 1000 (0 = off) | the most candidates a seed source is asked for when a `Current` or as-of reading drops entries from a full window (§9) |
| `AuthoritativeReserve` | `null` (unbounded) | slots exact facts may take **within** the limit |
| `SemanticSeedOptions.K` | not registered by default (`AddMemorySemanticSeeds`; `K` = 20 once added) | entries the query's embedding pulls into the candidate set |
| `SubjectSeedOptions.K` | 5 (channel registered by `AddMemoryEngine`; `AddMemorySubjectSeeds` only configures it) | entries each SUBJECT the query names pulls into the candidate set |
| `SubjectSeedOptions.Scan` | 256 | handles a recall matches its query against |
| `IdentifierSeedOptions.MaxIdentifiers` | not registered by default (`AddMemoryIdentifierSeeds`; 8 once added) | identifier-shaped words of one query the channel looks up, a store read each |
| `MaxContentChars` | `null` (no bound) | the longest content a write may state; a longer one throws |
| `MemoryQuery.SpanChars` | 400 | the longest passage `MemoryDetail.Matching` returns |

### Learning

| option | default | what it does |
|---|---|---|
| `Reinforcement` | `All` | which EFFECTS apply — `AgeReset`, `StabilityGrowth` |
| `ReinforceOn` | `All` | which CALLS reinforce — `Recall`, `Expansion` |
| `RecallReinforceCap` | `null` | how many of a recall's hits reinforce, from the top |
| `LogReviews` | `true` | record each reinforcement for later fitting |
| `DsrOptions.ReinforceGain` | **`0`** | how much a recall lengthens the half-life — **zero in 3.0** |

**`Reinforcement = All` does NOT mean a recall lengthens a half-life.** The two rows interact and the
combination is the default that most surprises (**D54**): `StabilityGrowth` is selected, and the shipped
curve's gain is `0`, so the growth arm is a no-op at the defaults. Measured on every corpus shape, with
every alternative built and beaten (`docs/memory-measurements.md` §5, `reinforce-gain-zero-fixed-pin`).
<br>The age reset is what a recall is worth, and it EXPIRES; permanent growth instead banks the ranker's own
errors, so an entry wrongly returned becomes more likely to be returned wrongly again. To ask the 3.0 curve
for a growth arm anyway: `new DsrRetrievability(new DsrOptions { ReinforceGain = 2.0 })`. The two knobs are
separate because the seam is cut at the EFFECTS: `Reinforcement` says which effects a deployment wants at
all, `ReinforceGain` is one curve's magnitude for one of them.

`StabilityGrowth` without `AgeReset` **throws**: the store resets the age as part of the same write, so that
combination would apply neither effect.

#### The difficulty law, and how it is adapted from FSRS

Here rather than in the decision log or a method's `<remarks>`, because it is REFERENCE — what you need to
check the implementation against the published form, or to judge a `DsrOptions` value before changing it.
The decision to site it here is **D79**; the rule behind that is `.claude/rules/code-commentary.md`.

Adapted from FSRS-5's `next_difficulty` with FSRS-6's constants, checked against `py-fsrs/scheduler.py`,
`fsrs-rs/model.rs`, fsrs4anki v4.7.2 and the Anki manual. FSRS-4/4.5 has NO damping term; FSRS-5 introduced
the linear damping and moved the reversion target from `D0(3)` to `D0(4)`; FSRS-6 kept that SHAPE and
recalibrated `w6`/`w7`/its own `D0` sub-formula. The form:

    ΔD  = -w6 · (G - 3)
    D'  = D + ΔD · (10 - D) / 9        (linear damping toward the ceiling)
    D'' = w7 · target + (1 - w7) · D'  (mean reversion)                then clamp to [1, 10]

**Four adaptations, so the implementation can be checked against that form:**

1. **The discrete rating `G ∈ {1,2,3,4}` becomes a continuous derived grade** restricted to the success
   range, `g = 2 + 2·retrievability ∈ [2, 4]` — exact at both ends (`r=0 → g=2` "Hard", `r=1 → g=4`
   "Easy"), with `g=3` ("Good", FSRS's own no-change reference) landing at `r = 0.5`, this library's OWN
   half-life anchor rather than an arbitrary point.
   <br>**The FLOOR is a constraint, not a tuning choice: the mapping may never reach `g=1`** — `Again`, a
   LAPSE, the one rating a purely-successful recall must never emit. A linear `1 + 3r` would emit it at
   `r=0` while growing stability maximally in the same call.
2. `w6` is `DsrOptions.DifficultyChangeWeight`, `w7` is `DifficultyReversionWeight`, and the target is
   `DifficultyReversionTarget` — all three adopt FSRS-6's OWN published defaults, not invented numbers.
3. The linear damping term is kept verbatim.
4. **The reversion target is a directly-settable NUMBER** rather than FSRS's per-grade `D0` sub-formula:
   this library has no `w4`/`w5` pair to compute one from, and the target is a plain constant once
   `w4`/`w5` and the grade (always `4`, Easy) are fixed. Exposing the result changes where one
   sub-computation's output comes from, and nothing about the SHAPE of the law.
   <br>**Reversion is not optional**: linear damping's own factor is identically zero at `D = 10`, so
   dropping it leaves that ceiling ABSORBING.

#### Salience inflates stability growth once `ReinforceGain` is raised — measured, deliberately left

**At the shipped `ReinforceGain = 0` this is a no-op**: the gain multiplies the whole increase term, so there
is no growth to inflate (**D54**). It is live for a deployment that raises the gain.

`ModulatedRetrievability` calls `Reinforce` with the RAW stored state, because `Reinforce`'s return is what
gets STORED and compounding a modulated figure would bake the modulation in permanently. The consequence is
not neutral: a modulated (for instance salient) entry has a raised effective retrievability the curve never
sees, so `r` reads LOW, the spacing term `e^(spacing·(1−r)) − 1` reads HIGH, and the entry gains more
stability per recall than an equally-aged unmodulated one. **The same signal both slows decay and speeds
growth.**

Measured on the increase term at every other default, with a stored stability of 100:

| age/S | salience 1.5 | salience 2.5 | salience 4.0 |
|---|---|---|---|
| 0.5 | 1.33× | 1.99× | 2.98× |
| 1 | 1.26× | 1.77× | 2.53× |
| 5 | 1.12× | 1.35× | 1.66× |

`SalienceRetentionPolicy` is registered for every graph engine, so a consumer who raises the gain and never
mentions salience still gets this. **The shipped ceiling is the 2.5 column, not the 4.0 one**: `MaxSalience` defaults to 4, but
at the shipped `NoveltyWeight` of 1.5 the reachable maximum is `1 + 1.5 x 1` = **2.5**, so the default
ceiling sits outside the reachable range and never binds. Reaching the right-hand column takes a raised
`NoveltyWeight` — which is the knob that scales magnitude — so read 4.0 as the headroom a re-tuned
deployment has, never as what a default install reports. The inflation is LARGEST for the FRESHEST recalls —
the opposite of the intuition that a retention signal matters most on rarely-touched entries — and it
COMPOUNDS, because each inflated gain raises the base of the next.

**Left in place, and the alternatives are why.** Removing it means either compounding the modulated figure
into stored stability — exactly what `ModulatedRetrievability` refuses to do, since that bakes a signal's
effect in where no later change to the signal could undo it — or giving that wrapper a second,
modulation-aware seam only one shipped curve would use. Both are changes to the modulation CONTRACT rather
than fixes to the curve, and the direction is safe (more stability → a wider `CandidateCutoff` → fewer
deletions).

**It does confound a curve-vs-curve measurement**, so any such comparison must register no retention
policies or control for salience explicitly (`docs/task-archive.md` Part 54).

### Model-backed steps (all opt-in, all fail-open)

| call | when | what it costs |
|---|---|---|
| `AddMemoryAnnotation()` | every WRITE | one model call; links entries about the same entity |
| `AddMemoryVerification()` | every RECALL | one model call; promotes buried answers |
| `AddMemoryScoringVerification()` | every RECALL | one scoring call per recall, over every candidate `VerificationDepth` deep — a cross-encoder rather than a chat model |

**The two verification calls are ALTERNATIVES, not a pair.** Both fill the singular
`IMemoryVerificationPolicy` seam, so registering both — or either one twice — throws
`InvalidOperationException` at the second call, naming the first; pick one. A policy of your own registered
first still wins silently, as on every seam here. On the field benchmark the cross-encoder is the one that wins, and not narrowly: **91.0%
against the judge's 71.0%** over an 85.5% model-free base, with an oracle at 92.5%
(`docs/memory-measurements.md` §5). The obvious confound was tested and refuted — capping the judge's
endorsements at the page size moved nothing in any cell — so what remains is the judge's own calibration:
its endorsements run 34.3 per call at 2.3% precision. It is also the cheaper of the two, ~2x faster before
any contention and ~10x once a shared instruct server is also serving annotation.

The first two take `ClientName` to point at a named `AddTextClient`, so judging runs on a backend you size
deliberately; the third selects by BACKEND ID (`ScoringVerificationOptions.ProviderId`, or the first
registered provider producing `ProviderKinds.Score`), because what it needs is a scorer rather than a text
client. **Absent, the engine behaves exactly as it always has** — the model-free floor is a supported
configuration, not a degraded one.

**Annotation and verification ask the model DIFFERENT SHAPES of question, and the shape predicts more than
the size does** —
annotation extracts handles out of free text, verification selects from a visible list, and only the first
of those takes a budget from its prompt. `docs/model-tasks.md` is the inventory: every model-backed seam in
the library by shape, what is measured about each, and why list LENGTH is the variable to watch here.

**Memory's model calls bill to a name, and a cap on that name degrades a recall rather than failing it**
(`docs/DECISIONS.md` **D163**). Every memory-seam embed, semantic recall and scoring verification carries
`ProviderConsumers.Memory` — the annotation and judge calls too — so an operator's `Budget.PerConsumer["memory"]` genuinely fences memory spend —
and when the cap is reached the refusal arrives as a VERDICT through the seams' existing fail-open paths:
the recall still returns, with its semantic channel or its verification silently absent. That is the
model-free floor again, reached by an accounting decision instead of by configuration, which is worth
knowing before you read a quality drop as a bug in the engine. It applies only where governance is
switched on (`AddUsageBudget()` / `AddRateLimit()`); a deployment that called neither is unaffected.

**SCREEN YOUR ANNOTATOR, because a real one DRIFTS.** Two facts link because their subjects MATCH, and
local models invent a new handle on most of the facts where the right one was already on offer
(`docs/memory-measurements.md` §5, `annotation-drift-corrected-context`), so the figures the annotation
mechanism reports with a PERFECT annotator are a ceiling, not a result a deployment inherits.
`node devtools/dev.mjs memory-annotation-drift` prints the rate for a candidate model, with a self-check
that fails the table if the scorer is wrong. **Spend on the model, not on repairing or re-asking it**: a
bigger annotator is the one lever that measured, and four alternatives to it were refused —
`docs/model-tasks.md` §3 says why this is the one shape where size is the lever.

#### What it costs you NOT to use a judge

The model-free floor is supported, and it is also where the single largest measured gain sits. On this
repository's synthetic corpus a local `gemma3:4b` judge takes miss from 0.5357 to 0.2571 at ~1.5 s per
recall and 3.3 GB of VRAM (`docs/memory-measurements.md` §5, `judge-gemma3-4b-miss-lever`, which also
prices a hosted judge) — **~28 points of miss**, more than every ranking-policy decision in this library
combined. The reason is that **0% of misses are retrieval failures** (`rank-miss-decomp-outranked-n140`):
the answers are already in the candidate set and merely ranked below the cut. Nothing inside the library's
own arithmetic fixes that, which is why the seam exists.

> **READ THIS BEFORE TURNING IT ON. That is the SYNTHETIC corpus, and on the FIELD benchmarks a small local
> judge at the shipped defaults is net NEGATIVE.** On LoCoMo, n = 200, `gemma3:4b` at the shipped depth and
> combination costs **10.5 points** of evidence-hit against no judge; halving `VerificationDepth` makes it
> +1.0 and `VerdictCombination = Fuse` 0.0, against a PERFECT judge's +9.5 ceiling
> (`docs/memory-measurements.md` §5, `locomo-judge-4b-depth80-n200`, `locomo-judge-depth40-n200`,
> `locomo-judge-fuse-depth80-n200`).
>
> **So the seam's VALUE is real and this model does not earn it.** On the 19 calls of 200 where a verifier
> could possibly help, it ranked the deep evidence in its own top five **zero** times — its confidence tracks
> what the ranking already found.
>
> **The actionable rule, if you register one anyway:** halve `VerificationDepth` or set
> `VerdictCombination = Fuse`. The shipped depth factor of 4 was fitted against an ORACLE, for which depth is
> free because it never endorses junk; for a real judge depth is a PRECISION trade and the same model is
> level with no judge at 2×.
>
> **`Fuse` is insurance and it is priced at both ends** (`docs/memory-measurements.md` §5): it costs a
> PERFECT judge 2.0 points and saves a 4B one 10.5. So the shipped `Partition` is a bet that your judge is
> good — take it knowingly, and if you
> are running a small local model the odds are about 5:1 against you.

**Measured at the ANSWER, the layer a verifier repairs depends on the workload** (`docs/memory-measurements.md`
§5, `layers-locomo-lyntai-n200`, `layers-lme-ku-lyntai-haystack-n70`). On a SEARCH workload such as LoCoMo,
the shipped engine loses more at ranking than at retrieval or reading, and a reader answers far more often
with the evidence on the page, so a scoring verifier — the cross-encoder above — is aimed at the right layer;
registering the semantic seeds widens the candidate pool as well. On a REVISION workload such as LongMemEval's
knowledge-update class, the current fact is already on the page and the reader is what fails: spend on the
reader there, not on a verifier. Nor is "0% of misses are retrieval failures" a field fact — on LoCoMo some
questions never reach the candidate pool at all.

So the honest framing is not "the judge is an optimisation" but: *this engine's ranking is its weakest part,
and a judge is the only shipped mechanism aimed at repairing it* — with the field caveat above on whether a
given model actually does. Whether ~1.5 s and 3.3 GB is worth it is an application question, and it should
be answered knowing both numbers rather than the encouraging one.

#### Choosing the model — three criteria, in this order

Learned by measuring seven models on one machine (`docs/memory-measurements.md` §5). Every one of them is
a *disqualifier*, not a
preference: a model failing any of them is unsuitable however well it scores.

1. **NOT a reasoning model.** This seam fires once per recall, and chain-of-thought turns a ~10-token answer
   into hundreds. Measured: `qwen3:4b` 2,214 tokens/~30 s, `gemma4:12b` ~270 tokens/40–65 s, against
   `gemma3:4b`'s 11 tokens/~1.5 s. **It is not visible from the model card** — check for a `thinking` field
   in the response, because `gemma4:12b` reasons and does not say so anywhere obvious.
2. **Leaves the card room for its neighbours.** `nomic-embed-text` must stay resident if you use semantic
   memory, and your application has its own needs. A judge at 93% of VRAM makes every embedding recall
   thrash. Judge *headroom*, not size.
3. **Answers in the languages you store.** Three of the models tested pass English and fail elsewhere —
   `llama3.2:3b` misses the answer entirely in Japanese, `qwen2.5-vl:7b` returns an empty verdict.

`TextRequest.Reasoning = Suppress` is set by both policies already, so the library asks. Ollama's qwen-family
models reason regardless — asking is not the same as being obeyed.

**Over the OpenAI-shaped wire the ask needs your server's spelling**, because that schema has no field for it
and the library ships none (**D179**): set `HttpModelOptions.SuppressReasoningFields` on the judge's
registration to what your server and chat template take. Unset, a thinking-capable model reasons on every
verdict. For `llama-server` serving a Qwen3 template — an example, not a default — through the preset's
options action, which seeds `http://localhost:8080` before it runs:

```csharp
services.AddLyntai(b => b
    .AddLlamaProvider("llama", o =>
        o.SuppressReasoningFields = """{"chat_template_kwargs":{"enable_thinking":false}}""")
    .UseDefaultCandidates("llama")
    .AddMemoryEngine("project", e => e.UseGraph())
    .AddMemoryVerification());
```

Only calls asking `Suppress` carry the fields. A server that rejects one fails the call. With the judge's
backend as its ONLY candidate, the judge then leaves the ranking alone — the router logs the `Failed` verdict at
Information, and the judge logs it only at Debug, since it reads `Failed` as transient — so a value your server
rejects would look like no judge at all, were it not for the provider: the first call carrying the fields that
a server answers with a client error left `Failed` logs ONE Warning per registration, naming the option and
quoting the server. With a fallback list, the failure advances instead: the judge quietly runs on the next
candidate, which may be a paid one, and consecutive failures bench the host for its cooldown for every caller
(`LyntaiOptions.DeadHostThreshold`). Try the value against your server before relying on it.

#### It is a policy, so switching is one line

Everything above is a REGISTRATION, not a rebuild — the point of the seam table below. The judge is
`IMemoryVerificationPolicy`, singular, defaulting to none:

```csharp
// the model-free floor — the shipped default, nothing to write
services.AddLyntai(b => b.AddMemoryEngine("project", e => e.UseGraph()));

// a local judge: one call, one line
services.AddLyntai(b => b
    .AddOllamaProvider(baseUrl: "http://localhost:11434", model: "gemma3:4b")
    .UseDefaultCandidates("ollama")
    .AddMemoryEngine("project", e => e.UseGraph())
    .AddMemoryVerification(o => o.Model = "gemma3:4b"));
```

**A cross-encoder is the other shipped way to fill this seam, and on the field benchmark it is the one that
wins.** `AddMemoryScoringVerification` points the same seam at any backend producing `ProviderKinds.Score`
instead of at an instruct model: it scores `(query, candidate)` pairs and never generates, so it needs a
fraction of the memory and pays none of generation's latency. **That backend need not be a server** — a
`/v1/rerank` endpoint through `AddHttpProvider`, or `AddOnnxProvider` with `Produces = ProviderKinds.Score` running the model in process. **A small-window reranker behind `/v1/rerank` rejects the WHOLE call when one candidate outgrows its window**, so set `HttpModelOptions.MaxInputChars` on its registration — the pair window, query and candidate together — and an over-long candidate is scored as its best piece instead (**D177**). A sub-500 MB cross-encoder captured **6.0 of the 7.0 points**
a perfect judge offers on LoCoMo, where the 4B instruct judge *spends* 10.5 at the shipped depth — figures
and their limits in `docs/memory-measurements.md` §5, and both are ladder rungs rather than defaults, since
this seam still ships empty. **Set `EndorseCount` to your recall limit**: a fixed count keeps promotion a
refinement, and endorsing more than a page is what made the instruct judge replace the ranking instead.
**And set `ProviderId` the moment a SECOND backend produces that kind** (**D148**) — unset, the seam takes
whichever was registered first, which is registration order deciding what verifies memory and saying so
nowhere. A cross-encoder registered for a tool selector is enough to make that reachable.

**The instruct judge reads HEADLINES unless told otherwise** — the cheap default (**D108**), and the right
one while a headline is a truncation of its content. **If your application AUTHORS headlines** — a topic,
a title — the judge sees only the label and declines entries that do answer, so set
`LlmVerificationOptions.ContentChars` (`AddMemoryVerification(o => o.ContentChars = 400)`) to show it up to
that many characters of content instead (**D170**). That cost multiplies with `VerificationDepth`, and it is
unpriced on this policy: every judge figure above was taken on headline-length notes.

Because it is a policy rather than a mode, a consumer who disagrees with every judgement above implements
`IMemoryVerificationPolicy` themselves — a hosted reranker, a different model, a hand-written rule — and
registers it. The engine consults whatever is there and behaves identically when nothing is
(**fail-open**, `docs/memory-measurements.md` §5). `GraphMemoryOptions.VerificationFilters` then decides
whether a verdict merely reorders or also drops, and `VerificationDepth` how many candidates it sees.

### The seams you can replace

Every one is `IMemory<Domain>Policy` (**D47**), registered in DI; all but age, retention and salience can
also be passed per engine:

| domain | plural? | default |
|---|---|---|
| age (interference) | plural | `BurstDampenedAgePolicy` |
| retrievability (forgetting) | singular | `DsrRetrievability` |
| retention (modulation) | plural | `SalienceRetentionPolicy` |
| salience | plural | `StructuralSaliencePolicy` |
| ranking | singular | `ReciprocalRankFusionPolicy` |
| annotation | singular | none |
| verification | singular | none |
| traversal | singular | `KindWeightedTraversal.Default` (every kind but the write-order ones) |
| linking | plural | `SimilarityLinkingPolicy`, `SubjectLinkingPolicy`, `SequenceLinkingPolicy`, `ThreadLinkingPolicy` (inert until a key is set) |

Plural domains coexist and are combined by a **composition policy**; the engine composes nothing itself
(**D48**). To turn salience OFF, register `NeutralSaliencePolicy` BEFORE `AddLyntai` — registered after it, it sits
beside the shipped default and building the engine throws, naming it. **Registering nothing takes the shipped
default instead**, which is the one trap in this table.

#### Age: what counts as time passing

An entry ages by INTERFERENCE — what happened since it was last used — and the age policy says what counts:

| policy | an entry ages by | choose it when |
|---|---|---|
| `PerWriteAgePolicy` | one per write to the engine | every write is roughly one fact |
| `ContentSizeAgePolicy` | the characters written (200 to a unit by default) | a long document should crowd harder than a note |
| `ElapsedAgePolicy` | real days | "untouched for three months" is meaningful — a project memory. It gives up rarely-used-decays-slowly: an idle memory still ages |
| `BurstDampenedAgePolicy` (the default) | a wrapped policy, damped inside a burst | always, around a count or volume clock |

**The default is `BurstDampenedAgePolicy` over `PerWriteAgePolicy`**, and the damping is what makes ingest
safe: the n-th write inside a five-second window crowds by `1/n` and is encoded at `1/√n` of the usual
half-life, so 200 rapid writes advance the position by about 6 rather than 200, and a skimmed document fades
faster than a note written in a quiet moment. **Registering any `IMemoryAgePolicy` replaces the default
outright**, so wrap a count or volume clock yourself; `ElapsedAgePolicy` needs no wrapper, because elapsed
time is self-limiting:

```csharp
services.AddSingleton<IMemoryAgePolicy>(new BurstDampenedAgePolicy(new ContentSizeAgePolicy()));
```

Age is plural: several registered policies are summed by `SummedAgeCompositionPolicy`, and at most one may be
`Accumulating` (only `BurstDampenedAgePolicy` is), or composition throws. Summing policies of different units
is well-defined but only meaningful if `Stability` and `EdgeHalfLife` are chosen against the combined scale.

#### Ranking: one policy per engine, and a per-call override

**The default, `ReciprocalRankFusionPolicy`, fuses by RANK POSITION** — `Σ w / (K + rank)` over
retrievability, salience, hop, diagnosticity and each matching source's relevance — so no signal's raw scale
can drown another (**D49**, **D82**). Salience and diagnosticity ship at weight `0`, so at the defaults only
relevance, retrievability and hop vote. `MultiplicativeRankingPolicy`, a product of the same factors, ships
beside it and is one line away: `UseGraph(ranking: new MultiplicativeRankingPolicy())` for one engine, or
`services.AddSingleton<IMemoryRankingPolicy>(new MultiplicativeRankingPolicy())` for every engine that names
none. **`CompositeRankingPolicy(primary, secondary)` blends two whole policies the same way** — by each one's
rank position, never its raw score, because a score means nothing outside the policy that produced it; a
candidate one member drops ranks worst for that member rather than disappearing.

**Over a small candidate pool, fusion counts the channels that matched before it reads any channel's order.** One
channel's whole order over `n` candidates is worth at most `w/(K+1) − w/(K+n)`, and one more channel matching a
candidate adds about `w/K`: at the default `K = 60` over seven candidates, about 0.0015 against 0.016. So a channel's
own ranking only breaks ties among candidates the same channels matched, and a weight per channel would have to sit
near 0 to matter — which is leaving the channel out of that engine (*Choose which channels an engine seeds from*, §9;
**D381**).

An engine can also expose alternates by NAME, for one call to pick:

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .AddMemoryEngine("project", e => e.UseGraph(namedRankingPolicies: new Dictionary<string, IMemoryRankingPolicy>
    {
        ["multiplicative"] = new MultiplicativeRankingPolicy(),
        ["blend"] = new CompositeRankingPolicy(new ReciprocalRankFusionPolicy(), new MultiplicativeRankingPolicy()),
    })));

var recall = await engine.RecallAsync(
    new MemoryQuery("project", Query: "deploy pipeline", RankingPolicyName: "blend"));
```

The name is scoped to the engine that registered it, and **an unknown name throws `KeyNotFoundException`**
rather than falling back, so a typo fails where it was made, **through a blend and `MemoryWalk` too**: a
member's `KeyNotFoundException` or `ArgumentException` is the caller's mistake and propagates, where any other
member failure is logged and the blend goes on. A name is therefore registered on every graph member of a blend
that is asked for it. Engines with no ranking concept (lexical, semantic, curated) ignore the field.

## 7. Things that will surprise you

Each of these cost a real measurement to find.

- **A small-limit recall can return fewer ordinary hits than you expect.** Authoritative facts take slots
  *within* the limit. That is objective (1) working, not a bug (**D56**).
- **Registering an empty policy collection does not disable a seam** — it takes the shipped default.
- **A write goes to ONE member of a blend** — the first that can hold its grade. So `UseGraph().UseSemantic()`
  leaves the semantic store permanently empty, because the graph supports both grades and takes everything.
  `FanOutWrites()` sends the write to every capable member; a member no write can reach is reported at
  startup, and `StrictWiring()` makes that a failure rather than a log line (**D85**).
- **`IMemoryVerificationPolicy` and `IMemoryAnnotationPolicy` are consulted by a GRAPH member only.**
  Registered onto a blend with none, they never run — and a recall then reports `Answered = null`, which is
  exactly what it reports with nothing registered at all. The wiring check reports that too
  (`MemoryWiringProblem.VerificationUnconsulted`, `AnnotationUnconsulted`).
- **A recall with no scope searches every scope of the task** (**D86**), for semantic memory as much as for
  the rest. Through 3.0.0 the semantic member returned nothing there, so a consumer treating scope as an
  optional filter got no semantic recall on its ordinary path. It needs an `IListableVectorStore` underneath;
  all three shipped stores are one. The graph engine's own semantic SEEDING had the identical defect one
  layer down and was fixed after an adopter measured it — one engine had held two answers to "unscoped",
  because its lexical half spanned scopes and its semantic half did not.
- **Registering an embedder does not switch semantic RECALL on.** It switches semantic WRITES on: novelty and
  similarity linking run, every write is embedded, and the semantic seed source still is not registered by
  default (`AddMemorySemanticSeeds`), so no recall reads any of it. That gap is now reported at wiring time
  (**D85**) — but the shape is worth knowing, since the bill arrives per write and the benefit does not
  arrive at all until you register the source.
- **The review log records every returned associative entry, not every reinforced one.** A judge-rejected entry is
  logged with `Verified = false` and never touched, which is what lets the log contain failures at all. An
  authoritative entry is neither logged nor reinforced, since its retrievability is fixed at `1`.
  `null` (no verifier ran) and `false` (judged irrelevant) are **not** interchangeable.
- **`VerificationFilters: false` does NOT mean the verdict leaves the results alone.** Off — the default,
  and what the option's own docs recommend — a verdict still **promotes** every endorsed candidate to the
  front, before the caller's limit is applied and over a candidate set `VerificationDepth` deep, so it
  reorders the page and can pull onto it an answer that never fitted. `VerificationFilters` adds
  *removal*; it is not the switch that makes a judge visible.
  <br>Corollary, because an adopter reached the opposite conclusion from a real measurement: **a judge that
  changes nothing is a fact about your corpus, not about the wiring.** Endorsing the entries that already
  lead *is* agreement with the ranker, and the page is then identical. Both wrong readings — "a verdict
  never reaches the ranking" and "verification always reorders" — are reachable from the code, so all three
  behaviours are pinned in `MemoryVerificationOrderingTests`.
- **A recall MUTATES, so an A/B over it must be paired and counterbalanced.** It reinforces what it returns
  and links those entries together; run one arm to completion and then the other and you have compared a
  cold graph against one the first arm warmed. Ask each query under both arms back to back with the order
  alternating. The bias is silent and lands on whichever arm ran second.
- **An embedder alone does not give you semantic recall**, and **registering the semantic seed source alone
  does not either.** It is what consults the vector store at query time, and it is not registered by
  default. Registered, it makes a paraphrase *reachable* — but **no shipped ranking configuration that keeps the
  age vote will spend a slot on it**: measured against RRF's defaults, an 8× relevance weight, `K = 1`, both
  together, and `MultiplicativeRankingPolicy`, the paraphrase is outranked by recent unrelated material in every one.
  <br>Every one of those keeps retrievability voting. With the age vote off (*Search an archive that does not age*,
  §9) the channel's candidates compete on relevance alone, and on a real record set the page then beat the plain
  keyword store's on every question kind with one embedder and on three with the other (`docs/memory-measurements.md`
  §5, `corpus-hit-embedder`).
  **`SemanticSeedOptions.K` is useful in combination with `AddMemoryVerification`** — seeding widens the
  candidate set, the judge is what promotes from it. Pinned by `SemanticSeedProbeTests`, which asserts the
  negative for all five configurations so a future ranking change forces this claim to be re-read.
- **A default recall reads the facts valid NOW, and an entry that has ended is not buried — it is out of the
  reading.** Burial is a rank (§4), and an outranked entry can still surface under another query; an ended one
  leaves every `Current` and `AsOf` reading it does not cover and returns only under `Validity = History` or by
  reference. For an entry nothing timed this changes nothing, so the surprise is reachable only by a write that
  stated valid time. **It is also not a deletion**: `CountAsync` still counts it, and `PruneAsync` leaves it. An entry
  that states an end (a successor, a `ValidTo`, an end with a reason) is history whether or not the instant has come, on
  every store, and a recall of it under `History` or an expansion by reference does not reinforce it. Only
  `ForgetAsync` removes it.
- **A model-extracted PROFILE beside the raw exchange is REFUTED, on valid time as well** — so the recommendation
  stays: write the raw exchange, and where the application KNOWS which entry a new one replaces, say so with
  `Supersedes`. A write supersedes only an entry it names, and a model asked to file each fact under an attribute
  key named the revised value's key the same way in 25% of questions on a haystack and 66% on the oracle, so most
  revisions superseded nothing. On the haystack the profile gained 5.7 points over the raw page (p = 0.289), the
  same facts without valid time did as well, and it cost 47 model calls a question where the raw path makes none
  (`docs/memory-measurements.md` §5, `profile-valid-time-haystack-4b`). The identity of an attribute is the
  caller's knowledge; the engine will not take it from a model's key.
- **`Stability` has exactly one meaning**: the position delta at which retrievability is `0.5`. FSRS anchors
  at 90%; adopting that convention would silently reinterpret every stored value, so a contract fact makes
  it unshippable.
- **Two-character CJK words produce no index terms** — below the trigram floor, which is the deliberate
  signal to fall back to a substring scan.
- **`MemoryGrade.Inherit` on a re-remember inherits from the ENTRY, not from the engine's role.** Writing a
  fact again without naming a grade keeps whatever grade it already had. Naming one — including naming
  `Associative` — applies it, so promotion and deliberate demotion both still work.
  <br>**Through 3.1.0 this demoted instead**, silently: `Inherit` resolved to the engine's role before the
  store saw it, so "said nothing" and "said Associative" were the same value, and refreshing an
  authoritative fact lost decay-immunity, prune-immunity, its reserved recall slot and untruncated content.
  If you added a defensive "always restate the grade" to work around it, it is now belt-and-braces rather
  than load-bearing — and harmless to keep.
- **A re-remember applies several update rules to the fields around the content**, and they are worth
  knowing together. **The rule for everything you supply is the same: say it and it lands, leave it out and
  what is stored survives.** `Headline` and `Grade` are overwritten only when you NAME one; `Metadata` and
  `Signals` (and salience) keep what is stored when you supply nothing or an EMPTY bag, so an empty bag cannot
clear one, and REPLACE it wholesale when you supply a non-empty one —
  unless the write sets `MemoryWrite.KeepStoredGrade` or `KeepStoredMetadata`, when a stated grade or bag lands on a new
  entry only (**D361**, **D372**);
  `Difficulty` changes only when the signals bag names one; and `Stability`, `provenance_retrievability` and
  `CreatedAt` are never revisited — stability is what the retention policy has learned, and a re-remember is
  not a review.
  <br>**Replace, not merge**, for both bags: keys you do not restate are gone. Merging would make removing a
  key impossible. Through 3.1.0 `Metadata` was write-once instead — a correction was silently ignored
  (**D91**).
- **`Metadata` comes BACK on `MemoryItem`, and `null` is a statement about the ENGINE.** Graph and curated
  engines round-trip whatever you wrote; lexical and semantic return `null`, because `MemoryEntry` and a
  vector hit have nowhere to keep it. So `null` means *this engine does not carry metadata*, never *the caller
  wrote none* — the two are not distinguishable here, and if you need them apart, write a sentinel key.
  **A recall and an expansion answer alike**, including the entry an expansion was asked for.
  Through 3.1.0 it was write-only: stored, returned by the store, and dropped at all three of the projections
  onto `MemoryItem` (**D93**).
  <br>It stays a `string→string` bag deliberately rather than becoming a typed kind. A kind is your
  vocabulary, and Core stays neutral of it.
- **`taskKey` isolates every READ, and `LinkAsync` is the one way across.** No recall, expansion, subject
  seed, semantic seed, prune or forget crosses a task — pinned on every backend
  (`MemoryGraphStoreContract.No_read_crosses_a_task_key`, `No_removal_crosses_a_task_key`) and end to end
  (`MemoryTaskIsolationTests`). The engine never links across tasks by itself either: recalled-together edges link
  what one task-scoped recall returned, similarity links inside a per-task-and-scope vector collection, and
  subject linking looks up the write's own task.
  <br>**A cross-task link is REFUSED** (**D92**): `ILinkableMemory.LinkAsync` throws rather than writing
  an edge between two tasks, and traversal is scoped to the task besides — so an edge a pre-D92
  database already holds is never walked either. If you were relying on cross-task links, keep the
  association in your own data; two facts that belong together belong in one task.
- **A `MemoryRef` names ONE engine.** Expanding a reference another engine issued returns nothing, and
  linking across engines throws `ArgumentException`: an id means a node only in the store that wrote it, so
  honouring a foreign one would expand or link whichever local node happens to share the number.
- **Scale is measured, and a default recall is WRITER-BOUND.** `memory-scale` (1k / 10k / 100k, SQLite):
  write throughput does not degrade with size, recall grows sub-linearly, and concurrency buys a default
  recall nothing because it ends in a write-back — read `ReinforceOn = None` as a concurrency knob, and
  `ReinforceOn = None`, `CoRecallCap = 0`, `LogReviews = false` together as roughly halving a recall.
  Pure reads scale only once SQLite's allocation statistics are off (`SqliteRuntime.DisableMemoryStatistics`,
  **D107**), which Lyntai does not do for you because the setting is process-wide. Figures, repeats and the
  refuted explanations: `docs/memory-measurements.md` §5, `scale-graph-sqlite-sequential` and its neighbours.

- **On a large archive that does not age, the shipped ranking spends relevance on recency, and a WIDER pool
  makes it worse.** 11,112 chunks of real records, model-free (`memory-corpus`; `docs/memory-measurements.md`
  §5, `corpus-ranking-archive`, `corpus-pool-width`): on one question kind the answer was among the 40 candidates
  for 73% of questions and on the page for 26% under the default ranking, against 45% with relevance alone, and
  the oldest fifth of the archive was found 23% of the time against 59% for the newest. Raising
  `CandidateMultiplier` to 100 took the candidates from 45–97% to 86–100% and the page DOWN from 22–88% to 8–69%,
  because every candidate casts a retrievability vote and the votes of the unrelated recent ones outweigh a
  relevant old one.
  That is the design working — decay is the engine's point — on a corpus where age carries no signal. The recipe
  is *Search an archive that does not age*, below; the age weight stays on where recency IS evidence
  (`docs/memory-measurements.md` §5, `layers-lme-ku-lyntai-haystack-n70`).
- **A decision that amends another does not END it, and `Supersedes` cannot say so.** In the same records the
  amending text states the CHANGED rule and shares few words with the text it amends, so a query for the old
  topic returns the old text (the amender above the original in 4–17% of those questions on every engine and
  embedder tier measured). Writing each amender as superseding what it names ended whole documents that were
  only partly replaced and cut recall of an amendment's own claim from 66% to 14%
  (`corpus-amendments-supersession`): what ends is a CLAIM, which the caller knows and the engine cannot read
  off a link. Register supersession per claim, or not at all. An entry also has ONE successor, so a document
  amended twice throws on the second `Supersedes` that names it.
- **The keyword store keeps 500 entries a scope by default**, evicting FIFO, so a corpus past that quietly
  loses its oldest records (hit@10 of 0–8% on 11,112 chunks). It is documented on
  `LyntaiOptions.MemoryEviction`; a corpus-sized store sets `MemoryEvictionPolicy.Manual`. A cap no scope
  reaches costs what `Manual` does (`corpus-cap-evict-before-after`: 11,163 writes took 111 s at
  `CountCap(int.MaxValue)` against 114 s), and a scope AT its cap pays for the delete of one entry per write,
  about 5 ms of the 5.6 ms an eviction took there.

### What is not measured

- **Scale beyond cost, outside one corpus.** Recall QUALITY at scale is measured on ONE real record set,
  English, in three record shapes (`memory-corpus`); Postgres, a model in the loop and any other language or
  record shape are not.
- **Salience's admission priority on its OWN.** It is live at the defaults and has been priced only by
  difference: against a genuine off arm it nearly cancels retention's miss cost (`docs/memory-measurements.md`
  §5, `salience-novelty-nw15-true-off`).
- **Real-world recall quality, beyond one record set.** The sweep corpus defines relevance lexically and is
  synthetic throughout; `memory-corpus` is the one real measurement, and says what it is (above).
- **Parameter fitting.** Every `DsrOptions` constant is either FSRS's published default — fitted against an
  external corpus — or marked unmeasured in its own XML doc; none is fitted against this library's own reviews — **with one exception, `ReinforceGain`, which 3.0 moved
  to `0` on a measurement taken here** (§6's Learning table, **D54**). The review log can now carry real
  outcomes, so the blocker is a deployment's data rather than a design question.
- **Abugida end-to-end recall.** Those scripts are measured for tokenizer discrimination only.

## 9. Recipes

Task-first, in the order you meet them. Every block here is compiled by `node devtools/dev.mjs
check-samples`, so a signature that drifts fails the build rather than misleading a reader.

### Store something and get it back

`RememberAsync` returns a `MemoryWriteResult`: its `Reference` is the handle you use to expand or link later,
and its `Ran` names the tiers that took the write (see *Know whether a write kept its vector*, below). Recall
returns **headlines**, not full text; that is what makes the first load cheap.

```csharp
await engine.RememberAsync(new MemoryWrite("project", "backend", "the deploy gate is dev.mjs verify"));

var recall = await engine.RecallAsync(new MemoryQuery("project", "backend", "deploy", Limit: 5));
foreach (var item in recall.Items)
    Console.WriteLine($"{item.Headline}  (r={item.Retrievability:F2}, ref={item.Reference.Id})");
```

`TaskKey` and `Scope` are the two-level namespace: a write names both, and everything is stored within a
`(taskKey, scope)` pair. A recall naming no scope (`null`) searches every scope of the task (§7).

### Know whether a write kept its vector — and its subjects

A write's `Ran` is the write side of a recall's `Ran` (**D175**): each flag says a tier of that kind took THIS
write, so an entry stored without its vector — the embedder down, the vector store refusing it — is visible
rather than silent. A rebuild that must not count such a write as done checks the flag its engine kind owes,
with `HasFlag`, since flags may be added:

- **Graph** — `Similarity` when this write's vector was indexed, even if its neighbour search failed and
  nothing was linked. With `GraphMemoryOptions.SimilarityK` at zero nothing is embedded, so no write
  carries it, while a recall still reports it (there it means enrichment is wired). **`Annotation`** when the
  annotator answered for this write — with subjects or with none — and what it answered was recorded; absent
  when no annotator is wired, when it threw or answered `MemoryAnnotation.Unanswered` (the shipped one does on
  a refused call, an empty or unparseable reply and a timeout), or when the subject index refused the write,
  since the entry is then stored without its subjects for good. An annotator of your own returns
  `MemoryAnnotation.None` only for a fact about nothing: returned on a failure, it sets the flag. A recall
  reports it when an annotator is wired.
- **Semantic** — `Semantic`, which already means the vector exists (the store throws on a failed embed), and
  never `Similarity`. Over the shipped `SemanticMemory`, a BLANK write stores nothing and reports `None`, so a
  rebuild skips it rather than waiting on it.
- **Composite** — the union across the members it wrote. A graph and a semantic member cannot hide each
  other's miss, since each owes its own flag, but of two GRAPH members, one indexed and one not, the union
  still reads `Similarity`. Write through the member (`"<engine>/<member>"`, which `IMemoryEngineFactory`
  resolves by hierarchical name) to see its own result.

A graph write embeds BEFORE it annotates, so a rebuild that retries every write lacking `Similarity` can set
`GraphMemoryOptions.SkipAnnotationWithoutVector`: a write owed a vector that did not get one then skips its
annotation and carries neither flag, and the retry that keeps the vector annotates once. Without it, every
write made while the embedder is down pays an annotation call that its retry pays again.

`Ran` covers the storage tiers, the vector index and the annotation and nothing else; a storage tier that fails
throws rather than going missing. The graph engine's similarity links and salience are best-effort, logged,
and not reported — the stored node's `GraphNode.ProvenanceSalience` names the policies
behind its STORED signals, which a later write whose policies all decline leaves as they were.

### Search an archive that does not age

The shipped engine is built for material whose recency is evidence: what was said last is more likely to matter,
and what nothing has touched fades. A reference archive — decisions, a fix log, finished tasks — is the opposite,
since an entry's age says nothing about whether it answers the question, and on 11,112 such chunks the default
ranking let the unrelated recent candidates outvote the relevant old ones (`docs/memory-measurements.md` §5,
`corpus-ranking-archive`). Switch the age vote off, and stop a recall from reinforcing what it returns:

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("archive.db")
    .AddMemoryEngine("archive", e => e.UseGraph(
        new GraphMemoryOptions
        {
            ReinforceOn = MemoryReinforcementActs.None,
            CoRecallCap = 0,
            LogReviews = false,
        },
        ranking: new ReciprocalRankFusionPolicy(new ReciprocalRankFusionOptions
        {
            RetrievabilityWeight = 0,
            HopWeight = 0,
        }))));
```

The page then follows the lexical ranking it is seeded from, which on that archive is within six points of the
plain keyword store's on every question kind and, with `AddMemorySemanticSeeds` and a local embedder, above it on
all six kinds by 2 to 15 points with one of the two embedders measured and on three with the other
(`corpus-hit-embedder`). **Leave `CandidateMultiplier`
alone**: under the default ranking a wider pool lowers recall of the page (§7), and with the age vote off it buys
nothing the seed's own ordering did not already give. Nothing is buried or deleted either way — this changes what
a recall RANKS, not what is kept. It is a measured recipe for one kind of corpus, not a new default: where recency
is evidence, keep the shipped weights.

### Find an entry by its identifier

A history archive is asked by NAME as often as by meaning: *what did D123 decide*, *what became of row ABC1d*. The text
channel matches by substring and ranks by how often the query's words recur, so `D123` also fetches `D1234`, and a long
entry that cites it outranks the short one about it. The identifier channel reads each identifier-shaped word of the query
alone and puts the entries that hold it **whole and in the same case** ahead of every other (**D377**):

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("history.db")
    .AddMemoryEngine("history", e => e.UseGraph())
    .AddMemoryIdentifierSeeds());

var named = await engine.RecallAsync(new MemoryQuery("history", Query: "what did D123 decide about storage"));
```

An identifier-shaped word mixes letters and digits (`D123`, `ABC1d`, `ISSUE-42`, `v3.5.3`), joins words with an underscore, has an
inner capital (`GraphMemoryEngine`) or is a dotted name (`Type.Member`, `README.md`). A bare number or a plain word is not one, and a query
with none makes no read. Among the entries that hold it, the one whose headline does leads, then the one that holds it most
often, then the shorter; the rest keep the ranking policy's order. **It is opt-in** because each identifier costs a store
read (`IdentifierSeedOptions.MaxIdentifiers`, 8), and `Pin = false` leaves it as one more rank-fusion vote, which measured
too weak: the entry that tops the text ranking and cites the identifier once stays first.

**`IdentifierSeedOptions.Probe` (200) is how many of the store's matches for one identifier are read before the whole-word test.** The
store matches by substring, so a short identifier that prefixes many others (`D1` against `D10` to `D19`) can fill a narrower window with
entries the test then drops; raise it for such a corpus.

### Read an entry by its passage, and tell a strong hit from a weak one

`MemoryDetail.Matching` returns the passage of the content that matched instead of the content, so an entry of any length costs about
`SpanChars` (400) beside its headline, and the character budget prices it so (**D379**). `MemoryItem.Score` says how much of the query
the entry covers (**D378**):

```csharp
var passages = await engine.RecallAsync(
    new MemoryQuery("history", Query: "ABC1d migrated", Detail: MemoryDetail.Matching) { SpanChars = 300 });
foreach (var item in passages.Items)
    Console.WriteLine($"{item.Score:P0} {item.Headline}: {item.Span?.Text}");
```

`Span` carries its `Start` in the content and the content's `ContentLength`, so a caller knows how much of the entry it is not reading
and can expand for the rest. It is null when the content holds none of the query's words (a match in the headline, by meaning or by a
link) and for an expansion; **an authoritative entry still comes back whole**, because it is never returned truncated. Only a graph
engine fills it.

**`Score` is not `Relevance`.** `Relevance` is source-specific and comparable only within one recall from one engine: a graph engine
passes its store's normalized rank position through, and an engine that ranks by recency reports 1. `Score` is 1 for an entry holding every
distinctive word of the query and 0 for one holding none, and a word counts by how rare it is among the entries the recall
considered, so `what` and `did` do not make a weak hit strong. An identifier counts only whole and in the same case. It is
lexical: a paraphrase found by an embedding reads low, and a high score is coverage, not an answer; its cosine is on the explained
candidate's rank (*Know when the memory has nothing useful*). **The library fixes no threshold** — look at your own recalls to choose
one; `MemoryRecall.Answered` is the judged signal.

### Keep entries short

A long entry dilutes its own ranking and costs its length wherever it is read whole. `GraphMemoryOptions.MaxContentChars` makes a write
past it throw before anything is stored, embedded or annotated, and `MemoryChunks.Split` cuts the text into parts that each fit, after a blank
line, a line break, a sentence or a space (**D380**). The host writes the parts, because it knows their headlines and which one a
supersession ends; the engine does not split for it, since a write has one `Reference`:

<!-- compile-given: string longText = null!; string title = null!; -->
```csharp
foreach (var part in MemoryChunks.Split(longText, maxChars: 4000))
    await engine.RememberAsync(new MemoryWrite("history", "log", part, Headline: title));
```

### Keep a fact exactly, forever

An `Authoritative` entry never decays, is never truncated, is never removed by `PruneAsync` at any floor, and
takes a reserved slot inside a recall's limit. Use it for things that would be wrong to forget — identifiers,
rules, stable preferences.

```csharp
await engine.RememberAsync(new MemoryWrite("project", "backend",
    "the production database is db-prod-2 in eu-west-1",
    Grade: MemoryGrade.Authoritative));
```

Everything else defaults to `Associative` (unless an annotator opted into `LlmAnnotationOptions.SuggestGrade` and advises
otherwise on a write that states none): it decays, competes, and can be buried. **That two-tier split is
the design** — §3 objective (1) applies only to the first tier.

### Say when a fact held, and what it replaced

A fact that used to be true is not a fact that decayed: "the client lives in Paris" stops being the answer the day
the client moves, however recently it was recalled, and decay cannot know that. **Valid time** is a writer's
statement of WHEN a fact held in the world — a different axis from when the engine learned it (`CreatedAt`) and
from how well it is remembered. `MemoryWrite` states it; nothing else does, and nothing infers it.

```csharp
var paris = (await engine.RememberAsync(new MemoryWrite("project", "people", "the client lives in Paris")
    { ValidFrom = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) })).Reference;

// Berlin says it REPLACES Paris, so Paris ends where Berlin starts
await engine.RememberAsync(new MemoryWrite("project", "people", "the client lives in Berlin")
    { ValidFrom = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), Supersedes = [paris] });

var now = await engine.RecallAsync(new MemoryQuery("project", "people", "client lives"));            // Berlin
var then = await engine.RecallAsync(new MemoryQuery("project", "people", "client lives")
    { Validity = MemoryValidityReading.AsOf(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)) });   // Paris
var ledger = await engine.RecallAsync(new MemoryQuery("project", "people", "client lives")
    { Validity = MemoryValidityReading.History });                                                       // both
```

**An interval is half-open and a null bound is unbounded.** An entry is valid AT `ValidFrom` and not valid AT its
end, which is the earlier of `ValidTo` and the instant a successor took over; no bound at all is valid at every
instant. So every entry written before valid time existed — and every write that states none — is untimed, and
reads exactly as it always did under every reading. A stated `ValidTo` before `ValidFrom` throws.

**There are three readings, and the default is the current one.** `MemoryQuery.Validity` is `Current` (valid now,
by the engine's clock — what a default recall now does, so an ended entry leaves it), `AsOf(instant)` or `History`
(every entry, each carrying its `MemoryItem.Validity` so a caller can tell). It is a FILTER on what was stated,
never a resolver: two entries valid at one instant are both returned, and the engine does not decide which is true.
It is applied to the PAGE after candidates are gathered, so an ended entry is still walked through — what it links
to is reached as it always was — and a scope dense in ended entries can return fewer than `Limit`, never an ended
one. **Gathering widens where ended entries fill the window**: a seed source that filled its window while the reading
dropped some of what it returned is asked again with a window four times larger, up to `WidenedCandidateLimit`, and the
candidates are ranked among the entries the reading admits. So a scope's current entries come back as they would with no
ended ones in it, until the ended entries matching the query outnumber that bound (`ended-entries-crowd-page-n4`, then
`ended-entries-widened-n4` in `docs/memory-measurements.md` §5). `Explain` reports what the reading left out as `MemoryCandidateOutcome.OutsideValidity`. A walk passes its
query's reading into every expansion, and an expansion always returns the entry it was asked for, ended or not:
asking for it by reference is how history is read.

**To supersede is to END, never to delete.** `Supersedes` names entries of this engine in this write's task; each
takes the successor's start as its end and records who ended it. A write that supersedes and states no
`ValidFrom` starts when it is written, and repeating that write moves nothing. The ended entry keeps its text,
metadata, decay state and links: the end itself buries nothing (its retrievability is whatever it was), reinforces
nothing and deletes nothing, and neither does a later read of it: a `PruneAsync` leaves it and a `History` recall or an
expansion by reference does not reinforce it. `ForgetAsync` removes it as it removes anything. **An entry has one successor**: naming
one another entry already ended throws `InvalidOperationException` before anything is written — supersede the
newer entry instead, or bound the older with `ValidTo`. A successor that was later forgotten does not reopen what it
ended, and a new write may then take over. **An entry cannot be superseded before it began**: a stated start earlier
than the entry's own throws `ArgumentException` before anything is written, and an unstated one that turns out
earlier throws `InvalidOperationException` with the successor stored and nothing ended. **A restated claim never succeeds
through an ended entry**: a write whose content is an entry that has ended by its start — a status that flips open, closed, open restates
the first entry — lands on that entry, ends nothing and throws `InvalidOperationException`; `SupersedeAsync` and the gate
refuse it too, so the entry it would have ended stays current. State the claim in other words. What the engine will not do
is guess: near-identical text is never a supersession, and an entry nobody named stays valid.

**Valid time is the world's clock, so a late write may name an earlier instant.** A fact learned in April that held
from February is written with `ValidFrom` in February; where that overlaps an entry written earlier, both are valid
at the overlap and both are returned — a conflict is shown, never hidden. A re-remember of identical content
replaces a bound the write states and keeps one it does not (D91), so a corrected start lands and a bare refresh
changes nothing. **An entry an end recorded keeps its bounds whatever a write states**: its content is its identity, so a
restated claim lands on that entry and never reopens it.

**An engine that cannot hold valid time refuses it.** A write that states any throws `NotSupportedException` on a
lexical, semantic or curated engine, and on a graph engine whose store does not implement
`ITemporalMemoryGraphStore` (all four shipped stores do): storing it without would return an ended fact as current.
`ITemporalMemory.HoldsValidity` says which. A blend routes such a write to the first member that holds it and
refuses where none does, and a fan-out that includes a member that cannot refuses before writing anywhere. A write
that supersedes goes to the one member that owns the entries it names, whatever the routing, and to no other. Reads
need no refusal: an engine that holds none has only untimed entries, which every reading admits.

A rendered memory says when it held — `- the client lives in Paris (valid from 2026-01-01 until 2026-03-01,
superseded)` — so a prompt built from a `History` recall never presents an ended fact as current, and the memory
tools report `validFrom`, `validTo`, `supersededAt`, `supersededBy` and `endedReason` on an entry that has them. An
untimed entry renders exactly as before.

**To see what a write may update before confirming it, call `IMemoryCandidates.FindUpdatesAsync(write, limit)`** (the graph
engine and a blend implement it; the default limit is 10, because the lexical basis put the true predecessor in the first four for 54% of measured pairs and in the first ten for 89%). It returns the live entries of the write's own task and scope,
other than the write, each with the `MemoryUpdateBasis` that found it — `Lexical` (the store's own match over the write's
words, which admits any shared token of three characters or more, so a common word brings noise) or `Similarity` (needs an
embedder and a vector index; one that fails leaves the lexical list). It reads only: nothing is superseded, ended, linked or
reinforced, and an ended entry, another scope or another task never appears. Each candidate is a
`MemoryUpdateCandidate(Item, Basis)` whose `Item` is a `MemoryItem`, so its `Reference` and `Revision` are what `Supersedes` or
`EndAsync` take. **A list the writer reads demotes nothing**: the
writer confirms (D239).

**To have a host re-check a stored fact, write it with `MemoryWrite.Recheck` and record what the check concluded** — `Recheck` is an
opaque text of at most `MemoryLimits.MaxRecheckChars` that the library never reads and never runs (a re-remember that names none keeps the
stored one). `IConfirmableMemory.DueAsync(taskKey, scope, notConfirmedSince, limit)` returns the live entries that carry one and were last
confirmed before the instant or never, never-confirmed first, each with its `Recheck` and `Revision`; the host runs its check and calls
`ConfirmAsync(taskKey, entry, outcome, at, note, expectedRevision)`. **`Held` stamps `ConfirmedAt`** (never backwards; nothing else moves, so
it is not a reinforcement). **`Failed` means the host confirmed the named claim no longer holds**: the entry ends at the confirmation instant,
never an earlier one, with the required `note` as its reason, and reads back under `History`. **A run that did not finish — a timeout,
missing access, an ambiguous answer — is reported by calling nothing**: the library records no state for it, the entry stays exactly as it was
and stays due. Passing the `expectedRevision` the due read returned makes either apply only if the entry is unchanged, otherwise
`Changed` with the revision found. **A due sweep is eventual repair, not proof of currency at presentation**: a caller presenting cached
material as current checks the revision then. A store that cannot hold a re-check refuses the write rather than drop it
(`IConfirmableMemoryGraphStore`, which all four shipped stores implement).

**To let a person, a check or a model-with-a-measured-bound confirm an agent's supersession or end, register an
`IMemoryChangeApprover` (`AddMemoryChangeApprover`) and put proposals through `MemoryChangeGate`** — `EndAsync(engine, task,
entry, revision, reason, evidence)` and `SupersedeAsync(engine, write, targets, reason, evidence)`, each target carrying the
`MemoryItem.Revision` the proposer read. **The library ships no approver that approves by itself** (D241): with none registered
nothing ends (`MemoryChangeStatus.NoApprover`), and a supersession's successor is stored live and unlinked, since an observation
is not a confirmation. Every approver must approve, the first refusal decides, and one that throws or answers null refuses.
**The approver is shown what applies**: beside the targets, claim, reason and evidence, `MemoryChangeRequest` carries the
`Successor` each target would be ended by, the `At` the proposer stated and, for a supersession, the successor's whole `Write`
(scope, headline, validity, metadata). **What the engine would refuse is refused before any approver is asked**
(`MemoryChangeStatus.Refused`): a successor whose content is an entry that has ended, and an instant before a target began —
both read through the engine's view, which moves nothing, so an engine without one is left to its own `EndAsync` after approval. An
approval applies through `EndAsync` with that revision, so an entry rewritten after it was read changes nothing and returns
`Changed` with the revision found (`MemoryChangeResult.Revisions`) — read again, propose again; the guard is never dropped. A
reference the engine did not issue for this task is `Refused` in words the proposer can act on, and a retried supersession finds
the same successor.

**To say that two live entries may disagree, state it when you write** — `MemoryWrite.Disputes` (this entry says another's claim is
wrong or in doubt) and `MemoryWrite.Amends` (it corrects or extends one claim of another and leaves the rest standing) — **or after
it** with `IRelatableMemory.RelateAsync(taskKey, from, to, relation)`. Neither ends anything: both entries stay current, which is
the point of `Amends` (ending a whole entry for one amended claim cost 66% to 14% in §7). Both ends must be valid now, of this
engine and task, and not the write itself; a store that cannot read a typed link (`ITypedLinkMemoryGraphStore`, which all four
shipped stores implement) refuses rather than record what it could not show. A recall returns `MemoryItem.Relations` on an entry
**only where the other end is in the same reading**, so a relation whose other end has ended, or fell off the page, is not
reported; the memory tools and a rendered memory say it in fixed words as an assertion by the entry that made it, never as an
established disagreement. **The engine states no relation it was not told**: nothing is inferred from overlapping text (D240). A
relation is an edge of its own kind, so a recall's recalled-together edges do not strengthen it, and like any edge it counts in an entry's
`Degree` and connection strength.

**To end an entry that nothing replaced, or one a successor is not at hand for, call `IEndableMemory.EndAsync`** (the
graph engine and a blend implement it): `EndAsync(taskKey, entry, new MemoryEnding("moved away"))`, with an optional
`At` (the engine's clock, or the successor's start), an optional `Successor` of this engine, and an optional
`ExpectedRevision`. It refuses what a supersession refuses, and an end already recorded returns
`MemoryEndOutcome.AlreadyEnded` with the first reason standing. **An `At` after now schedules the end**: it is recorded at
once — `EndedReason` is set, a second end reports `AlreadyEnded` and the entry is no longer due — and the entry reads current
until that instant and ended from it. Only a host schedules one; the end tool refuses a model's. **An end is valid-time state beside the decay seam
(D241), never a decay input**: it is out of `Current` however the entry ranks, read back under `History` as
`MemoryValidity.EndedReason`, and no recall, expansion or touch restores it, nor does any re-remember, whatever validity
it states (**D362**). **A confirmer's approval is bound to a revision**: every `MemoryItem` carries an opaque `Revision` that
advances when a write lands on the entry (on the SQL stores any refresh, on the in-process stores one that changes it),
an end lands or a supersession does, and nothing a recall does moves it;
passing it as `ExpectedRevision` makes the end apply only if it is still current, in one statement on the SQL stores and
under the lock on the others. A rewrite that keeps the validity and changes the headline, the grade or the metadata
mismatches, and the call returns `MemoryEndOutcome.Changed` with the revision found, writing nothing — the approval is
read again, never dropped. A store that does not implement `IEndableMemoryGraphStore` throws `NotSupportedException`
on any end. Ended entries are filtered after the candidates are gathered, so a scope dense in them can return fewer than `Limit`, never an ended one.

**To settle a write whose answer was lost, give it a key** (**D242**) — `MemoryWrite.OperationKey`, `MemoryEnding.OperationKey`, or
`IKeyedMemory.RelateKeyedAsync` / `ConfirmKeyedAsync` for the two that take no record. The key is opaque, at most
`MemoryLimits.MaxOperationKeyChars`, and scoped to (engine, task); it is **not** an entry's identity, which stays its content. A keyed call
that takes effect leaves a `MemoryReceipt` — the call kind, the reference, the revision after, and an outcome that tells `Created` from
`Refreshed` — **in the effect's own transaction**, so it exists exactly when the effect does. **A repeat with the key answers the
receipt and applies nothing**: no revision moves, no weight is added, nothing is stamped, and the result carries `Receipt.Replayed`. A
repeated keyed end reports `AlreadyEnded` even on the revision it was first reviewed on, which an un-keyed repeat refuses as `Changed`. **A call
that changed nothing leaves no receipt** (a stale revision, an entry already ended), so its key is still free for the call that will. The
same key with other content, or for another kind of call, throws `MemoryKeyConflictException` and applies nothing. `IKeyedMemory.ReceiptAsync(taskKey, key)`
reads a receipt without effect. A receipt names its expiry (`GraphMemoryOptions.ReceiptRetention`, thirty days) and a later keyed
write purges the expired ones — the library runs no timer — so a repeat after it is a new call, which the revision guard answers.
**Retention is by the calling engine's clock**, never the store's (the file store judges none when it starts), so hosts sharing a
store share its skew: one whose clock runs ahead purges receipts another still counts live. The file store journals a keyed end's
or confirmation's receipt before its memory file, and a restart drops — and compacts away — one whose effect never landed, so the
repeat applies; not closed is a memory file that cannot be written whose compaction then also fails, after which a later write
reaching the receipt's revision and a restart would let it answer.
Removing an entry removes the receipts that name it. **An engine over a store that cannot hold receipts refuses a keyed call**
(`IKeyedMemoryGraphStore`, which all four shipped stores implement; the portable line does not carry receipts), and a lexical, semantic
or curated engine refuses one; an un-keyed call is unchanged on every store. A keyed write states no `Supersedes`, `Disputes` or `Amends`: each
is its own call with its own receipt. A repeat of a keyed write answers before the embed and the annotation run, so it costs neither.

**To replace one or more entries in a single change, call `ISupersedingMemory.SupersedeAsync`** (**D242**; the graph engine and a blend
implement it): `SupersedeAsync(new MemorySupersession(successor, predecessors, "relocated") { OperationKey = "…" })`, each predecessor a
`MemorySupersededEntry` carrying the `Revision` its approver read. **One store transaction stores the successor and ends every
predecessor with the reason, or changes nothing**: afterwards the successor is current and each predecessor ended by it, or
`MemorySupersessionResult.Applied` is false and `Predecessors` says, per entry, whether it was `Unmoved` (fine, but left alone because
another failed), `Changed` (not at the revision read, with the revision found — a fresh review reads it), `Refused` (a different live
successor, or a successor that would start before it) or `Missing`. The in-process store does it under its lock, the file store as one
journal line (a crash tears it whole, and a restart finishes a predecessor's memory file the line already committed), and the SQL stores in
one transaction that includes the position the successor advanced. **With a key it is one receipt**: a repeat answers `Applied`, naming
the successor, though every revision it carries is stale by then. The embed and the annotation precede the transaction; the similarity
index and the subject links follow it, are derived, and a failure there leaves the supersession applied. **It never falls back to storing then
ending**: an engine over a store that cannot make the pair atomic (`ISupersedingMemoryGraphStore`, which all four shipped stores
implement) throws `NotSupportedException`. `MemoryChangeGate`'s agent path is unchanged — an agent's observation is its own, and this call is for
a host that holds the successor and calls after approval.

**To read a task another host owns, ask for a view** (**D242**) — `IViewableMemory.ViewOf(taskKey, check)` on a graph engine or a blend
returns an `IMemoryView` whose type has no write: `RecallAsync`, `ExpandAsync` and `RevisionOfAsync`, plus the `TaskKey` it reads and
the `Engines` whose entries it returns, nothing else. **A read through it
moves nothing the owner holds** — no reinforcement, recalled-together edge, review-log row or age — because it is the engine's own recall and
expansion with the write-back switched off, so it ranks and returns what the engine would. The reader builds its engine over the owner's
store and the owner's engine name (`MemoryEngineBuilder.UseView("project/graph", "task")` does), and every result is a reference into the
owner's engine, never a copy. Each `MemoryViewItem` carries the `MemoryItem` (reference, opaque `Revision`, in-page `Relations`,
`Validity`), its `SourceTask`, and a `MemoryStanding`: nothing is cached, so an owner's supersession or end reads at the next call, and a
`History` reading returns the ended entry with who superseded it. `RevisionOfAsync(reference)` is one read by id. A reference of another
task, another engine or none reads as a missing one. **The host's `IMemoryViewCheck` is asked about the named reference before an
expansion or a `RevisionOfAsync` reads anything**, and a refusal returns nothing (a null revision); it is a call, not a grant — owners, grants and the change log stay the host's.
**It gates the reference a caller names, never what the task returns — it is not a filter**: a recall is not checked per reference,
and an expansion's neighbours are not asked about, so an entry the check refuses by name can come back as a neighbour of one it
permits. The view is of a task the host already chose to share; a host that must hide an entry keeps it in another task. `CompositeMemoryEngine.Views` recalls from views beside its members (each in its own task, no scope) and routes `ExpandAsync`
by `MemoryRef.Engine`; `LinkAsync`, `RelateAsync`, `EndAsync`, `ConfirmAsync` on a view's reference throw `NotSupportedException`, and the
views are not members, so removal, re-embedding and export never visit them. An expansion naming a `MemoryExpansion.TaskKey` reaches a view only for the view's own
task. A reader that relies on a shared fact stores a citation with a `Recheck` (MC5) and adds no cross-task link (**D92**). An engine with no
graph member, or a store without revisions (`IEndableMemoryGraphStore`), reports `HoldsView` false and `ViewOf` throws.

### Read the full text of one entry, and what it is linked to

<!-- compile-given: IExpandableMemory expandable = null!; MemoryRef reference = default!; -->
```csharp
var expanded = await expandable.ExpandAsync(reference, hops: 2, charBudget: 4000);

var entry = expanded.Items[0];                    // the entry itself, full Content
var neighbours = expanded.Items.Skip(1);          // what it is connected to, as headlines
```

`hops` is clamped to the reading's `ExpandHops` — the lens's when it sets one, the engine's configured `Hops`
otherwise; `charBudget` bounds the neighbours and never the entry.

### Walk outward from a recall

A recall returns HEADLINES, a cheap index, and the mode the graph engine is built for is an n-shot WALK over
them rather than one top-k read (**D100**, **D102**): `MemoryWalk.WalkAsync` recalls, then expands outward
from what each step newly turned up.

```csharp
await foreach (var step in engine.WalkAsync(new MemoryQuery("project", Query: "deploy pipeline")))
{
    if (step.Items.Any(i => i.Headline.Contains("rollback"))) break;   // the question is answered
}
```

Step 1 is the recall; each later step expands up to `MemoryWalkOptions.SeedsPerStep` (3) of the previous
step's new arrivals, `MemoryWalkOptions.Hops` (1) edges deep (an expansion clamps that to the engine's `Hops`). **Your `break` is the stop condition**, because the useful depth belongs to
the question (**D100**); the walk also ends on its own when a step discovers and upgrades nothing, or once it
holds `MaxItems` entries (by default twice what step 1 returned). `UpgradedCount` says how many held
headlines a step turned into full content — ask for `MemoryDetail.Full` and every entry arrives whole, leaving
the walk only discovery. It fails open: a step that faults ends the walk with the last good one. **Its recall
mutates as any recall does**, so an A/B over it is paired as §7 says; the expansions its default selector makes
read without learning, since the engine chose them, while a walk given a `SeedSelector` learns from what it opens
(**D392**). An engine that cannot expand yields exactly one step.

### One store, two lenses

One write feeds two readings at once (**D391**): `lookup` for a prompt that must say what is known and change nothing,
`wander` for free association that walks far along what was written around a hit. Writes are linked by similarity,
subject and write order by default; name a metadata key and conversations run through as threads too.

```csharp
using Lyntai.Memory.Linking;

services.AddLyntai(cfg => cfg
    .UseInMemoryStorage()
    .AddMemoryEngine("mind", e => e.UseGraph())
    .AddMemoryThreadLinking(new ThreadLinkingOptions { Key = "thread" }));
```

```csharp
var facts = await engine.RecallAsync(new MemoryQuery("me", Query: "where is the spare key") { Lens = MemoryLenses.Lookup });

await foreach (var step in engine.WalkAsync(new MemoryQuery("me", Query: "the trip to Oslo") { Lens = MemoryLenses.Wander }))
    foreach (var item in step.NewItems)
        Console.WriteLine(item.Reach is null ? $"hit  {item.Headline}" : $"far  {item.Headline} via {item.Reach.Kind}");
```

A lens of your own replaces any part: `UseGraph(lenses: new Dictionary<string, MemoryLens> { ["recent"] = new() { … } })`,
and one named like a built-in replaces it. The memory tools and the composer take a lens too (`AddMemoryTools(…,
lookupTool: true)`, `UseMemoryComposer(name, MemoryLenses.Lookup)`).

### One store, three verbs — lookup, wander and dream

[Lyntai.Dreaming](../samples/Lyntai.Dreaming/Lyntai.Dreaming.csproj) is a referenceable, non-packable sample.
Reference the project or take its sources including the linked vector collection address alongside Core and Storage.Basic. The
[SQLite example in the tests](../tests/Lyntai.Tests/Memory/DreamingTests.cs) exercises review, restart and undo.
Use `lookup` to find evidence, `wander` to follow associations and `dream` to propose refinements.
The first two are lenses. The third is an explicit host operation with a separate approval step.

**Evaluate on your own questions.** The [agent comparison](memory-measurements.md#dreaming-with-intuition-review-2026-12-18)
measures answers, reading cost and whether the reader could reach a complete answer within budget.
The [incident benchmark](memory-measurements.md#dreaming-over-past-incidents-2026-12-17)
counts original evidence reached by a walk. Start with originals and test each reading separately.
Both records ran the full-row recipe with the `Hard` check, and the benches behind them pin
`DreamRecipe.Checked` and `DreamCheck.Hard` rather than the defaults below.

1. In `AddLyntai`, use storage whose `ICuratedMemoryStore` implements `IRevisionedCuratedMemoryStore`
   (for example SQLite). For this selection add `.AddMemoryEngine("work", e => e.UseGraph())`.
   Configure a provider and a named text client `reflect` for model proposals, then call `.AddDreaming()`.
   Resolve `Lyntai.Dreaming.DreamJournal`. Reserve the disabled catalogue kind `dream.journal` for the recipe.
2. Once per authorized selection, keep the id from
   `await journal.CreateAsync(new DreamScope(task, scope, ThreadId: thread, GraphEngine: "work/graph", IncludeLog: true))`.
   Enabled notes match task and scope exactly. Grant the whole thread separately. The graph contributes current
   entries and the log unexpired entries. Omit any of these three inputs. Use a member in the view's `Engines`
   for the graph. The blend name `work` has no partition of its own.
   A scope names data. Check permission to read it and send it to the chosen provider before granting access.
3. Call `var plan = await journal.DreamAsync(book, new DreamOptions("reflect"))`. Review
   `plan.Before.Sources`, `plan.Before.Active`, `plan.After.Changes`, `plan.After.Tiers` and `plan.After.Calls`.
   The recipe checks references and quotations. A separate call through the named client checks each
   proposed entry against its cited passages. `DreamOptions.Check` sets how hard: by default (`Soft`) only a
   contradiction or a misattribution, a claim that states about one thing what the sources say about another,
   rejects the entry, and a summary may leave details out unless it deletes the originals it folds. `Hard`
   audits every assertion and any editorial reason, and a merge must keep every original's fact and reason.
   `Off` makes no separate check. An association needs no explanation. A claim with no stated
   support marks the whole entry as an intuition for the reader to weigh.
   A fold that deletes its originals must state each source's fact and any reason the source gave for it,
   checked so at every level, and `Off` refuses it.
   **Review the result**, especially speakers, dates, exceptions and reasons. A model can miss a false claim.
4. Approve all proposals with `await journal.ApplyAsync(plan)` or review a subset, for example
   `await journal.ApplyAsync(plan.Select([0, 2], promote: [2]))`. Indices start at zero.
   Only a proposed rule of at most 240 characters can enter `snapshot.Context`. The host chooses whether
   to include those strings in its prompt. A fourth accepted rule refuses publication. A revision needs
   fresh acceptance. Use `await journal.SetContextAsync(book, snapshot.Revision, keys)` to choose
   again from the approved output keys, or pass `[]` to clear the selection. Reopen on a false result.
   The plan may be empty or another writer may have won.
5. After restart or publication, `var snapshot = await journal.ReadAsync(book)` gives the originals,
   projected `Entries` and approved `History`. Use `var graph = await snapshot.BuildAsync()` for
   `RecallAsync`, `ExpandAsync` and `WalkAsync` under the same task and scope. Reuse that graph until the inputs or selection
   change. Each build has a distinct engine name. Keep its references local to that graph.
   It keeps links between selected graph entries and has its own decay and learning state.
   The owner's graph remains the place for history and valid time.
6. Review `snapshot.HeadId` and `snapshot.Revision`. When the head has an id, pass it to
   `await journal.UndoAsync(book, id, snapshot.Revision)`. False refuses the change. A successful undo removes
   the head and any invalid generations and restores the newest valid predecessor, or the original reading.

**Select originals.** Curated notes default to authoritative. Pass the grading delegate from `UseCurated` to
`.AddDreaming(new DreamSourcePolicy(Grade: grade))` for a mixed catalogue. `Inherit` keeps a note authoritative.
The recipe excludes `summary` and `*.summary` kinds, cache markers (`cache=true`), `dream.*` metadata, graph copies
with Dreaming source keys and events with malformed JSON metadata. Supply `IsOriginalEvent`, `IsOriginalNote`,
`IsOriginalNode` and `IsOriginalLogEntry` for your own provenance conventions. Without a predicate, other
records in that input count as originals.
The log has no metadata. Omit it if you cannot distinguish original entries from derived text.

**Read the ranked page.** For example, call
`var page = await graph.RecallAsync(new MemoryQuery(task, scope, question, Limit: 5) { Lens = MemoryLenses.Lookup })`.
Use `page.Items` under either lens. Originals and refinements compete in `graph.Index`.
A matching refinement ranks ahead of the matching sources and earlier summaries it cites.
They can appear together, and a refinement can displace an original. The usual first-hit
exception to the character budget applies. `page.Original` carries this search and its diagnostics.
Use `await snapshot.BuildAsync(DreamReading.Originals)` to search or walk originals alone.
Equal strings share a node with all their keys. Only originals get sequence links.

**Read an intuition as a hunch.** Look for `[intuition]` at the start of the entry, including
in a promoted rule. The mark counts toward the rule length limit. The metadata key
`dream.intuitionAt` carries the UTC proposal time. Keep `dream.key` for claims an answer uses.

**Review an intuition.** For a wrong answer use
`await journal.ApplyAsync(snapshot.Review(key, DreamFeedback.WrongAnswer, note))`
with the specific intuition the answer relied on. Seeing an entry on the page alone gives
no grounds for a verdict. Use `Corrected` or `Confirmed` for direct feedback. Give a nonempty
note. The review needs an active intuition and the same journal revision and sources at publication.
The note stays in history. It supplies no searchable evidence. Reopen and rebuild after success.

`snapshot.Intuitions` lists each approved claim with its evidence and first date, confirmation
and correction times. `snapshot.Score(through)` counts confirmed, corrected and open intuitions
through an inclusive instant. Omit the date to include the whole available history. A correction
takes precedence over confirmation. Retaining an entry adds no observation. An unreviewed
intuition remains open even if a parent revision retired it. Undo, withdrawal, source validity
and destructive folds limit this history.

Open a hit with `await graph.ExpandAsync(new MemoryExpansion(hit.Reference) { Lens = MemoryLenses.Lookup, Detail = MemoryDetail.Full })`.
The first item is the hit itself. For a refinement, the remaining items are its cited originals within
the requested character budget. Use `Hops = 0` for just the hit. Both lenses can open citations even
with `DreamReading.Refinements` alone. A walk selects from the visible entries and counts citations
toward `MaxItems`. Inspect `Reach` for the path through `learns-from` or `groups`.

With `MemoryLenses.Wander`, `Additions` carries up to two associations per manual opening or two
across a walk. In the combined reading, follow `refined-by` from a source or `builds-on` to a parent.
A direct association adds `reminds-of` both ways without a searchable entry. A host can mark a direct
proposal with `plan.WithRelation(index, MemoryRelation.Disputes)` or `MemoryRelation.Amends` before approval.
The first citation makes that assertion about the second in the projection. Both stay current.
Use `MemoryChangeGate` separately for an actual supersession at the owner.

The projection marks every copy with `dream.projection` and derived entries with `dream.id`, `dream.kind`
and `dream.reason`. Follow `sources` directly to original keys at every level. `dream.evidence` records dates
and revisions. `dream.parents` and `builds-on` point to earlier summaries. Only this journal's approved
outputs can re-enter a pass. The planner includes the original passages alongside their summaries or
leaves the summaries out when the group cannot fit. A correction targets an earlier output by its window
number. On approval, that output and its dependent summaries leave the current reading. Unrelated
outputs remain in `Active.Outputs`. The next named-client pass requests fresh summaries for
`Active.Rebuilds` from their original passages, including new corrective evidence. Oversized
groups and unsuccessful or declined replacements remain pending. Increase the limits if needed.
The [level tests](../tests/Lyntai.Tests/Memory/DreamingLevelsTests.cs)
exercise the review and restart boundaries.

**Dream what was added.** A dream runs again and again, each time over what arrived since the last one.
The default `DreamOptions.Recipe` is `DreamRecipe.Incremental`: windows are seeded only with sources the
active generation has not read, each new entry brings its three nearest read neighbours, and a window reopens
earlier dreams that share its seed's words, three per 200 rows and at least one, so a dream's cost follows
what was added rather than the size of the memory. Rows are compact and list the window rows already linked to
them, and a link must state the use it enables. Notes, events and log entries carry no graph links: supply
`DreamSourcePolicy.Related`, the source keys (`note/12`, `event/7`) a host already relates to each, or their rows
list only links an earlier dream made. The measured default had 7,510 such edges. `DreamRecipe.Checked` is
the full-row recipe over every source. The flags combine for a host that measures its own variant;
`LinkedRows` without `CompactRows` and `NearestOnly` without `Increment` are refused.
The bound was measured at 200 rows, 240,000 bytes, 80 calls and 4,096 tokens, not at the limits below.
At those limits a window holds two or three new entries and a dream at most about a dozen; the rest
stay unread for the next dream. Raise the limits with a model that takes the larger prompts.
Whether any dream beats the originals is not shown: D399 holds the evidence and what stays open.

**Arrange the page.** `graph.RecallAsync(query, new DreamArrangement { Blend = new(MemoryLenses.Lookup, 1, Lead: true) })`
opens a `wander` page with lookup's top hit, the arrangement every dreaming record was read with. Giving a
lookup page's place to wander measured no gain. An entry both rankings hold is shown once. Without an
arrangement the page is the query's own ranking. `graph.AssociationsOf(hit.Reference)` lists a hit's dreamed
links with the text the dream gave them, its stated use included, without opening it; the reader arm that
showed them measured inside noise.

**Budget and routing.** Omit the options for exact merges only. Rebuilds precede ordinary windows. Under
`Increment` the unread sources, new, edited or deferred, seed windows oldest first; without it new originals
seed first, then `Deferred` keys.
Grouping uses shared words, event order, selected graph links including threads and the graph store's
lexical index. It skips stored `resembles` edges and makes no embedding calls.
With a named client, `DreamOptions` limits each window
to 12 records (`WindowSize`) and 32,768 UTF-8 bytes (`MaxPromptBytes`, including instructions, JSON escaping
and schema). Each call requests at most 1,536 output tokens (`MaxTokens`). The pass stops after eight
named-client calls (`MaxCalls`), including checks and failures. All four limits are configurable. These limits bound
the requests the recipe makes. Account separately for provider overhead, retries, fallback and billing.

Review `plan.After.SkippedSources`, the count of `Deferred`: sources a later dream still reads, including
those of a window whose call or check did not answer.
Oversized passages stay whole in the originals and out of the prompt.
Windows with fewer than two distinct texts cost no call. Exact merges still see all selected originals.
Each call uses the memory consumer. Inspect its `Status`, `Rejected` count, issue, usage and observed
provider/model. A readable response can contain invalid candidates. Each is checked independently.
Calls marked `Checking` test support, contradiction, misattribution (`Soft`) or speaker attribution
(`Hard`), and fold retention under `Hard` or when a fold deletes its originals.
A missing, invalid or unaffordable claim check excludes the entry. With room in the same call
and prompt budgets, an additive pass also compares prior intuitions in a window with new originals
and independently supported proposals. A later dream can revise an intuition. Only a new original
can confirm it in this comparison. Review every proposed verdict. A missed pairing, unavailable
review or ambiguous result supplies no verdict.
Exact duplicates retain their text without a model. Direct links add no searchable text and need only
endpoint validation. A failed window leaves the other proposals available for review.
The [agent bench](../bench/Lyntai.Benchmarks/DreamAgentBench.cs) selects a strong route at the host,
using `AddCodexCliProvider` with `-c model_reasoning_effort=high` and a single candidate
`codex-cli` with model `gpt-6.3-astra`. The deployment can change the model. The tier records the observed
attempt. The CLI does not independently report what served it. No dream has been shown to beat the originals:
on one private memory, across four models of three makers, no dream read above the originals alone in the same
session by more than the readings' noise. Every dream a Claude Sonnet 5.5 or Claude Opus 5.5 generator made read
below them; DeepSeek-V4.1-Flash at maximum effort broke even, the only one, for about five times Claude's output
tokens, nearly all thinking; Grok 4.7 was read after one dream only, inside Claude's range. So dreaming stays
opt-in, and a host that dreams for another reason, such as links or intuitions, uses DeepSeek at effort `high`,
which also broke even with the originals at about half of maximum effort's output tokens; `low` saved a little
more and cost precision. `gpt-6.3-astra` is not yet measured against same-session originals. These readings score
answers per page token only, not whether an agent gains from the links a dream adds. The recipe stays experimental
under D398's rule, so read the host's own questions against `DreamReading.Originals` in the same session before
relying on any generator (`docs/memory-measurements.md` §"Dreaming with DeepSeek and Grok generators (2026-12-19)"
and §"Dreaming with DeepSeek at a lower thinking level (2026-12-20)").

**Lifetime.** One revision-checked catalogue write publishes an additive pass. It contains sensitive text and grows
with each generation. Serialize source edits and withdrawals with publication in the host. Reopen after edits.
`History` shows only generations whose evidence still holds. A stale head has `Stale` true and `Active` null.
Undo can recover a valid predecessor by the stale head's id. If none survives, clear the journal.

**Destructive fold.** Only use `new DreamOptions("reflect", DeleteOriginals: true)` on a selection the
host owns exclusively. Stop other readers, proposals and edits. Review the source keys before applying.
The recipe removes folded associative notes from the catalogue, selected graph nodes and their vectors
from the registered stores, and drops prior journal history.
It never folds authoritative evidence or removes an entire log or conversation to delete one record.
For events and log entries supply `DreamSourcePolicy.RemoveOriginal`, an idempotent host operation that
removes exactly the identified original and its projections. Without one the journal refuses those
folds before writing. When supplied, this operation handles every source kind. Supply it too if the
owner uses other indexes. A replacement keeps original ids and dates without their quotations and
`ParentDates` records when its immediate summary inputs were proposed. Subsequent
passes read the surviving summary. A destructive fold has no undo.

The journal first saves the replacement and pending fingerprints. A failure during removal blocks reads
until `await journal.ResumeDeletionAsync(book, plan.After.Id)` completes. Keep the same policies, check
the result and discard previous snapshots, graphs and plans. The source stores and journal share no
transaction. Account for other books, traces, provider copies and backups separately.

**Withdrawal.** Stop new work on every affected book. Cancel and await outstanding proposals in **every host**
before removing evidence. A proposal holds later windows in memory, and an in-flight request may already have
reached a provider. Discard open readings and plans. Call `await journal.ClearAsync(book, revision)` for each
book and check success before completing withdrawal. This cancels and drains proposals on that journal instance
and blocks new proposals there during the clear. Keep the host's block in place through source removal.
Apply your retention policy to traces, caches, backups and provider copies too. The source engine's
`ForgetAsync` cannot erase a host's separate journal.

### Let a model search its own memory

`AddMemoryTools` exposes `<engine>_recall` and `<engine>_expand` to a tool loop, so the model decides when to
look things up instead of you pre-loading context.

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .AddMemoryEngine("project", e => e.UseGraph())
    .AddMemoryTools("project", taskKey: "project", scope: "backend"));
```

**To let it write and end what it learns, add `AddMemoryWriteTools(name, taskKey, scope, options: …)`** — a second registration
that `AddMemoryTools` never makes, so no existing agent gains a write it did not choose. It adds `<engine>_remember` and
`<engine>_end`. The HOST owns the task (from `MemoryToolScope`, never an argument), the grade (a new entry is associative, and a
remember landing on an entry already held keeps that entry's grade — `MemoryWrite.KeepStoredGrade` — so restating a fact never
demotes one the host made authoritative), the scope (unless `ModelMayNameScope`), valid time (unless `ModelMayStateValidity`: the
schema omits `validFrom` and `validTo`, and a call passing either is refused with an error naming `<engine>_end`, never stored
without them) and a metadata stamp, which lands on a new entry only — `MemoryWrite.KeepStoredMetadata` — so restating a fact
never overwrites what the host recorded on it. `MaxContentChars` bounds what a call may write (its `content`, `headline`, `reason` and
`evidence`), as `MaxRefs` bounds each list of refs. **A model states no instant after now**: the end tool refuses a later `at`
by `MemoryWriteToolOptions.Clock`. **Nor one the tool cannot read**: a `validFrom`, `validTo` or `at` that is not a string, is blank
or does not parse is refused with an error naming the field and quoting what was passed, never read as absent; JSON null is
absent. `_remember` returns its `ref` and `mayUpdate` — the live entries it may update, each with its `revision` — and
applies none. `disputes` and `amends` end nothing and apply alone; `supersedes` (each entry a ref and the revision read, with a
`reason`) and `_end` go through `MemoryChangeGate`, so **with no approver registered the write lands live and unlinked and the
end is refused as a result the model reads**, and an approval applies only to the revision the model read. An engine's refusal
(another task's ref, a second successor) reaches the model as an `{"error"}` or a `Refused` status it can act on.

### Two engines that behave differently

Named engines carry independent configuration, so a fast-moving chat memory and a stable archive can share
one application and one database.

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    // chat: reinforce on every recall and expansion (the default)
    .AddMemoryEngine("chat", e => e.UseGraph(
        new GraphMemoryOptions { ReinforceOn = MemoryReinforcementActs.All }))
    // archive: never reinforce, so nothing a query touches becomes more durable
    .AddMemoryEngine("archive", e => e.UseGraph(
        new GraphMemoryOptions { ReinforceOn = MemoryReinforcementActs.None })));
```

### Choose which channels an engine seeds from

Every graph engine seeds from the channels the container registers unless it names its own (**D381**). The vector channel is
built from the container, so an engine picks it with a factory the container answers when the engine is built:

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .AddMemorySemanticSeeds()
    // short lessons read by meaning: the vector channel alone
    .AddMemoryEngine("lessons", e => e.UseGraph(
        seedSources: sp => sp.GetServices<IMemorySeedSource>().Where(s => s.Kind == MemorySeedKind.Semantic)))
    // everything else keeps every registered channel
    .AddMemoryEngine("diary", e => e.UseGraph()));
```

A choice that finds no channel throws when the engine is built, since an engine given none would seed by the lexical and
subject channels. Choosing is the lever, not a weight: rank fusion counts how many channels matched a candidate before it
reads the order within one (§6, *Ranking*), so a channel that helps one kind of question and costs another belongs in the
engines that ask the first.

### Turn the judge on — and the two options to set with it

**See §6 before copying this.** On this repository's synthetic corpus a judge is worth ~28 points of miss;
on the FIELD benchmarks a small local model at the SHIPPED defaults measured **−10.5 points**, and the two
options below are what separates those outcomes. ~1.5 s and 3.3 GB of VRAM per recall either way.

```csharp
services.AddLyntai(cfg => cfg
    .AddOllamaProvider(baseUrl: "http://localhost:11434", model: "gemma3:4b")
    .UseDefaultCandidates("ollama")
    .AddMemoryEngine("project", e => e.UseGraph(new GraphMemoryOptions
    {
        // The shipped depth factor of 4 was fitted against a PERFECT judge, for which depth is free
        // because it never endorses junk. A real small model loses precision on a long list: HALVING
        // the depth took the same model from -10.5 points to +1.0 (docs/memory-measurements.md).
        //
        // 20 IS the halving, and the arithmetic is worth keeping because the number alone reads
        // arbitrary: VerificationDepth is ABSOLUTE, and its default is DefaultVerificationDepthFactor
        // (4) x the recall limit (DefaultLimit, 10) = 40. Writing 40 here would set the default and
        // change nothing.
        VerificationDepth = 20,

        // ...or leave the depth alone and stop the verdict PARTITIONING the page, which removes the
        // same loss. Either one; both together is untested.
        VerdictCombination = MemoryVerdictCombination.Fuse,
    }))
    .AddMemoryVerification(o => o.Model = "gemma3:4b"));
```

### Know when the memory has nothing useful

`Answered` is the abstention signal: `true` a judge found an answer, `false` a judge looked and found none,
`null` nothing judged. **Only meaningful with a verifier registered** — without one it is always `null`.

```csharp
var recall = await engine.RecallAsync(new MemoryQuery("project", "backend", "deploy"));

if (recall.Answered == false)
    Console.WriteLine("memory has nothing that answers this — don't put it in the prompt");
```

**Without a judge, the vector channel's own similarity is a model-free hint** (**D382**). An explaining recall carries, on each
channel's rank, the value that channel ranked by; the vector channel's is the cosine to the query:

<!-- compile-given: double threshold = 0.5; -->
```csharp
var explained = await engine.RecallAsync(new MemoryQuery("project", "backend", "deploy") { Explain = true });

double nearest = 0;
foreach (var candidate in explained.Candidates ?? [])
    foreach (var rank in candidate.Ranks.Span)
        if (rank.Source == "semantic" && rank.Relevance is { } cosine) nearest = Math.Max(nearest, cosine);

if (nearest < threshold)
    Console.WriteLine("nothing stored is close in meaning");
```

**The library fixes no threshold**: a cosine is the embedder's scale, so choose it from your own recalls, against questions
your store cannot answer. The text channels report a normalized rank position there, which says order and not strength;
`MemoryItem.Score` is the lexical strength.

### See why an entry was not returned

A miss has two causes the page alone cannot tell apart: the entry was never a CANDIDATE — no seed channel
found it and no edge reached it — or it was found and RANKED off the page, the case §6 measures as most of the
misses. Ask the recall to explain itself (**D200**):

<!-- compile-given: MemoryRef expected = default; -->
```csharp
var recall = await engine.RecallAsync(new MemoryQuery("project", "backend", "deploy") { Explain = true });

var mine = recall.Candidates?.FirstOrDefault(c => c.Reference == expected);
Console.WriteLine(mine is null
    ? "never a candidate — a retrieval miss"
    : $"{mine.Outcome} at position {mine.Position}, hop {mine.Hop}, score {mine.Score}, verified {mine.Verified}");
```

Each entry carries the seed channels that matched it and its rank in each (`Ranks`, empty for a hop neighbour),
and its `MemoryCandidateOutcome`: `Returned`, `Floored` by the ranking policy, `CutByLimit`, `FilteredByVerifier`
(only with `VerificationFilters`), `CutByBudget`, or `OutsideValidity` (gathered, but outside the query's valid-time
reading, so never ranked). **Off by default, and explaining changes nothing the recall
returns, reinforces or logs** — it reads the sets the recall already built, so objective (4) is not spent. A blend
carries its members' lists, each entry naming its member, and re-reports what its own limit and budget removed;
lexical, semantic and curated engines have no candidate stage and leave `Candidates` null.

### Check how a memory is wired, and how much it holds

Both reads are read-only: they report, and nothing here repairs. The wiring check (**D85**) is logged when the
engine factory is built; `MemoryWiringReport` is the same findings as data, each with its `MemoryWiringProblem` and
the engine it is about (`null` for one about the whole container), readable without a log or `StrictWiring()`
(**D202**). An empty report is not proof of good wiring: around an engine this library does not ship, a check that
cannot be sure stays silent.

<!-- compile-given: IMemoryEngineFactory factory = null!; -->
```csharp
foreach (var finding in sp.GetRequiredService<MemoryWiringReport>().Findings)
    Console.WriteLine($"{finding.Problem} in {finding.Engine ?? "the container"}: {finding.Message}");

var graph = (GraphMemoryEngine)factory.Get("project/graph");
var counts = await graph.CountAsync("project");   // null scope = every scope of the task
if (counts is not null)
    Console.WriteLine($"{counts.Entries} entries, {counts.Buried} buried, {counts.Links} links, {counts.Subjects} subjects");
```

`Entries` is everything stored, since decay removes nothing; `Buried` is the associative entries whose
retrievability, as a recall reports it, is below `GraphMemoryOptions.MinRetrievability` (or the floor you pass) —
what `PruneAsync` on that floor targets — and the rest are live. Counting burial reads the scope's entries once.
The counts come from the store's `ICountableMemoryGraphStore`, which every shipped store implements; over a store of
your own that does not, the answer is `null`, never a zero that looks like an empty memory.

### Delete things, deliberately

Decay never deletes; it only buries. Removal is always an explicit call.

<!-- compile-given: GraphMemoryEngine graph = null!; -->
```csharp
// remove entries that have faded past the configured MinRetrievability
var removed = await graph.PruneAsync("project", "backend");

// erase a whole scope — the user-facing "forget this"
await graph.ForgetAsync("project", "backend");
```

`PruneAsync` never removes authoritative material at any floor. Set `MinRetrievability = 0` to make it remove
nothing on that criterion.

**Both verbs also clear the similarity index.** With an embedder and a vector store wired, each write is
indexed with its **full content as the payload**, so a removal that stopped at the graph store would leave
that content readable — `ForgetAsync` is the consent-withdrawal path and has to be complete. Nothing extra
to configure, and it needs no `IListableVectorStore`. Two consequences worth knowing: `ForgetAsync` clears
the index *before* the nodes, so a vector-store outage fails the call with the nodes intact rather than
half-forgetting; and pruning through the store's own path pays a scope read before and, when anything was removed, one after,
to learn which ids it removed, which a deployment with no vector store does not pay.

**A write racing a removal never leaves its vector behind** when both go through the same engine instance, which
the DI-registered singleton is: a write indexes its vector under the lock the removal verbs hold, after re-reading
that its entry survived, so a forget landing between the write's entry and its vector wins, and the write reports no
`MemorySources.Similarity`. The price is that a write's index step waits for a running forget or prune, and
concurrent writes to one engine take that step one at a time; the embed call, the slow part, stays outside.
**Two instances over one store — two processes, say — are not serialized, and are still covered** (**D198**): a
forget sweeps the index again after it deletes the nodes, and a write re-reads its entry after indexing it and takes
the vector back if it is gone, so whichever lands second clears it. That costs every indexed write one more entry
read, and a write landing just after the node delete may lose its vector — never its entry — to the second sweep.

### Re-embed after changing the embedding model

A new embedder leaves every stored vector on the old model. Re-embed in place — entries keep their ids, links and
decay state:

<!-- compile-given: GraphMemoryEngine graph = null!; -->
```csharp
// after the registered embedding backend has changed; null scope = every scope of the task
var result = await graph.ReindexAsync("project");
if (result.Failed > 0)
    result = await graph.ReindexAsync("project");   // under a declared space, resumes from the failed batch
```

**Pause writes to the task while it runs**: a write landing mid-pass is embedded by the new model, but its
similarity search still meets old vectors, so under a new model of the same dimension its links may be scored
against the wrong one — under a declared space it meets none, since a collection mid-move is not searched. A forget or prune landing mid-pass is safe — the pass never writes a vector back for an
entry it removed — and a FORGET from another instance is too, by the same re-read a write makes (**D198**); a
PRUNE from another instance is best-effort and may orphan one. `similar` links stay as the old model scored them.
Through the factory, the blend implements `IReindexableMemory` and fans out to the members that can; a member that
cannot is named in `Skipped`, and **a semantic member is one**: its vectors stay on the old model until the
application writes its corpus again (`docs/DECISIONS.md` **D194**).

**Declare the vector space, so a swap cannot mix two models silently.** A store compares vectors by dimension
only, so a new model of the SAME dimension scores its queries against the old model's vectors with no error.
`UseVectorSpace("bge-m3@1")` names the space the deployment's embedder produces and stamps each collection with
the space that first wrote it (**D199**): after the name changes, a write into an old collection throws (a graph
write is stored without its vector instead, as an enrichment failure), a search of one finds nothing and logs a
warning, and `ReindexAsync` moves a collection to the new space when it re-embeds it with no failed batch. Declare
it before the first swap — a collection written before is unstamped, and its first write claims it.

**Under a declared space an interrupted re-embed resumes** (**D212**). The pass goes in entry-id order and marks
each collection MOVING into the space, with the id through which it is done; a cancelled, crashed or partly
failed pass leaves that mark, and the next `ReindexAsync` into the SAME space skips those entries and reports them
in `MemoryReindexResult.Resumed`. Until its pass finishes a collection is searched and read back by neither space,
and only the new space may write into it, so recall loses its similarity channel there in the meantime; rerun
until `Failed` is zero. Renaming the space again before it finishes starts the next pass over, and with no space
declared every rerun re-embeds the whole task, because nothing then says which model wrote a stored vector.

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .UseVectorSpace("bge-m3@1")   // rename on every embedder change, same dimension or not
    .AddMemoryEngine("project", e => e.UseGraph()));
```

**Pin the embedder the moment a second vector backend is registered** (**D209**). Unpinned, a graph engine's
embeds route over every backend producing `ProviderKinds.Vector` in registration order, so a backend added for a
tool selector decides which model fills the index, and a FAILOVER writes the next backend's vectors into the same
collection — which a declared space cannot catch, because the stamp compares the id you declared, not the model
that answered. `GraphMemoryOptions.VectorProviderId` names one backend for the engine's writes, its semantic-seed
query and its re-embed; a failed embed then stays a failure (the write is stored without its vector, the re-embed
counts it), and an id naming no backend, or one that does not embed, throws when the engine is built. The space
says WHICH model the collection holds; the pin is what makes that true.

```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .UseVectorSpace("bge-m3@1")
    .AddMemoryEngine("project", e => e.UseGraph(new GraphMemoryOptions { VectorProviderId = "bge" })));
```

### Re-link after changing configuration

The edges a write makes come from its engine's linking policies (**D393**), so changing them — a new similarity floor, a
thread key, a policy added or left out — applies to new writes only. `RelinkAsync` rewrites the derived kinds for what is
already stored, from stored vectors with no embed, and never touches an entry, an app's link or a write's declared one
(**D395**):

```csharp
using Lyntai.Memory.Linking;

if (engine is IRelinkableMemory relinkable)
    await relinkable.RelinkAsync("project", scope: null, kinds: [MemoryEdgeKinds.Resembles, MemoryEdgeKinds.Precedes, MemoryEdgeKinds.Follows]);
```

Null `kinds` rewrites every kind the policies own. Re-linking `resembles` needs a vector store that reads vectors back.

### Carry a memory to another store

`IPortableMemory` writes one task's entries as JSONL and reads such a file back into another store, backend or
deployment (**D204**). `CuratedMemoryEngine` and `GraphMemoryEngine` implement it, and through the factory the blend
does too, exporting its capable members into one file and naming the rest in `Skipped`.

<!-- compile-given: IMemoryEngineFactory factory = null!; IMemoryEngineFactory target = null!; -->
```csharp
var source = (IPortableMemory)factory.Get("project");
await using (var file = File.CreateText("project.jsonl"))
{
    var exported = await source.ExportAsync("project", scope: null, file);   // null scope = every scope of the task
    Console.WriteLine($"{exported.Exported} entries; not exported: {string.Join(", ", exported.Skipped)}");
}

using var reader = File.OpenText("project.jsonl");
var result = await ((IPortableMemory)target.Get("project")).ImportAsync("project", scope: null, reader);
Console.WriteLine($"{result.Imported} imported, {result.AlreadyPresent} already there");
```

**There is no whole-store export**: both verbs name a task, and neither defaults it or the scope. An import writes
under the task it names, whatever task the file came from; a named scope receives every line, a null one keeps each
line's own. Each line is one object:

| field | meaning |
|---|---|
| `v` | the format version, `1` — or `2` on a `graph` line that carries valid time, a re-check or a confirmation (below), and nowhere else. A reader refuses any version it does not know, rather than guess what a newer writer added: that is what stops a reader that predates valid time importing an ended fact as an open one |
| `record` | what the line holds: `curated`, or a graph engine's `graph` and `link` (below) |
| `engine` | the engine that exported it; a blend routes an import by it, a single engine ignores it |
| `taskKey`, `scope` | where it was exported from — informational, since the import names its target |
| `kind`, `content`, `enabled` | the entry; a curated engine bound to one kind refuses a line of another |
| `metadata` | the app-owned map, or absent |
| `grade` | what the exporting engine's `Grade` delegate read; an import re-derives its own from `metadata` |
| `createdAt`, `updatedAt`, `revision` | the source's record. An imported entry is NEW: its timestamps are the import's and its revision starts at 1 |

**What an import promises.** The whole file is checked before the first write: a malformed line, a version the
line's record does not take or a record the engine cannot hold throws `InvalidDataException` naming the line, and nothing is written. An
entry the target already holds — the same kind, content, task and scope — is left exactly as it is, so importing a
file twice adds nothing, and a disabled entry arrives disabled. **What it cannot promise is that nothing comes back.**
No store records a forget, so a file taken before one brings the forgotten content back with it: import only a file
taken after the last removal you mean to keep. **No vectors travel**: a vector is the content under one model, and
the receiving engine indexes on write. A curated entry with no task, which applies everywhere, belongs to no task's
export.

**A graph engine carries its decay state and its links** (**D213**), through its store's `IPortableMemoryGraphStore`,
which every shipped store implements; over a store of your own without it, both verbs throw
`NotSupportedException` and a blend names the member in `Skipped`. Its file holds a `graph` line per entry, then a
`link` line per link to an entry of the same task:

| field | meaning |
|---|---|
| `id` | the entry's id in the SOURCE, read only to resolve links; the target allocates its own |
| `headline`, `content`, `grade`, `metadata`, `createdAt` | the entry; `grade` is `Associative` or `Authoritative` |
| `stability`, `difficulty`, `recallCount`, `signals`, `provenanceRetrievability`, `provenanceSalience` | its decay state, as stored |
| `subjects` | what it is about, as the annotator recorded it, or absent |
| `age`, `ordinalAge`, `volumeAge`, `elapsedAge` | how far behind its engine's position it sits on each scale |
| `validFrom`, `validTo`, `supersededAt`, `supersededBy` | its valid time, each present only where set: when it started and stopped holding as its writer stated, when a successor took over, and that successor's `id` in the SOURCE. A line carrying any is `v: 2`; an untimed one is exactly the line it always was |
| `endedReason`, `recheck`, `confirmedAt` | why the entry was ended, the host's opaque re-check text and when a check last held, each present only where set. A line carrying a `recheck` or a `confirmedAt` is `v: 2` too |
| `from`, `to`, `kind`, `weight` | a `link` line: two `id`s, the relation and the raw weight, with the same four ages |

**Ages are relative, so the state survives a different clock.** An imported entry or link is stamped as far behind
the TARGET's position as it was behind the source's, and the import advances nothing, so what was buried stays
buried, a recall over the imported task ranks as the source's did, and nothing the target already held ages. An
entry the target already holds — the same content, task and scope — is left exactly as it is, decay state and
subjects included, and the file's links still attach to it; a link it already holds keeps its weight, so a second
import writes nothing. A link whose other end is not an entry of the file — a scope the export did not cover — is
dropped and counted in `MemoryImportResult.LinksDropped`. **Valid time travels, and is refused where it cannot be
kept**: an imported entry carries its interval and its end, which land with the insert, and the successor is then
named by its NEW id — or not at all, when the file does not hold it, which leaves the entry ended all the same, so
an import cut short never leaves an ended fact open. An entry the
target already holds keeps its own valid time, as it keeps everything else. A file carrying valid time imported into
an engine whose store does not implement `ITemporalMemoryGraphStore` throws `NotSupportedException` before anything is
written, and so does a file carrying a re-check or a confirmation into a store that does not implement
`IConfirmableMemoryGraphStore`. The review log does not travel. With a vector index, the
engine embeds each imported entry, best-effort; one whose embed fails is stored without its vector until a
`ReindexAsync`.

### Blend two members that index the same material

A graph member for decay and links, a semantic member for meaning — over the same facts. Both hold
associative material, so by default the graph takes every write and the semantic store stays empty.

<!-- compile-given: class MyVectorBackend : Lyntai.Inference.IModelProvider { public string Id => "mine"; public static readonly Lyntai.Inference.ProviderCapabilities Declared = new() { Accepts = [Lyntai.Inference.ProviderKinds.Text], Produces = [Lyntai.Inference.ProviderKinds.Vector], Operations = [Lyntai.Inference.ProviderOperation.Complete] }; public Lyntai.Inference.ProviderCapabilities Capabilities => Declared; public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<float[]>>([]); } -->
```csharp
services.AddLyntai(cfg => cfg
    .UseSqliteStorage("app.db")
    .UseSqliteVectorStore()
    .AddProvider(_ => new MyVectorBackend(), MyVectorBackend.Declared).AddSemanticMemory()
    .AddMemoryEngine("project", e => e.UseGraph().UseSemantic().FanOutWrites()));
```

Two members sharing a grade is the signal to reach for `FanOutWrites()`; the cost is one write (and one
embedding) per member. Leave it off when the members hold DIFFERENT grades — a curated catalog beside a
graph — because there the routing is already right and fanning out would store one fact at two grades.

### Compose a prompt from your own retrieval

`ComposeAsync` recalls and renders. If your application already selects its own material — a fused semantic
and keyword search of your own — `Render` is the second half on its own, with no engine involved.

<!-- compile-given: string basePrompt = ""; IReadOnlyList<MemoryItem> myItems = []; -->
```csharp
var prompt = MemoryComposition.Render(basePrompt, myItems, new MemoryCompositionOptions
{
    Budget = 4000,
    AuthoritativeCharacters = 1200,
});
```

Grades come off the items, so set `MemoryItem.Grade` yourself: authoritative material renders first, in its
own section, verbatim — on ONE line, like every rendered memory (**D166**): its line breaks become spaces, so
no recalled text can start a heading of its own, and no other character is dropped. **The reserve protects exact material from the BUDGET, not from your retrieval** — a
fact your own selection dropped cannot be rescued here, and the section still looks full.

**Pass `""` to get a standalone block** rather than an appended one — the blank line between prompt and
sections is a separator, so with no prompt it is not emitted and there is nothing to trim. Both uses are
first-class; a formatting-only entry point is as often used to build a block you place yourself as to append
to a prompt.

**Ask what it left out with `RenderWithManifest`** (**D201**). Its `Text` is `Render`'s, byte for byte; its
`Entries` hold one per item, in your order — the section it went to, its `MemoryCompositionOutcome` (`Rendered`,
`CutByBudget`, or `Duplicate` of a line already rendered) and the `Characters` its line costs against the budget,
bullet and line break included:

<!-- compile-given: string basePrompt = ""; IReadOnlyList<MemoryItem> myItems = []; -->
```csharp
var composed = MemoryComposition.RenderWithManifest(basePrompt, myItems);

foreach (var cut in composed.Entries.Where(e => e.Outcome == MemoryCompositionOutcome.CutByBudget))
    Console.WriteLine($"{cut.Section}: {cut.Item.Headline} needed {cut.Characters} characters");
```

These are the RENDERER's cuts. What a recall removed before any rendering is `MemoryCandidateOutcome`, through
`MemoryQuery.Explain` (*See why an entry was not returned*, above); with `ComposeAsync`, recall yourself and pass
`recall.Items` here to get both.

### Replace a policy with your own

Every seam is an interface plus a registration. Nothing here is a mode or a flag.

<!-- compile-given: class MyRanking : IMemoryRankingPolicy { public IReadOnlyList<RankedMemory> Rank(IReadOnlyList<MemoryCandidate> candidates, in MemoryRankingContext context) => []; } -->
```csharp
services.AddSingleton<IMemoryRankingPolicy, MyRanking>();
```

Registered before or after `AddLyntai`, a container registration of a SINGULAR seam — ranking, the forgetting
curve — wins over the shipped default, and so does an age policy. Two PLURAL seams depend on order: a salience
policy registered before `AddLyntai` replaces the default and one registered after runs beside it, and a
retention policy always runs beside `SalienceRetentionPolicy`. An argument passed to `UseGraph(...)` wins over both, for that engine only.

## 10. Where to look next

| you want | read |
|---|---|
| the seed this contract grew from, and its original argument | `docs/2026-07-17-lyntai-design.md` §5.7.0 and §5.7 |
| why a choice was made | `docs/DECISIONS.md` from **D39** on — its generated index names each (and D13 for the *keyword* store's eviction bound, which is a different surface) |
| every measured figure, and whether it still holds | `docs/memory-measurements.md` §5 |
| the consuming story | `docs/guide.md`, behind the overview in `README.md` |
| which SHAPE of question each model-backed seam asks, and what is measured about each | `docs/model-tasks.md` |
| traps that pass the build while being wrong | `.agents/knowledge/pitfalls.md` |
