# Memory measurements — retired results

> **Every result in this file is SUPERSEDED or RETRACTED. It is kept as evidence, never as a current
> figure.** Each section below was moved here whole and verbatim from `docs/memory-measurements.md` §5 on
> 2026-12-20, because every result in it already read SUPERSEDED or RETRACTED in that record's generated
> index (**D400**). That index still lists every row here, as `archive N`, and its status column names the
> row that superseded it. A section that mixes a current result with a retracted one stayed in the record.

> **A word of place inside a section — "above", "below", "two sections up" — still means the record it was
> written in**, not this file. The table says where each section stood, so the passage it points at can be
> found there; `check-measurements` reads this file with the record, so every `supersedes=` still resolves.

## Where each section stood, and what replaced it

| Section, as moved | Stood in `docs/memory-measurements.md` §5 between | The current result |
|---|---|---|
| And salience's OTHER two consumers cost miss as well (2026-08-28) | "Salience's RANKING voice is a net cost" and "The same ladder against an off arm that is actually OFF" | `salience-novelty-nw15-true-off`, the next section there: the re-measurement against a real off arm |
| Where the −26 actually goes, and two hypotheses that died finding out (2026-08-31) | "The first number against the FIELD's benchmark" and the next row's section | `locomo-fusion-sem-rel-only`, the next section here, itself superseded by `locomo-sem-rel-only-full-n1540` ("The retrieval ladder at FULL sample"), which also replaces the 16-point multi-hop residual |
| Per-source fusion clears cosine, and the 63.5% bar above is now STALE (2026-08-31) | the row above's section and "RETRACTED — ranking × the walk are NOT shown to be superadditive" | `locomo-sem-rel-only-full-n1540` |
| (n = 200, superseded above) At 40 slots of whole entries the walk reaches cosine (2026-09-02) | "RETRACTED in part — at 40 slots the walk is LEVEL with cosine" and "CONFIRMED at full sample — at 20 slots" | `locomo-3shot-full-40slot-n1540`, the section that stood above it |
| A real 4B judge SPENDS the +9.5 the oracle offers, and the audit says why (2026-09-03) | "The judge on the arm that is actually GOOD is worth +9.5" and "It was the DEPTH, not the model" | `locomo-judge-depth40-n200`, the section that stood below it |
| RETRACTED: the first decision grid let a SECOND correct answer into the options (2026-09-12) | "The backlog predicted a NULL and the run REFUTES it" and "A decision at 3-7 options" | `decision-shape-single-evidence`, the section that stood below it |
| RETRACTED the same day — a real annotator drifts, but this run measured it through a context no deployment has (2026-09-15) | "The embedding tool-selector at CATALOGUE scale" and "REFUTED: code cannot reconcile annotator drift" | `annotation-drift-corrected-context` ("The corrected run") |
| RV27 Track A: the profile gate passes 40 of 42 cases on the projection over curated memory (2026-10-28) | "The partial amendment on the real records" and "RV28: the prototype closes both declared gaps" | `profile-prototype-rv28`, the section that stood below it |
| Ended entries crowd the current ones out of the candidate window (MC1, 2026-10-30) | "RV28: the prototype closes both declared gaps" and "A widened window returns all 5 current entries" | `ended-entries-widened-n4`, the section that stood below it |

## The retired sections

### And salience's OTHER two consumers cost miss as well (`memory-salience`, 2026-08-28) <!-- result: id=salience-consumers-retention-only arm="shipped salience vs a `SalienceOff` control that was NOT off — labelled 'retention + store admission', actually RETENTION alone (`nomic-embed-text`)" metric=miss n="30 seeds × 6 shapes × 2 arms, paired per (seed, shape), run twice against two real embedders" value="+0.0384" ships=no status=RETRACTED -->

> **CORRECTION 2026-08-30 — every figure in this subsection and the two ladders below measures RETENTION
> ALONE, not "retention and store admission".** The arm labelled `SalienceOff` passed
> `saliencePolicies: null`, and `GraphMemoryEngine.NormalizeSaliencePolicies` substitutes the shipped
> `StructuralSaliencePolicy` for a null or empty collection ("empty does NOT mean off"). So the control arm
> judged every write at the shipped `NoveltyWeight` and wrote the signal **store admission reads** — the
> admission consumer was live in BOTH arms and cancels out of every paired difference here. The numbers are
> real and reproduce; the LABEL was wrong. `docs/FIXES.md` carries the incident and `pitfalls.md` the
> general trap. Read every Δ below as "what registering a retention policy costs", and note that the
> lexicographic verdict was also computed on miss alone until the same day.

D89 measured the RANKING voice and shipped it at 0. This measures what is left — retention and store
admission, the two consumers that actually ship ON (**but see the correction above: it separated only
retention**) — with the rank boost already at its shipped 0, so the
two studies do not overlap. `node devtools/dev.mjs memory-salience`, 30 seeds × 6 shapes × 2 arms, paired
per (seed, shape), run **twice against two real embedders**: positive Δ means salience makes recall worse.

| shape | `nomic-embed-text` | `embeddinggemma:300m` |
|---|---|---|
| baseline | +0.0375 * | +0.0117 * |
| low-reuse | +0.0489 * | +0.0313 * |
| high-reuse | +0.0240 * | +0.0044 * |
| high-noise | +0.0188 * | **−0.0251 \*** |
| many-candidates | **+0.0786 \*** | +0.0374 * |
| rare-critical | +0.0223 * | +0.0321 * |
| **mean combined Δ miss** | **+0.0384** | **+0.0153** |

`*` = the 95% paired interval excludes zero; 15 of 36 cells significant in each run.

**The direction replicates and the magnitude does not.** Five of six shapes are positive under both
embedders, so "salience costs miss through retention and admission" is not one embedder's artefact — but the
means differ by ~2.5× and **`high-noise` reverses sign**, so no single figure should be quoted as *the* cost.
That is D89's own lesson holding: it required a second embedder because the first run's reading did not
survive one. Here the second moderated the reading instead of refuting it.

**The sharpest cell is the class salience exists for.** `attribute (subject cue)` — a cluster stated once and
thereafter referred to obliquely, which is precisely "does not fade away" — is hurt on five of six shapes
under BOTH embedders (up to +0.266 / +0.138). Salience is worst at the case it was built for.

**It is not uniformly harmful**: `critical-rare` improves significantly on the shapes that stress rarity.

**This runs through a REAL embedder and refuses without one, changed 2026-08-28.** It previously built a
`FakeEmbedder` per replay, so "unlike anything already stored" was measured as "shares few words with
anything already stored" — a different quantity, and the one whose numbers Part 69 withdrew. Its two
siblings already refused; this one did not.

**`MaxSalience` is a SWITCH, not a dial, and its shipped default is dead configuration** (`memory-salience
--ceiling`, 30 seeds × 2 shapes × 5 arms, `nomic-embed-text`). The ladder was run because `MaxSalience` looked
like the bounded-admission lever Part 65 wanted. It is not:

| arm vs Off | baseline combined | many-candidates combined |
|---|---|---|
| `Max1` | +0.0016 [−0.0066, 0.0097] | −0.0085 [−0.0253, 0.0083] |
| `Max2` | +0.0375 * | +0.0786 * |
| `Max3` | +0.0375 * | +0.0786 * |
| `Max4` | +0.0375 * | +0.0786 * |

**`Max2`, `Max3` and `Max4` are identical in every cell**, so the ceiling never binds at 2 — and the reason
is arithmetic: salience is `Clamp(1 + NoveltyWeight × novelty, 1, MaxSalience)` with `novelty ∈ [0,1]` and
`NoveltyWeight = 1.5`, so the unclamped value cannot exceed **2.5**. The shipped `MaxSalience = 4` therefore
sits outside the reachable range and can never bind at all; the identity of the three arms further says no
write on this corpus reached even 2, i.e. novelty stayed at or below `(2−1)/1.5 ≈ 0.667`.
<br>**`Max1` is indistinguishable from Off on all four cells** (every interval includes zero) while still
REGISTERING a retention policy — the controls report `Max1 retention policies: 1` against `SalienceOff: 0`.
That is the measured form of an option-level neutral: at that ceiling the clamp makes
`StructuralSaliencePolicy` return `MemorySignals.Empty`, so the DI collection and
`NormalizeSaliencePolicies`' "empty does NOT mean off" contract are both untouched while the effect is gone.
<br>**So bounding salience's magnitude is `NoveltyWeight`'s job, not `MaxSalience`'s.** `MaxSalience` offers
exactly two reachable behaviours, full and off.

**And `NoveltyWeight` IS a real dial, measured the same way** (`memory-salience --novelty`, same 30 seeds ×
2 shapes, `nomic-embed-text`). Every prediction stated before the run held:

| arm vs Off | baseline combined | many-candidates combined | attribute (baseline) |
|---|---|---|---|
| `NW-1.5` | +0.0016 [−0.0066, 0.0097] | −0.0085 [−0.0253, 0.0083] | +0.0104 |
| `NW0` | *identical to `NW-1.5`* | *identical* | *identical* |
| `NW1.5` (shipped) | +0.0375 * | +0.0786 * | +0.2178 * |
| `NW3` | +0.0363 * | **+0.0954 \*** | **+0.2619 \*** |

**Turning the dial UP makes recall worse**, monotonically where it matters: many-candidates +0.0786 → +0.0954
and the attribute class +0.2178 → +0.2619. `NW1.5` reproduces the standalone run's cells exactly, which is
the control that says the ladder measures the same thing.
<br>**`NW-1.5` is byte-identical to `NW0`, and that refuted a shipped DOC rather than a value.**
`SalienceOptions.NoveltyWeight` claimed "a negative weight legitimately inverts the effect"; it cannot,
because `Math.Clamp(1 + w × novelty, 1, MaxSalience)` floors at 1, so any negative weight returns the neutral
value and no signal. The doc was corrected on 2026-08-29. Inverting the preference needs a different policy,
not a negative weight — which matters, because "prefer the FAMILIAR" is exactly the hypothesis the attribute
column above invites, and this knob cannot express it.

**What it does NOT settle, and the caveat did not weaken with a real embedder.** The corpus's noise is
TEMPLATED, so the second noise entry onward reads as familiar under *any* embedder — the novelty-inversion
concern stays unreachable by construction, and `memory-importance`'s `diverse-noise` shape is what reaches
it. `MinimumComparables` is still unswept and still documented "Unmeasured" in its own XML. **`MaxSalience`
and `NoveltyWeight` no longer are** — both ladders above are their measurement, and both XML docs were
corrected on 2026-08-29 to carry what those runs found rather than the "a starting point" they shipped with.
`MaxSalience = 1` makes `StructuralSaliencePolicy` return `MemorySignals.Empty` while remaining registered —
an option-level neutral that changes no DI registration. A bound on what salience may displace is therefore
a VALUE, not a mechanism somebody still has to design.
<br>**What the ceiling ladder leaves for someone to DECIDE rather than measure**: `MaxSalience`'s default of
4 is unreachable at `NoveltyWeight`'s own default, so two shipped defaults make one of them inert. Lowering
it is a no-op *on this corpus* and not in general — a consumer who raises `NoveltyWeight` would feel it —
which is why it is an owner's call and sits in `docs/task-archive.md` Part 216 rather than being quietly changed here.

### Where the −26 actually goes, and two hypotheses that died finding out (`memory-locomo --retrieval`, 2026-08-31) <!-- result: id=locomo-sem-rel-only-n200 arm="`+sem+rel-only` (semantic seeds on, `RetrievabilityWeight = 0` and `HopWeight = 0` — every other vote off)" metric=evidence-hit@k n="200" value="63.5%" ships=no status=CURRENT -->

Three ladders, 200 questions, model-free except where a judge is named, all against `vector` at **80.5%**.
Opened because the owner asked why search quality is not good enough; the gap turned out to decompose
cleanly, and neither of the first two explanations survived.

| arm | multi-hop | temporal | open-domain | single-hop | **overall** |
|---|---|---|---|---|---|
| `lyntai` (shipped) | 45.9% | 47.6% | 33.3% | 62.4% | **54.5%** |
| `+sem` (`SemanticSeedOptions.K = 20`) | 51.4% | 50.0% | 33.3% | 65.1% | 57.5% |
| `+sem80` | 51.4% | 47.6% | 33.3% | 61.5% | 55.0% |
| `+forget0` (`RetrievabilityWeight = 0`) | 51.4% | 54.8% | 41.7% | 67.0% | **60.0%** |
| `+rel-only` (also `HopWeight = 0`) | 51.4% | 54.8% | 41.7% | 67.0% | 60.0% |
| `+sem+mult` (magnitude preserved) | **64.9%** | 64.3% | 41.7% | 61.5% | 61.5% |
| `+sem80+mult` | 27.0% | 9.5% | 8.3% | 25.7% | **21.5%** |
| `+forget0+oracle` (PERFECT judge) | 64.9% | **85.7%** | 58.3% | 80.7% | **77.5%** |
| `vector` (plain cosine) | 81.1% | 81.0% | 58.3% | 82.6% | **80.5%** |

`items/q` is 20.0 on every arm, so **nothing is filtered before ranking** — the column exists to catch that
and it is clean.

**Decay costs 5.5 points and no more.** `+forget0` removes forgetting's vote from ranking and improves every
category. LoCoMo rewards a perfect archive by construction, so some of this is the benchmark punishing the
design's premise rather than a defect — but it bounds that share at 5.5 of 26.

**HYPOTHESIS 1, REFUTED: "the edges aren't connecting evidence to queries."** The n-shot walk recovers only
+1.5/+1.0 (Part 118), so a map argument predicts recovery the walk does not deliver — but **D59 already
decomposed this**: 100% of misses are reachable-but-outranked, 0% unreachable. The pool holds the evidence.

**HYPOTHESIS 2, REFUTED: "RRF flattens the cosine magnitude, so preserve it."** `MultiplicativeRankingPolicy`
nets **+1.5** overall. It is not nothing — multi-hop goes 51.4 → 64.9, exactly what a PERFECT judge achieves
there — but single-hop pays it back (67.0 → 61.5). And `+sem80+mult` **collapses to 21.5%**: multiplicative
ranking over a large pool is actively destructive, which is worth knowing before anyone reaches for it.

**What survives is sharper, and it was visible in the first table.** `+sem` (57.5%) is WORSE than `+forget0`
(60.0%). At `SemanticSeedOptions.K = 20` the pool provably contains cosine's entire top-20 — the exact set that
scores 80.5% — and the engine ranks them out. At 80 seeds it holds cosine's top-80 and still scores 55.0%.
**Adding good candidates makes it worse.** `GraphNode.Relevance`'s own contract names the mechanism: for a
lexical hit it is "a backend's own normalized rank POSITION within one seed, not a portable score", while a
semantic seed carries a COSINE. The fusion treats two incomparable scales as one signal.

**The judge recovers what ranking loses, and is still not enough.** A perfect judge promoting before the cut
takes 60.0% → 77.5%, beating cosine on temporal (85.7 vs 81.0) and tying it on open-domain. That is D59
confirmed on this workload. But **cosine at 80.5% beats the engine WITH a perfect judge**, so on a
uniform-history search workload the graph is not paying for itself, and no arm on this ladder makes it.

**Read the oracle as a CEILING.** It endorses exactly the evidence LoCoMo names, agrees with the metric by
construction, and says nothing about any real model's accuracy. Its purpose is to price the mechanism before
spending a model run — the stance `memory-annotation` takes with a perfect annotator.

**CONFIRMED 2026-08-31, on a PRE-REGISTERED prediction.** The arm that isolates it — `+sem+rel-only`,
semantic seeds present and every other vote off, so relevance alone orders a pool provably containing
cosine's entire top-20 — was written with both branches stated in the source before it ran: *reaching ~80%
means the WEIGHTS diluted a good ordering; staying near 60% means the defect is RELEVANCE ITSELF.*

| arm | multi-hop | temporal | open-domain | single-hop | overall |
|---|---|---|---|---|---|
| `+sem+rel-only` | 51.4% | 64.3% | 41.7% | **69.7%** | **63.5%** |

**63.5% is the second branch.** Strip every other vote, hand relevance the right candidates, and it still
loses 17 points to cosine. **The weights were never the problem**, which retires weight-tuning as a direction
— though the arm is now the best mechanical configuration measured, and it is one line.

**The mechanism is visible in the harness's own control output**, and it is why no weighting can fix it:

```
returned Relevance : 0.963, 0.700, 0.738, 0.690, 0.900, …
semantic  cosines  : 0.742, 0.732, 0.726, 0.723, 0.721, …
```

Lexical hits carry a rank POSITION (0.963, 0.900), semantic seeds carry a COSINE (0.742, 0.732), and the two
are compared directly on one field. The lexical values sit systematically higher, so a semantic candidate is
outranked *by construction* however good its similarity — which is also why ADDING semantic seeds makes the
arm worse rather than better.

**What that leaves as a direction** (a design question, not a measured result): relevance has to be
comparable before it is ranked — normalised per SOURCE, or each source ranked within itself and fused
afterwards. Neither is measured, and `GraphNode.Relevance`'s contract would have to change, since it
currently promises only a backend-specific position.

**What is NOT settled.** Whether a real judge approaches 77.5% (the arm exists, `+forget0+judge`, and has
never completed). Whether multi-hop's residual — 64.9% even with a perfect judge, against cosine's 81.1% — is <!-- result: id=locomo-multihop-residual-oracle arm="`+forget0+oracle` (PERFECT judge) multi-hop residual against `vector`" metric=evidence-hit@k n="200" value="16 points" ships=no status=RETRACTED -->
evidence outside `VerificationDepth`, which no judge quality could reach. And every figure here is one
embedder on one workload.

> **Both open questions were answered later and neither survived as posed** (2026-09-02/03, subsections
> below). The multi-hop residual reads **3.2** points at full sample rather than 16, on a pre-fusion premise
> **D103** had already superseded. And `+forget0+judge` no longer exists: the real-judge arm was re-aimed
> onto `+sem+rel-only`, whose oracle reaches 92.5% where `+forget0`'s reaches 74.6% — so "does a model
> approach 77.5%" was a question about a dominated configuration.

### Per-source fusion clears cosine, and the 63.5% bar above is now STALE (`memory-locomo --retrieval`, seed-source fusion, 2026-08-31) <!-- result: id=locomo-fusion-sem-rel-only arm="`+sem+rel-only` under per-source seed fusion (`IMemorySeedSource`, D103); SQLite store, `nomic-embed-text`" metric=evidence-hit@k n="200" value="83.0%" ships=no status=CURRENT supersedes="locomo-sem-rel-only-n200" -->

`docs/task-archive.md` Part 235's surviving direction — make `Relevance` comparable before it is ranked —
shipped as `IMemorySeedSource` (**D103**): `ReciprocalRankFusionPolicy` now fuses each source's own ranked
list instead of one pooled `Relevance` field. **This measurement is what the 63.5% figure two sections up
predates.** That number was `+sem+rel-only` BEFORE this shipped; the same arm, same name, now reads 83.0%
below — read the table here, not the one above, for the current best mechanical arm.

**Controls, read before the result** — the same three the harness has reproduced before, run twice on tree
`7e77020`:

| control | why it cannot move | expected | read (both runs) |
|---|---|---|---|
| `vector` | never touches the graph store | 80.5% | **80.5%** |
| `+rel-only` | no semantic seeds, so a single ranked source | 60.0% | **60.0%** |
| `lyntai` (shipped) | semantic seeds not registered | 54.5% | **54.5%** |

All three reproduce to the decimal — the harness did not move under this change.

**One designated control failed, and it was a SPEC error, not a harness defect.** The design spec listed
`+sem+rel-only` as a control expected to *"reproduce 63.5% with the plumbing inert."* It read 83.0% instead:
that arm registers semantic seeds, so it is the arm MOST sensitive to per-source fusion, not the least. It
was never a valid control — `vector` was always the real one.

| arm | before this change | run 1 | run 2 |
|---|---|---|---|
| `+sem+fuse` | — | **76.5%** | **76.5%** |
| `+fuse` (lexical only) | 54.5% (`lyntai`) | **54.5%** | **54.5%** |
| `+sem+rel-only` | 63.5% | **83.0%** | **83.0%** |
| `vector` (plain cosine) | 80.5% | 80.5% | 80.5% |

**The first pre-registered branch fired.** `+sem+fuse` clears the old 63.5% bar; `+fuse` (a single source,
where the weight-shift confound the spec pre-registered cannot occur by construction) does not move at all.
The gain is per-source fusion, not an incidental reweighting.

**`+sem+rel-only` at 83.0% is the actual best mechanical arm, above plain cosine's 80.5%** — the first time
this engine has beaten the formula it was losing to by 26.0 points two sections up. Category detail:
multi-hop 81.1% against cosine's own 81.1% (equal, where `docs/task-archive.md` Part 235 recorded 64.9%
even with a PERFECT judge), single-hop 87.2% against cosine's 82.6%.

**Reproducibility establishes DETERMINISM, not a noise bound.** The two runs' arm tables are byte-identical.
This harness is deterministic by construction — each conversation ingested once, cloned per question,
embeddings cached — so there is no stochastic variation to bound; the repeat can only detect
non-determinism, and found none.

**Two readings that are not independent evidence.** `+sem+fuse` and `+sem` are identical at 76.5% because
`+sem+fuse` IS `+sem` once RRF fuses per source by default — their config tuples match except the name
(`MemoryLocomoBench.cs:247` vs `:358`), so the arm is permanently redundant and will never disagree with its
twin. And `+sem+hop0` still matches `+sem` exactly, as before.

**An unplanned side effect: the Multiplicative arms moved**, `+sem+mult` to 60.5% and `+sem80+mult` from a
recorded 21.5% to **57.0%**. `MultiplicativeRankingPolicy` itself was never touched — `SemanticSeedSource`
now reports `Matched = true` carrying its clamped cosine as `Relevance`, so the policy's own
`Matched is null ? 1 : Relevance` read stops treating a semantic seed as "nobody asked" and starts
multiplying an honest relevance into the product.

**No default moved.** Clearing the bar earns the seam; whether semantic seeding ships ON is a separate
decision on separate evidence, and `SemanticSeedOptions` is still not registered by default.

**83.0% is a SQLite number, and two of four shipped backends never reach this path.**
`InMemoryMemoryGraphStore` reports a flat `Relevance` for every lexical match and `Matched null` for every
subject fetch, and the file graph store shares its core (`docs/DECISIONS.md` D174), so under the shipped
default registration (lexical + subject, no semantic) no candidate carries a rank and the recall runs the
pre-branch pooled fallback — this measurement never touches either store. `MultiplicativeRankingPolicy` still ranks on the pooled `GraphNode.Relevance` field, so the
mixed-scale defect this fusion removes survives unchanged in the second shipped ranking policy; see
`docs/DECISIONS.md` D103.

**What this does not settle**, same shape as the section above: one workload (LoCoMo rewards a perfect
archive and penalises forgetting by construction; LongMemEval knowledge-update — the shape this design
actually claims — was not run); one embedder (`nomic-embed-text` only; `embeddinggemma:300m` sits on this
machine unused, and earlier sweeps found the two disagree by ~2.5× and reverse sign on one shape); and the
real-judge arm (`--no-judge`), still unrun. `items/q` is 20.0 on every arm, so no arm is filtered before
ranking here either.

### (n = 200, superseded above) At 40 slots of whole entries the walk reaches cosine (`memory-locomo`, 2026-09-02) <!-- result: id=locomo-3shot-full-40slot-n200 arm="`lyntai-fused-3shot-full` (+ the walk, 39.7 items/q) against `vector-40`" metric=token-f1 n="200" value="+0.9" ships=no status=RETRACTED -->

**Instrument.** `node devtools/dev.mjs memory-locomo --n 200 --no-judge`, seed 12345, reader `gemma3:4b`,
embedder `nomic-embed-text`, 3,487s. Raw output: the gitignored
`devtools/_locomo-40slot-v2.txt` <!-- link-ok: gitignored raw sweep output, named as provenance for the table below -->.
`lyntai-fused-3shot-full` is the three-shot walk asking for `MemoryDetail.Full` (**D104**) — the only arm
size-matched to `vector-40` on BOTH axes.

| arm | token-F1 | unknown | items/q | chars/q |
|---|---|---|---|---|
| `lyntai` (shipped defaults, 1 shot) | 19.9% | 53 | 20.0 | 2,283 |
| `lyntai-fused` (+ fused ranking) | 28.9% | 30 | 20.0 | 2,289 |
| `lyntai-fused-api` (+ full detail) | 41.1% | 12 | 20.0 | 3,583 |
| **`lyntai-fused-3shot-full`** (+ the walk) | **44.8%** | 6 | 39.7 | 7,084 |
| `vector` | 41.5% | 12 | 20.0 | 3,541 |
| `vector-40` | 43.9% | 5 | 40.0 | 6,924 |

**1. The engine ends AHEAD, and the whole ladder is worth stating in one line.** Shipped defaults at one shot
score 19.9%; ranking, detail and the walk take it to **44.8%** against plain cosine's 43.9% at 40 slots, for
2.3% more context. `unknown` falls from 53 refusals to 6, against cosine's 5.

**2. Read +0.9 as LEVEL-or-slightly-ahead, not as a win.** This run measures its own noise floor: the
harness-rehydrated and API arms send byte-identical prompts and score **40.7 against 41.1** — a 0.4-point
spread from reader nondeterminism alone, replicating the 0.4 seen in the previous run. **+0.9 is about twice
that floor**, which is suggestive and not decisive. The claim that survives is that the engine is no longer
behind, which is a change from every previous reading here.

**3. What the fix was worth, isolated.** The same arm scored 42.0% before expansion honoured the detail
request, when it held 20 whole items and ~20 truncated ones (6,053 chars). Making the discovered items whole
too is **+2.8** and +1,031 chars.

**4. The pre-registration was HALF right, and the wrong half is the interesting one.** It called 40–45%
(44.8 ✓) but said explicitly *"NOT reaching `vector-40`'s 44.5"* (✗), reasoning that the walk's items 21–40
are graph NEIGHBOURS while cosine's are the next-most-similar turns, so the two populations should not be
worth the same. **At this reader tier they are** — the neighbours a walk discovers are as useful to an
answer as reading further down the cosine list, which is the strongest result this benchmark has produced
for the design and the one it was built to test.

**Not settled.** n = 200, one reader tier (`gemma3:4b`), one embedder, one workload. +0.9 needs the full
1,540 to become a claim rather than a direction, and the category splits are not resolved at this sample.
Nothing here licenses a default moving: `MemoryDetail.Full` is opt-in precisely because the cheap first load
is what a different consumer wants (**D100**).

### A real 4B judge SPENDS the +9.5 the oracle offers, and the audit says why (`memory-locomo --retrieval`, 2026-09-03) <!-- result: id=locomo-judge-4b-depth80-n200 arm="`+sem+rel-only+judge` (gemma3:4b, shipped `VerificationDepth` 4× = 80)" metric=evidence-hit@k n="200" value="72.5%" ships=no status=CURRENT -->

The subsection above prices what a PERFECT judge could recover on this base. This is the same arm with the
shipped `LlmMemoryVerificationPolicy` behind it — the seam a deployment actually switches on, exercising the
shipped prompt, parsing, depth handling and fail-open behaviour — reading this machine's local `gemma3:4b`.

**Instrument.** `memory-locomo --retrieval --n 200 --arms
+sem+rel-only,+sem+rel-only+oracle,+sem+rel-only+judge,vector`, 2052.1s; then the arm and its base alone,
1340.7s. Raw output, both gitignored:
`devtools/_locomo-real-judge.txt` <!-- link-ok: gitignored raw sweep output, named as provenance for the tables below -->
and `devtools/_locomo-real-judge-repeat.txt` <!-- link-ok: gitignored raw sweep output, named as provenance for the tables below -->.
All three model-free controls reproduce (`+sem+rel-only` 83.0%, `+sem+rel-only+oracle` 92.5%, `vector`
80.5%), and the repeat reproduces the judge arm **cell for cell**.

| arm | multi-hop | temporal | open-domain | single-hop | **overall** |
|---|---|---|---|---|---|
| `+sem+rel-only` | 81.1% | 81.0% | 58.3% | 87.2% | **83.0%** |
| `+sem+rel-only+oracle` | 86.5% | 95.2% | 75.0% | 95.4% | **92.5%** |
| **`+sem+rel-only+judge`** (gemma3:4b) | 70.3% | 78.6% | 41.7% | 74.3% | **72.5%** |

**1. It costs 10.5 points where a perfect judge gains 9.5**, and it loses in every category. This is the
third branch of the prediction registered in the ladder before the run — *below the unjudged base*.

> **CORRECTED the same day by the depth ladder below, and the correction is the more useful half.** This
> subsection read the result as a **capability floor**. It is a **depth×capability interaction**: at half
> this run's `VerificationDepth` the SAME model on the SAME arm is level with no judge, so the 10.5-point
> loss belongs to the shipped depth default at least as much as to the model tier. The caveat this run put
> into `LlmVerificationOptions.ClientName` was corrected with it. The mechanism below — a candidate list so
> long the model stops discriminating — is what the "capability floor" reading was missing, and this
> subsection's own limits section is what named it.

**2. The arm cannot be silently inert, which is the first thing to rule out.** Fail-open returns
`MemoryVerification.NoOpinion`, which leaves the ranking untouched — so a judge that failed, refused, timed
out or emitted unparseable JSON on every call would score the base's **83.0% exactly**. 72.5% is only
reachable by a judge that answered and was wrong. The audit confirms it directly: **0 of 200 calls
declined**.

**3. What the model actually did**, from the `JudgeAudit` decorator (the shipped policy, delegated untouched,
scored against LoCoMo's own evidence labels — the same labels the oracle and the arm's own column use):

| | per call |
|---|---|
| candidates shown | 80.0 — `VerificationDepth`, 4 × the recall's limit of 20 |
| endorsed | **29.1** |
| evidence among those shown | 1.19 |
| **precision** | **2.6%** (151 of 5,829 endorsed were evidence) |
| **recall** | **63.4%** (151 of 238 evidence shown) |
| declined — fail-open | 0 of 200 |
| judged "none relevant" | 0 of 200 |

**4. The endorsement set is BIGGER than the page, so promotion cannot refine — it REPLACES.** 29.1
endorsements against a limit of 20: promotion moves every endorsed candidate ahead of the cut keeping the
policy's order within each group, so the returned page becomes *the 20 best-ranked of the 29 endorsed* and
**everything unendorsed is pushed off entirely, however well the ranking placed it**. That is the whole
mechanism: at 63.4% recall the judge fails to endorse a third of the evidence it was shown, and each of
those is not merely un-promoted but demoted below 29 other candidates.

**5. The judge beats chance, and it does not matter.** Evidence is 1.19 of 80 shown, so it is **1.49%** of
the pool; the model endorses at **2.59%** precision — a **1.74×** lift. Read the other way it recalls 63.4%
while endorsing 36.4% of the pool, which is the same 1.74×. So the endorsements carry real signal. They
still destroy the result, because the ranking they overwrite is far better than 1.74× over chance: it puts
evidence on the page for 83.0% of questions. **A verifier does not need to be good to be consulted; it needs
to be better than what it displaces.**

**What this does NOT say.**
- **One model, one workload, one embedder, n = 200.** It is not a claim that 4B judges are useless, nor that
  the seam is wrong — `+oracle`'s +9.5 on this same base says promotion has genuine work to do here.
- **The judge is shown 120-character DERIVED headlines** (`GraphMemoryOptions.HeadlineChars`, what the
  engine writes when a caller authors none), not full turns. A deployment authoring real headlines is giving
  its judge a different and probably easier task, and that is untested.
- **Temperature is 0** (`SweepDoubles.OpenAiCompatibleChat`), so the exact reproduction bounds HARNESS
  variance and says nothing about sampling variance. A judge run at a real temperature is unmeasured.
- **A `VerificationDepth` of 80 is a choice this run inherited**, not one it tested. A shallower depth
  shows the model fewer chances to be wrong and is the obvious next arm if anyone wants to rescue this.

### RETRACTED: the first decision grid let a SECOND correct answer into the options (`memory-decision`, 2026-09-12) <!-- result: id=decision-shape-hard-n200 arm="the first `memory-decision` grid — gold taken as the FIRST evidence id, so a question's other evidence turns stayed eligible as distractors" metric=forced-choice-accuracy n="200 trials x 5 list lengths, run twice" value="rerank 53.5% at N=7, since corrected to 67.4%" ships=no status=RETRACTED -->

Kept rather than deleted, because what it got wrong is instructive and the control that caught it is
reusable. LoCoMo's `evidence` is a LIST: **409 of 1,540 scored questions (26.6%) carry more than one
evidence turn present in their own conversation — 97.9% of the multi-hop class.** The grid took the first
evidence id as gold and left the rest in the distractor pool, where — being highly query-similar by
construction — they were exactly what a cosine-ranked pool selects. So a quarter of the trials had a second
correct option while the prompt asserted *exactly one* answers, and a multi-hop question has no single
answering turn at all. <!-- result: id=decision-generative-score-ties arm="the same grid's generative tie counts, taken under the retracted trial construction AND a tie rule since changed" metric=forced-choice-accuracy n="200 trials x 5 list lengths" value="score-4b 100/200 ties at N=3 rising to 121/200 at N=7" ships=no status=RETRACTED -->

**The bias had a direction, and one arm proves it.** Re-measured clean, every arm that actually reads the
options gained — `rerank` **+13.9 to +15.5**, `select-4b` **+7.1 to +13.0**, `cosine` +8.2 — while
`select-1b` moved **−0.3 to +2.9**, i.e. not at all, because it emits a constant and cannot benefit from
options being cleaner. **The contamination was compressing the gap between judgement and none**, which is
the axis the retracted write-up argued from. It also reversed a headline: the 468 MB cross-encoder read 3.0
points BEHIND the 2.49 GB instruct model and actually sits ahead of it.

**The general trap — a dataset's ground truth is a SET, and taking its first element makes the rest
distractors — is `.agents/knowledge/pitfalls.md`.** Nothing in the run could have shown it: `oracle` was
hardcoded to 100%, so the one control aimed at gold labelling could not fail.

### RETRACTED the same day — a real annotator drifts, but this run measured it through a context no deployment has (`memory-annotation-drift`, 2026-09-15) <!-- result: id=annotation-drift-three-models arm="the SHIPPED `LlmMemoryAnnotationPolicy` against three local chat models — `qwen2.5-0.5b-instruct` q4_k_m (491,400,032 B), `gemma-3-1b-it` Q4_K_M (806,058,240 B), `gemma-3-4b-it` Q4_K_M (2,489,757,856 B) — 8 entity clusters x 4 facts, English and Chinese" metric=drift-rate n="24 eligible facts per model per language (32 annotated, 8 anchors)" value="41.7% to 87.5%; no monotone relationship with model size" ships=no status=RETRACTED -->

**The mechanism's CEILING was measured with a perfect annotator and the live test asserts only that SOME
handle is shared by two of three facts. Neither is a rate, and the rate is bad.** Two facts link because
their subjects MATCH, so a model that phrases the same entity differently each write connects nothing —
DRIFT is how often it does that when the anchor handle was in `Known` and reuse was there for the taking.

| model | on disk | lang | drift | collapse | empty | distinct handles |
|---|---:|---|---:|---|---:|---:|
| **PERFECT (self-check)** | — | both | **0.0% (0/24)** | 0 of 8 | 0 | 8 |
| `qwen2.5-0.5b-instruct` | 491,400,032 B | english | 62.5% (15/24) | 1 of 35 | 0 | 35 |
| `qwen2.5-0.5b-instruct` | 491,400,032 B | chinese | 70.8% (17/24) | 0 of 47 | 0 | 47 |
| `gemma-3-1b-it` | 806,058,240 B | english | 76.2% (16/21) | 1 of 22 | 3 | 22 |
| `gemma-3-1b-it` | 806,058,240 B | chinese | 58.3% (14/24) | 1 of 21 | 0 | 21 |
| `gemma-3-4b-it` | 2,489,757,856 B | english | **87.5% (21/24)** | 5 of 14 | 0 | 14 |
| `gemma-3-4b-it` | 2,489,757,856 B | chinese | **41.7% (10/24)** | 2 of 8 | 0 | 8 |

**SIZE IS NOT THE LEVER.** 5x the bytes makes English WORSE (62.5% → 87.5%) and Chinese BETTER
(70.8% → 41.7%). There is no monotone relationship in either direction, and the best English model is the
worst Chinese one — so **a deployment cannot pick an annotator by size, and cannot carry a choice across
languages.** That is the same shape §3 already records for the selective seams: the model, never the size.

**The two failure modes are OPPOSITE, and the handle count names them.** Distinct handles over the same 32
facts run 35/47 → 22/21 → 14/8 as the model grows. The 0.5B invents a near-unique handle per fact — too
SPECIFIC to ever match. The 4B generalises to topic-level handles that span unrelated clusters (5 of 14
collapse in English against 1 of 35 for the 0.5B) — too GENERIC to distinguish. Both fail to link, and a
prompt fix aimed at one would move the other the wrong way.

**Three controls, because drift alone is vacuous.** A model answering one handle for everything drifts 0%
and links everything; one answering nothing drifts 0% and links nothing. So COLLAPSE and EMPTY are reported
beside it, and the **self-check gates the table**: a perfect annotator scores 0.0% drift, 0 collapse, 0
empty and exactly 8 handles for 8 clusters, which is what separates "models drift" from "the scorer is
broken". Every figure above reproduced exactly on a second run of all three models.

**What this does NOT say.** The fixture is SYNTHETIC — the weakest evidence tier here — so read the
directions and not the magnitudes. It measures the annotator alone: no engine, no store, no recall, so it
says nothing about how much recall quality the drift actually costs, which is the question
`memory-annotation`'s ceiling answers from the other end. Three models, all local and quantised, all
small-to-mid; nothing here is evidence about a frontier model. And the drift reference is the cluster's
FIRST labelled fact, which is the item's own definition ("invents past a perfectly good existing subject")
and is stricter than "the cluster is connected at all". `ships=no`.

### RV27 Track A: the profile gate passes 40 of 42 cases on the projection over curated memory, and each broken projection fails its own bucket (`memory-profile`, 2026-10-28) <!-- result: id=profile-track-a-gate arm="the projection over curated memory (D224, `ProfileOverCurated`) on SQLite and files, and five projections with one deliberate flaw each on SQLite — `node devtools/dev.mjs memory-profile`" metric=case-pass n="42 cases in 9 buckets per arm, 7 arms, one run each; the same run repeated, and run again before and after the one defect it found" value="projection 40/42 on both stores (7 buckets 100%, concurrent-writes 3/4, export-import 3/4: the two declared gaps); in-place correction 3/7 of corrections-history, ranked read 2/4 of zero-model-read, unchecked correction 1/4 of concurrent-writes, replay that writes again 2/4 of replayed-event, shared subjects 0/6 of isolation" ships=no status=CURRENT -->

Tier: **none**. RV27's Track A is the model-free half of the profile benchmark RV27 filed (`docs/task-archive.md` Part 387): a gate, so a
bucket is scored by how many of its cases pass and never folded into one accuracy figure. No model, judge or embedder
runs, and every read in it asks the store exact verbs only. It runs the projection **D224** chose
(`tests/Lyntai.Tests/Memory/Prototype/ProfileOverCurated.cs`), test-only code over shipped store interfaces: it adds no
public type, package or default. The cases are `ProfileTrackA.cs` beside it, linked into the bench, and
`ProfileTrackATests` pins the same set in `verify`. Docker was not needed: the Postgres store is not an arm.

**The cases.** VN2's scenarios first, then **D220**'s (a partial amendment, a schema rename, a partial correction, an
older export imported), then the shape the real records showed in `corpus-amendments-supersession` and
`vn2-partial-amendment-real-records`: a decision of eight fields amended in turn, one of them twice, because 97% of
amendments leave other fields standing and the records do not name the field (46% decisive), so every case here names
it and Track A cannot say how it was found. Each bucket and its cases:

| bucket | cases | what a pass means |
| --- | ---: | --- |
| `exact-reads` | 6 | what was set reads back exactly, in 60 fields, with awkward values, after a later session, and a neighbouring field id never bleeds |
| `zero-model-read` | 4 | no model seam to reach, a read asks the store only list/get verbs and writes nothing, and the current value is the one that holds, not the best match |
| `corrections-history` | 7 | a correction ends and never edits: history, as-of, a value that returns, a stale or missing claim refused, no sweep removes a claim |
| `isolation` | 6 | reads, history, forget, export and a correction stay inside their subject, including a handle read under another subject |
| `concurrent-writes` | 4 | of 2 or 8 writers on one claim exactly one is told it applied and what reads return is theirs; 16 fields written at once all land; one event delivered four times is one claim |
| `replayed-event` | 4 | a replayed set, correction, old event after the field moved on, and import write nothing |
| `partial-amendment` | 4 | one field changes and the rest stand, a correction writes no other row, a many-field record amended in turn, a bundle makes the second writer stale |
| `schema-rename` | 3 | claims move with their history, no other field or subject moves, an export from before the rename brings the old id back and renaming again merges it |
| `export-import` | 4 | an export read elsewhere is alike, a value that returns survives it, an older export is a dispute and never wins, and never rewrites or reopens what the target holds |

**The projection: 40 of 42, and the two it fails are findings.** The gate found three things on VN2's projection.
(1) **A defect, fixed here:** a correction took any row id as its predecessor, so a handle read under `u1` and named
for `u2`'s field ended `u1`'s claim and wrote one to `u2`; the projection now refuses a handle whose row is not of
that subject and field (`isolation/a-handle-from-another-subject-corrects-nothing`, and the comparison below). (2)
**A limit of the design, declared:** `CuratedMemoryEngine.ImportAsync` adds each entry with `dedup: true` on (kind,
content), so a field that held `Paris`, `Berlin`, `Paris` comes back from an export as two claims and the returning
value is lost (`export-import/a-value-that-returns-survives-an-export`, both stores, every run). **D224** says a replay
is found by a claim id, and an import's identity is the content. (3) **A race, declared:** a set finds its claim by id and
then adds it, two steps no store verb makes one, so one event delivered to four writers at once left more than one claim
in 16 to 20 of 20 trials on SQLite and in 3 to 12 of 20 on files in the runs here
(`concurrent-writes/one-event-delivered-to-four-writers-at-once-is-one-claim`). Two writers on one CORRECTION are not
affected: the revision check gave one winner in every trial, as `vn2-concurrent-corrections` found. A declared gap is a
ratchet: `ProfileTrackATests` requires the projection to fail exactly these (the files race only may), so closing one
fails its entry until it is removed, and any other failure is a regression. RV28 closed them (`profile-prototype-rv28`).

| bucket (cases passed) | projection, SQLite | projection, files | in-place correction | ranked read | unchecked correction | replay writes again | shared subjects |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `exact-reads` | 6/6 | 6/6 | 6/6 | 4/6 | 6/6 | 6/6 | 6/6 |
| `zero-model-read` | 4/4 | 4/4 | 4/4 | **2/4** | 4/4 | 4/4 | 4/4 |
| `corrections-history` | 7/7 | 7/7 | **3/7** | 4/7 | 6/7 | 7/7 | 7/7 |
| `isolation` | 6/6 | 6/6 | 6/6 | 6/6 | 6/6 | 6/6 | **0/6** |
| `concurrent-writes` | 3/4 | 3/4 | 0/4 | 1/4 | **1/4** | 3/4 | 2/4 |
| `replayed-event` | 4/4 | 4/4 | 1/4 | 4/4 | 2/4 | **2/4** | 4/4 |
| `partial-amendment` | 4/4 | 4/4 | 2/4 | 3/4 | 3/4 | 4/4 | 4/4 |
| `schema-rename` | 3/3 | 3/3 | 2/3 | 1/3 | 3/3 | 3/3 | 2/3 |
| `export-import` | 3/4 | 3/4 | 1/4 | 1/4 | 3/4 | 3/4 | 3/4 |

**What the broken projections show.** Each differs from the projection at one verb (`ProfileFlaws.cs`): **in-place
correction** rewrites the entry it replaces, so the past is gone (the February value reads nothing, a returning value
and a capacity sweep both lose a claim); **ranked read** asks the store's keyword search and returns its first hit, so a
validity question is answered by relevance (`SearchAsync` is caught by the verb log, and the current value is wrong in
the cases where the older text matches better); **unchecked correction** ends the old entry with no revision check, so
both of two writers are told they applied; **replay that writes again** adds a claim a second time; **shared subjects**
gives every subject one task key. Each fails the bucket it should, and **every bucket is failed by some broken
projection**, so no bucket is one the instrument cannot see. A broken projection fails more buckets than its own, because
the cases overlap by design: the bucket in bold is the one the flaw is about, and it is the one `ProfileTrackATests`
requires. A cell outside it moves by a case between runs where the outcome depends on a race (ranked read's
`concurrent-writes` read 0/4 in one run and 1/4 in another). **A bucket without a failing flaw is vacuous, so adding a
case needs a flaw that fails it.**

**The comparison.** `bench-compare` on two runs of the same code pairs 294 rows with 0 disagreements. On the run before
and the run after the handle fix, the same 294 questions pair with one disagreement in each of four arms, all in
`isolation` (6 cases: 5 passed before and 6 after; McNemar exact p=1.000, since one discordant pair cannot reach
significance): the projection on both stores, and the two broken projections that delegate their corrections to it and
still pass the case (**ranked read** and **replay that writes again**). The other three arms do not move: two carry the
check themselves, and **shared subjects** fails the case either way. That is a bucket moving for a named cause, and the
pairing shows exactly the change made.

**What it does not hold.** Track B's cases (negation, a third party's speech, reported speech, a one-off request
against a standing preference) need an extractor choosing attribute ids, which **D217** says is not built; scopes that
conflict and a provider fault have no seam in the projection. The two costs **D224** names for RV28 are not injected
here: a crash between a correction's two writes, and a claim whose content no longer matches its id after the catalog's
own edit path changed it in place. The Postgres store is not an arm. One run per arm, a deterministic gate rather than a
rate, so a pass is not a significance claim: what separates arms is a bucket's cases and which of them fail.

### Ended entries crowd the current ones out of the candidate window: 0 of 5 current entries returned once 100 ended ones match better (MC1, 2026-10-30) <!-- result: id=ended-entries-crowd-page-n4 arm="graph engine on the in-process store, per-write ageing, default limit; 5 current entries written first and N ended ones (EndAsync) written after, all matching the query" metric=current@k n="4 corpora (N = 0, 20, 100, 500), one run each, deterministic" value="5/5 at N=0 and N=20, 0/5 at N=100 and N=500; History returns 10 throughout" ships=yes status=CURRENT -->

**Measured, not fixed here.** The validity reading is applied to the page after the candidates are gathered
(`docs/memory.md` §9), so a scope where ended entries outrank the current ones on the query loses the current ones
entirely, not only a few places. It is a property of where the filter sits, not a lost or doubled end: the race cases,
the retry and the failed-end case in `MemoryEndTests` and the four store facts find none. Its repair is
`ended-entries-widened-n4` below, which reads the same corpus after the engine widens its window. One deterministic run per
corpus on the in-process store; no SQLite or Postgres arm, no embedder.
