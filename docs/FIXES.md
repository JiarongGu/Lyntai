# Fix log

Per-incident records: **symptom → root cause → fix → verification**, plus the commit that introduced the
bug. Newest first. The other two homes, so nothing has to be guessed (`.claude/rules/repo-mechanics.md`
§Fix log): a decision and its reasoning goes to `docs/DECISIONS.md`; the reusable trap a fix revealed goes
to `.agents/knowledge/pitfalls.md`; the release-facing line goes to `CHANGELOG.md`.

---

## 2026-12-20 — The SQL stores' keyed replay of a supersession with no reason answered its predecessors `Changed`

**Symptom.** A keyed `SupersedeWithAsync` with a null reason, repeated, answered each predecessor `Changed` on SQLite and Postgres and
`Ended` on the in-memory and file stores, though the successor held every one.

**Root cause.** `GraphSupersedeSql.ReplayedAsync` read "ended by this successor" as `ended_reason IS NOT NULL AND superseded_by =
successor`. The reason was a proxy that held only while the call demanded one; **D411** let it be null, and the in-process replay
(`MemoryGraphState.PlanSupersedeWith`) had always judged by the successor alone. Nothing else reads the reason as "ended": the engine's
replay, the file journal's `ended` line, export and import already carry a null reason as an end without one.

**Fix.** The SQL replay judges by `superseded_by` alone, as the in-process one does.

**Verify.** `MemoryGraphStoreContract.A_keyed_reasonless_supersession_repeated_answers_its_predecessors_ended` failed on SQLite and
Postgres and passes on all four.

**Introduced by.** `246e68d8` (2026-12-20), which let the reason be null; never released.

## 2026-12-20 — Postgres's conditional delete could deadlock with a link, a keyed write or a supersession

**Symptom.** A code reading: the conditional delete locked the position, the entries `ORDER BY id`, then their outgoing edges, and
waited on each. A link that updates an existing edge and then inserts a new one (whose key check needs the entry) takes the edge
first; a keyed write purges a receipt before it advances the position; `SupersedeAsync` locks entries in the caller's order. Each
forms a wait cycle with the prune, and Postgres aborts one side (`40P01`), so a writer's call could fail for a maintenance pass.

**Root cause.** Writers lock in no one order, so no order the prune picks avoids every cycle; the comment claimed "a writer's order".

**Fix.** Every row the delete reads or cascades to (the position, the entries, their edges both ways, subjects, receipts, metadata) is
locked `NOWAIT`. A held lock throws `55P03`; the store rolls back and returns no ids, so the entry is kept for the next prune and
nothing waits on anything the prune holds but its own short transaction (**D410**).

**Verify.** `PostgresStorageTests.A_conditional_delete_keeps_an_entry_a_write_in_flight_holds_without_waiting_on_it` (another
transaction holds the entry's key) hit its ten-second guard before and returns at once with nothing deleted after.

**Introduced by.** `492e9ab7` (2026-12-20); never released.

## 2026-12-20 — A remember that supersedes left the successor and its predecessors current together when its end failed <!-- keeps: the symptom, cause and fix; the refusal's message and the SQL replay are corrected -->

> Correction: the refusal first answered one generic sentence; it names its cause again (an ended entry's content, a start before
> the predecessor's, another successor, a removal), pinned by `MemoryValidityTests.An_entry_cannot_be_superseded_before_it_began` and
> `A_write_superseding_with_an_ended_entrys_text_ends_nothing_and_says_so`, which also assert the refused write stored nothing. The
> SQL replay this change exposed is the entry "The SQL stores' keyed replay of a supersession with no reason…".

**Symptom.** `RememberAsync` with `Supersedes` upserted the successor and then ended each predecessor in a second store call; a
failure or a refusal between the two (the end step throwing, a start before the predecessor began, a successor whose content is an
ended entry) left the successor stored and every predecessor current, so a reading answered two claims for one fact.

**Root cause.** The remember kept the two-step path when **D242** added the one-transaction `SupersedeWithAsync`, because that call
demanded a reason and an expected revision per predecessor, neither of which a remember states.

**Fix.** The superseding call takes a missing reason and an unjudged predecessor (`GraphPredecessor.ExpectedRevision` optional),
ending each as `SupersedeAsync` would; the remember goes through it on a store that implements it, and keeps the two steps on one that
does not (**D411**).

**Verify.** `MemorySupersessionTests.A_remember_that_supersedes_never_leaves_the_successor_and_its_predecessor_current_together`
(the end step failing; the atomic call failing) failed first and passes after;
`MemoryGraphStoreContract.A_reasonless_unjudged_supersession_ends_as_a_remember_would` passes on all four backends; every
existing remember and supersede test passes with its expectation unchanged.

**Introduced by.** `57fbfee9` (2026-10-31), which added the atomic call (D242) beside the two steps; not a regression.

## 2026-12-20 — The derivable prune deleted an entry a write had just reinforced <!-- keeps: everything but how Postgres locks -->

> Correction: on Postgres the delete first locked in an order that could deadlock with a writer; it now locks `NOWAIT` (the entry
> "Postgres's conditional delete could deadlock…").

**Symptom.** A touch, a link or a re-remember landing after the derivable prune re-read an entry and before it deleted it was lost
with the entry: the delete removed by id, whatever had happened since the judgement.

**Root cause.** `IMemoryGraphStore.DeleteAsync` takes ids and no condition, so the re-read before it narrowed the window to one round
trip and could not close it; a revision guard would not have either, since none of those writes moves the revision (**D409**).

**Fix.** `IConditionalDeleteMemoryGraphStore.DeleteIfUnchangedAsync` deletes only while the entry reads as judged
(`IConditionalDeleteMemoryGraphStore.Unchanged`), atomically on all four stores, and `GraphMemoryEngine.PruneAsync` passes the
entry it judged when the store holds it (**D410**).

**Verify.** `MemoryAuthoritativeSurvivalTests.A_write_between_the_derivable_prune_judgement_and_its_delete_keeps_the_entry` (a touch,
an identical re-remember) failed first and passes after; `MemoryGraphStoreContract.A_conditional_delete_keeps_an_entry_changed_since_its_judgement`
passes on all four backends; the prune suites pass unchanged.

**Introduced by.** `dec8fd71` (2026-12-20), which added the re-read and named the window it left; not a regression.

## 2026-12-20 — An identical re-remember staled a review on SQLite and Postgres and on neither in-process store

**Symptom.** An end or confirmation guarded by the revision read before an identical re-remember answered `Changed` on SQLite and
Postgres and applied on the in-memory and file stores, so one engine's guarded call meant two things by backend.

**Root cause.** The SQL upserts set `revision = revision + 1` on every conflict, while `MemoryGraphState.Refresh` advanced it only
when the record differed; `IEndableMemoryGraphStore` documented the divergence as allowed. Both SQL stores also read `revision == 0`
as "created", which only held while every refresh bumped.

**Fix.** Each SQL `DO UPDATE SET` adds one only when a stated headline or grade, a supplied metadata bag, a valid-time bound or a
re-check differs from the stored one, the fields `SameRecord` compares; "created" comes from a read under SQLite's write lock and
from `xmax = 0` on Postgres (**D409**).

**Verify.** `MemoryGraphStoreContract.A_refresh_that_changes_nothing_moves_no_revision` failed first on SQLite and Postgres and passes
on all four; the storage and memory suites pass unchanged.

**Introduced by.** `3f9acdd7` (2026-10-30), which added the revision (D241) with the two rules side by side; not a regression.
## 2026-12-20 — A keyed end or confirmation whose line landed while reporting failure could leave a receipt without its effect

**Symptom.** Two readers walked the file store's keyed end and confirmation after **D407**: if the line's flush threw after its
bytes landed, the cut that undoes it failed, and the compaction meant to remove it was refused (any unreadable journal line refuses
every compaction, D171), the line stayed on disk while the call took the memory file back. A later write bringing the entry to the
line's revision, then a restart, let its receipt answer for an end or confirmation the entry did not have.

**Root cause.** The failure path assumed the compaction removed whatever the failed append left; `GraphJournal.Rewrite` reports a
refusal by returning `false`, never by throwing, and the path did not read it.

**Fix.** `GraphJournal` records whether a failed append may have left bytes (`Stray`, the file's length moved). Where it did and the
compaction is refused, `WriteThenCommit` keeps the memory file as written and takes the effect in process without the receipt, and
the call still fails (**D407**). `FileSystemRoot.AfterAppend` is the tests' seam for an append that landed and reported failure.

**Verify.** `FileSystemGraphRestartTests.KeyedCall_LineLandedButReportedFailedAndCompactionRefused_TheEffectStandsSoTheReceiptNeverAnswersAlone`
(end and confirm) failed first and passes after.

**Introduced by.** `1b393eaa` (2026-12-20), the effect-first order, on this branch; it never shipped.

## 2026-12-20 — A compaction dropped the only record of a keyed end that stated just its ValidTo

**Symptom.** A reader found that a compaction run while an entry's memory file lagged its committed `ended` line re-emitted that line
only when the row held a reason, a successor or an instant. A keyed end with no reason (a store caller may pass one; the store does
not check) states only its `ValidTo`, so the compaction dropped its line, and the next restart read the lagging file as never ended
and dropped the receipt.

**Root cause.** `CatchUpLines` tested three of the four end fields; `Load` and `MemoryGraphState.StatesEnd` test all four.

**Fix.** `CatchUpLines` asks `MemoryGraphState.StatesEnd`, now shared.

**Verify.** `FileSystemGraphRestartTests.A_compaction_while_a_memory_file_lags_keeps_the_line_that_catches_it_up` ("end") failed
first and passes after; the "confirm" case passes on both.

**Introduced by.** `1b393eaa` (2026-12-20), on this branch; it never shipped.

## 2026-12-20 — A non-finite edge weight or difficulty was stored on three graph stores and refused by SQLite

**Symptom.** D403 listed what its rule did not cover: a `NaN` or infinite edge weight or difficulty — on a link, a write-back (its review
rows included), a touch or an import — was stored as written on the in-memory, file and Postgres stores, where one `NaN` weight made every
strength summed over the edge `NaN` for good; SQLite stored an infinite one and refused a `NaN` ("Cannot store 'NaN' values"), so a
write-back whose review row carried one failed after its touches had committed.

**Root cause.** No store checked either number before writing it; only the advance and the signals were read through D403's rule.

**Fix.** Every backend reads a non-finite weight as `GraphEdgeWrite`'s default (1) and a non-finite difficulty, a review row's before
and after included, as `GraphTouch`'s (the neutral 5), each taken from the record's own default, in `MemoryGraphState` and in the
relational `GraphFinite`; the file store reads one an older journal spelled the same way. The stability fields are left: none has an
absent case. A value the SQL stores already hold is read as stored (**D408**).

**Verify.** `MemoryGraphStoreContract.A_non_finite_edge_weight_weighs_what_an_unstated_one_does`,
`A_non_finite_difficulty_is_the_neutral_one` and `A_non_finite_difficulty_in_a_review_row_is_the_neutral_one` failed first on all four
backends, Postgres included, and pass after; `GraphJournalTests.A_non_finite_edge_weight_or_difficulty_in_a_journal_loads_as_none`
and `A_non_finite_difficulty_in_a_review_line_loads_as_none` pin the load.

**Introduced by.** Not a regression: the stores wrote both as given since the graph store shipped (`4199069c`, 2026-08-14) and the
import since `5dba2c01` (2026-10-24).

## 2026-12-20 — A keyed end or confirmation on the file store journaled its receipt before its effect

**Symptom.** `FileSystemMemoryGraphStore`'s keyed end and confirmation appended the receipt line, then wrote the memory file, so a crash
between the two left a receipt for an effect that had not happened. A load dropped it by revision and compacted it away; if that
compaction failed too and a later write reached the revision before a restart, the receipt answered for the missing effect.

**Root cause.** D364's receipt-first order, which D402 kept as its one exception; a confirmation's stamp had no journal line, so the
receipt was the only line the call could write.

**Fix.** Both now follow D402's order (**D407**): the memory file, then ONE journal line holding the effect — the `ended` line, which now
carries an end's `ValidTo` and a null `at` for an end with no successor, or a new `confirmed` line — and the receipt. A load catches a
lagging file up from either line. A journal in the receipt-first shape loads as it did.

**Verify.** `FileSystemGraphRestartTests.KeyedEnd_CommittedLineWithAFileBehindIt_RestartRebuildsTheEndFromTheJournal` and
`KeyedConfirm_CommittedLineWithAFileBehindIt_RestartRebuildsTheStampFromTheJournal` failed first and pass after; the crash orders
(`…_whose_line_cannot_be_journaled_…`, `…_whose_file_cannot_be_written_…`, `…_CrashAfterFileBeforeLine_…`) and the old shape
(`OldJournal_AReceiptWhoseFileLandedLoadsAndAnswers`, `OldJournal_AReceiptAheadOfItsFileIsDroppedAndTheRepeatApplies`,
`OrphanReceipt_DoesNotAnswerAfterALaterWriteReachesItsRevision`) pass on both orders.

**Introduced by.** `3071c0f3` (2026-11-15), which made the keyed end and confirmation journal their receipt first (D364).
## 2026-12-20 — A non-positive recall `Limit` returned nothing on one engine and everything on another

**Symptom.** A code reading found that `MemoryQuery.Limit` of zero or less returned no items from the graph, lexical and semantic
engines, while `CuratedMemoryEngine`'s query-less recall, `CompositeMemoryEngine` and its view read it as unbounded, so one query answered
differently by engine and a blend over a curated member returned its whole catalog.

**Root cause.** Each engine decided the case for itself: the curated read mapped `cap > 0 ? cap : int.MaxValue`, the blend's cut ran
only for `limit > 0`, and the other three relied on a store or an early return. The `Limit` doc said nothing about it.

**Fix.** The curated, lexical and semantic engines return an empty page for a non-positive `Limit` before they read a store, as the
graph engine already did, and the blend's cut and its view's cut take it to nothing, whatever a member returned (**D404**). The
`MemoryQuery.Limit` and `MemoryViewQuery.Limit` docs say so.

**Verify.** `MemoryEngineContract.A_non_positive_limit_returns_no_items`, run on every engine by `MemoryEngineContractFacts`, failed
first on the curated and composite engines and passes on all five after; `CompositeEngineContractTests.A_non_positive_limit_cuts_a_member_that_ignored_it_to_nothing`
and `MemoryViewTests.A_blend_s_view_cuts_a_member_view_that_ignored_a_non_positive_limit_to_nothing` fail against the old cuts and
pass after. The lexical and semantic guards are pinned by `A_non_positive_limit_returns_nothing_from_a_store_that_ignores_it` on each
engine's contract class, each failing with its guard removed. The memory suite passes unchanged.

**Introduced by.** `9a52ece8` (2026-08-17), the pre-3.0 review, where both engine readings first appear, and `75ea7c31` (2026-10-31,
**D242**), whose view copied the blend's cut; not a regression.

## 2026-12-20 — A blend found update candidates in one member only, even one no superseding write could reach

**Symptom.** A code reading found that `CompositeMemoryEngine.FindUpdatesAsync` asked the first member that offers candidates and
stores the write's grade: a member over a store without valid time, listed first, offered candidates no `Supersedes` write could end,
and a later member's candidates were never offered, though a superseding write goes to whichever member owns the entry it names.

**Root cause.** The member was chosen by capability alone, without the valid-time filter `RememberAsync` applies to a write that
supersedes, and only one was asked.

**Fix.** The grade routing is one helper both calls use, and `FindUpdatesAsync` asks every member of it that holds valid time and
offers candidates, interleaving their lists rank by rank in member order, at most `limit`.

**Verify.** `MemoryUpdateCandidatesTests.The_blend_asks_the_member_a_superseding_write_would_reach` (the untimed member answered) and
`The_blend_offers_the_candidates_of_every_member_a_superseding_write_could_reach` (only the first member's) failed first and pass
after; the composite, candidate and write-tool suites pass unchanged.

**Introduced by.** `a183bbc7` (2026-10-30), which added update candidates (D239).

## 2026-12-20 — A policy on provenance bit 63 passed validation and always read as None

**Symptom.** A code reading found that `MemoryProvenance.ValidateProvenanceBits` accepted `long.MinValue` (bit 63, a single bit), which
`Pack` masks away, so a policy declaring it passed composition and every row it computed carried no trace of it.

**Root cause.** The check tested for zero and for one bit, never against the range `Pack` keeps.

**Fix.** Bit 63 is refused with `ArgumentException`, as zero and a multi-bit value are.

**Verify.** `MemoryProvenanceTests.Bit_63_is_rejected` failed first (nothing thrown) and passes after; the provenance, salience and
engine suites pass unchanged.

**Introduced by.** `9a52ece8` (2026-08-17), which added the check.

## 2026-12-20 — An import took an end's reason without the end

**Symptom.** A code reading found that a graph import accepted a line with `endedReason` and neither `supersededAt` nor `validTo`, so
the entry read as current under `Current` and `AsOf` while `StatesEnd`, and so reinforcement and co-activation, took it as history.

**Root cause.** The reader refused a `supersededBy` without its instant, but checked nothing about a reason.

**Fix.** `GraphPortableLines.Read` refuses such a line, naming it, before anything is written. Every shipped end sets `ValidTo` or
`SupersededAt` with its reason, so no file Lyntai exports is refused.

**Verify.** A new row of `GraphMemoryPortabilityTests.A_line_this_reader_cannot_honour_refuses_the_whole_file_and_writes_nothing`
failed first (nothing thrown) and passes after; the portability, import and export suites pass unchanged.

**Introduced by.** `3f9acdd7` (2026-10-30), which added ending with a reason and carried it in the file (D241).

## 2026-12-20 — The scoring verifier endorsed candidates of a query-less recall

**Symptom.** A code reading found that `ScoringVerificationPolicy` scored a recall with a blank query, which the graph engine hands
it as an empty string, so the backend's best `EndorseCount` were endorsed and promoted on a recall that asked nothing to judge them
against; `LlmMemoryVerificationPolicy` already gives no opinion there.

**Root cause.** The policy guarded an empty candidate list and a non-positive `EndorseCount`, not a blank query.

**Fix.** A blank query is `NoOpinion`, and the backend is not called.

**Verify.** `ScoringVerificationPolicyTests.A_blank_query_gives_no_opinion_and_never_calls_the_backend` (empty and whitespace) failed
first (judged) and passes after; the verification and verdict suites pass unchanged.

**Introduced by.** `03b86341` (2026-09-15), which moved the policy into Core (D139).

## 2026-12-20 — Subject linking linked one entry too many on a re-remember of an older entry

**Symptom.** A code reading found that `SubjectLinkingPolicy` fetched `Links + 1` ids per subject on the assumption that the written
entry was among them; on a re-remember of an older entry it was not, so the write linked `Links + 1` others.

**Root cause.** The cap was the fetch's limit, and the written entry was skipped inside it rather than before it.

**Fix.** The written entry is excluded, then the subject's ids are cut to `Links`.

**Verify.** `MemoryLinkingTests.Subject_linking_links_Links_others_when_the_written_entry_is_not_among_the_newest` failed first (three
links at `Links = 2`) and passes after; the linking, subject and relink suites pass unchanged.

**Introduced by.** `73dbe8fc` (2026-11-28), which made linking a set of policies (D393).

## 2026-12-20 — A walk's selector could expand an entry of another task

**Symptom.** A code reading found that `MemoryWalk.WalkAsync` expanded each seed without `MemoryExpansion.TaskKey`, so a caller's
`SeedSelector` handing back an entry of another task (ids are engine-wide) opened it and folded it, with its neighbours, into the
walk's items, across the task boundary **D92** makes absolute.

**Root cause.** The walk forwarded the query's detail, reading and lens to every expansion but not its task, and an expansion with
no task admits any.

**Fix.** Each expansion carries the query's task, so an entry of another task expands to nothing.

**Verify.** `MemoryWalkExpansionTests.A_selector_cannot_expand_an_entry_of_another_task` failed first (the foreign entry among the
items) and passes after; the walk, dreaming and lens suites pass unchanged.

**Introduced by.** `ec557706` (2026-08-30), which added the walk; `59dc4089` (2026-11-28) gave the expansion its task and the walk did
not pass it.

## 2026-12-20 — A stale subject id used the subject seed source's cap

**Symptom.** A code reading found that `SubjectSeedSource` cut its id list to `MemorySeedRequest.Limit` before resolving the ids,
so an id whose entry is gone, listed first, cost a live entry the limit would have allowed.

**Root cause.** `ids.Take(request.Limit)` ran before the missing nodes were skipped; the semantic source counts only nodes that came
back.

**Fix.** The cap counts resolved nodes, as `SemanticSeedSource` documents for its own.

**Verify.** `SeedSourceTests.A_stale_subject_id_does_not_cost_a_live_seed_the_limit_would_allow` failed first (nothing seeded at a
limit of one) and passes after; the seed and subject suites pass unchanged.

**Introduced by.** `282ad663` (2026-08-31), which added the source.

## 2026-12-20 — The semantic seed source seeded whatever entry a vector match named

**Symptom.** A code reading found that `SemanticSeedSource` resolved each vector match by id and seeded the entry without checking
it belonged to the query's task and scope, as every other seed does; a vector the index still holds under this address but naming
another task's entry (an orphan, an id a store reused) crossed the task boundary **D92** makes absolute.

**Root cause.** The source trusted the collection address to imply the entry's task and scope.

**Fix.** A match whose entry lies outside the query's task, or its scope when one is stated, is skipped like a missing one, without
using the cap.

**Verify.** `SeedSourceTests.A_match_naming_an_entry_of_another_task_or_scope_is_not_seeded` failed first (the other task's entry
seeded) and passes after; the seed, semantic and similarity suites pass unchanged.

**Introduced by.** `f86325e1` (2026-08-31), which added the source.

## 2026-12-20 — An explicit link from an entry to itself was silently dropped

**Symptom.** A code reading found that `GraphMemoryEngine.LinkAsync(a, a)` returned as if it had linked, while a declared link refuses
its entry as its own target. Every shipped store (`MemoryGraphState.PlanLink` for the in-process and file stores, the SQL stores'
`from == to` guard) drops a self-edge, so nothing was written and the caller was not told; only a BYO store could have kept one.

**Root cause.** `LinkAsync` checked the engine, the ids and the task, never that the two ids differed, and left the case to the store.

**Fix.** It throws `ArgumentException` before it reads the store; `ILinkableMemory.LinkAsync` says so.

**Verify.** `GraphMemoryBoundaryTests.Linking_an_entry_to_itself_is_refused_and_writes_no_edge` failed first (nothing thrown) and
passes after; its `Degree` assertion held before the change too, since the store dropped the edge.

**Introduced by.** `3a92276e` (2026-08-08), the 3.0 commit whose `LinkAsync` this is.

## 2026-12-20 — A retried import never named the successor its interrupted attempt left unnamed

**Symptom.** A code reading found that a graph import cut short after its inserts left each superseded entry ended with no
`SupersededBy`, and the retry the import is meant to be repeated by never named it: a held entry is left as it is.

**Root cause.** `GraphMemoryEngine.ImportAsync` named successors only for the entries the same call inserted.

**Fix.** It also names one for a held entry that is ended at the file's instant with none named, which is exactly what a cut
attempt leaves; naming it again changes nothing, and an entry held with an end of its own is still left alone. The instant is matched
to the microsecond, which every store keeps: Postgres's `TIMESTAMPTZ` keeps no finer, and the file carries the source's 100 ns ticks,
so an exact comparison never matched there. The named entry's revision moves, a write to a held entry that `docs/memory.md` and a note
at the head of **D213** now state.

**Verify.** `MemoryValidityPortabilityTests.A_retried_import_names_the_successor_the_cut_attempt_left_unnamed` failed first
(`SupersededBy` null after the retry) and passes after, and so does
`PostgresStorageTests.A_retried_import_names_the_unnamed_successor_whose_instant_postgres_kept_to_the_microsecond` (an end 0.7 µs
past a microsecond); `Importing_twice_adds_nothing_and_never_changes_what_the_target_already_holds` passes unchanged.

**Introduced by.** `05f1d8be` (2026-10-25), which landed an import's end with its insert and named the successor afterwards.

## 2026-12-20 — Re-linking without an embedder removed every similarity edge and rebuilt none

**Symptom.** A code reading found that `GraphMemoryEngine.RelinkAsync`, on an engine with a readable vector store and no available
embedder, removed every `resembles` edge and wrote none back, and with an unreadable store skipped the `NotSupportedException`
`IRelinkableMemory` documents.

**Root cause.** The stored-vector probe was gated on `Enriches` (an index AND an embedder that can run), though it reads stored
vectors and never embeds.

**Fix.** The probe is gated on the index being wired; the refusal for an index that cannot hand a vector back follows from it. Every
stored vector is read before an edge is removed, so an index failing mid-pass costs the call, never the edges. At `SimilarityK = 0` a
re-link still removes `resembles` and rebuilds none, which is what a write does there, as before.

**Verify.** `MemoryRelinkTests.Relinking_without_an_embedder_rebuilds_the_similarity_edges_from_the_stored_vectors` failed first
(nothing rebuilt) and passes after, with the refusal asserted beside it; `A_vector_read_failing_during_a_relink_removes_no_edge`
failed first (every re-linked edge gone) and passes after.

**Introduced by.** `e3549dfd` (2026-11-28), which added re-linking (D395).

## 2026-12-20 — A fused, filtering judge returned a short page, and `Answered` spoke of items it did not return

**Symptom.** A code reading found two faults in the graph recall's cut. With `VerificationFilters` and
`MemoryVerdictCombination.Fuse`, the page was cut before unendorsed items were removed, so it came back short while endorsed
candidates sat below it. And `MemoryRecall.Answered` was true whenever the judge endorsed anything, though its contract speaks of
the returned items, so a fused page holding no endorsement answered `true`.

**Root cause.** The filter ran over `ordinary.Take(page)`, which under the partition only ever holds endorsements first, and
`Answered` read `verdict.RelevantIds.Count`; both were right only while the partition was the one combination.

**Fix.** `GraphMemoryEngine.RecallCoreAsync` filters the ordinary set, then takes the page, under either combination; the page as it
would have been stays what is logged and explained, so a rejection on it is still observed. Under the partition the filter keeps an
exact fact the bounded reserve left to compete, so one below the page now fills it too. An item pulled onto the page is explained
where it is returned, ahead of the reserve. `Answered` is whether a returned item was endorsed.

**Verify.** `MemoryVerdictFusionTests.Fused_and_filtering_the_page_is_filled_from_the_endorsed_candidates` (one item for two),
`Fused_an_endorsement_below_the_page_does_not_make_the_page_answered` and
`Fused_and_filtering_an_endorsement_pulled_onto_the_page_is_explained_ahead_of_the_reserve` (positions 3 and 2) failed first and pass
after; the ordering, explanation and review-log facts pass unchanged.

**Introduced by.** `0bb53bba` (2026-09-04), which added `MemoryVerdictCombination.Fuse` and so a page that does not lead with its
endorsements; under the partition neither fault could occur.

## 2026-12-20 — A bounded authoritative reserve took the exact facts gathered first, not the ones ranked highest

**Symptom.** A code reading found that with `GraphMemoryOptions.AuthoritativeReserve` below the number of authoritative candidates,
the reserve took them in gather order, so the exact fact the policy ranked first could be left to compete as ordinary material. The
default reserve (the limit) is the same cut once exact facts outnumber the limit, and in either case the order is the one returned
and the one co-recall edges are written from.

**Root cause.** `ReserveAuthoritative` built its list from the candidate set and kept the policy's score but not its order.

**Fix.** The authoritative candidates are ordered by the policy's rank before `Take(reserve)`, bounded or not; one the policy dropped
follows, in gather order, so a policy that ranks no exact fact reserves as before.

**Verify.** `GraphMemoryRankingGoldenTests.A_bounded_reserve_takes_the_exact_facts_the_policy_ranked_highest` failed first
(the newest, lower-ranked fact was reserved) and passes after; the reserve's other golden facts pass unchanged.

**Introduced by.** `4199069c` (2026-08-14), the 3.0 commit that added the reserve.

## 2026-12-20 — The derivable prune deleted an entry promoted or ended after it read the scope

**Symptom.** A code reading found that `GraphMemoryEngine.PruneAsync`, on its derivable path, picked the entries to delete from a
scan and then deleted them unconditionally, so an entry raised to Authoritative, ended or reinforced in between was removed; and it
dropped a scope's vector collection when none of the SCANNED entries survived, taking the vector of one another instance wrote since.

**Root cause.** The scan is a snapshot, nothing serializes a write with it, and `IMemoryGraphStore.DeleteAsync` has no condition.
The in-store path is one statement and is not affected.

**Fix.** Each entry the scan condemns is read again, judged by the same criterion as it stands then, and deleted straight after; a
first version re-read them all and then deleted them in one batch, which moved the window rather than narrowing it. What survives is
read after the deletes, and a collection is dropped only if nothing survives in it. **What remains:** the delete is unconditional, so a
write landing between one entry's read and its own delete (one round trip) is still lost, and so is a vector another instance indexes
after that last read. Closing either needs a conditional delete on `IMemoryGraphStore`, a store-contract question left to the steward.

**Verify.** `MemoryAuthoritativeSurvivalTests.An_entry_promoted_or_ended_after_the_derivable_prune_read_the_scope_survives_it`
deleted all three entries before the change and deletes one after;
`An_entry_promoted_while_a_later_entry_is_judged_survives_the_derivable_prune` and
`MemoryRemovalCompletenessTests.An_entry_written_while_the_derivable_prune_ran_keeps_its_vector` failed against the batch version and
pass after.

**Introduced by.** `4199069c` (2026-08-14), the 3.0 commit that added the engine-side prune.

## 2026-12-20 — A keyed write whose declared link failed was answered by its receipt and never linked

**Symptom.** A code reading found that a keyed `RememberAsync` or `SupersedeAsync` with `MemoryWrite.Links` committed the entry and
its receipt, then wrote the links; when that write failed, the retry was answered from the receipt and the links were never written,
against `Links`' "they hold or the write throws". A repeat naming other links was answered too.

**Root cause.** The replay returned before anything after the store call, and neither fingerprint held `Links`.

**Fix.** A replay (the engine's, and the store's racing one) writes the declared links its entry does not hold, read through
`ITypedLinkMemoryGraphStore`, which every receipt-holding store implements; a first version restamped every declared link on every
repeat, which reset the edges' age and broke the keyed contract that a repeat applies nothing. Both fingerprints fold in the links as
resolved ids, only when stated. Keyed writes and `Links` both arrived after 3.5.3, so no stored receipt predates the change.

**Verify.** `MemoryReceiptTests.A_keyed_write_whose_declared_link_failed_writes_it_on_the_retry_its_receipt_answers`,
`A_keyed_write_naming_other_links_is_another_call`, `A_keyed_repeat_restamps_no_declared_link_the_first_call_wrote` and
`A_keyed_supersession_whose_declared_link_failed_writes_it_on_the_retry_and_states_its_links` failed first and pass after;
`A_keyed_supersession_repeat_restamps_no_declared_link_the_first_call_wrote` pins the supersession path.

**Introduced by.** `e2b3dc6d` (2026-11-28), which added declared links after the keyed replay of `6ee27d48` (2026-10-31, D242).
## 2026-12-20 — a BYO SQLite connection factory was not told what each connection must carry

**Symptom.** A reading found that `UseSqliteStorage(factory)`'s doc asked only for SQLite connections, while the stores rely on two
things `SqliteConnectionFactory` sets per connection: `PRAGMA foreign_keys=ON` (a memory's delete takes its edges and subjects by
cascade) and the `lyntai_fold` scalar function (the substring search calls it). A factory without them leaves rows behind on a
delete or fails a search.

**Root cause.** `lyntai_fold` arrived with D324 and the cascade with the graph store, both inside `SqliteConnectionFactory`; the
BYO overload's doc predates both and was never revisited.

**Fix.** The overload's XML doc states both requirements and the one-line registration. No behaviour change.

**Verify.** `check-warnings`, `check-comments` clean. Doc only.

**Introduced by.** D324 (`lyntai_fold`), which added the requirement without the doc.

## 2026-12-20 — Postgres refused a graph write whose metadata held a NUL character

**Symptom.** A reading of `M202611281851_MemoryNodeMeta` found its trigger skips only `invalid_text_representation` and
`invalid_parameter_value`. Reproduced: a `GraphNodeWrite` with metadata `{"source": "a\0b"}` failed on Postgres with `22P05:
unsupported Unicode escape sequence`, and stored on SQLite, in-memory and file.

**Root cause.** The metadata column is JSON text, where NUL is the escape `\u0000`; the trigger casts it to `jsonb`, which cannot
hold NUL and raises `untranslatable_character`, uncaught, so the whole upsert failed. The same path runs that migration's backfill,
so upgrading a database that already held such a row failed the migration.

**Fix.** `M202611281851`'s own trigger function also skips `untranslatable_character`, folded into that migration because no
release carries it (**D9**): the entry is stored and not indexed by its metadata, as a malformed cell is not, and the backfill
passes over an older row the same way.

**Verify.** `MemoryGraphStoreContract.A_metadata_value_holding_a_NUL_character_is_stored` failed on Postgres only and passes on all
four. `PgMemoryNodeMetaBackfillTests` stops the run before `M202611281851`, seeds a NUL row, and finishes: it failed with 22P05 and
passes.

**Introduced by.** `19fe48b9` (2026-11-28), which added the trigger.

## 2026-12-20 — a non-finite advance poisoned every age, and non-finite signals were stored three ways

**Symptom.** A reading of the graph stores found `Math.Max(0, write.Advance)` lets `NaN` through. Reproduced: one write with a `NaN`
advance left every entry's `Age` `NaN` on the in-memory, file and Postgres stores, and failed the write on SQLite ("Cannot store
'NaN' values"); `+∞` made every later age infinite or `NaN`. A non-finite signal was kept in the in-process bag and spelled as a
string in the file journal, while SQL dropped it.

**Root cause.** `Math.Max` is a clamp, not a finiteness guard (`Math.Max(0, NaN)` is `NaN`), and the in-process stores put the
caller's `MemorySignals` in the state as given, where `MemorySignalsJson.Serialize` filters it on the SQL side.

**Fix.** D403: every backend moves the position only by a finite advance above zero; `MemoryGraphState.Finite` drops non-finite
signals on write, refresh and import, and the journal codec drops them on load.

**Verify.** `MemoryGraphStoreContract.A_non_finite_advance_moves_the_position_nowhere` failed on all four backends and
`A_non_finite_signal_is_dropped_and_the_rest_kept` on the in-memory and file stores; both pass on all four.
`GraphJournalTests.A_node_state_round_trips_exactly_and_drops_only_a_non_finite_signal` now expects the signal dropped.

**Introduced by.** `3a92276e` (2026-08-08) for the advance clamp, carried into the shared core by `aae8036d` (2026-09-23);
`618d9198` (2026-09-23) for the journal's signals.

## 2026-12-20 — the in-process graph stores kept a caller's metadata dictionary by reference

**Symptom.** A reading of `MemoryGraphState` found that the in-memory and file graph stores stored the very dictionary a write or
an import passed, and handed it back on every read. A caller changing that bag, or one it read back, changed stored memory outside
the store's lock; the file store then compared the next write against the changed bag, found no change and skipped the file, so
the process and the disk disagreed.

**Root cause.** `PlanUpsert`, `Refresh` and `PlanImportNodes` put `write.Metadata` into the record as given, and `ToNode` returned
the record's own instance. The SQL stores serialize on write and parse on read, so they never shared one.

**Fix.** `MemoryGraphState.Own` takes a read-only ordinal copy on write, refresh, import and the file store's load; a read returns
that read-only copy, which a cast cannot change.

**Verify.** `MemoryGraphStoreContract.Metadata_a_caller_changes_after_writing_or_reading_it_stays_as_stored` failed on the in-memory
and file stores, passed on SQLite and Postgres, and passes on all four.

**Introduced by.** The in-memory store held the caller's instance from the start; `aae8036d` (2026-09-23) carried it into the
core the file store also runs (D174), where it first cost a skipped file write.

## 2026-12-20 — the file graph store's writes could land in part, on disk or in the process

**Symptom.** A reading found four ways a failed step left the file store's journal, its memory files and the running process
disagreeing. An upsert whose memory file could not be written left its totals line journaled, so a restart aged every entry
for a write that never landed. An import cut short by a file left the journaled entries whose files landed, and a retry wrote
them again under new ids. An un-keyed `SupersedeAsync` failing on its second file left the first ended on disk and open in the
process. A `SupersedeWithAsync` whose journal append failed left its new successor's file behind. Each reproduced in
`FileSystemGraphCommitTests`.

**Root cause.** Three orders in one store: upsert and import journaled first, then wrote files; un-keyed supersession wrote
files only; `SupersedeWithAsync` wrote the file first and committed one line, but took nothing back when the line failed.

**Fix.** One rule (D402): files the journal cannot rebuild, then one journal line holding the whole change, then the files it
can (an `ended` line, now carrying a null reason for an un-keyed supersession). A failed commit deletes or restores the files
written before it. A crash before a refresh's commit, or a restore that also fails, still splits the refresh; D402 says what
it leaves. A batch counts toward compaction as the records it holds, as before the commit became one line.

**Verify.** The five failing `FileSystemGraphCommitTests` facts pass, with two more guarding that a failed commit leaves no new
file and puts a refreshed one back; `GraphJournalTests.A_batch_counts_toward_compaction_as_the_records_it_holds` holds the count.
The torn-receipt restart test now tears the one commit line and is renamed for it. File-store, graph, supersession, receipt
and import suites: 814 passed.

**Introduced by.** `e3c7b116` (2026-09-23), the file graph store's first commit, for the upsert and import order; `57fbfee9`
(2026-10-31) added the one-line supersession without a take-back.

## 2026-12-20 — SQLite's graph seed dropped the authoritative facts its query matched

**Symptom.** A reading of `SqliteMemoryGraphStore.Merge` found that once a scope held `limit` or more authoritative facts
the query did not match, the full-text seed returned only those and dropped every match, and that a matching
authoritative fact ranked below the bm25 slice came back `Matched = false`, relevance 0. Postgres, in-memory and the
file store order by grade, then match count.

**Root cause.** The FTS query ranked by bm25 alone, so its `LIMIT` cut by match quality across grades, and `Merge`
reserved `min(unmatched, limit)` slots for exact facts outside that slice before taking any match.

**Fix.** The FTS query orders by grade, then bm25. `Merge` builds the page in the contract's order (matched exact
facts, unmatched exact facts, associative matches) and renormalizes the gradient over the matches it kept.

**Verify.** `MemoryGraphStoreContract.A_matching_exact_fact_survives_a_page_of_unmatched_ones` and
`A_weakly_matching_exact_fact_is_reported_matched` failed on SQLite only and pass on all four backends.

**Introduced by.** `4199069c` (2026-08-14), the 3.0 window as one commit.

## 2026-12-19 — An incremental dream marked a window read when its call failed or ran past the limit

**Symptom.** Two readings of the Dreaming branch found that under `DreamRecipe.Increment`, the default, a
window whose call failed, or whose check fell past `MaxCalls`, was never dreamed again once any other change
was approved. A verdict published after a source edit consumed that edit the same way. `Check = Off` with
`DeleteOriginals` deleted originals with no check, and a soft check asked a deleting fold only which sources
"the text keeps".

**Root cause.** The planner took a window's sources out of `Deferred` before asking for it, which had
cost only priority while every pass re-read every source. `Increment` seeds only unread sources, so the
loss became permanent. `Review` deferred new keys only, so an edited source looked read. The soft check
had its own fold sentence, and nothing refused `Off` with deletion.

**Fix.** A window leaves `Deferred` only after a readable call and a check of every proposal it made.
`Review` defers every source the head has not read as it is now. A fold that deletes its originals gets the
full fold clause under every level, and `Off` with deletion is refused (D399).

**Verify.** `A_window_whose_call_fails_or_falls_past_the_call_limit_stays_unread` (both cases),
`A_verdict_published_after_an_edit_leaves_the_edited_source_unread` (also re-checked against the old line),
`A_fold_that_deletes_its_originals_is_always_checked_for_every_fact_and_reason` and the deferral assertion
added to `A_checker_failure_keeps_the_link_and_audits_the_failed_attempt` failed first and pass after.

**Introduced by.** `1b14aed7` (2026-12-17) deferred before the call, which became a loss of coverage
with `6990242f` (2026-12-18, `Increment`). `49f23ece` (2026-12-18) deferred verdicts by key, and `b0572bbc`
(2026-12-18) added the soft check without the fold clause.

## 2026-12-18 — The Dreaming reader returned a bare ANSWER on three sampled questions

**Symptom.** Three replies in the ranked comparison's 30-answer review contained only the action label.

**Root cause.** The reader was asked to prefix a phrase with ANSWER. It could stop at the label,
and the parser only stripped a prefix followed by a colon or whitespace.

**Fix.** Ask for a short phrase directly or an OPEN command. Refuse an empty label before scoring,
including when a reader wraps it in punctuation. An invalid reply cannot earn abstention credit.

**Verify.** The prompt and three empty-label cases in `DreamingBenchTests` failed on the extracted
protocol. The fresh panel is recorded in `docs/memory-measurements.md` §5.

**Introduced by.** `1b14aed7` (2026-12-17), the first answering-agent comparison.

## 2026-12-17 — Dream summaries displaced original evidence and could omit a decision's reason

**Symptom.** Refinements filled original search slots and a merged decision lost its rationale.

**Root cause.** Refinements entered the same candidate pool and ranked ahead of matching sources.
New edges shared the walk's slots. Checking a citation's existence left the claim and omissions unchecked.

**Fix.** Isolate the original graph, bound additions separately and require an independent check of
each proposed entry. For every fold, check the text against each original in both directions (D398).

**Verify.** The crowded index, lost reason and unsupported claim cases in `DreamingLevelsTests`
failed first and passed after the fix. See `docs/memory-measurements.md` §5 for the paired runs.

**Introduced by.** `1b14aed7` (2026-12-17) preferred refinements. The citation check already covered
only references and quoted text.

## 2026-12-17 — Dreaming linked proposals in reply order and repeated single incidents as topics

**Symptom.** A walk from a rule reached the next proposal and the last source ahead of both citations.
The live run also produced topic pages that repeated one event and its resolution.

**Root cause.** The projection wrote rules and topics after the sources with ordinary sequence linking.
The model's list order created edges between otherwise unconnected changes. The prompt asked for two
source numbers without distinguishing a second account of one event from an independent episode.

**Fix.** Keep sequence links for sources and merge representatives. Give rules and topics their evidence
links alone. Ask for a short connection across episodes and leave the details in the cited passages.

**Verify.** Both new cases failed first in `DreamingTests` and passed after the change.
`Proposal_order_creates_no_sequence_edges_but_sources_keep_theirs` checks the projected graph.
`A_dream_distinguishes_two_accounts_of_one_event_from_a_connection_across_events` checks the instructions.
The paired runs and the fixed-proposal replay are in `docs/memory-measurements.md` §5.

**Introduced by.** `a847d2da` (2026-12-17), the original prompt and projection.

---

## 2026-12-17 — Dreaming lost valid proposals, misreported a failure and spent calls on lone records

**Symptom.** A string citation lost the whole window. A fallback with no configuration took credit for
another provider's failure. The planner could send a single passage, an oversized one or unlimited windows.

**Root cause.** The planner deserialized one typed array, kept only the last attempt and split by record
count alone. The benchmark inferred whether a window was readable from the wording of an issue.

**Fix.** Parse each candidate independently, match attempts to the returned verdict and record a structured
status and rejection count. Bound the serialized input, requested output and number of calls. Skip windows
without distinct witnesses and report coverage.

**Verify.** The citation, tier, singleton, duplicate, prompt size and call limit cases in `DreamingTests`
failed first. The custom limits case checks local numbering and whole passages after a split.

**Introduced by.** `a847d2da` (2026-12-17), the first planner and benchmark.

---

## 2026-12-17 — a cleared dream still sent a removed note, and an edit hid valid history

**Symptom.** A provider paused on one window received withdrawn text in the next. Losing a later input
also made an earlier approval impossible to recover, even when all its evidence was intact.

**Root cause.** The planner held the whole selection across calls. Clearing the catalogue had no way to
stop those calls. A single validity check over the whole stack hid the id needed for undo.

**Fix.** The journal cancels and drains proposals by book before clearing. The host coordinates withdrawal
across readers and processes. Each generation stands on its own inputs and undo checks the stored head.

**Verify.** The paused withdrawal, predecessor recovery and older collision cases in `DreamingTests` failed first.
Both variants of `Writers_that_read_the_same_revision_cannot_both_publish` caught an unchecked write substituted
for the final revision check.

**Introduced by.** `a847d2da` (2026-12-17), the initial journal.

---

## 2026-12-17 — Dreaming could merge exact notes, cite its own output and reuse a reference

**Symptom.** A proposed merge replaced authoritative notes. Imported copies and summaries counted as fresh
witnesses. Selecting a blend lost the graph, and a reference from a discarded reading opened a different note.

**Root cause.** The journal read raw catalogue rows without the D84 grading policy or provenance filters.
It exported the supplied view name even when a member owned the data. Each rebuild reused one engine name.

**Fix.** `DreamSourcePolicy` applies the host's grading and evidence rules alongside cache and projection checks.
The journal checks view membership. Each build owns a distinct name and marks every copy.

**Verify.** The default grade, import, blend and rebuilt reference cases in `DreamingTests` all failed first.
The mixed-policy case also exercises a provenance change between proposal and approval.

**Introduced by.** `a847d2da` (2026-12-17), the first Dreaming recipe.

---

## 2026-11-29 — `memory-sweep` died before its first table, reading an engine field that had moved

**Symptom.** `node devtools/dev.mjs memory-sweep` printed its corpus shapes and then threw `NullReferenceException` in
`MemoryPolicySweep.ReadBack`, at `master` and at the commit before the lens work alike.

**Root cause.** `ReadBack` reads each constructed engine's private fields by reflection, deliberately fragile to a rename, and looked
for `_agePolicies`. The engine's age policies moved into a `MemoryAgeResolver` held as `_age` when the engine handed its three
self-contained concerns to their domains, and the bench was not run after it, so the fragility it was built to have went unseen.

**Fix.** `ReadBack` reads the resolver from `_age` and its `_policies`; the null-forgiving reflection still throws on the next rename.

**Verify.** The sweep ran to the end at `master` (exit 0, 1,164 s), its C0–C3 controls confirmed on all 504 engines it built.

**Introduced by.** `a8c29f59`, which moved the field; the bench is outside every gate, so nothing ran it.

---

## 2026-11-28 — a long Chinese query matched by its first 34 characters, so an entry sharing only its last words was never found

**Symptom.** Found reading an adopter's recall exam against the code (`docs/task-archive.md` Part 539, R4): the text channel's matches on
cross-domain Chinese cues were weak, and nobody had looked at which of a cue's words reached the index. A 60-character cue whose only
word in common with an entry came last recalled nothing.

**Root cause.** `SearchTerms` splits on whitespace and caps each token at `MaxTermsPerToken` (32) grams. For a spaced script a token is a
word, and the query's own cap (`MaxTerms`, 256) is what bounds a long query; a spaceless sentence is ONE token, so the per-token cap read
the grams of its first 34 characters and dropped the rest, on the index path and the substring fallback alike.

**Fix.** `MaxTermsPerToken` is the query's cap, so a spaceless run is read to its end or until the query's terms reach 256 (**D383**); a
query whose runs stayed under 32 grams yields the same terms. The trap is in `.agents/knowledge/pitfalls.md` §Storage.

**Verify.** `SearchTermsTests.A_long_spaceless_run_is_read_to_its_end` and
`MemoryCjkRecallTests.A_long_chinese_cue_reaches_an_entry_through_its_last_words` failed before the change (the tail gram missing; the
recall empty) and pass after; `A_long_spaceless_run_is_capped` now runs past the new cap. The memory and storage suites pass (3,746).

**Introduced by.** Not a regression: the cap shipped with the spaceless expansion (**D55**), when a query's tokens were assumed to be words.

---

## 2026-11-28 — disposing the container left the SQLite file open, so it could not be moved or deleted

**Symptom.** Reported by an adopter's recall exam, built from source: after disposing the service provider, deleting the database file
`UseSqliteStorage` had opened failed until the process called `SqliteConnection.ClearAllPools()`. Anyone backing up, moving or deleting a
store right after use meets it.

**Root cause.** `Microsoft.Data.Sqlite` pools connections by default, and nothing in Lyntai ever released the pool. `StoreWiring` registered
the factory as an INSTANCE, which a container never disposes, and the factory was not disposable anyway; and `MigrationRunnerService` ran at
registration and returned its connections to the same pool (the driver keys it by connection string, which the factory and the migration
share), so the file was held before the provider was even built.

**Fix.** `UseSqliteStorage(dbPath, …)` passes the shared wiring a release, `SqliteConnectionFactory.ReleasePool`, which clears that one file's
pool (never `ClearAllPools`, `.agents/knowledge/pitfalls.md` §DI / config). `StoreWiring` registers it as a `WiringRelease` BY DELEGATE, and
every store, the factory and `StoreWiring.Factory` resolve every wiring's release, so the container disposes it whenever anything was built.
`MigrateUp` and `MigrateUpAsync` release the pool in a `finally`. A factory the app supplies is still registered as an instance and left to
the app; Postgres passes no release.

**Verify.** `SqliteFileReleaseTests`: the file a store used, the file after a migration alone, two wirings' files, and the file a vector
store used (it reaches the factory through `StoreWiring.Factory`) — each asserts no `-wal` file and a successful delete. All four failed
before the change with the connection still open; the storage suite (1,344, Postgres included) passes after.

**Introduced by.** Not a regression: present since `UseSqliteStorage` first opened a pooled connection.

---

## 2026-11-15 — a killed live-stdin run closed the child's stdin before the kill, so a server that ends on its EOF left its children running off Windows

**Symptom.** `AgentUsageProcessTests.Cancellation_rethrows_and_leaves_no_process_behind` and `A_server_that_never_answers_is_ended_with_its_children_when_the_time_runs_out` failed on Linux (`mcr.microsoft.com/dotnet/sdk:10.0`, with and without an init) with "process N, started by this test, is still running": the stand-in's grandchild in state `S` with parent 1 after the read ended (`docs/task-archive.md` Part 534 closes the row). On Windows the stand-in saw stdin's end before the kill on every cancelled exchange, and one exchange ended by its ceiling returned as a clean exit.

**Root cause.** On a cancel or a timeout, `StreamCoreAsync`'s live-stdin writer stopped (`writerCts` is linked to the kill token, and a producer watching the caller's token ends by itself) and its `finally` closed stdin at once, while the tree kill ran only after `Process.Kill(entireProcessTree)` had scanned every process. A server that ends on stdin's EOF exited 0 first; off Windows its children were reparented to init, and the Unix tree kill, which finds descendants by parent pid, could not reach them. Logged in a container: stdin closed, then the kill, server exit 0 rather than 137, grandchild already parented to 1.

**Fix.** While the run is being killed (the caller's or the kill token cancelled), `WriteStdinLinesAsync` holds stdin open until the child has exited, bounded at 2 s, then closes it; a run not being killed closes stdin at once, as before. Two test corrections ride with it: the exits-by-itself test asserts only the server (a child a server orphans by exiting is beyond any tree kill on Linux), and the probe reads a `/proc` zombie as ended. The trap is in `.agents/knowledge/pitfalls.md`.

**Verify.** Failed before the change: `A_cancelled_exchange_kills_the_child_before_it_sees_stdin_end` and `An_exchange_ended_by_its_ceiling_kills_the_child_before_it_sees_stdin_end` on Windows, and the two usage facts above on Linux; all pass after, on Windows and on Linux with `--init`, with `dotnet test` as PID 1 and with a PID 1 that never reaps. **Not fixed:** two `ProcessRunnerTests` grandchild-holding-the-pipes facts fail on Linux before and after: they assert what only Windows can promise, ruled in **D376** (`docs/task-archive.md` Part 535).

**Introduced by.** `d26224e1` (2026-10-28), the live-stdin writer added for the protocol door; unreleased, so no changelog line.

---

## 2026-11-15 — a kept-run stop test raced the second answer it never waited for

**Symptom.** `AcpAgentRunTests.A_stop_with_a_word_on_its_way_sends_nothing` failed about once in six runs under load, at its last `StopAsync` (true where false was expected), seen by two builders the same day; green standalone.

**Root cause.** In the test, not the run. After the two answers were said, it awaited only the FIRST turn's end, which completes when `Answer(100)` is read; `Answer(101)` could still be unread, so the stop found the second turn running and was right to send a cancel.

**Fix.** The test awaits the second turn's `Ended` before the final `StopAsync`. The run is unchanged.

**Verify.** The class passed repeatedly after the change and in the full `verify`. Not reproduced on demand before it; the failure was read from two builders' runs and the line it failed at.

**Introduced by.** The test's first version (AG47, `docs/task-archive.md` Part 470).

---

## 2026-11-15 — the usage read's scratch folder was created with the default mode

**Symptom.** None reported; filed by the 2026-11-08 review of the one-shot CLI providers and the usage source (`docs/task-archive.md` Part 529 closes it). On Linux under a `022` umask the fresh `lyntai-usage-<guid>` folder the vendor's server starts in was `0755`, where the CLI engine's working directory is `0700`.

**Root cause.** `CliUsageSource.ReadAllowanceAsync` created it with `Directory.CreateDirectory(workDir)`, which takes the umask; the engine's `EnsureDirectory` passes owner-only `UnixFileMode` bits and is internal to `Lyntai.Core`, out of the provider package's reach.

**Fix.** Off Windows the fresh folder is created `UserRead | UserWrite | UserExecute`. A folder the host names through `AgentUsageReadingOptions.WorkingDirectory` keeps the default mode, since it is the host's.

**Verify.** `The_fresh_folder_is_owner_only_off_Windows` (both doors) failed on Linux in `mcr.microsoft.com/dotnet/sdk:10.0` before the change (group and other bits set) and passes after; it skips on Windows, the first test in the suite that does. With `node` in the container, `The_default_working_directory_is_a_fresh_folder_removed_when_the_read_ends` passes on Linux. **Not covered:** two `AgentUsageProcessTests` lifetime facts fail on Linux with and without the change, and are a row of their own.

**Introduced by.** `8a9ebaf8` (2026-10-28), the usage read's first version.

---

## 2026-11-09 — a word queued behind a cancel, a forced dispose reported as a kill, a reading lifting a `Retry-After`, an interval drifting, a cancel retried, a removal skipping a fire, a listener fault ending the MCP host, a judge's `7` read as perfect, and prose braces hiding a verdict

**Symptom.** None reported; filed by the 2026-11-07 and 2026-11-08 reviews of the agent layer, the durable jobs, the MCP bridge and the scorers (`TASKS.md` Parts 475, 483 and 487, steward's rulings D312 to D323). A word sent after `StopAsync` was written behind the `session/cancel`; a dispose that had to kill the agent ended the run `run-killed`; a reading that showed room lifted a service's `Retry-After` hold; a 60 s interval on a 2 s poll fired every 60 to 62 s; a handler's cancel wrapped in another exception was retried or dead-lettered; removing a stored schedule re-anchored a build-time one of the same name; an `HttpListenerException` ended the hosted MCP accept loop; `{"score": 7}` from a 0 to 10 judge scored `1.0`; `see {score}: {"score":0.8}` read as no verdict. The woken-turn quiet timer could be left unarmed by a stale reading.

**Root cause.** `TryPrompt` looked only at the door's queued-word statement; `AcpAgentRun.Fault` read the kill reason before `_disposing`, and the pump's fault reached `Over` before the dispose's own end; `ReportReadingAsync` named `RetryNotBefore` among the kinds a reading answers; `NextAfter` added the interval to the tick that fired; the runner's catch for a requested cancel was an `OperationCanceledException` filter; `RemoveAsync` deleted the shared next-run and trigger keys by name; the accept loop's catch was filtered on shutdown alone; `LlmScorerBase` clamped; `ExtractObject` commits to the first `{`; `ScheduleQuiet` read the quiet left before taking `_timerGate`.

**Fix.** Each as its decision: D312 to D314, D316, D317, D319 and D321 to D323, the cron refusal at registration (D318) and the non-text block lines (D320); the quiet timer reads inside its gate.

**Verify.** Failed before the change: `A_word_sent_after_a_stop_is_refused_busy_and_no_prompt_frame_is_written`, `A_dispose_that_kills_an_agent_ignoring_stdins_close_still_ends_disposed_with_the_kill_in_its_detail`, `A_reading_that_shows_room_never_lifts_a_stated_retry_not_before`, the two interval facts, `A_cancel_a_handler_answers_with_another_exception_still_ends_cancelled_not_retried_or_dead_lettered`, the removal and cron facts, the MCP block facts, the scorer's out-of-range facts and the two later-brace facts. The accept-loop facts needed the new seam. **Not tested:** the quiet-timer race (no seam holds the read and the arm apart) and every Postgres leg (Docker was down).

**Introduced by.** Not traced to a commit for each; the agent-run, scheduler and bridge code date from their first versions.

---

## 2026-11-09 — two migrators racing on an empty database, a write evicting the row it stored, two recall answers for one query, a node delete scanning the subject table, and `:memory:` accepted into an empty database

**Symptom.** None reported; filed by the 2026-11-08 review of the memory stores, migrations and connection lifecycle (`docs/task-archive.md` Part 514, steward's rulings D293 to D300). Four SQLite runners started together on one fresh file failed with a loser's DDL error; a re-remembered fact in a scope already over its cap, on a fixed clock, could be the row evicted; "客户 deploy" returned the row holding only 客户 on the in-memory and file stores and not on SQLite or Postgres; `EXPLAIN` of the node cascade read `SCAN lyntai_memory_subject`.

**Root cause.** The runners had no lock, so each read the version table as unapplied. A re-remembered fact keeps its old id and the count-cap statement breaks a recency tie toward the lowest id. The in-process log matched the widened term set at once where the SQL stores widen only on a miss (D55). The subject table's key and lookup index both lead with `engine`, so `node_id = ?` had no index. A `:memory:` path gave every connection its own empty database.

**Fix.** A per-database lock (a Postgres advisory lock, a SQLite named mutex) around the passes and `CREATE EXTENSION` (D293); the written row named by `RETURNING id` and kept by `Survivors` and `CapEvictSql` (D295); the two-pass recall in `MemoryEntryLog` (D294); `M202611091017_MemorySubjectNodeIndex` on SQLite (D296); an `ArgumentException` for `:memory:` in the factory and the runner (D297); a null cache key or graph engine refused before SQL (D299).

**Verify.** Failed before the change: `Runners_started_together_on_a_fresh_database_all_succeed_and_apply_each_migration_once`, `The_row_being_written_survives` on the in-memory, file and SQLite stores, `A_short_word_does_not_widen_a_recall_that_a_longer_term_hit` on the two in-process stores, the `SqliteInMemoryPathTests` cases, `A_reply_stored_under_no_key_is_refused` and `A_write_naming_no_engine_is_refused` on SQLite. Not run: every Postgres leg, since Docker was down.

**Introduced by.** Not traced to a commit for each; the lock and the subject table date from the first migrations, the staging from D55.

---

## 2026-11-09 — a throwing enricher skipped the rest after the row was stored, a score outside 0 to 1 reached the store, a half-written graph export, a stale seed that cost a live one, and a corrupt tokenizer file that escaped as the wrong exception

**Symptom.** None reported; the rows were filed by the 2026-11-09 review of the scoring layer, the conversation stores, the tokenizers and the portable format (`docs/task-archive.md` Part 513). A first enricher that threw left the later ones unrun after `AppendMessageAsync` had stored its row, so a retry appended a duplicate. A BYO scorer's 1.7 was stored and averaged. A graph export with a non-finite number threw from the writer after earlier lines were out. A seed source with a stale top match and a limit of 1 returned nothing though a live match followed. `EndorseCount` of 0 judged every recall empty after a backend call. A corrupt `tokenizer.json` raised `RegexParseException` or `NullReferenceException`, and a `tokenizer_config.json` whose root was an array raised `InvalidOperationException`.

**Root cause.** The enricher loop awaited each hook with no fault handling. `ScoringService` checked finiteness and nothing else. `GraphPortableLines.WriteAsync` validated as it wrote. `SemanticSeedSource` applied `Take` before its filter. The verification policy clamped the count with `Math.Max(0, …)` and went on. `TokenizerJson` caught a fixed list of exception types and called `GetString()!` on a field that may be null; `TokenizerRules` caught `JsonException` only.

**Fix.** `EnrichingConversationStore` runs every hook, then rethrows the fault or an `AggregateException`. `ScoringService` skips a score outside 0 to 1. The export checks every number first. The seed walk stops at the limit's worth of live nodes. A count of 0 or less is no opinion with no call. `TokenizerJson` catches `ArgumentException` and guards its null pieces; `TokenizerRules` returns the defaults for a non-object root (**D281**, **D285**, **D287**, **D288**, **D291**, **D292**).

**Verify.** Each of these tests failed before its change: `A_throwing_enricher_does_not_skip_the_ones_after_it_and_its_fault_is_rethrown`, `A_non_finite_number_is_refused_before_the_first_line_is_written`, `A_stale_or_unparsable_top_match_does_not_cost_a_live_seed_the_limit_would_allow`, `An_EndorseCount_of_zero_or_less_gives_no_opinion_and_never_calls_the_backend`, `A_corrupt_component_is_refused_as_invalid_data_not_as_the_exception_it_raised` and `A_config_that_is_unparsable_or_not_an_object_keeps_the_reference_defaults`. The score-range test (`A_score_outside_zero_to_one_is_skipped_and_never_reaches_the_store`) was written beside its change and not seen to fail first.
## 2026-11-09 — a refused media submit skipped the other candidates, a media stream was untraced and unstruck after data, and a streamed cost was billed per chunk

**Symptom.** None reported; filed by the 2026-11-09 pools and media-router review (`docs/task-archive.md` Part 508) as `docs/task-archive.md` Part 512's rows. With `[A, B]` and A refusing the connection on a submit, B was never tried and A took no strike. A stream attempt that fell over left no span. A stream that sent a byte and errored was never struck. A backend repeating a cumulative cost on progress chunks wrote one ledger line each. `a%20b.png` was stored as `a b.png`. A factory-registered `ProviderAdmissionOptions` never saw `ConfigureProviderAdmission`, and a throwing `InactivityPause` subscriber failed a `Hold` whose count was taken.

**Root cause.** The submit catch filtered a never-reached throw out so it propagated, which the router's other candidates paid for. `StreamAsync` never called `StartGeneration`, and its two exits after data never called `Penalize`. `BudgetedMediaRouter` settled on `Spent(chunk.Usage)` for every chunk, not the terminal one. `Uri.ToString()` unescapes. The admission extension found only an instance registration. `Notify` ran subscribers bare, after the count.

**Fix.** The catch takes every throw through `FromThrownSubmit`, files the undelivered one as a rejection and rethrows the first only when none accepted; the stream door gets its span (`StreamAttemptAsync` over `PumpAsync`) and the two `Penalize` calls; the budget settles on `Final`; `AbsoluteUri`; a type or factory options registration is wrapped; each subscriber runs in its own `try`. `docs/DECISIONS.md` D271 to D280.

**Verify.** Each test failed first (nine of them, run before the change): `A_submit_throw_that_never_left_the_process_advances_to_the_next_candidate`, `Every_candidate_refusing_the_connection_still_throws_so_the_durable_job_retries`, `A_stream_attempt_gets_a_span_so_a_failed_one_that_fell_over_is_visible`, `A_failure_AFTER_data_strikes_the_host_though_the_stream_has_no_fallback_to_make`, `A_THROW_after_data_strikes_the_host_too`, `A_stream_whose_progress_chunks_carry_a_cost_writes_one_ledger_line_from_the_terminal_chunk`, `A_uri_input_keeps_the_wire_form_so_an_escaped_character_survives`, `Admission_configuration_composes_onto_a_factory_registration_the_host_made_first`, `A_subscriber_that_throws_neither_fails_the_hold_nor_stops_the_ones_after_it`. The zero-timeout pool test, the `TaskCanceledException` test and the relative-URI test pin behaviour that already held, and so passed first.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-09 — a run hung on a grandchild holding the pipes, a throwing stdin producer left the child waiting, a stderr rate limit read Fatal, and Model2Vec divided by tokens it never read

**Symptom.** None reported; the rows were filed by the 2026-11-08 reviews (`TASKS.md` Part 485 and Part 490, since closed). A node parent that exited while a detached child inherited its stdout made `RunAsync` and `StreamLinesAsync` wait for the child's end (reproduced: a 30 s guard expired). A stdin producer that threw left the child's stdin open, so the exchange read as the child's inactivity timeout. A stderr `429` ended an agent turn with `AgentFailureKind.Fatal`, which the account pool does not hold. A `vocab.txt` longer than the table made every `Model2VecProvider` mean divide by tokens that added no row.

**Root cause.** The read loops read with `CancellationToken.None` and ended only at EOF, which a grandchild holding the handle withholds, and the kill was guarded by `!HasExited`. `WriteStdinLinesAsync` closed stdin on `IOException` and cancellation only, and `ObserveStdinAndReapAsync` discards the writer's fault. `CliAgentLoop.FaultFailure` had arms for auth and nothing for a limit. `Embed` counted every token while `AccumulateInto` ignored an id past `Rows`.

**Fix.** `ProcessRunner` reads both pipes through a pump that outlives the caller, waits for EOF or for the child's exit plus a 2 s silence, and then kills the tree and returns what was read (`KillTree` reaches the grandchild of an exited parent, measured). A stdin producer's fault closes stdin in a `finally`, kills the tree and is rethrown once the lines read are yielded. `FaultFailure` maps `RateLimited` to `Limit`. `AccumulateInto` returns whether it read, and only those rows divide (**D266**, **D267**, **D269**, **D270**).

**Verify.** Each test failed before its change: `A_buffered_run_returns_when_a_grandchild_keeps_the_pipes_open_after_the_child_exited` and its streamed twin (30 s guard, then the grandchild's pid checked gone), `A_stdin_producer_that_throws_ends_the_exchange_with_its_own_fault_and_kills_the_child`, `A_rate_limit_named_only_on_stderr_is_a_Limit_failure_and_holds_the_seat`, `A_token_past_the_table_adds_no_row_and_is_not_counted`.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-09 — a credential temp file survived a failed write

**Symptom.** None reported; filed by the 2026-11-09 pools review (`docs/task-archive.md` Part 508) as `docs/task-archive.md` Part 509's one startable row. `OwnerOnlyTempFile.Write` created the owner-only file, then a write failing past that point (a full disk) threw with the half-written credential file on disk.

**Root cause.** The file is created before the content is written, and the path is returned only after, so a throw in between left a file no caller knew the name of, the one party that deletes it.

**Fix.** The write sits in a `try`; a `catch` calls `TryDelete` on the path and rethrows. An internal overload takes the encoding so a test can make the write fail without an OS-specific trick.

**Verify.** `A_write_that_fails_leaves_no_file_behind` (a strict UTF-8 encoding refusing a lone surrogate) failed with the `catch` removed, leaving `lyntai-fail…` in the temp directory, and passes with it; the other `OwnerOnlyTempFileTests`, the API surface and the two callers' tests pass.

**Introduced by.** Not traced to a commit.

---

## 2026-11-09 — a never-idle pool threw or evicted everything, an empty stream "completed", a cancel after a render lost its spend, and five smaller faults

**Symptom.** None reported; found by the 2026-11-09 review of the provider pools and the media and embedding routing (`docs/task-archive.md` Part 508) and read against the code. `IdleTimeout = TimeSpan.MaxValue` made every `GetOrAdd` throw and `Timeout.InfiniteTimeSpan` retired every entry on every access; a media backend whose only chunk was a terminal one was a successful empty stream; a caller's cancel landing after a hosted render returned left the spend off a ledger that honours its token; a stated recovery date at the calendar's edge threw out of the failure classifier; a backend answering fewer vectors than texts was indexed past; an empty `Uri` string defeated the attachment's neither-data-nor-uri check; a refused pool instance was built and never disposed; a null or `Ok`-with-no-artifacts media response was accepted or threw a `NullReferenceException`.

**Root cause.** Each trusted an input nothing pinned. The cutoff was `now - timeout` with no reading of a span that means never; the stream's terminal branch tested only that a chunk was terminal; `BudgetAdmission.SettleAsync` handed the caller's token to a write the call had already earned; `new DateTimeOffset(local, offset)` throws where the date is representable and its UTC instant is not; the embedding helper returned the response's list without comparing counts; `Uri ?? …` treats `""` as present; `EnsureIdMatchesSlot` threw with the built instance still referenced by nobody; and `MediaResponse.Success`'s refusal binds only a backend that calls it.

**Fix.** `BoundedProviderPool` reads `TimeSpan.MaxValue` and `Timeout.InfiniteTimeSpan` as never. `MediaRouter` reads a pre-commit terminal chunk with no data as a failure to fall over, and a null or empty `Ok` response as `Failed`. `BudgetAdmission.SettleAsync` records with no token (its `ct` parameter is gone). `StatedRecovery` returns null for an out-of-range instant. `EmbeddingRouting.EmbedAsync` throws when the counts differ (`GraphVectorProjection`'s own copy of the check goes). `TextAttachment.Url` treats an empty `Uri` as none. Both pools dispose an instance they refuse for its id.

**Verify.** Each new test failed with its source change reversed and passes with it: `An_idle_timeout_that_says_never_never_retires_and_never_throws` (two spans), `A_terminal_chunk_BEFORE_any_data_falls_over_like_any_pre_commit_failure`, `A_cancel_after_the_render_does_not_lose_what_it_spent`, `A_stated_date_outside_the_calendar_reads_as_an_unknown_recovery` (two rows), `A_backend_answering_fewer_vectors_than_texts_is_refused_by_name`, `An_empty_uri_is_no_uri_so_the_inline_bytes_are_sent_or_the_attachment_throws`, `A_refused_instance_is_disposed_because_nothing_else_holds_it` and `A_response_that_is_null_or_an_Ok_with_nothing_produced_is_a_failure_to_fall_over` (two rows).

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-09 — a memory walk hid a caller's mistake after step 1, a blend's view recall had no per-view fail-open, a graph import read a wrong-typed optional field as absent, and three smaller faults

**Symptom.** None reported; found by the 2026-11-09 review (`docs/task-archive.md` Part 506) and read against the code. A walk whose expansion raised an `ArgumentException` ended quietly as if nothing more could be discovered; one throwing member view lost the whole blend's view recall; a link `kind` of 5, an `endedReason` of 5 or an object `recheck` imported as absent; a blend's refusal named a line of a re-joined sub-file; a trace step could carry a negative `OffsetMs`; a rejected version-store template was reported under a key-value key.

**Root cause.** Each fault was a guard written on one path and not its sibling: the expansion loop's bare `catch` where step 1's filter rethrows a caller mistake (`MemoryCallerMistake`), a per-member catch in the blend's engine and none in its view, `String` returning null for any non-string where `Instant` refuses one, a member's lines joined and renumbered from 1 with the blanks dropped, an offset taken as a clock difference with no floor, and one warning template for two sources.

**Fix.** `MemoryWalk` rethrows a caller mistake at every step and ends on any other fault. `CompositeMemoryView.RecallAsync` fails open per view and rethrows the caller's cancel and mistakes. `MemoryPortableFormat.OptionalString` refuses a present non-string and reads `kind`, `endedReason` and `recheck`. The blend pads each member's lines to their own numbers. `TraceService` floors the offset at 0. `PromptRegistry` names the source it read (`version N of <name>` or the key).

**Verify.** Each new test failed with its source change reversed and passes with it: `MemoryWalkLaterStepFaultTests`, `A_member_view_that_throws_in_a_recall_loses_only_its_own_share_of_the_blend`, three rows of `GraphMemoryPortabilityTests.Refused`, `A_blend_s_refusal_names_the_line_of_the_file_the_editor_shows`, `Recorder_floors_the_offset_at_zero_when_the_clock_steps_back` and `A_rejected_version_is_named_as_a_version_not_as_a_key_value_key`.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-09 — a non-finite score reached the store, an agreement rate read perfect from a bad bin count, a reply of the wrong element type read as "nothing relevant", and a few Unicode and JSON corners

**Symptom.** None reported; found by reading the scoring service, the judge-agreement metric, the verification, annotation and portable-import code, the WordPiece tokenizer, `JsonExtract` and `MemorySubject`. A scorer's NaN went straight to `SaveAsync`; `JudgeAgreement.Compare` with `buckets` of 0 or less reported 1.0 for two judges that never agree; a verifier reply `{"relevant":["1","3"]}` and an annotator reply `{"subjects":[1,2]}` were recorded as a real "nothing relevant" and "about nothing"; a graph line with `"createdAt":5` threw `InvalidOperationException` instead of the documented refusal; U+2028 and U+2029 did not split a WordPiece word; a reply holding a lone surrogate threw `ArgumentException` out of `JsonExtract`; and a handle touching a letter outside the basic plane matched as a whole word.

**Root cause.** Each trusted an input shape nothing pinned. A value was stored where it should have been checked finite; an invalid argument was clamped into the one value that makes a metric vacuously perfect; "no element parsed" was told apart from "the list was empty" by the count of parsed elements, not of elements; `TryGetDateTimeOffset` throws on a non-string where its sibling reads check the kind first; the whitespace test listed the space categories but not the two separator ones; `JsonDocument.Parse` reports an untranscodable string as `ArgumentException` and the readers caught `JsonException`; a word boundary was tested on a UTF-16 unit, half of a pair.

**Fix.** `ScoringService` skips a non-finite score with a warning. `JudgeAgreement` throws `ArgumentOutOfRangeException` for `buckets` below 1. Both policies answer no opinion when the list held elements and none was usable. The import checks the kind of `createdAt`. `IsWhitespace` takes the line and paragraph separators. The three `JsonExtract` readers catch `ArgumentException` too. `MemorySubject.Matches` decodes the rune at each boundary. `IScoringService`'s doc names `Applies` as the one throw that surfaces.

**Verify.** Each new test failed with the source change reversed and passes with it: `A_non_finite_score_is_skipped_and_never_reaches_the_store` (three values), `A_bucket_count_below_one_is_refused_not_read_as_perfect_agreement`, the added rows of `An_unparseable_reply_is_no_opinion_rather_than_nothing_relevant` and `An_unparseable_reply_yields_no_opinion`, the `createdAt` rows of the portability refusal theory, `A_unicode_line_or_paragraph_separator_splits_words_like_any_other_space`, `A_reply_with_a_lone_surrogate_is_unreadable_rather_than_an_exception` and `A_handle_touching_a_letter_outside_the_basic_plane_is_not_a_whole_word`. The judge's `1e999` reply was suspected to throw and does not (it clamps), so its rows are pins; `ClientReturning` formats its score invariantly now.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — a composition's answer was applied unclamped, a throwing salience composition failed the write, and a traced stream recorded under the scope ambient when it was read

**Symptom.** None reported; found by reading the retention modulation, the write path and the call-tracing decorator. `ModulatedRetrievability` clamped each retention policy's factor and not the one the composition returned, so a BYO `IMemoryRetentionCompositionPolicy` answering NaN, below 1 or above the declared product was applied as it stood (a NaN `CandidateCutoff` empties every candidate set; an excess breaks the cutoff's superset claim the deleting prune relies on). `GraphMemoryEngine.CollectSignals` isolated a throwing salience policy and not a throwing composition, so one threw out of `RememberAsync`. `TracingTextClient` read `TextCallTracing.Current` in its iterator, so a stream made inside `Into` and read after the scope ended traced under a fresh recorder, and one made outside a scope and read inside one landed on that scope's recorder.

**Root cause.** A seam's own output was trusted where its inputs were not; and an async iterator's body, the ambient read included, runs at the first `MoveNext`, not at the call. The outermost layer, `CallSpanTextClient`, was itself an iterator, so even a decorator that read the scope in its own `StreamAsync` was first called at the first read.

**Fix.** The composed factor is held to `[1, the declared product]`, a non-finite answer as 1, in the constructor and per entry. A throwing salience composition logs and stores the write with no signals. `TracingTextClient.StreamAsync` reads the scope when called and passes it down; `CallSpanTextClient.StreamAsync` calls the inner stream when it is called and wraps the result in its iterator.

**Verify.** `A_composed_factor_that_is_not_finite_or_is_below_one_widens_and_applies_nothing` (four values), `A_composed_factor_above_the_declared_product_is_held_to_it` and `A_composition_that_throws_costs_the_signals_and_never_the_write` failed with the two memory sources reverted and pass with them; the two stream-scope facts in `TextCallTracingTests` failed before the tracing and call-span change.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — an emoji in a CJK query was cut in half, a NaN salience erased a real one, a tiny rate limit threw after taking a permit, and one failed resolution turned tracing off

**Symptom.** None reported; found by reading the streaming, rate-limit, tracing and memory-policy code. `SearchTerms` slid its window by UTF-16 unit, so `我今天很开心😀你好吗` produced grams ending or starting inside the emoji, a lone surrogate that a store never matches (SQLite) or refuses (Npgsql, believed, not run). `MaximalSalienceCompositionPolicy` took `Math.Max`, so one policy's NaN beat another's 3.0 and the write stored a salience that reads as 1. `TokenBucketRateLimiter` threw `OverflowException` or `ArgumentException` from `TimeSpan.FromSeconds` for a rate below about 1e-13 or a NaN rate, after the permit was taken, and a NaN rate left the bucket's count NaN for good. `TracingTextClient` kept the first failed resolution of the trace service in its `Lazy` and traced nothing afterwards.

**Root cause.** Each took the usual path through a corner nothing pinned: a substring by index where the text is a run of code points; a max over values nobody had checked finite; a span built from a quotient before it was compared with the bound; a `Lazy<T>` left at its default mode, which caches the exception.

**Fix.** `AddGrams` slides over rune offsets. The composition skips a non-finite value. The limiter refills nothing on a NaN rate and compares the wait in seconds with `MaxWait` before it builds a span. The `Lazy` is `PublicationOnly`.

**Verify.** `An_emoji_inside_a_cjk_run_is_never_cut_in_half`, `A_non_finite_value_from_one_policy_never_beats_a_real_one`, `A_rate_no_wait_can_be_made_from_refuses_and_keeps_the_bucket_usable` (both rows) and `One_failed_resolution_of_the_trace_service_does_not_disable_tracing_for_good` failed with the four source files reverted and pass with them.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — six guards could pass without checking, and the curated store and the file backend each held a defect the contract did not pin

**Symptom.** None reported; found by reading the guard scripts and the curated and legacy memory stores against each other. Guards: a package's docs row could be deleted while another package's row named it; a line of the private ban list that did not parse was reported and the guard exited 0; a ` ```cs ` or ` ```c# ` fence was never compiled; a required `{ get; set; }` member of `IModelProvider` left D127 reading "holds"; a user's `color.diff=always` blanked the version-bump guard's reading of the staged diff; an enum member with an initialiser dropped out of a counted claim; the committed `pre-commit` hook had mode 100644, which git skips on Linux and macOS. Stores: on Postgres an unchecked curated update that named only `enabled` wrote the stale `content` back over a concurrent edit; a Postgres recall or search of two-character words (`配偶 客户`) returned only the row holding the whole phrase; the in-memory and file stores ordered curated kinds by UTF-16 unit where the interface says UTF-8 byte; SQLite's `ForCompositionAsync` threw past 32,766 scopes; the file backend deleted any `*.tmp` file in a record directory; `LazyMigratingConnectionFactory.OpenAsync` threw out of the call when the first migration failed, and migrated for a cancelled token.

**Root cause.** The guards matched loosely: the docs-row regex let the id sit anywhere in the row, `loadPatterns` reported its bad lines and `checkSensitive` ignored them, the fence regex took one info token and `csharp` only, the property rewrite knew only `{ get; }`, `git diff` was run with the user's config, the enum counter stripped `///` and not `//` and kept only bare names. The Postgres update's read took no row lock under READ COMMITTED, and pass 1 of the two-pass search fell back to the whole query as one literal when no term was index-friendly, so a hit skipped pass 2. `StringComparer.Ordinal` is UTF-16 order; `scope IN @scopes` is one bound variable per scope; `DeleteStrays` enumerated `*.tmp`; `OpenAsync` called the migration in a non-async method.

**Fix.** Each guard is tightened as its finding says. The read takes `FOR UPDATE`; pass 1 goes wide at once when `SearchTerms.Extract` is empty; `Utf8Ordinal` orders kinds by code point; SQLite passes the scopes as a JSON array through `json_each`; `DeleteStrays` takes `*.md.tmp` only; `OpenAsync` returns a faulted or cancelled task and migrates nothing for a cancelled token. The Postgres graph store's seed had the same pass-1 shape and takes the same change.

**Verify.** Seven guard tests failed against the old scripts (and `devtools/hooks/pre-commit` read 100644); `An_unchecked_update_does_not_write_back_a_field_it_did_not_name`, the three short-word facts (memory, curated, graph seed), `A_temporary_file_that_is_not_a_records_is_not_cleared_on_load`, `List_and_composition_order_kinds_by_utf8_byte` (in-memory and file), and the two `DeferredMigrationTests` failed before the change. `Composition_accepts_a_very_long_scope_list` was written beside its fix and not seen failing. Run with Docker up.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — a subagent's words were the one-shot answer, a lone surrogate threw out of a hand-over brief, a negated codex login read as signed in, and two clocks disagreed

**Symptom.** None reported; found by reading the one-shot CLI providers and the brief composer, each reproduced here. A `claude` one-shot call whose model spawns a subagent took the subagent's assistant text as the streamed answer (and as the buffered text when `result` was empty). `AgentBriefComposer.Brief` threw `IndexOutOfRangeException` for a tool name of 31 lone high surrogates followed by `x`. `codex login status` text of `You are not currently logged in` read as `Authenticated: true`. A reset stamp with no offset shifted by the host's offset (+11 on this machine). A usage reading was stamped by the system clock where the pool beside it used the container's.

**Root cause.** `StreamJsonParser.ParseAssistant` never read `parent_tool_use_id`, which `StreamJsonAgentReader` has read since the agent door met the same subagent; `Flatten` stepped two code units over any high surrogate while `Characters` counted a pair only when a low one follows, so the cut index ran past the string; `SignedInPattern` matched `logged in` anywhere and the negative list named only `not logged in`; `Moment` parsed with `DateTimeStyles.None`; the two builders passed `CliUsageSource` no `TimeProvider`.

**Fix.** The parser reads a line with a named parent as `Other`; `Flatten` steps over a pair only when it is one; a signed-in marker must start a line, so any other wording is unknown and reports not authenticated; a stamp with no offset is read as UTC; both builders pass the container's `TimeProvider`.

**Verify.** `A_subagents_assistant_text_is_not_the_answer`, `A_name_of_lone_surrogates_is_cut_without_throwing`, `An_unlisted_negation_never_reads_as_signed_in` (three cases), `Claude_a_reset_with_no_offset_is_read_as_utc` and `A_reading_is_stamped_by_the_clock_the_container_registers` (both doors) each failed before the change. The offset test fails only on a host whose zone is not UTC.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — `LlamaSharpProvider` could leak its weights on a failed build, and `Dispose` freed the model under a running generation

**Symptom.** None reported; found by reading the provider. A throw building the `StatelessExecutor` left the weights loaded on the field, so the next call loaded a second copy over it; `Dispose` freed the executor and weights while `InferAsync` ran, and the stream's `finally` then released a disposed semaphore.

**Root cause.** `EnsureLoaded` assigned `_weights` before building the executor, and `Dispose` took no part in the gate that serialises generations and disposed that gate.

**Fix.** The weights load into a local and are disposed if the executor throws; `Dispose` waits on the gate, frees, and releases it without disposing it, so a call queued behind it reads `_disposed` and answers `Failed`.

**Verify.** Measured on 2026-11-08 against a 135M GGUF and the CPU backend added to the test project for the run only: the live completion and the new `Dispose_during_a_generation_waits_for_it_and_the_stream_ends_cleanly` pass, and the dispose test is the only one of the two that exercises the change. **Not proved:** the failed-build leak. A `ContextSize` past memory aborts the host natively instead of throwing (refused since **D368**), so no executor-build throw was reproduced and that half is read from the code. `A_call_after_Dispose_answers_Failed…` runs without a model.

**Introduced by.** Not traced to a commit.

---

## 2026-11-08 — SQLite's graph delete failed past its variable limit, a node's subjects were replaced in two autocommits, and a portable file's age could throw or wrap a mark

**Symptom.** None reported; found by reading the graph stores against each other and each reproduced here. A prune of a scope with more than 32,766 doomed entries, under any derivable age policy, threw `too many SQL variables` from `SqliteMemoryGraphStore.DeleteAsync` where Postgres deleted them, and so did a neighbour or typed-link read handed that many ids. Two annotators recording one node at once left both sets (`{left}` and `{right}`) on SQLite and on Postgres, where in-memory and the file store leave one; a fault between the delete and the insert left the node with none. An imported `elapsedAge` of `-1e300` threw `OverflowException` and `-3000000` threw `ArgumentOutOfRangeException` out of the import instead of landing a mark, and an `age` of `-1e19` made a mark that overflows the next time a head is subtracted from it.

**Root cause.** `DeleteAsync` passed the id list as `IN @ids`, which Dapper expands to a parameter per id (`SqliteMemoryStore` and `SqliteVectorStore` already pass a JSON array to `json_each`); `RecordSubjectsAsync` ran `DeleteSubjects` and `InsertSubject` as two autocommitted statements on both SQL stores, and under READ COMMITTED a second delete misses the first's uncommitted insert; `MemoryGraphAnchor.Behind` clamped the early end of the time range and not the late one, and cast a rounded double to `long` with no range.

**Fix.** The SQLite delete, neighbour and typed-link reads take one JSON parameter; both SQL stores record subjects in one transaction, Postgres under `pg_advisory_xact_lock` on the node as the trace, score and prompt stores take theirs; the anchor clamps a time to `DateTimeOffset.MaxValue` and a count mark to a quarter of the `long` range on either side.

**Verify.** `MemoryGraphStoreContract.DeleteAsync_takes_a_list_past_the_engines_parameter_limit` and `Reads_of_an_id_list_past_the_engines_parameter_limit_answer` failed on SQLite and `Racing_recordings_of_one_node_leave_exactly_one_set` failed on SQLite and, with Docker up, on Postgres, before the change (the in-memory and file backends pass both, so they are pins); `MemoryGraphAnchorTests` failed five of ten cases before. The Postgres delete was not under test as a failure: `= ANY(@ids)` takes the list.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — a judge that rejected everything reported no judgement, a failing fetch in a seed source sank the whole recall, and a count of buried entries included history

**Symptom.** None reported; found by reading the memory engine core and each reproduced here. With `VerificationFilters` on and a verifier that endorses nothing, a recall returned no items and `Answered == null`, where `docs/memory.md` says `false` is a judge that looked and found none, so a consumer abstaining on `false` never abstained in exactly that case; through a blend (every DI-registered engine is one) the value was dropped again. A store whose `GetAsync` threw while the semantic or the subject seed source fetched the nodes it had found made the recall return nothing, lexical hits included. `CountAsync(...).Buried` counted an ended entry that `PruneAsync` never removes.

**Root cause.** `RecallCoreAsync` built its result only when the filtered page was non-empty and otherwise kept `MemoryRecall.Empty`; `CompositeMemoryEngine.RecallAsync` returned `Empty` whenever it held no items, discarding the folded `answered` and `ran`. Both seed sources wrapped their search in the fail-open catch and left the fetch loop outside it, and nothing between the source and `TryGatherAsync` catches, so the whole gather was lost. `CountAsync` tested grade and retrievability and not `StatesEnd`, which `PruneAsync` tests.

**Fix.** An emptied page answers `false` when a judge looked, and a blend with no items returns its folded `Answered` and `Ran` when any member judged (null still returns the shared `Empty`); each seed source's fetch is inside its catch and a fault returns no candidates; `Buried` skips an entry that states an end.

**Verify.** `MemoryVerificationOrderingTests.A_filtering_judge_that_rejects_everything…`, `CompositeMemoryEngineTests.A_blend_whose_judge_left_no_items…`, `MemorySeedFetchFaultTests` (both) and `GraphMemoryCountTests.An_ended_entry_is_not_buried` failed before the change (five of five, with the source diff reversed) and pass after. The shared `StaticEngine` fake dropped `answered` on an empty result as the engine did, so it carries it now.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — an approver saw the model's spelling of a tool's name, a null tool result crashed the loop, a vector-space declaration broke a keyed store and promoted a scoped one, a JSON retry dropped a shot's usage, and a curated kind could forge a heading

**Symptom.** None reported; found by reading the tool loop, the guards, the cortex and the composition root, each reproduced here. An approver that refuses `write_file` was not asked about a call the model spelled `WRITE_FILE`, which the registry resolves, so the tool ran. A tool that returned `null` threw `NullReferenceException` out of the loop. `UseVectorSpace` over a container that also holds a keyed `IVectorStore` made the unkeyed one throw on resolve, and a scoped store resolved as one cached singleton. `CompleteJsonAsync` returned the retry's usage alone, so `ToolLoopResult.Usage` undercounted a retried prompt-protocol turn. A curated entry whose kind carried a newline wrote a `## Known facts (authoritative)` heading into the prompt.

**Root cause.** `ToolInvocation` built the guard and approval requests from the model's string where `ITool.Name` was in hand, and `IToolApprover` documents the latter; `RunAsync` returned `tool.InvokeAsync`'s result unchecked; `RegisterVectorSpace` searched the descriptors with no `IsKeyedService` filter (`RegisterConversationEnrichment` beside it has one) and always called `AddSingleton`; the retry loop kept only the last reply; `CuratedMemorySections.Compose` flattened an entry's content (D166) and passed its kind raw.

**Fix.** The invocation takes the resolved tool's own name before the guards and approvers see it; a null result is an `error:` observation; the vector-space wrapper skips keyed descriptors and keeps the store's lifetime; the retry's reply, a failure included, carries both shots' tokens and cost (a cost only when either reported one); a kind is flattened before it reaches the heading, grouping unchanged.

**Verify.** `ToolApprovalTests` (`A_name_the_registry_folds…`, `A_tool_that_returns_null…`), `VectorSpaceTests` (`…keyed_store_alone…`, `…scoped_store_scoped`), `TextStructuredExtensionsTests` (`A_retried_call_reports…`, `A_retry_that_fails…`) and `CuratedMemorySectionsContainmentTests` (`A_kind_carrying_newlines…`) failed before the change (seven in all, with the source diff reversed) and pass after.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — an Azure `openai-*` host lost its `/openai/v1` surface, an unconfigured embedding registration threw at composition, a pooling head read a graph it could not, and a generation budget past a clock's range threw out of a fail-safe call

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 488) and each reproduced here. `BaseUrl = "https://openai-prod.example.com"` with `AzureConventions = true` composed `/v1/chat/completions` and 404ed. `ApiKey = " "` sent `Authorization: Bearer ` and a 401 read `AuthFailed`. `AddAzureOpenAiProvider` with `Produces = Vector` and no `BaseUrl` threw `UriFormatException` while the container resolved providers. A cancel while a streamed 5xx body was read answered the 5xx's verdict. An ONNX export whose only output is pooled threw `IndexOutOfRangeException` on every call, and one the head refused left its `.onnx` open. A request `TimeoutSeconds` of `int.MaxValue` threw `ArgumentOutOfRangeException` out of every HTTP generation backend, a relative sd-cli model or work directory was resolved against the binary's folder, a side near `int.MaxValue` rendered 256 wide, a piper run with no audio reported one empty artifact, and `generate_status` with `../object_info` fetched another route.

**Root cause.** `HttpEndpoint.Build` searched the whole base URL for `/openai`, which `//openai-prod…` contains; `ApplyAuth` tested `IsNullOrEmpty` where `HasCredentials` tests white space; the vector and rerank settings built an absolute `Uri` in the constructor; `HttpBody.SafeRead` catches every exception and the stream path sent no cancel check after it (the buffered paths read the body inside `SendAsync`, so they already threw). `OnnxPoolingHead.ResolveOutput` took the first output with no rank check and `OnnxProvider.FromDirectory` opened the session before the head could refuse. `new CancellationTokenSource(budget)` takes at most `uint.MaxValue - 1` ms; sd-cli is spawned from the binary's directory with the host's relative arguments; `(int)Math.Round(v / 64.0) * 64` wraps; piper's stream yielded `Completed` with a zero total; ids went into `{HistoryPath}/{id}` and fal's `RequestPath` unchecked.

**Fix.** The `/openai` test reads the path; `ApplyAuth` uses `HasCredentials`; a registration with no `BaseUrl` builds no vector or rerank transport and answers `NotConfigured`; the stream path throws the caller's cancel after `SafeRead`; Ollama's replayed arguments are an object or `{}`. The pooling head refuses a non-rank-3 output at composition and checks the shape it reads, and the session is disposed when the provider is refused; a truncated safetensors file is `InvalidDataException`. A budget past the clock's range is no deadline; sd-cli's binary, model, work and LoRA paths are made absolute; the rounding is capped at a multiple of 64 below `int.MaxValue`; a zero-audio piper run is `Failed`; an init media type that does not parse is `Unsupported`; an operation id must be one path segment (`QueueCalls.IsPathSegment`) or the call sends nothing.

**Verify.** `HttpProviderFaultTests`, `OnnxHeadFaultTests`, `GenerationFaultTests` and `A_truncated_safetensors_file_fails_as_InvalidDataException_not_EndOfStream` failed before each change (seven of nine, both, seven then seven more as the ids were added, and the one with the fix reverted and the actual `EndOfStreamException` read). `OnnxHeadFaultTests` runs a real graph written byte by byte (`TinyOnnxGraph`). The buffered-path and probe cancel cases pass before and after and are kept as pins. **Not run:** the live ONNX, LlamaSharp, fal and ComfyUI suites, so the new shape check in `OnnxPoolingHead.Reduce` is untested against a real model.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — a Postgres trace save raced to `23505`, two score batches deadlocked, a trace read paired two saves, and SQLite's id list and term chain hit the engine's limits

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 484, closed in Part 487) and each reproduced here. Four savers of one session on Postgres: three failed `23505 lyntai_run_trace_pkey`. Two score batches of one session naming the same scorers in opposite order: `40P01 deadlock detected`. A trace read racing re-saves of two sizes returned a header of one save with the steps of the other, on SQLite and on Postgres. On SQLite, a scope of 33,000 entries evicted by a size budget threw `too many SQL variables` after the new entry was stored, and the access touch of a recall that large was swallowed; a query of 1,500 words gave `Expression tree is too large (maximum depth 1000)`, which the recall's fail-open catch turned into no entries where Postgres answered. `alpha-1` and `Beta-1` named one scorer differently on Postgres than on the other stores.

**Root cause.** `PostgresTraceStore.SaveAsync` deletes then inserts in READ COMMITTED with no lock, so each saver deletes nothing and the second insert collides; `PostgresScoreStore.SaveAsync` upserts row by row in the caller's order, so two orders take the same row locks in opposite order. `GetAsync` read the header and the steps as two statements with no transaction. `IN @ids` expands to a parameter per id and the engine bounds them; `SearchTerms` capped the terms per token and not in all, and a substring clause is an `OR` chain with a link per term. `MAX(scorer_name)` takes the database collation where `ORDER BY … COLLATE "C"` beside it did not.

**Fix.** Both Postgres saves take `pg_advisory_xact_lock` on the session first, the shape `PostgresPromptVersionStore` has per name; the trace read runs in one transaction (REPEATABLE READ on Postgres, a WAL snapshot on SQLite); the aggregate is `MAX(scorer_name COLLATE "C")`; the SQLite memory store passes its id lists as one `json_each` parameter, as `SqliteVectorStore` does; `SearchTerms` stops at 256 terms, keeping the leading ones.

**Verify.** `TraceStoreContract` (`Concurrent_saves_of_one_session…`, `A_read_between_re_saves…`) and `ScoreStoreContract` (`Batches_of_one_session_in_opposite_order…`, `Aggregate_takes_the_ordinally_greatest_name…`) ran on Postgres with Docker up and failed with the Postgres change reverted (the read fact also on SQLite, three runs of three); `SqliteMemoryLargeScopeTests` (33,000 rows) and `SearchTermsExpressionDepthTests` (1,500 and 5,000 words) failed before the change with the engine's own messages quoted above.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — an MCP tool's text resource was dropped, and a truncated argument string called the tool with its defaults

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 484, closed in Part 486). A file-read tool that answers its content as an embedded text resource reached the model as the literal `[resource content]`, or not at all when the result also held a text block. A model's argument string `{"path":"/tmp/x"`, cut off at its token limit, called the remote tool with an empty argument set, so a tool with defaults ran something the model never asked for.

**Root cause.** `McpToolset.ToText` read `TextContentBlock` alone and described the other blocks only when no text existed. The toolset's argument parser sent a string that was unparseable or not an object to an empty dictionary, the same value a deliberate `{}` gives.

**Fix.** `ToText` reads each text block and embedded text resource and names each resource link, in order; a blob, an image and audio stay described. `TryParseArgs` accepts a blank string, `null` and an object and answers an `error:` observation for anything else, without calling the tool.

**Verify.** `ToText_reads_an_embedded_text_resource_and_names_a_resource_link_beside_the_text` and `An_argument_string_that_is_not_a_JSON_object_is_an_error_observation_and_the_tool_does_not_run` (three malformed strings, through a hosted endpoint and Lyntai's own client, with the no-argument spellings still calling the tool) failed with the change reverted.

**Introduced by.** Not traced to a commit.

---

## 2026-11-08 — the embed, rerank and media routers struck a host for a caller's cancel, an out-of-range environment seconds threw at startup, and a registered ledger governed embeds without a budget

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 484, closed in Part 485). A provider whose transport the caller's cancel tore down threw an `IOException` through the generic router or the media router, which read it as the host failing: it benched the host and called the next candidate (a render, or a second submit that could bill twice). `LYNTAI_CACHE_TTL_SECONDS=1e12` or `Infinity` was an `OverflowException` out of `AddLyntai`, where a malformed value is ignored. A host with `UseSqliteUsageTracking` and no `AddUsageBudget` that set `LYNTAI_BUDGET_MAX_TOKENS` had embeds and reranks refused while text was not.

**Root cause.** `ProviderRouter.AttemptAsync` and the three `MediaRouter` attempts rethrew only an `OperationCanceledException` raised under a cancelled token, the same gap `TextRouter` had until Part 484. `TimeSpan.FromSeconds` was called on any parsed double that passed a sign test. The router factory read the unkeyed `IUsageTracker`, which the storage packages register for their ledger alone, though D163 says only `AddUsageBudget()` and `AddRateLimit()` reach it.

**Fix.** Each attempt calls `ct.ThrowIfCancellationRequested()` before the permit and in its catch (a submit's filtered catch too). `TryEnvSeconds` ignores a value that is not finite or reaches `TimeSpan.MaxValue`, for the ten duration knobs. `AddUsageBudget` registers the shared tracker under `LyntaiBuilder.BudgetSpendKey`, and the router factory reads that key, the shape `MediaSpendKey` has.

**Verify.** `EmbeddingRoutingTests`, `MediaRouterTests` (generate and submit) and `MediaRouterStreamTests` each have a test through a provider that cancels then throws, and the four failed with the router change reverted. `A_duration_env_override_outside_the_range_of_a_TimeSpan_is_ignored` covers every knob; `ProviderRouterFactoryTests` builds the container with a ledger and a zero token cap, with and without the budget. The duration and ledger tests were written against the fixed code and not seen failing; the first was reproduced by hand from the row.

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — a failing cache write replaced a paid reply with its exception, a cancelled caller started a fallback, and the smaller faults beside them in the front door, the hosted MCP door and the scorers

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 484). A response cache whose store threw (SQLITE_BUSY, a BYO cache down) made `CompleteAsync` throw after the backend had answered and the budget had recorded the spend; the next
identical call billed again. A provider whose transport the caller's cancel tore down threw an `IOException`, which the router read as the host failing: it struck the host and called the next candidate with a cancelled token. A hosted MCP tool that threw, was blocked or
was denied answered the CLI's agent `isError: false`. A judge answering `neither` was recorded as a judged tie; `Compare([.1,.1,.1], [.1,.1,.1])` reported a correlation of 1; a stored envelope naming `int.MaxValue` iterations ran PBKDF2 for hours.

**Root cause.** `CachingTextClient` awaited the store unguarded on both sides of the call. `TextRouter` rethrew only an `OperationCanceledException` raised while the caller's token was cancelled, so any other exception classified as `Failed`. `ToolFunction`
returned the observation string, which the SDK wraps as a success. `LlmPairwiseComparer.TryParse` mapped every winner but `a` and `b` to `Tie`. `JudgeAgreement.Pearson` tested a variance for exact zero, but the mean of identical non-dyadic values is not one of them.
`SecretKeyEnvelope` floored the iteration count and never capped it. `DeadHostTracker` cleared a lapsed cooldown only inside `IsDead`, and a sole candidate is never asked it. `now + TimeSpan.MaxValue` overflows in the three caches and the reservation expiry. A rate-limit
permit was taken before `ct` was read when no wait was needed. `McpToolHost.DisposeAsync` cancelled a disposed source on the second call.

**Fix.** The cache read is a miss and the write is logged and dropped; the router rethrows the cancel after a throw (complete, stream and the candidate's start); `ToolFunction` answers `CallToolResult { IsError = true }` with the message minus its `error:` prefix, which the client adds back once; an
unnamed winner is no verdict; a series is constant when its elements are equal; the envelope has a ceiling of 10,000,000; the tracker clears a lapsed cooldown before it records; `Expiry.After` saturates, and the SQL caches do the same inline; the limiter reads `ct` first; an empty model keys as no model;
`McpEndpoint` and `AgentMcpServer` print no token; the host disposes once and each step in `finally`. One fault of the previous piece surfaced in this one's `verify`: the scheduler's stored-schedule list waited and cancelled on the same 100 ms interval, so under load the wait gave up first and
`A_list_the_timeout_gave_up_on_is_cancelled_so_a_hung_connection_is_not_left_to_pile_up` read a token not yet cancelled (once in a full run, 3 of 3 passes alone); a timeout now cancels the call's token itself. No test fails deterministically without it.

**Verify.** Each test failed before its change (12 in the router, cache, limiter, tracker and budget set; 11 in the scorer, envelope and MCP set), the Postgres twin of the TTL change is the same expression and ran only with Docker up. **The hosted `isError` was not pinned by any test before; the existing
`error:` assertions read the client's own prefix.**

**Introduced by.** Not traced to a commit for each.

---

## 2026-11-08 — a job's cancel poll died on one failed read, its outcome was dropped by a shutdown, and fifteen smaller faults of the jobs, the file backend and the Codex door

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 483). One failed `GetAsync` ended the cancel poll, so `IJobQueue.CancelAsync` returned true and a long job ran on; a store timeout that surfaced as an
`OperationCanceledException` ended the poll or the slot heartbeat the same way, and with no heartbeat a slot lapsed under a running job. A handler that finished while the pass was stopping left its job `Running`, redelivered once the lease lapsed.
`Next` threw for `0 0 29 2 *` from 2097. A vector listing returned nothing for a prefix holding an emoji. A reset of every consumer left the in-memory global cost at `1.1e-16`. One failed first write of a thread left its id refused for good.

**Root cause.** `PollForCancelAsync` held its `while` inside the `try`, and the heartbeat and the poll caught any `OperationCanceledException` rather than the caller's. `RunJobAsync` passed the shutdown token to `ApplyAsync`, so a store that honours a
token threw before it wrote. The cron search stopped at five years, and 2100 is no leap year, so two Feb 29ths can be eight years apart. `ListCollectionsAsync` bound `prefix.Length` (UTF-16 units) to `substr`, which counts characters.
`InMemoryUsageTracker` subtracted a reset consumer from a running double. `CreateThreadAsync` refused any existing directory, and an interrupted `Write` leaves one holding only its `.tmp`. Codex's refresh sentences matched no auth pattern, and
`where.exe` searches the working directory first.

**Fix.** The poll and the heartbeat keep going past a failed read and end only on their own stop; `ApplyAsync` writes with no token; the cron search is eight years; `length(@prefix)` on both SQL stores; the global usage total is summed on
read; the in-memory score aggregate takes the greatest name as `MAX` does; the file backend deletes a directory's strays before judging it, encodes before it opens a temporary file, removes a prompt revision whose pointer write failed and loads one
entry for an id two files hold. The scheduler says a never-occurring cron once and hands the schedule list a token the timeout cancels; the in-memory job store copies a stage's arguments; the classifier reads Codex's refresh sentences as
auth; a `declined` item is an error; `Locate` asks `where.exe` for `$PATH:name`. `JobRunner.cs`, `CronExpression.cs`, `IJobScheduler.cs`, `FileSystemRoot.cs`, `ProcessRunner.cs`.

**Verify.** Each test failed before its change (`JobRunnerStoreFaultTests`, `CronExpressionTests`, `JobSchedulerTests`, the job, vector, usage and score contract facts on every backend that runs them, `FileSystemRestartTests`,
`CodexAgentFailureTests`, `CodexAgentSessionTests`, `ProcessRunnerTests`); the Postgres leg ran with Docker up. **The Codex sentences and `declined` come from Codex's source, not a capture here.** `Faulting` gained a thrown-exception choice and a call count for
these tests.

**Introduced by.** Not traced to a commit for each; the cancel poll is the original runner's.

---

## 2026-11-08 — an out-of-range rate-limit stamp ended a Claude turn with no terminal, and four smaller faults of the Claude door and the agent core

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 481, closed in Part 482). A `rate_limit_event` whose `resetsAt` was written in epoch milliseconds made
the Claude reader throw, so `StreamAsync` threw and the consumer saw no `SessionEnded`. A `hook_started` frame carrying the session id ahead of `init` left the stream with only an
unannounced start. A `total_cost_usd` of `1e999` was reported as infinity. The HTTP door's terminal had no `Turn`. An inner session that yielded two terminals showed the caller both.

**Root cause.** `StreamJsonFailure` passed each stamp to `DateTimeOffset.FromUnixTimeSeconds`, which throws `ArgumentOutOfRangeException` past year 9999, and `WireJson.IsShapeFault`
catches only `JsonException`, `InvalidOperationException` and `FormatException`. `ReadSystem` announced a start only when the id was new, so an `init` repeating a hook frame's id
announced nothing. `StreamJsonFields.ReadUsage` took `GetDouble()` of any number, which is infinity for an unrepresentable one. `HttpAgentSession.Stamp` never set `Turn`, which only
`CliAgentLoop.Stamp` did. `RetryingAgentSession` forwarded a `SessionEnded` that arrived after the first, and started `conversation` as `""` for an empty `ResumeToken`.

**Fix.** `WireJson.UnixSeconds` and `WireJson.Finite` read a stamp and a cost bounded, used at the four stamp sites and the cost; the reader keeps whether the current id was announced and
announces an `init` once; the HTTP door states `Turn` from the events it forwarded; the retry layer drops a later terminal and reads an empty token as none.

**Verify.** Each failed before the change: `StreamJsonAgentReaderTests` (four stamps, the hook-then-init order), `StreamJsonParserTests` (the cost), `HttpAgentSessionTests` (`Turn`) and
`RetryingAgentSessionTests` (both). The review's account of the cost, that it lost the terminal, was wrong and is corrected in `docs/task-archive.md` Part 482.

**Introduced by.** Not traced to a commit for each; the allowance reports (AG42, `docs/task-archive.md` Parts 459 and 460) are where the stamps began to be read.

---

## 2026-11-08 — a keyed retry threw once the world had moved, and the faults beside it in the memory-currency write path

**Symptom.** None reported; the rows `docs/task-archive.md` Part 479 left open (closed since in `docs/task-archive.md` Part 528). A keyed relation, end or supersession repeated after an endpoint
ended, a successor was removed or a predecessor was removed threw instead of answering its receipt. A supersession refused for a stale review still advanced the age policy. The
file store could answer a repeat `Refreshed` for a refresh its memory file never took. A relational supersession with no predecessor stored a successor and a receipt.

**Root cause.** `GraphMemoryEngine` checked the entries (still valid, still held) before the store looked up the key, so the check the receipt already answered could fail on the
retry; and `SupersedeAsync` ran `PrepareAsync` (embed, annotate, `_age.Advance`) before the store judged the revisions. `FileSystemMemoryGraphStore.WriteUpsert` journaled a
keyed refresh's receipt in the same append as its state, ahead of the memory file. The relational and in-process supersession runners judged an empty list and a repeated id as
any other predecessors, and judged the successor as its own predecessor after the revision, which its refresh had moved.

**Fix.** The engine reads the receipt first for a relation, end, confirmation and supersession (a relation's only while its target is held) and reads each predecessor's revision
before the embed. The file store appends a refresh's receipt after the file, and applies an effect that is on disk when its receipt append fails. The stores refuse an empty or
repeated list and read the successor as `Refused` first. `GraphMemoryEngine.cs`, `FileSystemMemoryGraphStore.cs`, `MemoryGraphState.cs`, `GraphSupersedeSql.cs`.

**Verify.** Each failed before the change: `MemoryReceiptTests` and `MemorySupersessionTests` for the retries and the age policy, two `FileSystemGraphRestartTests` for the receipt order
and the lost append, the `A_supersession_with_no_predecessor_or_a_repeated_one_is_refused_and_stores_nothing` contract fact (every store) and the changed assertion in
`A_supersession_refuses_what_an_end_refuses`. The Postgres leg ran with Docker up (0 skipped).

**Introduced by.** MC11 and MC12 (`docs/task-archive.md` Parts 424 and 425).

---

## 2026-11-07 — a keyed end or confirmation that lost a race on Postgres answered `Changed` with no receipt, and two smaller faults of the memory-currency layer

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 479). On Postgres, repeats of one operation key that raced, each carrying the revision the
first was reviewed on, left the losers answering `Changed` (or an `AlreadyEnded` with no receipt) and `Replayed` false, where the contract says a repeat answers the winner's
receipt. A refused supersession on the relational stores reported a predecessor it had not moved as `Unmoved` at the revision the rolled-back end would have written. The write
tools relayed the engine's refusal to a model, and the refusal for another task's entry named that task's key.

**Root cause.** `GraphReceiptSql.RunAsync` read the receipt once, before the effect. Under READ COMMITTED a loser's guarded `UPDATE` waits on the winner's row, finds it
changed, and reports no effect, so the winner's receipt is committed by then but was never looked for again (a supersession already re-reads after its rollback; this path did not).
SQLite is not exposed: the purge that comes first takes its write lock. `GraphSupersedeSql` mapped an `Ended` result to `Unmoved` and kept the revision the end returned,
which the rollback had undone. `GraphMemoryEngine.ReadOwnAsync` and the supersession read put `held.TaskKey` in the message of a foreign entry, and a missing entry had its own
words, so the pair told a model which ids exist in which task.

**Fix.** After an effect that reports none, `RunAsync` looks for the receipt once more in the same transaction and answers it. An unmoved predecessor reports the revision it was
judged at, which is the stored one. A foreign entry reads as a missing one, in task terms and without the other task's key. `GraphReceiptSql.cs`, `GraphSupersedeSql.cs`,
`GraphMemoryEngine.cs`.

**Verify.** `Racing_keyed_ends_and_confirmations_answer_the_winners_receipt` (a contract fact, so on every store) and an added assertion in
`One_stale_predecessor_stores_nothing_and_says_which_moved`, which failed on SQLite and Postgres before the fix; `MemoryWriteToolsTests` for the message. The race fact failed
on Postgres in three runs of three against the old code and passed in three after the fix; it cannot fail on the other stores, where a lock serializes the racers.

**Introduced by.** MC11 and MC12 (`docs/task-archive.md` Parts 424 and 425), and the cross-task messages before them.

---

## 2026-11-07 — the agent layer's pool kept a failed store write out of the store for good, and four smaller faults found beside it

**Symptom.** None reported; found by reading (`docs/task-archive.md` Part 474). A pool over a store that threw once on a write had memory and store disagree until the process
ended: a restart read back a hold the process never wrote, or a hold it had removed.

**Root cause.** `AgentAccountPool.CommitAsync` set `_state` before writing and diffed the next commit against `_state`, not against what was written, so a hold the failed commit left
out was in both sides of every later diff and was never written (nor was a delete repeated). Beside it: `ReportAsync` and `AbandonAsync` settled the pick before taking the gate,
so a cancelled wait consumed a pick that had reported nothing (it then read "already reported", and a probe's lease stood for 30 minutes); `PickAsync` left the lease it had
reserved in memory when its commit threw, for a token no caller held; `RecordingAgentSession` handed an event after the terminal to a recorder that had closed the turn and refuses it;
and the ACP reader read an `error` that was a string, array or number as no error, so a refused `session/new` with a resume token carried on and prompted a session that never
opened. The reader also dropped a `tool_call` without a string `toolCallId` and turned a `plan` without `entries` into `PlanUpdated([])`, which tells a host the plan was cleared.

**Fix.** A failed commit marks the store unsynced and the next commit writes every hold and deletes every key no hold names; the pick is settled once the gate and the load are
held; a pick whose commit threw restores the state it took the seat from; the decorator records up to the terminal and forwards the rest; an `error` of any other shape is an
error (a string is its message), and a known update without the member it is read by is noted unread. `AgentAccountPool.cs`, `AgentTranscriptRecorder.cs`,
`AcpAgentReader.cs`, `AcpFailure.cs`.

**Verify.** One test each in `AgentAccountPoolTests` (a failed write, a failed delete, a failed pick, a cancelled report), `AgentTranscriptRecorderTests`, and
`AcpAgentSessionTests` (four error shapes on two ids, three malformed updates); the 249 ACP and stream-JSON tests and the 58 pool tests pass. The tests were written to fail against the old code for
the pool: all four failed against the old code when run. The recorder and reader tests were written beside their fixes and not run against the old code.

**Introduced by.** `CommitAsync`'s diff against memory and the reader's `WireJson.Object` reading of `error`, each as first written.

---

## 2026-11-07 — the usage-process never-answers test raced node's cold start against its 3 s ceiling

**Symptom.** `AgentUsageProcessTests.A_server_that_never_answers_is_ended_with_its_children_when_the_time_runs_out` failed with "the stand-in never wrote its pids", 21 to 50 s
in, in about half of the full `verify` runs that touched it across six sessions, and passed alone.

**Root cause.** The usage source's 3 s ceiling started at spawn, so under load a node that took longer than that to start was killed before it wrote its pid file, and the test
then waited out `Pids` for a file that never came. Reproduced here with twice as many busy processes as cores: the committed test failed 1 run in 4, 23 s, the same message.
The cause is in the test's clock, not in `CliUsageSource` or `ProcessRunner`, whose kill is what the test is there to pin.

**Fix.** The test owns the ceiling's clock (`ProcessRunner.CeilingClock`, as in `docs/task-archive.md` Part 396), waits for the pids, then moves the clock past 3 s; `Pids` waits
up to 60 s, and the result is awaited with a 45 s bound since the stand-in ends itself at 60 s. No real elapsed time is asserted. `tests/Lyntai.Tests/Agents/AgentUsageProcessTests.cs`.

**Verify.** The 67 tests of this class and `InputSegmenterTests` passed 4 of 4 under the same load. Left to the person's full `verify` runs; one green run is not evidence.

**Introduced by.** The test's first version: a real ceiling measured against a real process start.

---

## 2026-11-07 — the NFKC-linearity test timed two ~25 ms runs, and a stall moved their ratio

**Symptom.** `InputSegmenterTests.Counting_NFKC_is_LINEAR_in_the_length_of_the_text` failed in two full `verify` runs, once reading a ratio of 17.3 (0.027 s against 0.462 s)
where linear code reads about 4.

**Root cause.** A ratio of two wall-clock timings on a loaded machine: measured here for linear code the old test read 2.9 to 11.9 against its bound of 10. The code under
test was not quadratic.

**Fix.** The test counts bytes allocated by its own thread (`GC.GetAllocatedBytesForCurrentThread`), the least of three runs at each of two sizes 4x apart, and asserts the ratio
under 8. The linear code reads 4.00 every time, load or none. A least-of-three because a first run allocates more while the method is unoptimised (7.5x on a quadratic `Split`),
so one run of each size could hide it. A mutation that made `Spans` normalise the remaining text on each piece read 12.1x and failed it. **It cannot see a quadratic that allocates nothing.**

**Verify.** Passed 4 of 4 beside twice as many busy processes as cores, and red on the mutation above. `tests/Lyntai.Tests/Providers/InputSegmenterTests.cs`.

**Introduced by.** The test's first version.

---

## 2026-11-07 — a Claude limit row whose model has a null id, or any row the reader could not read, read the whole usage answer as unrecognised

**Symptom.** A real read on the installed Claude server (2.1.319), made after the object-scope fix, still gave `unrecognised-answer` with no windows: the scoped row's
model was `{"id":null,"display_name":"…"}`, and the consumer kept its own reader for Claude accounts.

**Root cause.** `ClaudeUsageDialect.Scope` accepted a model only with a non-empty id, and `Rows` returned false for any row it could not read, which made the whole reading
unknown (**D237**). The id's presence was an assumption of the evidence the earlier fix was written from, which showed `"id": …`.

**Fix.** A model is read by its id, or by its display name when the id is null (`Scope` null, `ScopeName` set); a row the reader cannot read is skipped and the windows and
other rows are kept, and so is a `limits` that is not an array (`src/Lyntai.Providers.Basic/ClaudeCli/ClaudeUsageDialect.cs`). The windows stay strict, because `HasRoom` reads them (**D250**).

**Verify.** `Claude_a_model_with_a_null_id_is_kept_by_its_display_name_and_the_windows_stay`, `Claude_a_scope_this_reader_cannot_read_skips_that_row_and_keeps_the_rest` and
`Claude_a_limit_row_it_cannot_read_is_skipped_and_the_windows_are_still_read`; the six row cases that used to read unknown moved from the strict theory into them. The shape is the
consumer's measurement, not a run of the binary here.

**Introduced by.** `7957c4ef` (2026-11-07): the object scope was read with a required id.

---

## 2026-11-07 — a recreated pool hold reused revision 1, and a late success removed a hold another pick was probing

**Symptom.** Read from the source, then pinned by tests, not seen in a run: after a hold was removed and the same failure recreated it, `AgentAccountPool.ClearAsync`
naming the OLD revision 1 matched the new hold and released it; and a pick whose attempt lease had run out, reporting success after a second pick took the seat, removed
the hold the second pick was still probing.

**Root cause.** `AgentPoolReducer.Hold` gave revision 1 to any id not currently held, so a hold's identity was forgotten the moment it was removed. `Succeed` compared
the revision the attempt saw and never the lease token, so an attempt whose lease another pick had taken still removed the hold at that revision.

**Fix.** The pool state keeps the highest revision each removed id reached, written through the store as one record (`lyntai:agent-pool:<name>:revisions`) and read
back on load, and a recreated hold continues from it; `Succeed` removes a hold only while its lease token is the reporting pick's (`src/Lyntai.Core/Agents/AgentPoolReducer.cs`,
`AgentAccountPool.cs`; **D247**).

**Verify.** `AgentAccountPoolTests`: `A_removed_holds_identity_is_not_reused_…`, `A_restart_reads_the_retained_revision_back_…`, `A_hold_a_reading_lifted_keeps_its_identity_too`
and `A_success_reported_by_a_pick_that_lost_its_lease_removes_nothing`. They were written before the change and not run against the old code.

**Introduced by.** `03a17e96` (2026-10-28), AG6: the pool and its reducer.

---

## 2026-11-07 — a Claude limit row whose scope is an object read the whole usage answer as unrecognised

**Symptom.** A consumer measured the installed Claude usage server's `get_usage` answer, whose `rate_limits.limits[]` rows carry a `scope` shaped
`{"model":{"id":…,"display_name":…},"surface":null}`, and the layer's reading was `unrecognised-answer` with no windows, where the consumer's own reader kept
the five-hour and weekly windows and every row. Starting the server with or without `-p` changed nothing.

**Root cause.** `ClaudeUsageDialect.Rows` accepted a string or null `scope` and returned false for any other present value, which D237 makes the whole
reading unknown. The capture the row test was written from had a string scope (`"opus"`), and its doc already said a scoped row's real shape was not established.

**Fix.** A scope is read as a string, or as an object: the model's id is the row's `Scope`, with `ScopeName` and `Surface` as new init properties of `AgentAllowanceLimit`
(`src/Lyntai.Providers.Basic/ClaudeCli/ClaudeUsageDialect.cs`). An object naming neither is the account's own limit; a model or surface of another shape, and a scope of
another kind (a number, an array), still read unknown (**D222**, **D237**).

**Verify.** `Claude_a_row_scoped_by_an_object_keeps_its_model_and_surface_and_the_windows_stay` (a SOURCE-DERIVED capture of the measured shape) and
`Claude_an_object_scope_this_reader_cannot_read_still_reads_unknown`; the first was written before the change but not run against the old code (which returned false for every object scope). The shape is the consumer's measurement, not a run of the binary here.

**Introduced by.** `0a28653e` (2026-11-02), AG23: the limit rows were read from a capture whose scope was a string.

---

## 2026-11-01 — racing keyed supersessions on Postgres: five of six callers answered "not applied" instead of the winner's receipt

**Symptom.** `PostgresStorageTests.Graph_store_satisfies_the_contract("Racing_keyed_supersessions_land_once")` failed in the full `verify` run
and in 2 of 3 isolated runs of the Postgres storage tests, with five of six racers returning `Applied = false` and no receipt. The other stores passed.

**Root cause.** `GraphSupersedeSql.RunAsync` looks for the operation key's receipt once, at the start. Under Postgres's read-committed isolation, six
callers all find none, all upsert the successor, and the losers then read the predecessor after the winner ended it (or wait on its row and find its
revision moved). Each answers `Changed` and rolls back, and the answer is final: the receipt the winner committed meanwhile is never looked at again.

**Fix.** When a keyed call rolls back because a predecessor did not end, it looks for the key's receipt once more on a fresh statement and, if the winner
committed one, answers it as a replay (`src/Shared/Relational/GraphSupersedeSql.cs`). An unkeyed call, or a key nobody holds, answers as before.

**Verify.** The same fact, in 6 runs of the whole Postgres storage class, passed every time (139 of 139) after failing 2 of 3 before. No test was added:
the contract fact already pins the behaviour and a race fact fails or passes by chance, so six runs are the evidence, not a guarantee.

**Introduced by.** `57fbfee9` (2026-10-31), MC12: the keyed supersession's receipt check ran before the work and not after a lost race.

## 2026-10-29 — two callers renting from the SQLite pool at once could be handed one handle: `cannot start a transaction within a transaction`, or a disposed `SQLitePCL.sqlite3`

**Symptom.** Three failures of one shape, each green alone and on an unmodified re-run: `ObjectDisposedException … 'SQLitePCL.sqlite3'`
inside `SqliteConnectionFactory.OpenAsync` (`SqliteCuratedMemoryStoreTests.Dedup_race`, 2026-09-14), and twice `SQLite Error 1:
'cannot start a transaction within a transaction'` at the `BeginTransaction` after a fresh `OpenAsync` (`UpdateCoreAsync` in the
contract's racing-writers fact, then `AddAsync` in `ProfilePrototypeTests.One_file_imported_by_four_writers_at_once_adds_each_claim_once`).

**Root cause.** Not a handle returned inside a transaction: five forced failures INSIDE the transaction (a constraint violation, a
cancelled token, a busy timeout on the `BEGIN`, a commit refused by a deferred foreign key, and the store's early return without a
commit) each left the handle back in the pool in autocommit and the next rent got it clean. The driver's pool (`Microsoft.Data.Sqlite`
10.0.12, the same source at 10.0.0) hands ONE handle to two callers instead: `SqliteConnectionInternal.Activate` sets `_active = true`
and only then records which `SqliteConnection` holds it, `Leaked` reads `_active && no holder`, and `SqliteConnectionPool.GetConnection`
reclaims "leaked" handles whenever no idle one exists and the pool count is even. A rent landing between those two statements in
another thread's `Activate` returns that live handle to the pool, and the next rent pops it: two callers on one handle, so the second
`BEGIN` meets the first's transaction, and the first to close can dispose a handle the other is still using. The window is a few
instructions wide and opens only while the pool grows, which is why it took concurrent writers on a fresh database and 1 run in about
50 to hit. The driver's own bug, reported upstream as dotnet/efcore#39008 ("SQLite pool activation can lend the same connection to
two live owners") and fixed in 10.0.13 (PR #39009, backported as #39012), where `Activate` sets the owner before `_active`.

**Fix.** `SqliteConnectionFactory` opens through one process-wide lock (`Rent`), so no two rents run the driver's `Open` together. A rent
is a pool pop or one file open and waits on no database lock. `OpenAsync` calls it directly, since the driver's own `OpenAsync` is
`Open()` run synchronously, and checks the token first. No public type or default moves. A rent from outside the factory (a consumer's
own `SqliteConnection` on the same connection string) is not covered. `Microsoft.Data.Sqlite` 10.0.14 carries the upstream fix, and the
lock stays anyway: it costs nothing measurable and covers a consumer that pins 10.0.12 or earlier.

**Verify.** `SqliteConnectionPoolHandoffTests.Callers_renting_at_once_from_an_empty_pool_each_get_their_own_handle` (8 threads released
together on an emptied pool, 200 rounds, every held handle distinct) failed on the old factory in 3 of 200 rounds and passed on the
fix in 5 runs of 200 (1,000 rounds); its five-shape companion `A_handle_returns_to_the_pool_outside_any_transaction_after_a_failure_inside_one`
passes before and after and pins the clean return. On 10.0.14: 5 runs of the whole class green with the lock, and 8 runs of 200 rounds
green with the lock removed, against the same unlocked factory on 10.0.12 failing 3 of 5 runs (1 or 2 shared rounds in 200). A rent plus
the pragma statement takes about 15 µs, and locked and unlocked runs overlapped at 1 and 8 threads, so the lock's cost does not show.

**Not reachable here.** dotnet/efcore#39082, still open on 10.0.14 (a refused `ROLLBACK` detaches the transaction and the handle goes back
to the pool still inside it; fixed on the upstream main branch, not backported to 10.0), needs SQLite to refuse a `ROLLBACK`. Lyntai
installs no authorizer, issues no raw `ROLLBACK`, `COMMIT` or `SAVEPOINT`, and never interrupts a statement; every rollback is the driver's,
on a disposed transaction, and the five-shape test shows those succeed. Only an I/O failure inside the rollback itself could, and no test
of this repository can force one without testing the driver, so none is added.

**Introduced by.** The driver, not a Lyntai commit: the factory has always rented through the driver's pool.

## 2026-10-28 — the SQLite graph store's standalone `TouchAsync` committed every touched row on its own: a batch failing partway kept the touches that had run

**Symptom.** Found by reading the Postgres fix below against the SQLite one: `SqliteMemoryGraphStore.TouchAsync` was the one
batch member of the store still outside a transaction, so a touch batch that threw on its second row left the first row
reinforced (`RecallCount` 1, `Stability` rewritten) and paid one commit per row.

**Root cause.** The public `TouchAsync` handed the batch to Dapper's `ExecuteAsync` on a connection with no transaction, and
Dapper runs one statement per row, each autocommitting. The SQLite commit fix (`bda3c5e1`) wrapped `LinkManyAsync`,
`LinkAsync` and `WriteBackAsync`, whose shared private `TouchAsync` already took a transaction, and left the public member
calling it with none.

**Fix.** The public `TouchAsync` opens one transaction on its connection, runs the batch in it and commits once. The
statement, the private overload and the public surface do not move.

**Verify.** `SqliteMemoryGraphStoreTests.A_batch_of_touches_that_fails_partway_applies_none_of_them` (a touch whose NaN
stability binds as NULL, which the `NOT NULL` column refuses, after a good touch) fails on the old store with
`RecallCount` 1 and passes on the new; `MemoryGraphStoreContract` runs unchanged against SQLite.

**Introduced by.** `28024014` (2026-08-29), which batched the calls and kept the commits.
## 2026-10-28 — two concurrent Postgres write-backs or edge batches over the same nodes deadlocked when they listed them in different orders

**Symptom.** Reproduced from a reading of the commit below, not reported: two `WriteBackAsync` calls (and two `LinkManyAsync`
calls) over the same 40 nodes, one listing them ascending and the other descending, started together on a pgvector
container. Both races failed on the first attempt with `40P01: deadlock detected`, and the server aborts one transaction, so
the fail-open write-back in `GraphMemoryEngine` drops that write-back whole.

**Root cause.** The transaction of `8586cd8a` holds each row lock until commit, where autocommit released it at once.
`MemoryGraphSql.Touch` locks the `lyntai_memory_node` rows and `MemoryGraphSql.StrengthenEdge` the `lyntai_memory_edge` rows
(and, for a new edge, its unique-index entry) in the order the batch lists them, so two batches taking the same rows in
opposite orders each wait on the other.

**Fix.** `PostgresMemoryGraphStore` writes every batch in one order whatever the caller listed: touches by node id, edges by
`from_id, to_id, kind`, a symmetric edge expanded to its two directions first. A write-back takes its node rows before its
edge rows, as before. The sort is stable, so a node or edge listed twice keeps its own touches in the order given and the
rows written are the same; the only observable difference is which row a failing batch reaches first, and that batch commits
nothing. No public type or default moves. The SQLite store is not affected (it serializes writers).

**Verify.** `PostgresStorageTests.Concurrent_write_backs_listing_the_same_nodes_in_opposite_orders_do_not_deadlock` and
`Concurrent_edge_batches_listing_the_same_edges_in_opposite_orders_do_not_deadlock` (up to 25 rounds of the two racing) fail on
the unordered store at round 1 and pass with the fix; `A_batch_listing_a_node_or_an_edge_twice_writes_the_same_rows_as_before`
passes on both. All 115 `PostgresStorageTests` pass, the shared graph-store contract and the two partial-batch tests included.

**Introduced by.** `8586cd8a` (2026-10-28), which put each batch in a transaction.

## 2026-10-28 — the Postgres graph store committed every edge and every touch on its own: a batch failing partway kept the statements that had run

**Symptom.** Found by reading the SQLite fix below against its Postgres twin: `PostgresMemoryGraphStore` ran one statement
per edge or touched row with no transaction, so five symmetric edges paid ten commits and a batch that threw partway left
the earlier statements written. On a pgvector container a linked write took about 54 ms and a write-back about 137 ms
(medians, 3,000 and 6,000 stored entries).

**Root cause.** `LinkManyAsync`, `LinkAsync`, the public `TouchAsync` and the touches-and-edges half of `WriteBackAsync` handed
each row to Dapper's `ExecuteAsync` on a connection with no transaction, and each statement autocommitted. Only the SQLite
store had been fixed, because the Docker daemon was down for that work and the Postgres change could not be run.

**Fix.** Each of the four runs in one transaction on its connection; `WriteBackAsync` commits its touches and edges together
and writes the review log outside it and last, as `IMemoryGraphStore.WriteBackAsync` requires. The statements and the public
surface do not move. A linked write fell to about 18 ms and a write-back to about 33 ms (`docs/memory-measurements.md` §5,
`corpus-pg-graph-commit-before-after`). The transactions hold row locks to commit, which autocommit did not: the ordering
that avoids a deadlock between two write-backs followed as `docs/task-archive.md` Part 400.

**Verify.** `PostgresStorageTests.A_batch_of_edges_that_fails_partway_commits_none_of_them` (an edge whose kind holds U+0000,
which the server refuses, after a good edge) and `A_write_back_whose_edge_fails_leaves_its_touches_unapplied` fail on the
old store and pass on the new; `MemoryGraphStoreContract` runs unchanged against Postgres. The Docker-up `verify` at
`a4f61d83` passed without the Postgres skip.

**Introduced by.** `9f74880f` (2026-08-29) and `28024014` (2026-08-29), which batched the calls and kept the commits, as for
the SQLite store.

## 2026-10-28 — the chatty-child ceiling tests spent node's cold start from a real 2 s `maxDuration`

**Symptom.** `ProcessRunnerTests.Stream_lines_absolute_max_caps_a_chatty_child_that_never_stalls` failed twice across 31
full runs of the bridge test's session (`Assert.NotEmpty(lines)`, about 3 s elapsed), and both chatty-child tests failed
in one loaded `verify` while passing 108 of 108 alone.

**Root cause.** Both tests started `node -e` under a real `maxDuration` of 2 s and asserted that the ceiling fired
after the child had spoken (a yielded line; the `< 5 s` margin). The ceiling is armed before the child starts, so a
machine whose node start took the 2 s fired the ceiling before the first `spam0`: a margin the test could not own,
spent by load. The runner was right; widening the margin only moves the stall that loses it.

**Fix.** The test owns the ceiling's clock. `ProcessRunner` has an internal `CeilingClock` (default `TimeProvider.System`)
that the absolute `maxDuration` cancellation source is armed on, in `RunAsync` and the shared streaming core alike; the
inactivity window and the kill stay on real timers, and the public surface does not move. The streamed test moves
`ManualTimeProvider` 2 s on the first yielded line. The buffered test cannot see stdout mid-run, so the child writes a
marker file from the flush callback of its first line, and the test advances the clock once the marker exists and the
ceiling's timer is armed. Neither asserts on elapsed real time any more: they assert `MaxDuration`, the lines produced
before it (`spam0`), that the child was killed rather than finishing (no `spam120`; fewer than 121 lines), and that the
message names the 2 s window.

**Verify.** Both tests go red when the ceiling is made to bound nothing (`maxCts.CancelAfter` disabled in both paths:
`Assert.True()` failure on the buffered, "No exception was thrown" on the streamed), and pass with it restored. Twenty full
`test` runs, one after another with `LYNTAI_ALLOW_POSTGRES_SKIP=1`, are in the commit message.

**Introduced by.** `f33669da` (2026-07-23) for the buffered test and `7af5fe02` (2026-07-27) for the streamed one.

## 2026-10-28 — the bridge's stream-timeout test measured the machine: a 150 ms scheduling stall read as silence

**Symptom.** `BridgeProviderTests.The_stream_timeout_is_an_INACTIVITY_clock_a_slow_but_alive_stream_finishes` failed in
the full parallel `verify` of four sessions and passed unmodified on the re-run, and alone.

**Root cause.** The test (the pin for the clock's kind, 2026-10-25 below) ran five real 100 ms delays under a real 250 ms
window, so it asserted that no read of the test's own scheduling took 150 ms longer than asked. Under a loaded
machine one did. Widening the margin only moves that: a first widening to 300 ms gaps in a 1000 ms window failed in
the tenth of twenty full runs (a stall of 700 ms is rare, not absent), because the stalled thread starves the chunk's
timer and the guard's timer alike, and the guard's callback can run before the read it was guarding is resumed.

**Fix.** The test owns the clock. `InactivityClock` has an internal constructor that arms its window on a
`TimeProvider`, and `BridgeProvider` takes the container's `TimeProvider` when the application registered one, the way
`AgentAccountPool` does; with none it keeps the cancellation source's own timer, so the shipped behaviour and the public
surface do not move. The test registers `ManualTimeProvider` and holds each chunk until it has moved time 900 ms into a
1000 ms window, five times: 4500 ms in all, over the window, though never silent for it, in no real time. `CompleteAsync`
still uses the cancellation source's own timer; its tests drive real 150 ms deadlines against delegates that hang or
ignore their token, which a stall cannot turn into a pass or a fail.

**Verify.** The test goes red with `"a"` for `"abcde"` when the clock is made to bound the whole stream (armed once, never
stopped), and passes with it restored. Twenty full `test` runs, one after another, are in the commit message.

**Introduced by.** `878e7f65` (2026-10-25), which added the test with real delays.

## 2026-10-28 — a SQLite vector search parsed every vector and payload in the collection: 1.5 s a query at 11,000

**Symptom.** Found by `memory-corpus` over a real 11,112-chunk record set with a 384-dimension embedder: a
`SemanticMemoryEngine` over `SqliteVectorStore` answered a recall in p50 1,461 ms (p95 2,313 ms), where the same
engine over `InMemoryVectorStore` answered in p50 17 ms. The same scan ran inside every graph write that embeds, and
inside the semantic seed of every recall.

**Root cause.** `SearchCoreAsync` selected `vec_id, vector, payload` for the WHOLE collection, deserialized each
vector's JSON into a `float[]` and each row into an object, scored all of them, sorted all of them, and only then took
`k`. The cost was the per-row materialisation (about 77 MB of text for 11,000 rows), not the arithmetic.
`InMemoryVectorStore` had the same shape one level down: a `VectorMatch` per entry and a sort of the whole collection
per search, which is what a write that judges novelty pays against a growing index.

**Fix.** Both keep a bounded top-k in a heap and read nothing they will not return. SQLite streams each vector's text
straight into the dot product, summed in `VectorMath.Cosine`'s order so a score is the same double, and reads the
payloads of the `k` winners alone. The in-memory store caches each vector's squared length at upsert and copies the
vector it is handed, so a caller reusing its buffer can no longer change what is stored. The heap's worst-first order
(lowest score, then greatest id) is the exact reverse of the result order, which keeps the k-boundary tie rule
`VectorStoreContract` pins.

**Verify.** `SqliteVectorStoreScanTests` and `InMemoryVectorStoreScanTests`: scores equal `VectorMath.Cosine` to the
bit over magnitudes from 1e-7 to 1e4, the same k members as a full sort when k falls inside a tie, and a row whose
text is not a vector ranks last instead of failing the search. The buffer-reuse test fails before the change; the
others pin what must not move, and `VectorStoreContract` runs unchanged against both stores. Timing is in
`docs/memory-measurements.md` §5, `corpus-cost-before-after`.

**Introduced by.** `e97aeadc` (2026-07-18), the first semantic memory, which scored by sorting; `SqliteVectorStore`
kept the shape when it took its JSON column.

## 2026-10-28 — the SQLite graph store committed every edge and every touch on its own: a linked write cost six times an unlinked one <!-- keeps: the SQLite cause, fix and figures; only the Postgres sentence is superseded -->

> Correction: `PostgresMemoryGraphStore` has since been changed the same way; see the entry above. The sentence below saying it was NOT changed was true when written.

**Symptom.** Found by `memory-corpus`: ingesting 11,112 chunks took 516 s with similarity linking and the semantic seed on and 191 s with the
link floor above 1, the same embeddings, search and novelty either way; and a recall on shipped defaults took p50
517 ms where the same engine with reinforcement off took 230 ms. On 3,000 entries with the deterministic test embedder a
linked write cost 57.7 ms against 8.6 ms unlinked.

**Root cause.** `LinkManyAsync` and the touch statement ran one statement per edge or row on a connection with no
transaction, and each autocommits. A write linking five neighbours symmetrically paid ten commits; a recall's
write-back paid one per touched row and per edge. The batching of `9f74880f` and `28024014` had removed the repeated
connection opens and position reads and left the commits.

**Fix.** `LinkManyAsync`, `LinkAsync` and the touches-and-edges half of `WriteBackAsync` each run in one transaction.
The review log stays outside it, last, as `IMemoryGraphStore.WriteBackAsync` requires. A failure part-way now rolls the
batch back where it used to keep the statements that had run. `PostgresMemoryGraphStore` has the same loop and was NOT
changed: the Docker daemon was down for this work, so the change could not be run against it.

**Verify.** Not a failing test: no test asserts a commit count. The memory and storage suites pass unchanged
(`MemoryGraphStoreContract`, `GraphSimilarityTests` and the write-back tests among them), and the figures are
`docs/memory-measurements.md` §5, `corpus-cost-before-after`: the linked ingest (516 s to 210 s), the shipped graph recall
(p50 517 ms to 268 ms), and the 3,000-entry case above.

**Introduced by.** `9f74880f` (2026-08-29) and `28024014` (2026-08-29), which batched the calls and kept the commits.

## 2026-10-25 — a bridged backend had no provider timeout: a hung vendor held the call until the caller gave up

**Symptom.** Found assessing whether an `IChatClient` needs an adapter (RV18, `docs/task-archive.md` Part 373), by hanging an
`AddBridgeProvider` delegate under a 150 ms `ProviderTimeout`: the call never returned, the router never advanced
to the next candidate, and only the caller's own cancel ended it. The seam's docs promised "routing, fallback,
cooldown, admission" with the bridge, and a reader took the timeout to be among them.

**Root cause.** The router enforces no deadline: each backend owns its clock through
`LyntaiOptions.ResolveTimeout` (`HttpChatEngine`, `CliProviderEngine`, `LlamaSharpProvider` all do). `BridgeProvider`
was built from `(req, ct)` delegates and received no `LyntaiOptions`, so nothing resolved a timeout for it at all.

**Fix.** `AddBridgeProvider` builds the provider from the container (`sp.GetRequiredService<LyntaiOptions>()`);
`BridgeProvider.CompleteAsync` bounds the call as a whole and `StreamAsync` bounds each read by inactivity through
`GuardedStream`, both answering `Timeout` so the router advances. A delegate that ignores its token is abandoned
(`WaitAsync`), and its enumerator is disposed only after the pending move ends — an async iterator throws
`NotSupportedException` when disposed mid-move.

**Verify.** `BridgeProviderTests`: `A_bridge_that_hangs_is_cut_off_by_the_provider_timeout_and_the_router_FALLS_OVER`,
`A_bridge_that_ignores_its_token_is_still_abandoned_at_the_timeout`, `The_per_request_timeout_wins_over_the_configured_one`,
`A_stream_that_goes_silent_ends_in_a_Timeout_error_BEFORE_content_so_the_router_falls_over` and
`A_stream_that_goes_silent_AFTER_content_surfaces_the_Timeout_with_no_fallback` — all five failed before the change (each
ran to its 10 s safety cancel) — plus `The_stream_timeout_is_an_INACTIVITY_clock_a_slow_but_alive_stream_finishes` and
`The_callers_own_cancel_is_NOT_a_timeout_it_propagates`, which pin what must not change.

**Introduced by.** `90877b09` (2026-09-15), D147's `AddBridgeProvider`, which shipped without a timeout.

## 2026-10-24 — a forget from ANOTHER engine instance still left a racing write's vector in the index

**Symptom.** Found by an existence audit of an external review, not in the field: `docs/memory.md` stated that two
graph-engine instances over one store — two processes — were not serialized and "the window remains", so a
consent-withdrawing forget could report success with a concurrent write's content still readable as a vector
payload. The same held for a re-embed racing a forget.

**Root cause.** The 2026-09-27 fix below serialized the write's index step and the re-embed's write-back against
removals with `GraphMemoryEngine._removals`, an in-process `SemaphoreSlim`. A second instance holds a different
semaphore, so its forget could clear the index and delete the node between this instance's re-read and its
upsert — and nothing ran after the upsert to notice.

**Fix.** `GraphMemoryEngine.ForgetAsync` sweeps the index a second time after the node delete, remembering the
scopes it read before, and every vector upsert (`IndexUnlessRemovedAsync`, the `ReindexAsync` write-back) re-reads
its node afterwards and retracts the vector if it is gone (`GraphVectorProjection.RetractAsync`). Sound because a
graph store never reissues an id (**D198**).

**Verify.** Three facts in `MemoryRemovalCompletenessTests`, each over two engine instances sharing one store, all
failing before the change: `A_forget_from_ANOTHER_instance_landing_mid_index_leaves_no_vector`,
`A_write_from_ANOTHER_instance_indexed_while_a_forget_deletes_nodes_leaves_no_vector`,
`A_forget_from_ANOTHER_instance_landing_mid_reindex_leaves_no_vector`.

**Introduced by.** Not a regression: `baba9b25` (2026-09-27) closed the race for one instance and documented the
multi-instance window as open.

## 2026-09-30 — a hosted one-shot claude call silently dropped its consumer's settings file

**Symptom.** Reported by an adopting application, adopting `ClaudeCompletionOptions.SettingsPath` for every one-shot
call (`docs/task-archive.md` Part 343): for a consumer the MCP tool host served, the
settings the file carried — a blanked `apiKeyHelper`, `disableSkillShellExecution` — did not apply, and nothing
warned. The CLI started, the hosted tools were approved, the call answered.

**Root cause.** `ClaudeCliBackend.BuildCompletionArgs` returned `[.. ClaudeArgs.Build(…), .. toolHostArgs]`: the
consumer's `--settings` first, then the connector's `--settings` allow-list. The claude CLI applies only the LAST
`--settings` and never reads an earlier one — re-measured on 2.1.285 at 0 tokens (a blocking hook per file, an
unreachable base URL): A-then-B applies B, B-then-A applies A, and a MISSING file before the host's exits 0 where
alone it fails "Settings file not found". Two claude-specific components each emitted the flag, and neither knew the
other did — the connector cannot see the backend's per-consumer map.

**Fix.** `ClaudeCliBackend` merges the consumer's file into the host's per-call file (`ClaudeSettingsJson`: objects
by key, lists joined, the consumer's value winning) and hands only that one, which the tool-host session already
deletes. A file it cannot read as one JSON object — missing, malformed, duplicate keys, a relative path — is handed
LAST, unchanged, so the CLI judges it exactly as with no host. **D190** records the rule and the rejected shapes; the
trap is in `.agents/knowledge/pitfalls.md` ("Two of the same flag is not two of the same setting").

**Verify.** Ten `ClaudeCompletionOptionsTests` cases; nine were red before the change, among them the one through the
real tool host that reads the file handed at spawn
(`Through_the_tool_host_the_spawn_applies_ONE_settings_file_holding_the_consumers_keys_and_the_allow_list`). The
tenth, `A_hosted_call_with_no_settings_file_of_its_own_is_spawned_as_it_always_was`, pins the unchanged argv.

**Introduced by.** `86292724` (2026-09-30), which gave the one-shot path its `SettingsPath` and emitted it beside the
flags a tool host appends; before it the completion path carried no `--settings` of its own, so nothing collided.

## 2026-09-27 — a forget racing a graph write left the write's vector, and its full content, in the index

**Symptom.** Found by the final review of the re-embed work (**D194**); closed as `docs/task-archive.md` Part 325: a
`ForgetAsync` completing while a `RememberAsync` was in flight could leave that write's vector behind, its payload
the entry's full content, after the forget had reported success. That breaks the removal completeness **D90** holds
the engine to.

**Root cause.** `GraphMemoryEngine.RememberAsync` upserts the node, then `EnrichAsync` indexes its vector, and
nothing held the two together. A forget landing in between dropped the collection and deleted the node, and the
index write then re-created the collection holding the forgotten content. The store's own rows were never at risk:
every shipped store writes nothing for a link or subject whose node is gone (the SQL inserts are guarded by an
`EXISTS` or a join, and `MemoryGraphState` follows the same rule). The vector lives outside the store's contract,
which is the second-door shape in `.agents/knowledge/pitfalls.md` ("A projection the OWNING STORE does not hold").

**Fix.** `IndexUnlessRemovedAsync` takes the removal lock D194 added for the re-embed's write step, re-reads the
node, and indexes only if it still exists. Both halves are needed: the re-read alone still races a forget landing
between it and the index. The re-read is fail-open like the index itself, and a failure costs only the vector,
behind the `when (ct.IsCancellationRequested)` filter every memory catch uses. The guarantee is per engine
instance, as the re-embed's is. The alternative was a reader-writer lock, so that concurrent writes would not
queue behind one another's index steps; it was not built, because it is a hand-rolled async primitive and no
instrument measures concurrent writes with a vector index (`memory-scale` writes sequentially and embeds
nothing). The embed call stays outside the lock. The re-read trusts that an id is never reissued, which every
shipped store held unstated; `IMemoryGraphStore.UpsertAsync` now states it and
`MemoryGraphStoreContract.An_id_is_never_reissued_after_its_node_is_removed` pins it, rather than the re-read
comparing content to survive a store that breaks it.

**Verify.** Four tests, all red before the change:
`MemoryRemovalCompletenessTests.A_forget_landing_between_a_write_s_upsert_and_its_index_leaves_no_vector` (the
re-read), `…A_forget_arriving_while_a_write_indexes_waits_for_it_and_leaves_no_vector` (the lock), and
`MemoryFailOpenCancellationTests.A_graph_write_lands_unindexed_when_the_re_read_guarding_its_index_times_out` with
its caller-cancel twin. Four mutations, each caught by exactly one test: the lock without the re-read, the re-read
without the lock, a bare `catch (OperationCanceledException)`, and a catch that swallows every cancellation.

**Introduced by.** Not a regression. `c458ace2` (2026-08-26) made both removal verbs clear the similarity index,
where before they cleared none of it, and left the write's upsert-then-index unguarded. The lock it needed arrived
with `87c56be9` (2026-09-27).

## 2026-09-26 — an XLM-R or MPNet ONNX export took a window two positions past its table

**Symptom.** Found while bringing up the multilingual reranker mmarco-mMiniLMv2 (**D191**): its `config.json`
declares `max_position_embeddings: 514`, and `OnnxProvider` took 514 as the window, so any input of 513 or more
tokens — truncated or segmented — built a row the graph's position table cannot index.

**Root cause.** `SentenceTransformerConfig` read `max_position_embeddings` as the token limit. For the RoBERTa
family (XLM-R, MPNet) position ids start AFTER the padding index, so 514 positions hold 512 tokens; every such
tokenizer declares that 512 as `model_max_length`, and nothing read it.

**Fix.** The window is `max_position_embeddings`, narrowed to `tokenizer_config.json`'s `model_max_length`
where that is smaller. A larger declaration (potion writes 1,000,000; HF writes `int(1e30)` for "unset") never
widens it. A BERT export's window moves only where it declares a `model_max_length` below its positions, which is
where HF's own truncation cuts; all-MiniLM-L6-v2 declares both 512.

**Verify.** `SentenceTransformerConfigTests.The_window_is_the_position_limit_NARROWED_to_a_smaller_declared_model_max_length`
(514 → 512 and 8194 → 8192 failed before; the sentinel and the larger declaration pin that nothing widens), and
`OnnxCrossEncoderLiveTests` against mmarco-mMiniLMv2, whose passages run past 512 tokens.

**Introduced by.** Not a regression: `aaafd584` (2026-09-14) shipped the ONNX provider reading
`max_position_embeddings`, and every model it was measured on was BERT-family, where the two numbers agree.

## 2026-09-26 — llama.cpp's physical-batch refusal was a host fault, not an input too big

**Symptom.** Reported by an adopting application planning its 3.2.0 → 3.4.0 upgrade (`docs/task-archive.md` Part 310): an
input past llama-server's physical batch — a rerank pair or an embedding input — came back `Failed`, measured on
b10549 as HTTP 500 *"input (5218 tokens) is too large to process. increase the physical batch size (current batch
size: 4096)"*. So it counted toward benching a healthy host, and a reranker judge logged it at Debug as transient.

**Root cause.** `FromHttpFailure` reads a 500 by its body alone, and `ContextWindowPattern` knew llama.cpp's 400
("larger than the max context size") but not this wording. A **D177** bound avoids the refusal only where it is
set right, and it counts characters while the batch counts tokens.

**Fix.** The pattern matches `physical batch size`. Not `too large to process` alone, which an upload refused
for its size also says.

**Verify.** `ProviderVerdictClassifierTests` (the captured text, a 500 carrying the captured body, and an upload
refusal that stays `Failed`), `HttpRerankTransportTests.An_input_past_the_physical_batch_is_CONTEXT_WINDOW_EXCEEDED_though_the_server_answers_500`
and its `HttpVectorTransportTests` twin — each failed before.

**Introduced by.** Not a regression: `6c45d051` (2026-09-24) taught the pattern llama.cpp's 400, and this
refusal was never matched.

## 2026-09-26 — a graph write reported `Annotation` when the shipped annotator never answered

**Symptom.** Reported by an adopting application planning its 3.2.0 → 3.4.0 upgrade (`docs/task-archive.md` Part 310): with
a signed-out CLI, a refused call or a timeout, every write still carried `MemorySources.Annotation`, which
`CHANGELOG.md` 3.4.0 and `docs/memory.md` say is absent when the annotator "failed or timed out". Its rebuild,
the flag's reason to exist, would have counted each of those writes as annotated.

**Root cause.** `LlmMemoryAnnotationPolicy` fails open inside itself: every failure path returned
`MemoryAnnotation.None`, the value an answer "about nothing" parses to, and the engine counts any return as an
answer. Only a policy that THREW reached the engine's own catch, and that was the one failure
`GraphAnnotationRanTests` drove — so the flag detected only a refused subject-index write.

**Fix.** `MemoryAnnotation.Answered` (an init property, so `Deconstruct` keeps its arity) and
`MemoryAnnotation.Unanswered`; the shipped policy returns it on a non-Ok verdict, an empty or unparseable reply
and a throw, and the engine records nothing an unanswered annotation carries (**D175**, amended).

**Verify.** `GraphAnnotationRanTests`' three new facts — a policy failing without throwing, the shipped one
refused, and an unanswered annotation's subjects and grade left unrecorded — failed before (the member did
not exist); the annotation contract's fail-open and own-timeout facts now assert `Answered` false.

**Introduced by.** `9bb72aca` (2026-09-26), which added the flag and tested it only with a throwing annotator.

## 2026-09-26 — a Chinese memory's derived headline showed only its leading date

**Symptom.** Reported by an adopting application planning its 3.2.0 → 3.4.0 upgrade (`docs/task-archive.md` Part 310): a
500-character Chinese note whose only space followed a leading date was headlined as the date and `…`, and the
judge's `ContentChars` note of it read the same.

**Root cause.** `MemoryHeadline.Derive` cut at the LAST U+0020 within the cap wherever it fell. That is a word
boundary in a spaced script; in a spaceless one the one space is usually early — after a date, a Latin term,
a product name — so the cut kept almost nothing. The fallback for no space at all was a hard cut at the cap,
which can split a surrogate pair. Both tests cut spaced English, so neither could see either case.

**Fix.** A space counts only in the cap's latter half — the rule `InputSegmenter.Cut` already applies —
else the cut falls at the last text-element boundary within the cap, and a first element that alone outruns
it is cut at a code point, never inside a pair. One function, so the graph headline and the judge's content
note both take it.

**Verify.** `GraphMemoryEngineTests.A_derived_headline_in_a_spaceless_script_is_cut_near_the_budget_not_at_an_early_space`
and `LlmMemoryVerificationPolicyTests.Content_in_a_spaceless_script_is_cut_near_ContentChars_not_at_an_early_space`
(CJK after a dated space, an astral character straddling the cap) failed before; `MemoryHeadlineTests` pins
the edges no caller's text reaches.

**Introduced by.** `e98e44c9` (2026-08-08), the graph engine's first commit, which cut at the last space;
`511d884b` (2026-09-23) routed the judge's content through the same function (**D170**).

## 2026-09-26 — a bridge declaring `Vector` or `Score` registered, and no router ever selected it

**Symptom.** Found by the post-3.3.0 documentation sweep, not by an adopter: README and `AddBridgeProvider`'s
XML doc said a `Produces: [ProviderKinds.Vector]` bridge is an embedder and `[Score]` a reranker. Such a
bridge registered cleanly and served nothing; `BridgeProviderTests` asserted the declaration and never a call.

**Root cause.** `BridgeProvider` implements only `IModelProvider` — its delegates take and return text — while
the embed and score routers select on `IVectorProvider` / `IScoreProvider`. **D153**'s composition check
refuses exactly that mismatch, but reads INSTANCE registrations only, since a factory cannot be inspected
before it runs; `AddBridgeProvider` registers through a factory, so every bridge escaped it.

**Fix.** `AddBridgeProvider` applies the rule at the call, where its capabilities are known: a `Produces`
kind other than Text throws `ArgumentException` naming it (**D147** amended; Breaking under **D161**). A
warning was refused, since D153 already throws for the same mismatch.

**Verify.** `BridgeProviderTests.A_kind_its_delegates_cannot_produce_is_REFUSED_at_the_call` (Vector, Score,
Image — each failed before), and the two tests that encoded the defect were inverted: the field-merge case
now declares an image INPUT, a real declaration for a bridge.

**Introduced by.** `90877b09` (2026-09-15), which added the bridge with the capability premise; the check it
escaped arrived with `5c45c84c` (2026-09-18) and was never applied to it.

## 2026-09-26 — the release run failed `test-devtools` with "the run reported NaN", on a tree green locally

**Symptom.** The release workflow's `verify` failed at its first gate: `check-links.test.mjs`' real-tree pin
("scans a substantial number of code files") reported `NaN` code files, and `test-devtools` announced that the
guard scripts themselves were broken. The same commit was green locally, gate and suite alike.

**Root cause.** Two defects, one hiding the other. `docs/superpowers/INDEX.md` cited `CHANGELOG.md` §Unreleased — <!-- link-ok: quotes the dead citation -->
and the release workflow stamps `## Unreleased` with a version BEFORE it runs `verify`, so the citation resolved
on every ordinary run and dangled in the pipeline alone: the transient-region trap `check-samples` hit on
2026-09-19, now in the section half of `check-links`. And `check-links` printed its scan counts on the GREEN line
only, so the pin that reads them — whose own comment says it asserts the count, not the exit code, so that a
dangling reference stays `check-links`' to report — read `NaN` on any red tree and blamed the harness.

**Fix.** `check-links` resolves each citation twice, against every heading and against the headings the stamp
leaves alone (keyed on the stamper's own `unreleasedHeading` in `doctors.mjs`), and refuses one that resolves only
through the stamped heading — so it fails on every run, not only in the release. The counts now print on the red
path too. The INDEX row points at `CHANGELOG.md`'s two **D176** Breaking entries instead of the heading.

**Verify.** `check-links.test.mjs`: "a citation to the heading the RELEASE STAMP renames" (the measured citation,
the titled form, and the pipeline's stamp replayed through the gate — each failed before; the counter-case of a
released version and a surviving subsection passes on both sides) and "reports what it scanned on a FAILING run
too" (failed before). Replayed end to end: the fixed tree with `changelog --fix` applied, in a scratch worktree,
passes `test-devtools` and every prose gate.

**Introduced by.** `d4a9a2ae` (2026-09-24), which archived Part 284 and wrote the citation; the NaN half by
`9a52ece8` (2026-08-17), which added the pin while the counts printed only on the green line.

## 2026-09-25 — the `AddMemory()` chat never recalled anything it had said

**Symptom.** Found by the 2026-09-25 full review; no adopter report. README's headline setup,
`UseSqliteStorage("app.db").AddMemory()`, produced a chat that recalled nothing it had said: every turn composed
its prompt with an empty memory section, silently, because recall fails open.

**Root cause.** The chat's memory had two halves wired to different stores. `AddMemory()` backs `IPromptComposer`
with a `UseBestAvailable()` engine, which is a GRAPH engine whenever an `IMemoryGraphStore` is registered — and
SQLite's Memory feature registers one — so the READ came from the graph store. `ChatOrchestrator` still took
`IMemoryStore` and `ISemanticMemory` and WROTE each exchange only there; nothing wrote the graph. It worked only
where an engine's members were exactly those two stores (`UseLexical().UseSemantic()`), and no test drove a chat
end to end through `AddMemory()`. The two write `catch` blocks also swallowed the caller's cancellation.

**Fix.** One seam carries both halves (**D188**): `IPromptComposer.RememberAsync` writes where `ComposeAsync`
reads, `EngineBackedPromptComposer` writes into its own engine, and `ChatOrchestrator` writes only through the
composer. `MemoryPromptComposer` is removed; the default composer is an engine-backed blend over the keyword store
and semantic memory, every write fanned out to both. The write rethrows the caller's cancellation and logs a
store's own failure without failing the turn.

**Verify.** `ChatMemoryRoundTripTests` runs two chat turns and asserts the second prompt carries the first:
`The_README_headline_chat_over_SQLite_recalls_its_own_earlier_turn`,
`An_in_process_AddMemory_chat_recalls_its_own_earlier_turn`,
`A_chat_with_no_engine_registered_still_recalls_its_own_earlier_turn` and
`The_engine_UseMemoryComposer_names_is_the_one_the_chat_writes_into`;
`The_callers_cancellation_during_the_memory_write_propagates` and
`A_stores_OWN_deadline_during_the_memory_write_leaves_the_turn_Ok` pin the cancellation split.

**Introduced by.** `aaa1eb67` (2026-08-08), the one-line `AddMemory`: its composer read an engine while
`ChatOrchestrator` kept writing the two older stores, which agreed only while the engine sat on exactly those.

## 2026-09-25 — two SQL storage wirings in one container ran each other's stores over the wrong database

**Symptom.** Found by the 2026-09-25 full review. `UseSqliteStorage("a.db", StorageFeature.Memory)` followed by
`UseSqliteStorage("b.db")` gave the container a memory store writing to b.db, and where b.db lacked the table,
`IMemoryStore.RecallAsync` failed open to nothing. `UseSqliteStorage(…)` plus `UsePostgresStorage(…)` was worse:
SQLite SQL over an Npgsql connection. The Governance helpers (`UseSqliteVectorStore` and its siblings) bound to
whichever wiring registered last, the other backend's included.

**Root cause.** Two registration rules disagreed. Every domain store registered first-wins, so an app's own store
wins, but was built over the `IDbConnectionFactory` it resolved from the container at run time — and every wiring
registered its factory last-wins. The FIRST wiring's stores ran over the LAST wiring's factory. The file backend
was right, since its root is a keyed singleton per path, and no test put two SQL wirings in one container. The
wiring was copied into both adapters, so both carried it.

**Fix.** Each store is built over its own wiring's captured factory, and the factory's own registration is
first-wins. Each wiring's feature-selection sentinel carries its factory, so a Governance helper binds to its own
backend's last wiring — the one its guard reads. The wiring lives once, in `src/Shared/Relational/StoreWiring.cs`
(**D186**).

**Verify.** `SplitStorageWiringTests.Two_sqlite_files_split_by_feature_each_keep_their_own_rows` writes memory,
graph and key-value rows and asserts each lands in its own file, and
`A_governance_helper_binds_to_its_own_backends_wiring` asserts the vector row lands in the governance wiring's
file; `SplitStorageAcrossBackendsTests.Sqlite_and_postgres_split_by_feature_each_run_their_own_sql` runs the
SQLite/Postgres split on the Postgres leg, so it needs Docker up.

## 2026-09-25 — a queue backend's failed submit bought the render again from the next backend

**Symptom.** Found by the 2026-09-25 full review. When a fal or ComfyUI submit threw after the request had left the
process — a connection dropped after sending, a body that failed to read — or answered 2xx with no `request_id` /
`prompt_id`, the router took it as a conclusive failure and submitted the same render to the next queued
candidate, while the first queue might already hold a billable render.

**Root cause.** `MediaRouter` turns a THROWN submit into `Inconclusive` unless it provably never left the process
(**D64**), but both shipped queue backends caught every exception themselves first and returned a plain `Failed`,
so the router's rule never ran for a shipped backend; only their timeout arms were marked Inconclusive. The same
pre-emption hit the `Refused` clamp: OpenAI images and Automatic1111 classified their own caught exceptions with a
classifier that can return `Refused`, and Automatic1111 read every `HttpRequestException` — a WebUI crashing
mid-render included — as `NotConfigured`.

**Fix.** The router's throw rules are public in Core, and every backend applies them to what it catches: a caught
submit throw is `QueuedOperation.FromThrownSubmit(ex, sent)` — fal passes `sent` once sending starts, ComfyUI once
the queue call is out — and a 2xx submit with no operation id is `Inconclusive`. OpenAI images and Automatic1111
classify with `ProviderVerdictClassifier.FromThrown`, never `Refused`; Automatic1111's `NotConfigured` is narrowed
to a refused connection; an unconfigured fal submit is `NotConfigured` (**D31**).

**Verify.** `GenerationBackendThrowTests.Fal_a_submit_that_throws_after_sending_is_Inconclusive_and_no_second_backend_is_asked`
and `ComfyUi_a_submit_that_throws_after_the_workflow_is_sent_is_Inconclusive_and_no_second_backend_is_asked` throw
after sending and assert the second candidate is never asked;
`Fal_a_submit_whose_connection_was_refused_is_a_plain_failure_the_router_advances_past` and
`ComfyUi_a_throw_while_UPLOADING_an_input_is_a_plain_failure_because_no_workflow_was_queued` keep the advance where
nothing was queued; the id-less 2xx, proxy-page and dropped-render facts in the same class cover the rest.

**Introduced by.** No single commit: the router's rule (**D64**) was written for a throw that escapes a backend,
and both queue backends already caught their own, so it never fired for a shipped one.

## 2026-09-25 — the claude agent session let a flag-shaped resume token reach the CLI as a flag

**Symptom.** Found by the 2026-09-25 full review; none observed. `ClaudeAgentSession` forwarded
`AgentSessionOptions.ResumeToken` straight after `--resume`, which takes an OPTIONAL value (measured,
`claude --help` 2.1.281), so a token such as `--dangerously-skip-permissions` was parsed as that flag — bypassing
every permission prompt — rather than as a session id.

**Root cause.** The token is free-form data in a data slot, and `ArgumentList` stops shell injection, not the
CLI's own parser reading a value as an option (`.agents/knowledge/pitfalls.md`, "Forwarding a free-form option
value straight into argv"). The codex session refused a blank or `-`-leading token for exactly that reason, since
its `--last` would resume the wrong thread; the claude twin never had the check.

**Fix.** The check lives once, in `AgentResumeToken`, and both sessions refuse a blank or `-`-leading token with a
single `SessionEnded` (`Unsupported`, subtype `resume-token-invalid`) before anything is spawned. An empty token
still starts a fresh session.

**Verify.** `AgentResumeTokenTests.A_resume_token_the_cli_would_read_as_an_option_is_refused_without_spawning`
runs eight tokens over both backends and asserts one refusal and no spawn;
`A_session_id_is_forwarded_as_the_resume_value` is the positive control, and
`An_empty_token_starts_a_fresh_session` keeps the empty token's meaning.

**Introduced by.** `212560c9` (2026-07-19), which added `ClaudeAgentSession` and its argument builder.

## 2026-09-25 — Postgres left two active prompt revisions when a save and a rollback raced

**Symptom.** Found by the 2026-09-25 full review. A `SaveAsync` racing a `RollbackAsync` on one prompt name — or
two rollbacks — could leave TWO active revisions on Postgres, and `GetActiveAsync` then threw "Sequence contains
more than one element" until the next save repaired it. The SQLite, in-memory and file stores serialise their
writers and were right.

**Root cause.** Under READ COMMITTED the rollback's `UPDATE … SET is_active = FALSE WHERE name = @name AND
is_active` blocks on the row the save is deactivating. When the save commits, the rollback re-checks that one row,
now inactive, and skips it — the save's newly inserted active row is not in its statement's snapshot — then
activates its own version. The active index is not unique, and the retry loop covered only save against save,
where the version index rejects the loser.

**Fix.** Both transactions first take `pg_advisory_xact_lock(hashtext('lyntai_prompt:' || name))`, which
serialises a name's writers; the loser's `MAX(version)` then reads the winner's commit, so the retry loop is gone.

**Verify.** `PromptVersionStoreContract.Racing_saves_and_rollbacks_leave_exactly_one_active_revision` races saves
and rollbacks and asserts exactly one active revision on every backend; its Postgres run,
`PostgresStorageTests.PromptVersion_raced_rollbacks`, is the one that proves the fix, so it needs Docker up.

**Introduced by.** `5adc547a` (2026-07-17), the Postgres prompt store as first written.

## 2026-09-25 — pgvector failed a whole search over a vector of another dimension, and scored a zero vector NaN

**Symptom.** Found by the 2026-09-25 full review. A Postgres vector collection holding a row of another
dimension — which the dimension-agnostic column allows, and which a collection that outlives an embedder swap
holds — made every search of it throw `different vector dimensions`, and `SemanticMemory`, failing open, returned
nothing until the collection was re-embedded. A zero-norm vector scored NaN. The SQLite and in-memory stores score
both 0 and rank them last, as `VectorMath.Cosine` promises.

**Root cause.** `PostgresVectorStore` scored with pgvector's `<=>` directly, which checks dimensions for the WHOLE
statement and divides by a zero norm. The rule was an invariant documented in one implementation, and the shared
contract mentioned both cases without pinning either (`.agents/knowledge/pitfalls.md`, "An invariant DOCUMENTED
in one implementation is not a contract").

**Fix.** The score is a `CASE` applying `VectorMath.Cosine`'s rule: a row whose dimension differs from the
query's, or either vector with a zero norm, scores 0. The order stays score descending, then `vec_id COLLATE "C"`.

**Verify.** `VectorStoreContract.A_vector_of_another_dimension_scores_zero_and_ranks_last` and
`A_zero_vector_scores_zero_and_ranks_last` run on every backend; the Postgres run
(`PostgresGovernanceStoreTests.Contract_other_dimension` and its zero-vector twin) is the one that proves the fix.

**Introduced by.** `1f38ae52` (2026-07-18), the pgvector store.

## 2026-09-25 — the file store's atomic replace failed on a transient Windows refusal

**Symptom.** Found while adding the prompt-store race fact above: `FileSystemPromptVersionStoreContractTests`
failed it on every run, a record's replace-rename throwing `UnauthorizedAccessException` or `IOException`, so the
write it belonged to failed.

**Root cause.** `FileSystemRoot` writes a record to a temporary file and moves it over the target. Windows refuses
a replace-rename while another process holds the target open — an indexer, or a scan of the file just written —
and a burst of rewrites to one file provokes it reliably. The move was attempted once.

**Fix.** The replace retries a refusal briefly and boundedly — eight attempts with a growing pause, about 140 ms
in all — and a refusal that outlasts that is reported.

**Verify.** The race fact passes on the file backend on every run. No fact provokes a refusal on demand, because
the holder has to be another process.

**Introduced by.** `500c4a74` (2026-09-23), the file-system backend.

## 2026-09-25 — streamed Ollama tool calls on separate lines merged into one invalid call

**Symptom.** Found by the 2026-09-25 full review as an unmeasured risk, then measured on Ollama 0.34.2 (qwen3:4b,
a two-tool prompt): each call streams COMPLETE on its own NDJSON line with its `index` inside `function`, and the
streamed chat turned two calls into one — the first name kept, the arguments appended into
`{"city":"Paris"}{"city":"Tokyo"}`, the second call lost. The buffered path was right, and it was the only one a
live test ran.

**Root cause.** The streaming assembler took a call's slot from a TOP-LEVEL `index`, else its position within the
line. Ollama nests the index inside `function`, so each line's call landed in slot 0 and joined the one before;
the wire's "calls arrive complete on one line" had been inferred, never measured on the streamed path.

**Fix.** A wire whose calls arrive whole marks its deltas `ToolCallDelta.Complete`, and a complete delta always
takes a fresh slot, whatever index it carries, so slots never join across lines. The assembler moved into
`Lyntai.Providers.Http`, the one adapter type that had sat in Core's namespace.

**Verify.** `OllamaStreamedToolCallTests.Two_calls_on_two_lines_stream_as_two_calls` replays the measured stream
and asserts both ids, names and argument objects; `Unnumbered_calls_on_two_lines_still_stream_as_two_calls` covers
a build that sends no index at all.

**Introduced by.** `e327ba67` (2026-08-17), which added streamed tool calls.

## 2026-09-25 — a ComfyUI run that failed while executing polled as "still running" until the caller gave up

**Symptom.** Found building GEN7's mesh stage (**D180**), filed beside the queued-pipeline gap **D181** closed: a
graph that raises at run time — measured with a GLB holding a node and no mesh, which makes `Get3DComponents`
raise — never reached a terminal state. Every poll answered `Running`, "not in history yet", although the history
entry was already there, so a broken graph read exactly like a slow one until the job's own deadline or retry budget
ran out.

**Root cause.** `ComfyUiProvider.Completed` trusted `status.completed`, and ComfyUI leaves that `false` on a run
that errored; the entry's `status.status_str` (`"error"`) and its `execution_error` event were never read. The
poll's "not finished" branch was the only one such an entry could reach.

**Fix.** `ExecutionFailure` reads `status_str` and, when it equals `ComfyUiOptions.FailedStatusText`, the poll
answers `Failed` and a fetch answers a failure, both with the node and its `exception_message` from the
`execution_error` event — or a generic line when there is none. The event's `traceback` and `current_inputs`
are never copied: they carry the server's file paths. The field, the value, the messages array and the event
name are options with the measured defaults (**D69**).

**Verify.** `ComfyUiProviderTests.A_run_that_failed_during_execution_polls_as_FAILED_with_the_nodes_message_and_no_server_paths`
replays the measured entry, with a marker standing in for the paths, and asserts the marker is absent;
`An_error_entry_with_no_execution_error_message_still_polls_as_failed`,
`Fetching_a_run_that_failed_reports_its_error_rather_than_not_finished` and
`The_failure_status_its_messages_and_the_error_event_are_host_options` cover the rest, and
`A_run_that_succeeded_with_a_status_text_still_polls_as_succeeded` keeps the success path. All but the last failed
before the change; making the poll ignore the status text fails three of them again.

**Introduced by.** `a0efbe65` (2026-08-04), the commit that added the ComfyUI backend and read completion from
`status.completed` alone.

## 2026-09-24 — an input over a reranker's window benched the host and switched verification off unseen

**Symptom.** Reported by an adopting application screening a 512-window reranker on llama.cpp b10549: one
candidate over the window gets `400 input (1052 tokens) is larger than the max context size (512 tokens).
skipping`, and the WHOLE scoring call fails (`docs/memory-measurements.md` §5,
`rerank-screen-adopter-b10549`). The verification seam then reported no opinion for that recall, logged only
at Debug, and did so on every recall that surfaced the same candidate.

**Root cause.** Two independent gaps. `ProviderVerdictClassifier`'s context-window pattern knew
`maximum context` but not llama.cpp's `max context size`, so the rejection classified `Failed` — a host fault
that `RoutingPolicy` penalizes toward the dead-host threshold — rather than `ContextWindowExceeded`, which
advances without blame. And both verification seams logged every non-Ok answer at Debug, which was right for
the transient case they were written for and wrong for a failure the same recall will meet again.

**Fix.** The pattern reads `max(?:imum)? context`. `ScoringVerificationPolicy` and `LlmMemoryVerificationPolicy`
log a failed answer at Warning when its verdict is not `IsTransient()` — an over-long input, a rejected key, a
refusal — and keep Debug for a transient one, so the rule "a blip is per-recall noise" stands.

**Verify.** `ProviderVerdictClassifierTests` carries the captured wording;
`HttpRerankTransportTests.An_input_over_the_models_window_is_CONTEXT_WINDOW_EXCEEDED_not_a_host_fault` reads it
from a 400 body; `ScoringVerificationPolicyTests.A_failure_that_will_REPEAT_is_a_WARNING` and
`LlmMemoryVerificationPolicyTests.A_failed_verdict_that_will_REPEAT_is_a_WARNING_and_a_transient_one_stays_at_DEBUG`
pin the level, beside the existing `A_TRANSIENT_failure_stays_at_DEBUG_rather_than_crying_wolf_every_recall`.
All four failed before the change and pass after it.

**Introduced by.** `b827de01` (2026-09-18, D153 step 5), which made a failed rerank a classified verdict
rather than a throw; the Debug-only judge line dates from `4199069c` (3.0). Neither caused the whole-call
rejection itself, which is the backend's — `HttpModelOptions.MaxInputChars` segments an over-long input instead
(**D177**).

## 2026-09-24 — a failed similarity link or search cost the graph engine its vector

**Symptom.** None observed; the link half was found while designing `docs/task-archive.md` Part 285's write
result, the search half by that branch's final review. When a similarity link threw — a store fault or a timeout
on `LinkAsync` — the graph engine logged "stored with fewer links" and skipped the vector upsert too. When the
neighbour SEARCH threw after a good embed — pgvector comparing across dimensions after an embedding-model swap,
while its column stores either — the upsert was skipped the same way. Either way the entry was stored WITHOUT
its vector, nothing said so, and after a model swap a rebuild could never converge.

**Root cause.** Two best-effort `try` blocks each spanned a step whose failure should not have cost the next.
`GraphMemoryEngine.EnrichAsync` ran the link loop BEFORE the index write inside one, so any link failure jumped
over the upsert — and the log line named the lesser of the two losses; `SearchAsync` wrapped the embed and the
search in one, so a failed search returned no vector at all.

**Fix.** The vector is upserted first and the links follow, each in its own best-effort block, so a failed link
costs links and never the vector. The embed and the search are separate blocks as well, and a failed search
keeps the vector with no neighbours — salience then has nothing to judge against, exactly as with no search.
The write's `Ran` carries `Similarity` exactly when the upsert landed (**D175**).

**Verify.** `MemoryWriteResultTests.A_failed_similarity_link_still_indexes_the_vector` times out every
`LinkAsync`, asserts a link was attempted, and asserts both `Similarity` and the indexed id. Moving the upsert
back inside the links' `try`, after the loop, fails it and nothing else in `MemoryWriteResultTests`; restoring
passes the class. `A_failed_similarity_search_still_indexes_the_vector` throws on every search, asserts one was
attempted, and asserts the same two things; re-merging the embed and the search into one `try` fails it and the
failed-embed fact (whose warning the merge removes), nothing else in the class, and restoring passes it.

**Introduced by.** `6216c226` (2026-08-08), which added similarity enrichment with the embed, the search and the
loop all ahead of the index write in one `try`; every release since has carried it.

## 2026-09-24 — the file graph store reported a durable write as failed when its compaction was refused

**Symptom.** None shipped; found by the whole-branch review of `docs/task-archive.md` Part 282. When the
journal's snapshot rewrite or the review log's trim could not write (a rename held by an indexer or antivirus),
`UpsertAsync`, `TouchAsync`, `LinkManyAsync`, `WriteBackAsync`, `RecordSubjectsAsync` and `RecordReviewsAsync`
threw after their change was already appended and applied — a stored memory reported as failed, a write-back's
reviews skipped, a retried touch counted twice — and every later write threw the same way, because nothing
backed the retry off.

**Root cause.** `GraphJournal.Rewrite` let the file system's exception escape, and both of its callers run it
after the change is durable. Separately, `FileSystemRoot.Append` left whatever a failed write had put down, so
the next append joined onto it and the merged line became unreadable.

**Fix.** A rewrite the file system refuses (`IOException`, `UnauthorizedAccessException`) is logged and returns
false, backing off as the unreadable-line refusal does — a compaction is retried once the journal doubles
again, the review trim at its next pacing boundary. An append
that throws cuts the file back to its length before the write, best-effort, and rethrows the original failure.

**Verify.** Two `FileSystemGraphRestartTests` facts put a directory where the rewrite's temporary file goes —
one for compaction, one for the trim; both threw `UnauthorizedAccessException` before the fix and pass after,
and removing the back-off fails the first. The append's cut has no test: a partial write needs the file system
to accept some bytes and then fail, which no in-process obstacle produces deterministically.

**Introduced by.** `618d9198` (the journal), `e3c7b116` (the store).

## 2026-09-23 — the pre-release review: a person's broken file written over, and a line break D166 missed

**Symptom.** None shipped; found by reading `v3.2.0..HEAD -- src/` before the release (`docs/task-archive.md` Part 279).
In the file-system package: a hand-edited prompt revision, thread file or key file that failed to parse was
rewritten by the next save of the same name; a deleted key came back after a restart when a hand-made copy
also held it; a hand-renamed curated file was duplicated on update and resurrected after a remove; and a
recall whose access time could not be written returned no memories at all. In Core: `MemoryLine` let `\v`
and U+001C–U+001E through, and the judge's `ContentChars` rendered an EMPTY content as an empty note.

**Root cause.** `FileSystemRoot`'s promise — a skipped file is never written over — was honoured only where a
name is a NUMBER (`MaxId`); every name derived from a key had no equivalent, and the curated store addressed
files by id rather than by where it loaded them. The access-time write sat inside the recall's fail-open
`catch`, so a failure to record a touch discarded the hits. `MemoryLine`'s doc asserted `ReplaceLineEndings`
folds `\v`, which it does not; the judge's fallback tested `Content` for null, not for nothing.

**Fix.** Prompt revisions number past every `v####.md` on disk (`MaxId` takes a prefix). A new thread or key
whose own name is already on disk is REFUSED with the path named (**D171**'s new paragraph says why). A key
remembers every file that held it and a delete removes them all; the curated store writes back to the file it
loaded. A failed touch is logged and skipped. `MemoryLine` folds the four extra separators and
`MemoryHeadline.Derive` calls it; the judge falls back on null-or-whitespace content.

**Verify.** Six `FileSystemRestartTests` facts (one per door), `MemoryLineTests` (eleven characters plus the
forged heading), and a two-case judge theory — all 13 failed before the fix and pass after; 190 tests across
the touched areas pass.

**Introduced by.** `500c4a74` (the package), `a7305589` (D166's doc claim), `0ce6d8ea` (D170's fallback).

## 2026-09-23 — the next release's notes led with a Breaking section the CHANGELOG did not have

**Symptom.** Previewing the notes for the release after 3.2.0 (`release-notes --tag`): *"Breaking changes —
This release requires changes to consuming code. See the **Breaking** section of `CHANGELOG.md`"* above
`fix(memory)!:`, while the CHANGELOG files that change under `### Security` with "nothing at a call site"
and has no Breaking section to see. A gate repair, `fix(gates):`, was listed under Fixes.

**Root cause.** Two. The generator read breaking-ness from the subject's `!` alone, and that commit is
pushed, so the marker can never be corrected — while the entry is what **D161** classifies and review
reads. And `NON_SHIPPING_SCOPES` was a list from 2026-08-23 that `gates` post-dates; a census of every
`feat`/`fix` scope in history found `measure`, `archive`, `e2e` and `playground` in the same position.

**Fix.** `changelogDeclaresBreaking` reads the version's stamped section (or `## Unreleased` for an untagged
preview, which the stamp renames); where it declares nothing Breaking, a `!` commit is listed by its kind
and printed to stderr as a disagreement, and where it declares a break no subject marked, the section is
rendered from the CHANGELOG alone. The five scopes joined the list, and a compound scope is dropped only
when every part ships nothing. The ruling itself is recorded in **D161**.

**Verify.** Seven new cases in `release-notes.test.mjs` (27 pass), including the real subject shape both
ways and a Breaking heading in an OLDER section that must not bleed into Unreleased. The preview now lists
the D166 commit under Fixes, drops the gate repair, and names the demotion on stderr.

**Introduced by.** Not one commit: the `!` rule is from 2026-08-16's extraction, and it was right while no
`!` commit had ever been misfiled. `a7305589` was the first.

## 2026-09-23 — a Claude agent session announced "session started" once per thinking tick

**Symptom.** An adopter persisting `IAgentSession`'s event stream stored one `SessionStarted` per turn plus
one per thinking update — invisible in any UI, and a row per tick in its chat history. It shipped its own
one-announcement guard around the stream to cope.

**Root cause.** `StreamJsonAgentReader.ReadSystem` yielded `SessionStarted` for ANY `system` line carrying a
`session_id`. Measured against `claude` 2.1.280 (`-p --output-format stream-json --verbose`): a turn emits
`system/init`, then `system/thinking_tokens` PROGRESS events (`estimated_tokens`, `estimated_tokens_delta`,
`session_id`), and a `rate_limit_event` before `result`. Every progress event was read as a session start.

**Fix.** The reader remembers the id it announced and yields `SessionStarted` only for a new or changed one.
Keyed on the id rather than on `subtype == "init"`, because not every emitter sets the subtype — two
existing session tests feed a bare `system` line — and an id-keyed rule still reports a real change. The
`rate_limit_event` arm stays "yield nothing", now with a comment saying that surfacing it is a public-surface
decision rather than an oversight.

**Verify.** `StreamJsonAgentReaderTests.Progress_system_events_do_not_restart_the_session` feeds `init` plus
two `thinking_tokens` lines and asserts ONE `SessionStarted`; it failed with three before the fix.
`A_changed_session_id_is_announced_again` pins the other half. The adopter's own end-to-end check counts
announcements through a stub emitting that exact sequence, so its guard becomes deletable once this ships.

**Introduced by.** `3b89a17d` (2026-07-19), which wrote the reader against streams whose only `system` line
was `init` — every fixture its tests fed was one.

## 2026-09-21 — every sweep's single-text embed crashed on a cast the D153 refactor left stale

**Symptom.** The first sweep run since 2026-09-18 dies immediately:
`InvalidCastException: Unable to cast object of type 'CachingVectorProvider' to type
'Lyntai.Inference.IVectorProvider'` — from `BenchVectors.EmbedAsync`, reached by `memory-longmemeval`'s
new `--corroborate` mode, and equally reachable from every existing single-text embed site in
`memory-locomo`, `memory-decision` and the longmemeval cosine controls. The bench BUILDS clean.

**Root cause.** **D153** step 4 (`5c45c84c`) moved `EmbedAsync` off `IModelProvider`; the bench's bridge
extension was rewritten to cast to the new `IVectorProvider` — but the two bench doubles it is always
called on (`SweepDoubles.OpenAiCompatibleVectorProvider`, `SweepDoubles.CachingVectorProvider`) still
declared bare `IModelProvider`. An extension-method cast defers the break to runtime, the compiler stayed
green, and no sweep is in `verify` because sweeps need a live model — so the break sat invisible until the
next measurement run, three days later.

**Fix.** Both doubles now implement `IVectorProvider`: `CallAsync(VectorRequest)` wraps the existing batch
`EmbedAsync`, throwing on a dead server rather than mapping a verdict — a sweep wants a crashed run, not a
silently degraded figure, the same posture `TryRealVectorProviderAsync` takes about fakes. The reusable
half is in `.agents/knowledge/pitfalls.md` §Refactoring: **when a refactor touches a seam the instruments
double, run ONE sweep before recording it done.**

**Verify.** The failing call is the proof both ways: `memory-longmemeval --corroborate` crashed with the
cast before the fix and completed on both corpus variants after it (oracle 70/70, haystack 70/70 at
34,242 turns per arm), through the same `BenchVectors.EmbedAsync` path the other sweeps use.

**Introduced by.** `5c45c84c` (D153 step 4, 2026-09-18) — the refactor updated the bridge's cast but not
the doubles the bridge is cast ON, and every recorded sweep figure predates it.

## 2026-09-20 — `verify` reported the guards themselves failing on a tree where all 871 passed

**Symptom.** `verify` dies at its FIRST gate: *"test-devtools: ✗ the scripts that GATE this repository are
themselves failing"* — while the runner output printed directly above it reads `tests 871 / pass 871 /
fail 0`. Reproducible on unmodified `master`, and the spawned runner exits `0` when run by hand, so nothing
about the tree or the tests was wrong. The message names no failing test because there is none.

**Root cause.** `test-devtools` reads the runner's SUMMARY rather than trusting its exit code alone —
deliberately, since these scripts fail permissively. It parsed the counts with `^ℹ <name> (\d+)`,
anchored at line start. Node's spec reporter writes a colour escape BEFORE that `ℹ`, and it honours
`FORCE_COLOR` through a PIPE, which is exactly how the gate spawns it. So under any environment that sets
`FORCE_COLOR` — a terminal that exports it, and Claude Code sets `FORCE_COLOR=3` — every count parsed as
`NaN`, `tests > 0` was false for `NaN`, and the gate reported red. Not a flake and not the tests: a
false RED, which is the safe direction to fail in and still blocks the only gate that says "am I done".

**Fix.** The parse is an exported `testSummaryCounts(out)` — ANSI stripped before matching — so it can be
driven by a test, the same reason the doctors left this switch (`docs/task-archive.md` Part 62). Missing
counts stay `NaN` rather than collapsing to a plausible `0`, and the failure message now says when the
summary did not PARSE, naming the exit code and the `--test-reporter=spec` re-run, instead of implying a
counted test failure. The reusable half: **a guard that parses a tool's human-readable output is hostage to
that tool's colour decisions, and a pipe does not turn colour off.**

**Verify.** Driven red first — the new test imports `testSummaryCounts` before it exists, then asserts the
counts survive a coloured summary (the measured defect) and that an unparseable one yields `NaN` rather
than zeroes. Then measured green the way the defect actually arrives: `node devtools/dev.mjs test-devtools`
**with `FORCE_COLOR=3` still set** now reports `873/873` and exits 0, where it previously exited 1.
Baseline moves 871 → 873 for the two tests added; `check-counts` caught that itself.

**Introduced by.** The gate as originally written — the anchored parse has been there since `test-devtools`
gained its quiet-when-green shape. It was invisible for as long as nobody ran `verify` from a
colour-forcing environment, which is why it surfaced now rather than at the change that caused it.

## 2026-09-19 — the release pipeline failed `verify` on a tree that was green minutes earlier

**Symptom.** Every gate green locally at `d1219c2d`, `consumer-smoke` green, `doctor` green — and the
release run failed at `check-samples`: *"CLAUDE.md says 'doc samples 61/61' — this run compiled 60"*. Every
other gate in that run reported numbers identical to the local one (12 decision claims, 61 commands, 174
options, 3983 baseline lines, 840 prose files), so it was the same tree, same code, one sample short.

**Root cause.** The release workflow stamps `## Unreleased` with a version BEFORE it runs `verify`.
`CHANGELOG.md` is historical except for that prefix, so the D157 entry's fenced `AddOnnxProvider` sample
was compiled on every ordinary run and historical the instant the stamp landed — census 61 → 60, while the
CLAUDE.md baseline the gate checks itself against still said 61. **A live PREFIX is transient by
construction**, which the D164 mask work (same day) wired check-samples onto without noticing that one
region it admits is scheduled to disappear. Not a flake and not environmental: reproducible by replaying
the stamp through the gate's own `read` seam.

**Fix.** `check-samples` now REFUSES a compiled sample in any `LIVE_PREFIX` region, naming the stamp and
saying what to do instead — keyed on the registry rather than on a filename, because an amendment region
(the design record) is permanent and unaffected. The changelog entry keeps its prose and points at
`.agents/knowledge/extending-lyntai.md`, where the identical recipe was already compiled — so nothing went
unchecked; the duplicate went. Census is now 60 before and after the stamp. A doubled `compile-given`
annotation found in that section is removed with it.

**Verify.** Driven red first: a compiled fence under `## Unreleased` fails with the stamp named; a
`compile-skip` one there still passes (only the compiled census moves); and — the regression that matters —
**the real tree's census is invariant under the exact stamp the workflow applies**, replayed through the
`read` seam. One existing test asserted the opposite contract ("the live prefix IS compiled") and was
INVERTED rather than deleted, carrying why.

**Introduced by.** **D164** (2026-09-19), which pointed check-samples at the live mask; the fence it tripped
over arrived with D157 the day before. Found by the release run itself — no gate could have caught it,
because the failure only exists in the state the pipeline creates.

## 2026-09-19 — the default img2img argv passed a mode value the current engine rejects

**Symptom.** An img2img render through `LocalDiffusionProvider` against a current stable-diffusion.cpp
build fails immediately: `invalid mode img2img, must be one of [img_gen, adetailer, vid_gen, convert,
upscale, metadata]`. txt2img was unaffected (it never passed a mode), and no test could see it — the argv
was ported, and the unit tests pin what the backend BUILDS, not what an engine ACCEPTS.

**Root cause.** Upstream folded txt2img/img2img into one `img_gen` mode and retired the `img2img` value;
the engine now selects img2img by the PRESENCE of `-i` alone. The ported default (`Img2ImgMode =
"img2img"`, always appended after `-M`) was correct for the build it was ported from and is an argv error
on `master-874-656a135`. D69's escape hatch could already absorb it (`Img2ImgMode = "img_gen"` is
accepted), but the shipped DEFAULT was broken against the engine a host downloads today.

**Fix.** `Img2ImgMode` is nullable and defaults to null — the mode pair is omitted entirely, matching the
measured engine; a host on an older build that still requires the pair sets `"img2img"` back. Found by
GEN-VERIFY-SD's measurement (`docs/task-archive.md` Part 261), from the engine's own argv parse.

**Verify.** Driven red first: the two exact-argv tests in `LocalDiffusionProviderTests` (no `-M` on the
img2img path; byte-identical unconfigured argv without the pair). Then measured green:
`LocalDiffusionLiveTests` ran txt2img and img2img end to end against the real engine, and the requested
250×250 came back as the clamped 256×256 on both legs.

**Introduced by.** The 2026-08-04 generation platform (archive Part 33), which ported the argv with its
own header saying "confirm against a live engine" — this was that confirmation, thirty-one engine
releases later.

## 2026-09-19 — `ConfigureRouting` reached chat alone; vector and score routed on the defaults, silently

**Symptom.** An operator's routing configuration — `ConfigureRouting(p => p.Retry(Failed, 2))`, the
`LYNTAI_RETRY_*` variables, a per-verdict `Surface` override, `ExemptSoleCandidate = false` — applied to the
text front door and was silently ignored by every factory-built router: vector, score, and any kind an
application closes `IProviderCall<,>` over. A vector backend that failed transiently was never retried,
whatever the operator had configured. Nothing failed and nothing logged; the calls simply routed on
`RoutingPolicy`'s defaults.

**Root cause.** `TextRouter` reads its policy from `LyntaiOptions.Routing` live. `ProviderRouter<,>` takes a
`policy` parameter defaulting to `new RoutingPolicy()`, and `ProviderRouterFactory` never passed one — it
was built (D155) without `LyntaiOptions` in its constructor, so it had nothing to pass. The rule existed on
the text side and was never carried across, the same one-sided shape D155's own entry records for the
bookkeeping.

**Fix.** The factory takes `LyntaiOptions` (optional, trailing) and defaults `For(...)`'s `policy` to
`options?.Routing`; an explicit `policy:` argument still wins, and DI supplies the options. Found by the
2026-09-19 design-closure review's call-shape symmetry pass (`docs/task-archive.md` Part 256).

**Verify.** Driven red first: `The_CONFIGURED_routing_policy_reaches_a_factory_built_router` (a flaky
vector backend heals on the configured retry) and `An_EXPLICIT_policy_still_wins_over_the_configured_one`,
both in `ProviderRouterFactoryTests`. Full suite green with the change.

**Introduced by.** D155's factory (2026-09-18) — one day old; found by review, not by a gate.

## 2026-09-19 — two backends named "onnx" shared one bench, so a failing reranker silenced recalls

**Symptom.** With an embedder and a reranker registered through `AddOnnxProvider` — both defaulting
`Id = "onnx"`, which the registration's own doc suggests distinguishing but nothing enforces — a rate-limited
or failing SCORE backend benched the VECTOR backend for the cooldown window: recalls quietly lost their
semantic channel because a different kind's backend had a bad minute. Two shipped docs
(`ProviderRouterFactory`'s parameter doc and `llm-and-router.md` §Dead-host tracker) claimed the tracker's
keys were domain-prefixed, so a reader checking the claim would have been reassured by prose the code did
not implement.

**Root cause.** `MediaRouter` prefixes its cooldown keys (`generation::`) and `TextRouter`'s bare format is
the historical one — but `ProviderRouter<,>` keyed on the bare configuration/id while sharing the ONE
`DeadHostTracker`, so every kind routed through the generic router shared one bench namespace with every
other. The prefixing rule existed, was documented as universal, and was applied in two of three routers.

**Fix.** `ProviderRouter<,>` takes an optional `cooldownScope`; the factory derives it per closed shape
(`vector::`, `score::`, an app kind's own request-type name), so an application-defined kind gets its own
namespace without telling the factory anything. The two doc claims now describe code that exists. A
duplicate-id guard in `AddProvider` was considered and refused — the TryAdd/BYO-wins pattern makes duplicate
ids transiently legitimate (**D162** records the refusal).

**Verify.** Driven red first: `A_score_failure_never_benches_a_vector_backend_sharing_the_same_id`
(`ProviderRouterFactoryTests`) — a benched `score::onnx` leaves `vector::onnx` asked and answering. Full
suite green with the change.

**Introduced by.** D155's factory (2026-09-18), inheriting D153's bare keys; found by the same review pass.

---

## 2026-09-17 — removing the embedder seam made a BYO backend invisible, and the error told you to use it

**Symptom.** After **D151**, `AddSemanticMemory()` threw for a consumer who had registered their own
embedding backend as an `IModelProvider` — either `services.AddSingleton<IModelProvider>(backend)` before
`AddLyntai`, or `builder.AddProvider(_ => backend)`. The thrown message named that exact route as the
remedy: *"A backend of your own is an IModelProvider declaring that it produces vectors"*. So the library
refused a wiring, and told the consumer to do the thing it had just refused. `AddSemanticMemory`'s own XML
doc made the same promise, and so did D151.

**Root cause.** The pre-D151 guard had TWO conditions — a builder flag (`EmbeddingProviderRegistered`, set
by `AddEmbeddingProvider`) **and** a descriptor scan for a registered `IEmbedder`. Deleting the interface <!-- drift-ok: the fix entry records the pre-D152 spelling -->
removed the type the scan looked for, and the scan went with it instead of being repointed. Only the flag
survived, and nothing but `AddEmbeddingProvider` sets it. Every SHIPPED backend was fine — Model2Vec, Onnx <!-- drift-ok: the fix entry records the pre-D152 spelling -->
and the HTTP provider all funnel through that method — so only bring-your-own broke, which is the half no
shipped test covered.

**Why the test suite was green.** The one test for the route, `An_embedder_registered_by_any_route_...`,
had both its arms rewritten to the same call during the refactor. Two identical arms cannot fail
independently: the second `Assert.NotNull` was guaranteed by the first. The test name still said "by any
route" and its doc still listed three.

**Fix.** `EmbeddingIsWired` restores the second route on the only footing that survives the deletion. A
FACTORY registration cannot be inspected before a provider is built, so the flag remains the statement for
it; an INSTANCE registration needs no statement, because the object is in the descriptor and declares its
own `ProviderCapabilities`. Reading the capability rather than counting providers is what keeps a chat-only
deployment failing fast — a second fact now pins that direction.

**Verify.** Two facts, both driven RED first: the host-instance route threw before the fix and wires after
it, and a host-registered chat-only backend still throws. The two arms of the repaired test are now
genuinely different code paths, and its doc says that if they ever read alike again, one of them is
testing nothing. Full `verify` green with Docker up, 3821 / 3854 / 33.

**Introduced by.** `355221d8` (D151), the same day — found by a review pass, not by a gate.

---

## 2026-09-17 — the release gate had not compiled since the rename campaign, and nothing said so

**Symptom.** `node devtools/dev.mjs consumer-smoke` — the gate whose whole job is proving the PACKAGES work
for a fresh consumer — exited 1 with four compile errors. It had last passed before the D125–D147 renames,
so it had been broken across the largest breaking change in the project's history while `verify` stayed
green on all 24 gates, twice a day.

**Root cause.** The gate writes a consumer app in the library's own public API and compiles it against the
packed nuspecs. That fixture is a CONSUMER, so every sweep that updates call sites has to update it — and
none did: it still constructed `GenerationCandidate` (**D125** replaced it with `ProviderCandidate`), passed <!-- drift-ok: the retired name the fixture held is the defect -->
`AddOllamaProvider(defaultModel:)` (**D132**/**D133** reshaped the registrations to `model:`), and lacked
the `using` for `ProviderKinds` and `ProviderVerdict` after both moved to `Lyntai.Lifecycle` <!-- drift-ok: the record names where the type went AT THE TIME; D154 renamed it after -->
(**D127**/**D136**/**D140**).

**Why nothing caught it.** Three mechanisms all miss `devtools/`: no prose gate scans it, the solution build
never compiles a fixture that exists only as a template string, and `verify` does not run this gate at all —
deliberately, because it is minutes. So the only thing that could have reported it was somebody running it,
which is what "run it before a release" actually means.

**Fix.** The template updated against the shipped API baselines rather than by guessing: `ProviderCandidate`,
`model:`, and `using Lyntai.Lifecycle`. The gate then passes end to end — pack, symbol-package check, <!-- drift-ok: the record names where the type went AT THE TIME; D154 renamed it after -->
restore, build, run.

**Verify.** `consumer-smoke` green, exit 0: 11 packages, 10 symbol packages each carrying a PDB, and the app
restores, compiles and runs. Re-run from a cold scratch feed, so the eviction step proves it compiled
against today's packages rather than a cached copy.

**Introduced by.** The D125–D147 sweeps, 2026-09-15 — the fixture was never in any of their call-site
updates. The reusable half is in `.agents/knowledge/pitfalls.md`: a gate outside the routine run rots like
an unrun test, and reports it at release time.

---

## 2026-09-16 — the retirement roster named a NAMESPACE, so the package it retired stayed listed

**Symptom.** None from the tool, which is the defect. `node devtools/nuget-unlist.mjs` printed
`Lyntai.ExtensionsAi` / `- not published, skipping` and ended `Planned: 0 version(s)… Done.` On nuget.org,
`Lyntai.Providers.ExtensionsAi` holds **30 versions, ten of them still LISTED** (2.0.1–3.1.0) — the package <!-- drift-ok: the PUBLISHED id this entry is about; it is data on a feed, not a name in the tree -->
**D123** folded away, which this array exists to unlist. The id in the array was never published at all.

**Root cause.** **D145** renamed the NAMESPACE `Lyntai.Providers.ExtensionsAi` → `Lyntai.ExtensionsAi` and <!-- drift-ok: as above -->
the sweep rewrote the `RETIRED` entry with everything else, turning a published package id into a namespace
name. The commit message states the opposite in as many words — *"The PACKAGE does not move… only the
namespace moves"* — so the sweep contradicted its own author. This is the THIRD instance: the commit
immediately before it (**D144**) had repaired two of these and written the warning into the file's header.

**Why nothing caught it.** The array is the one part of the roster with no on-disk counterpart, by design
(*"NOTHING on disk remembers them"*), so there is nothing for a rename to disagree with. No prose gate reads
it either: `check-docs` excludes `devtools/` structurally and `check-links`' code tier is `.cs` only.
Measured before concluding that: running every `retiredTerms` pattern over `devtools/**/*.mjs` comments
gives **28 hits, all legitimate** (a registry has to quote what it retires), so widening that gate is
refused — as is widening it to `*.csproj`, which scores **0 hits over 18 files**.

**Fix.** The published id restored. `mustBePublished(id, listed)` makes a `RETIRED` id the feed has never
published an ERROR rather than a skip — true by construction, since the array holds only ids that WERE
published. The tool's body moved into `main()` behind an `import.meta.url` check so the predicate is
importable without the network, which is the pure seam `.claude/rules/repo-mechanics.md` §Dev loop asks for.

**Verify.** Driven RED against the roster as it stood at HEAD: `mustBePublished('Lyntai.ExtensionsAi', null)`
returns `true` under the old array, and the roster fact fails on the missing published id. Five facts in
`devtools/scripts/__tests__/nuget-unlist.test.mjs`, including a positive control so an emptied array cannot
pass. A live dry run then resolves all eight retired ids and reports `Planned: 0` with no error line.

**Introduced by.** `888e0fde` (D145), 2026-09-15 — one commit after the header warning it broke.

---

## 2026-09-16 — a rename sweep collapsed CONTRASTS, in prose, in a sample, in shipped code and in a test

**Symptom.** None visible, which is what let it spread. `docs/DECISIONS.md` **D36** read *"translating
between `ProviderVerdict` and `ProviderVerdict`"* — a decision about a translation, describing a type <!-- tautology-ok: quotes the defect this entry is about -->
translated to itself. Six sentences across `DECISIONS.md`, `CHANGELOG.md`, `pitfalls.md` and a shipped
`Lyntai.Core` comment had the same shape. The README's capability-probe sample shipped
`if (provider is not IModelProvider installation) continue;` against a variable already typed
`IModelProvider`, and `check-samples` compiled it happily. `MediaRouter.StreamAsync` carried the same
test as a live branch with an error message naming a case that could no longer occur, and
`GenerationProviderContract` asserted `Assert.True(provider is IModelProvider)` on an `IModelProvider`
parameter — a contract fact that could not fail.

**Root cause.** **D127** collapsed `ILlmProvider` / `IGenerationProvider` / `IGenerationStreamProvider` <!-- drift-ok: names the three seams D127 retired, which is this entry's subject -->
into one `IModelProvider`, and the sweep replaced every occurrence of the retired names. <!-- drift-ok: continues the sentence above --> Where a sentence
MENTIONED one, the result is correct; where it CONTRASTED two, both sides became the survivor. The type
tests went the same way: a real question became a tautology the compiler cannot object to, because
`x is not T` on a `T` is still meaningful for null.

**Every gate was satisfied by construction.** `check-docs` hunts vocabulary a decision RETIRED and the
retired name was gone; `check-links` resolves member names and the survivor resolves;
`check-api-vocabulary` reads the frozen surface, which never held prose; `check-samples` compiles a sample
and a tautological type test compiles. **`check-docs.mjs`'s own `HISTORICAL` list records this happening in
`docs/2026-07-17-lyntai-design.md` and fixes it by exempting that file** — the incident was filed as *this
file was damaged* rather than *this sweep was damaging*, so the other ten sites were never looked for.

**Fix.** All ten prose and sample sites corrected. The router's dead branch deleted — post-D127 such a
backend inherits `IModelProvider`'s default `StreamAsync(GenerationRequest, …)` and lands in the ordinary <!-- drift-ok: the record names the type AS IT WAS; D154 renamed it after -->
pre-commit failure path carrying its own `NotServed` detail, which is a better message than the branch
gave. `GenerationProviderContract.ServesMediaStream` replaces the vacuous type test: it reads the INTERFACE
MAP and asks whether the concrete type OVERRIDES the default member, which is the question that survived
the collapse. `check-tautology` is the new gate for the prose half.

**The orphaned fixture is the part worth carrying.** `LyingStreamProvider` was built to drive that router
branch. D127 made the branch unreachable, so the fake was used by NOTHING for a release — build green,
suite green, coverage reported. A fixture whose only caller is a branch that stopped existing is invisible
in exactly the way the branch is.

**Verify.** `check-tautology` was driven RED against `git show HEAD:` copies of the six prose files and
reported all six, one line each — synthesized fixtures prove the patterns, the real pre-fix tree proves the
gate. `DeclaredDeliveryIsBackedTests` drives the contract fact both ways: the two streaming fakes pass,
`LyingStreamProvider` fails with the new message, and a backend that declares no Stream is not asked. The
router deletion was checked against the full Generation suite (374 passed, 0 failed) and `check-warnings`.

**Introduced by.** The D127 sweep on 2026-09-15 — one day before, so every site had been wrong since it
landed and none of it had ever been right under the new names.

---

## 2026-09-15 — a cross-encoder refused a multi-label export where nothing was listening

**Symptom.** None visible, which IS the defect. `AddOnnxCrossEncoder` pointed at an NLI-shaped export — <!-- drift-ok: the record names the registration of its day; D157 folded it into AddOnnxProvider -->
three labels per pair rather than one — loads cleanly, and every recall through
`AddMemoryScoringVerification` comes back exactly as the engine ranked it. That is indistinguishable from
having registered no scoring backend at all, and nothing above debug level says otherwise.

**Root cause.** `CrossEncoderLogits.Read` refuses such a head rather than reading column 0, and its own
comment calls that *"safe and LOUD"*. It is loud only for a DIRECT caller. The seam it was built to serve
(**D139**) is `ScoringVerificationPolicy`, which is fail-open by contract: it catches every exception, logs
at `LogDebug` and returns `NoOpinion`. **The refusal was raised into the one consumer designed to swallow
it.** The asymmetry sat inside a single method — `OnnxCrossEncoder` already ran one shape check at <!-- drift-ok: the record names the class of its day; D157 folded it into OnnxProvider -->
composition (an output it cannot name) and left the sibling label-count check to run time.

**Fix.** `CrossEncoderLogits.ShapeProblem` states the rule once, and both `CrossEncoderLogits.Read` and the
new `CrossEncoderLogits.ScoreOutput` ask it — so a graph cannot be refused at one time and accepted at the
other. `OnnxCrossEncoder.FromDirectory` now resolves its output through `ScoreOutput`, against the graph's <!-- drift-ok: the record names the class of its day; D157 folded it into OnnxProvider -->
DECLARED `OutputMetadata`, so a multi-label head throws at composition. A graph declaring a dynamic label
axis (`-1`) states too little to refuse on and is deferred to `Read` and the tensor it really returns.
`ScoringVerificationPolicy` keeps failing open — that is its contract and is pinned separately — but a
`NotSupportedException` now logs at **Warning**, because a backend declaring a kind it does not serve is a
permanent wiring defect and not a transient failure.

**`ScoreOutput` takes the declaration, not the session, and that is the load-bearing half of the fix.** A
check welded to a native `InferenceSession` is one no test can reach, so deleting it leaves the suite green
— the defect this repository records against `OnnxRegistrationTests` (`docs/task-archive.md` Part 226).
Passing the output names plus a shape lookup is the same separation `EmbeddingPooling` and
`CrossEncoderLogits` already make for the same reason.

**Verify.** `CrossEncoderShapeDeclarationTests` — the declared happy path, the multi-label refusal naming
what it read, a dynamic axis DEFERRED rather than rejected, and a theory asserting the declaration check and
`Read` judge four shapes identically. **The composition refusal was mutation-checked**: disabling the
`ShapeProblem` call in `ScoreOutput` failed exactly one test, the multi-label one, and nothing else. The log
level is pinned by a pair — a `NotSupportedException` reaching Warning, with a transient failure asserted
NOT to, so an implementation that warned about everything cannot pass.

**Introduced by.** `c1a62871`, the commit that added the cross-encoder — the refusal and the fail-open
consumer arrived together, so no window existed in which it behaved differently.

---

## 2026-09-15 — a graph engine's vector collections could be forgotten ACROSS a task boundary <!-- keeps: the collision, the U+001F fix and the three-spellings lesson all stand; "one spelling" was too strong, and the MECHANISM below is superseded -->

> **SUPERSEDED the same day, MECHANISM only: the bench reaches that one spelling by a compile-LINK, not by
> `InternalsVisibleTo`.** The correction below is right that a harness asserting against an internal address
> is a spelling of it, and right that the locomo control had to call the owner. What it reached for was too
> big: `Lyntai.Core` is published and NOT strong-named, so an `InternalsVisibleTo` is matched on assembly
> NAME alone, ships inside the nupkg, and hands every internal in Core to anything built under that name —
> bought for two static string methods.
> <br>**The bench now links `MemoryVectorCollection.cs` as a source file** (`<Compile Include=… Link=…>`),
> which the same csproj already did three times over for exactly this reason. It is the SAME source, so the
> one-spelling guarantee is unchanged; only the door is gone. `Lyntai.Tests` keeps its grant — it has to
> reach what it gates, and that trade is worth making once. Found by the Part 221 review
> (`docs/task-archive.md` Part 225).

> **CORRECTED the same day: there was a FOURTH spelling, and it was outside `src/`.** The
> `memory-locomo --retrieval` semantic CONTROL composed `locomo|{conv}|session` by hand and prefix-swept
> `locomo|{conv}|`. After the fix it matched nothing and printed
> *"collections=0 [] vectors=0 of 369 turns; semantic top-20 returned 0"* over a store holding all 369 —
> **a false zero, and one that reads as a dead retrieval channel rather than as a stale probe.** It is the
> more dangerous direction than the bug it was watching for: the control exists to prove semantic seeding
> runs, and it now disproved it. Caught only because a cross-encoder measurement needed that arm as its
> base (`docs/task-archive.md` Part 215).
> <br>**Why the tests could not catch it.** `MemoryVectorCollectionTests` asserts write-side/read-side
> agreement inside `Lyntai.Core`, and the bench is neither side — it is a third party asserting against an
> internal address, and nothing gated it because `bench/` has no API surface to gate.
> <br>**Fix.** `Lyntai.Core` now grants `InternalsVisibleTo` to `Lyntai.Benchmarks`, and the control calls
> `MemoryVectorCollection.For` / `PrefixFor` like everything else — so the owner really is the only
> spelling. The control now reads `collections=1 … vectors=369 of 369 turns; semantic top-20 returned 20`.
> <br>**The lesson below gets stronger, not weaker.** Grepping for the SHAPE rather than the helper's name
> is right and still would not have found this one, because the shape search was run over `src/`. **A
> harness that asserts against an internal address is a spelling of it**, and the search has to cover
> every tree that can compose one.

**Symptom.** `GraphMemoryEngine` addressed a similarity-index collection as `{engine}|{taskKey}|{scope}`.
Because `|` is an ordinary character a caller may put in either component, two different triples composed to
ONE address: engine `E` + task `a` + scope `b|c` and engine `E` + task `a|b` + scope `c` both give
`E|a|b|c`. Forgetting either task erased the other's enrichment vectors, and `SemanticSeedSource`'s
unscoped path — which prefix-swept `{engine}|{taskKey}|` — could read a neighbouring task's collections. A
task boundary is the one thing `docs/memory.md` §7 holds absolute (**D92**), and nothing validated either
component for the separator.

**Root cause.** Two independent mistakes that only bite together. The separator was PRINTABLE, so composed
addresses are ambiguous; and the address was spelled in THREE places — the engine's `VectorCollection`
helper, the seed source's own copy, and an inline interpolation on the engine's similarity-SEARCH path —
so no side could be fixed without another silently disagreeing. The engine's own doc named that hazard
(*"two spellings of one address is how a removal quietly misses the collection a write created"*) while
carrying a second spelling next door and a third inside itself.

**The third spelling was missed on the first pass and found by the tests**, which is the detail worth
carrying: grepping for calls to the helper (`VectorCollection(`) finds every site that USES the owner and
none that bypasses it, and the bypassing one is the only kind that can drift. The search that finds it is
for the SHAPE — an interpolation composing the address — not for the helper's name.

**The repository had already solved this TWICE elsewhere.** `MemoryContentId.For` length-frames its
components (`{len}:{value}`) with a comment naming the same collision, and `SemanticMemory` has used U+001F since it shipped, with
the reason in a comment: *"so ("ab","c") and ("a","bc") can't collide onto one collection."* The graph
engine, written later, did not inherit it. A convention that lives in one implementation's comment is not a
convention.

**Fix.** `MemoryVectorCollection` (internal, `Lyntai.Core/Memory/`) now owns the address for both sides:
`For(engine, taskKey, scope)` and `PrefixFor(engine, taskKey)`, separated by U+001F. The engine's
`VectorCollection` and the seed source's `Collection`/prefix all delegate to it, so there is one spelling
and an unambiguous one. Validating keys was considered and rejected: it moves a silent corruption to a
runtime throw on data a caller may already hold, where an unambiguous separator makes the collision
unrepresentable instead.

**Verify.** `MemoryVectorCollectionTests` — a theory over three ambiguous triples, the prefix's
non-reach into a neighbouring task, write-side/read-side agreement, and a behavioural test that remembers
into both colliding triples, forgets one, and asserts the other keeps its vectors. **All three of the
collision tests were confirmed to FAIL with the separator temporarily set back to `|`**, which is the only
evidence that they test the defect rather than the fix.

**Introduced by.** The graph engine's enrichment write path, at its introduction — the address has had this
shape since the vector collections existed. Persisted vectors written under the old address are orphaned by
the change rather than migrated, so a deployment re-indexes; enrichment rebuilds them on the next write.

---

## 2026-09-14 — the static embedder's tokenizer silently DELETED text: newlines, `$ ^ + = | < >`, and every emoji
 <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
**Symptom.** `StaticEmbedder` tokenized through `Microsoft.ML.Tokenizers`' `BertTokenizer`, which departs <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
from the reference BERT pipeline in four ways — and every one of them LOSES text rather than mis-splitting
it, so the vector is finite, plausible and wrong:

1. **`\t`, `\n`, `\r` do not separate words.** `"alpha\nbeta"` is one unmatchable token, so it embeds as a
   single `[UNK]`. Any multi-line document, memory entry or conversation turn is affected at every break.
2. **ASCII symbols are dropped entirely.** `$ ^ + = | < >` each have their own vocabulary row and each
   vanished — so a price, a comparison, and a URL's query string lose characters the model was trained on.
3. **An unmatchable symbol is dropped rather than `[UNK]`.** An emoji produced no token at all, silently
   shortening the mean rather than contributing the row the table has an opinion about.
4. **Accents were not stripped**, though every BERT `tokenizer_config.json` declares `strip_accents: null`,
   which the reference reads as *follow `do_lower_case`* — on. `"café"` was `[UNK]` instead of `cafe`.

**Root cause.** (1)–(3) are one mistake: the reference's `_is_punctuation` tests the ASCII ranges 33-47,
58-64, 91-96 and 123-126 **and then** the Unicode `P*` categories, precisely because `$ ^ + = | < >` are
Unicode *symbols* (Sc/Sk/Sm) rather than punctuation. Testing only the categories fails to split on them,
and the characters are then neither matched nor emitted. (4) is a plain default disagreement — the library
leaves accents on; the model's own config asks for them off.

**A fifth hazard that was not a defect, but was one edit away.** `BertTokenizer` shadows `EncodeToIds` with <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
a `new` method that adds `[CLS]`/`[SEP]`; the base does not. `StaticEmbedder` held the field as `Tokenizer`, <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
so it got the base one — correct for a `model2vec` table, and correct **by the declared type of a private
field**. Narrowing that field to `BertTokenizer`, which reads as a safe tidy-up, would have folded two rows
into every vector (`.agents/knowledge/pitfalls.md`).

**Fix.** The tokenizer is owned: `WordPieceTokenizer` implements the reference pipeline, and
`TokenizerRules` reads `do_lower_case` / `strip_accents` / `tokenize_chinese_chars` / `unk_token` from the
model's own `tokenizer_config.json` rather than defaulting them — the same stance `NormalizeFromConfig`
already took for `normalize`. This was reached while pricing the dependency for **D122**, not while
hunting a bug.

**Verify.** 15 new tests. The load-bearing one asserts id-for-id equality against
`Microsoft.ML.Tokenizers` — now a TEST-only reference — over a corpus built to hit the rules
implementations disagree on, and again over a **real 29,528-row pruned vocabulary** behind
`LYNTAI_STATIC_MODEL_DIR`; both are exact. The four corrections are pinned by a test that asserts the OLD
answer as well as the new, so if the library is ever fixed upstream the exclusion fails rather than rots.
`StaticEmbedderLiveTests` still passes against a real `potion-base-8M`.

**Introduced by.** **D121**, the commit that shipped the static embedder (2026-09-13) — the defect shipped
with the feature and was never released.

---

## 2026-09-12 — three fail-open contracts were false for the BYO implementations they were written to protect

**Symptom.** `ScoringService`, `MemoryPromptComposer` and `PromptRegistry` each promise fail-open in their
shipped XML docs — *"skips null/faulted results"*, *"Never throws — an outage in either source yields
whatever the other returned"*, *"a store outage → the default"* — and each guarded its handler with a bare
`catch (OperationCanceledException) { throw; }`. A BYO scorer, embedder, memory store or key-value store
that imposes its OWN deadline raises that exact type, so its timeout propagated out instead of degrading.
Worst of the five sites is `ScoringService`'s per-scorer loop: `results` is a method-local, so one scorer's
deadline discarded every score already computed.

**Root cause.** A component's own timeout and the caller's cancellation are the same exception type and can
only be told apart by asking whose token is cancelled. `Lyntai.Memory` was swept for exactly this on
2026-09-09 (`docs/task-archive.md` Parts 173–174) and the pattern it settled on —
`catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }` above the fail-open arm —
is used at a dozen sites there. Cortex and Prompts were never swept; that sweep's own closing note names
only the SWALLOWING (`{ return; }`) shape as surviving outside memory, which is true and is a different
shape from this one.

**Fix.** The memory pattern applied verbatim at all five sites. `Winner`-style behaviour is unchanged for a
caller who never cancels; what changes is that a component's own deadline now degrades as documented.

**Scope, measured rather than assumed.** The tree holds **27** bare rethrows of this shape outside
`Lyntai.Memory`; **5** are fixed here and the other 22 are deliberately left, because reachability is the
test rather than the text. Those sit in `Lyntai.Generation` (which reports a verdict rather than promising
fail-open) and in the SQLite/Postgres stores, where the wrapped component is the database driver: SQLite
sets `DefaultTimeout = 30` and surfaces it as `SqliteException`, Npgsql as `NpgsqlException` /
`TimeoutException` — **neither is an `OperationCanceledException`**, so the fail-open arm already catches
them and the rethrow is unreachable. The five fixed are precisely the ones wrapping a **BYO seam**, where a
consumer's own `CancellationTokenSource` genuinely produces this type.

**Verify.** Nine new tests, 33/33 across the three suites. Each class gets the same pair — a component's
own timeout degrades, AND the caller's cancellation still propagates — because without the second half
"swallow every `OperationCanceledException`" would pass the first. Full `verify` green with Docker up.

**Introduced by.** Each site as written; found by the generic-solution audit, not by a failure. Nothing
regressed — the promise was never true for a BYO implementation.

---

## 2026-09-12 — a malformed embedding element became a silent ZERO, and a zero is a legitimate component
 <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
**Symptom.** `HttpEmbedder.ToFloats` <!-- link-ok: the PRE-RENAME name, which this entry exists to describe; the fix renamed it to TryToFloats --> read every element as <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
`n.ValueKind == JsonValueKind.Number ? (float)n.GetDouble() : 0f`. A JSON `null`, a number sent as a
string, or an object in an `embedding` array therefore became `0f` — indistinguishable from a real zero
component — and the result was a plausible, wrong vector that got stored, indexed and compared by cosine
with nothing anywhere reporting it. The only upstream guard checked the CONTAINER
(`emb.ValueKind == Array`) and the batch guard checked the COUNT of vectors, never their contents.

**Root cause.** A tolerant parse in the one place tolerance cannot be detected. Everywhere else this file
fails loudly — a non-2xx throws, a malformed body throws, a vector-count mismatch throws, and the type's
own XML doc promises `InvalidOperationException` for "the response was malformed" — so the element loop was
the single silent path in an otherwise strict reader. A wrong vector has no symptom at the seam: it is the
right length, the right dimension, and it ranks.

**Fix.** `TryToFloats` returns null when any element is not a number, or is not FINITE — a large enough
magnitude overflows float32 to Infinity and poisons every cosine it touches. All three shapes route that
null into the failure the caller already had (`?? throw new InvalidOperationException("malformed or empty
embeddings response")`), so this is not new behaviour but the documented behaviour finally reached. A bad
element fails the WHOLE response rather than dropping one vector, because dropping one would trip the count
check instead and report an arity problem pointing away from the real defect.

**Verify.** Five new tests, 22/22 in `HttpEmbedderTests`. The load-bearing one is the positive control —
*a legitimate ZERO is still a perfectly good component* — because the obvious over-correction is to reject
`0f`, which is common in a real embedding and was exactly what the old coercion produced. Full `verify`
green, 22/22 gates, with Docker up.

**Introduced by.** Present since the embedder was written; found by the generic-solution audit rather than
by a failure, which is the point — this class of defect produces no symptom to notice.

---

## 2026-09-12 — a judge that never answered reported a substantive TIE, and nothing typed said otherwise

**Symptom.** `LlmPairwiseComparer` returned `PairwiseWinner.Tie` in three unrelated situations: the model
answered *"tie"*, the model did not answer at all (`Verdict != Ok`, a refusal, an unparseable reply), and a
two-pass position-bias run whose passes contradicted each other. `PairwiseResult.Winner` was the only typed
channel, so a consumer could not tell a judge being DOWN from a judge saying *neither is better* — a model
outage read as an evaluation result. The only difference was the prose `Reason`, which is `string?` with no
contract and nothing a caller can branch on.

**Root cause.** The seam was written with one output channel where it needed two, and the library already
knew that: `MemoryVerification.Judged` exists one subsystem over for exactly this, and its own doc says
collapsing *"the verifier could not decide"* into *"nothing was relevant"* is the defect to avoid. The
pairwise seam simply never got the same treatment. Found by an audit for places the library behaves like a
wrapper for one model rather than a generic solution — a seam that cannot report that its model failed is
one of those, because the failure becomes indistinguishable from a result.

**Fix.** `PairwiseResult` gains `Judged` (default `true`) and a `NoOpinion(reason)` factory, mirroring
`MemoryVerification`. `Judged` means **the model produced a usable answer** — not that the answer was
decisive — so a genuine *"tie"* and a self-contradicting two-pass run are both `true`, and only the absence
of a usable answer is `false`. A pass that produced nothing now POISONS the combined two-pass result, which
the original could not express: it would otherwise report a confident verdict built on one real answer and
one failure. `Winner` is unchanged in every case, so a caller that ignores `Judged` behaves exactly as
before.

It is an init-only property rather than a positional parameter deliberately: a positional one changes the
record's constructor AND `Deconstruct` arity, which the frozen surface (**D70**) does not allow. Both API
baseline diffs are purely additive.

**Verify.** Six new tests, 10/10 in `PairwiseComparerTests`, and the one that matters is the positive
control — *a judge that genuinely answers TIE is still judged* — without which an implementation reporting
`Judged = false` for every `Tie` would pass everything else. Full `verify` green, 22/22 gates.

**Introduced by.** `456047f` (judge calibration helpers, v0.4), which shipped the seam with a single output
channel. Nothing regressed since; the defect is as old as the type.

---

## 2026-09-11 — a bench printed a HARDCODED caveat about its own output, and it was wrong in both directions

**Symptom.** `memory-locomo --verdict` printed *"'judge-graded' is generous by roughly 12 points"* under its
own results table, on every run, regardless of what that table said. At `--n 300` the measured gap was
**26.7 / 27.8 / 26.5 points** across the three arms — about 15 points off. On the bring-up run the gap ran
the OTHER way, judge-graded BELOW token-F1, so the sentence was not merely stale but directionally wrong.

**Root cause.** The number was a string literal in `PrintVerdictBound`, written from one early observation
and never connected to the arms printed three lines above it. A literal in an explanatory note reads exactly
like a derived one, and a caveat is the last line anybody re-checks against the table it explains — so it
rots invisibly while the table beside it moves. Nothing could catch it: `check-counts` gates counted claims
in maintained PROSE and this is a bench's stdout, `check-measurements` reads the record rather than the
harness, and the run's own exit code is 0 either way.

**Fix.** The caveat now DERIVES everything it asserts from the rows it has just printed: the per-arm gap,
its spread across arms, and the largest paired arm difference it is judged against. The load-bearing half of
the sentence is kept — the bias is COMMON-MODE, which is the only reason the column is reported beside
token-F1 rather than instead of it — but it is now stated as a computed comparison (*"the gap VARIES x
points against a largest arm difference of y"*) with the note that a spread comparable to those differences
would mean the opposite. A derived number cannot be wrong in either direction.

**Verify.** `build` clean. Not re-run: the n = 300 sweep is a ~50-minute contended-model run and this
changes only a report line, so the arithmetic was checked against the recorded table instead — the three
gaps and the 1.3-point spread follow from the arms in
`devtools/_verdict/run-verdict-n300-2026-09-11.txt` <!-- link-ok: gitignored raw sweep output, named as provenance -->,
and the 3.5-point reference is that file's own `partition − base` mean of −0.0346. **That file predates this
fix and still shows the literal**: every other number in it stands, and only that one caveat line does not,
which `docs/memory-measurements.md` §5 states where the figures are published.

**Introduced by.** `01b9889` (2026-09-11, the paired bound for the verdict study), the same commit that
added the table the caveat describes.

---

## 2026-09-11 — a burst-1 rate limiter test on the REAL clock, flaking only under `verify`'s own load

**Symptom.** Two `GenerationGovernanceTests` (the hosted-image and TTS-stream rate-limit cases) failed
intermittently under a full `verify` run and passed every time in isolation — the same "invisible to a
standalone run that starts clean" shape as Part 99's watched flake below, but a DIFFERENT cause: this is two
tests, not nine, and neither spawns a process or resolves a PATH entry. **This is NOT Part 99's watched
flake** (`TASKS.md` Part 99) — that one is nine `ProcessRunner`/CLI-provider tests failing together from one
cached-failed-lookup cause. Conflating the two would dilute the only refutable claim Part 99's item has:
recurrence of exactly those nine names, from that one mechanism.

**Root cause.** Both tests built a `TokenBucketRateLimiter` with `RateLimitOptions { PermitsPerSecond = 1,
Burst = 1 }` on the REAL clock, then asserted the second of two immediately-awaited calls was refused. A
burst-1 bucket refills at 1 permit/second, so the assertion only holds if the gap between the two `await`s
stays under a second — true in isolation, not guaranteed once `verify` has run `test-devtools`, `build` and
nine gates ahead of the test step and the machine is under load. A stall of a second or more between the two
calls refills the bucket and wrongly admits the second one.

**Fix.** Both sites now inject a fixed clock instead of the real one — `TokenBucketRateLimiter` already
accepts an optional `Func<DateTimeOffset>? clock`, so this is a one-line change per site, matching
`RateLimitTests`' own pattern (`FrozenNow`, a constant `DateTimeOffset`).

**Verify.** The subsequent full `verify` ran clean.

**Introduced by.** `86ee606` (2026-08-04, GEN5 governance/telemetry), which built both tests on the real
clock; fixed the same day `verify` first surfaced the flake, in `93689ca`.

---

## 2026-09-09 — the fail-open chain: 16 more sites, and the contracts that stated the false premise

**Symptom.** None observed, and that is the entry's own point. This closes the item the entry below opened:
16 bare `catch (OperationCanceledException) { throw; }` sites remained in `Lyntai.Core/Memory`, filed as
needing individual answers because "cancellation semantics differ" between them.

**Root cause.** They did not differ. Every one of the 16 sits above a handler making the SAME promise —
"must not sink the blend", "returning nothing", "the entry is stored unlinked", "a broken custom store must
not sink the caller's prompt" — and every one wraps a **BYO interface** (`IMemoryGraphStore`, `IMemoryStore`,
`ICuratedMemoryStore`, `ISemanticMemory`, `IEmbedder`, `IVectorStore`, `IMemoryEngine`), any of which a
consumer may implement over HTTP. The driver question that framing invited — what Npgsql and
Microsoft.Data.Sqlite throw on a command timeout — turned out to be **irrelevant here**: `Lyntai.Core`
references neither, and both are reachable only from the adapter packages.

**And the handlers NEST, which is why a per-site answer was the wrong shape.** One timeout from a BYO
embedder passes through `SemanticSeedSource` → `GraphMemoryEngine.GatherAsync` (no catch of its own) →
`GraphMemoryEngine.RecallAsync` → `CompositeMemoryEngine` → `MemoryWalk`/`MemoryComposition`. A bare rethrow
at any link breaks the promise of every link above it, so fixing a subset buys nothing.

**Fix.** The filter at 15 sites. The sixteenth — `CollectSignals` — has its catch **deleted** instead:
`IMemorySaliencePolicy.Signals` is synchronous and takes no token, the method has no `ct` to test, and
nothing there can be relaying a caller's cancel.
<br>**Four seam CONTRACTS said the false premise and were corrected with the code**, because fixing one
without the other ships a doc that contradicts the behaviour and no gate can see it. `IMemoryEngine` said
*"Only `OperationCanceledException` propagates, because cancellation belongs to the caller"*;
`IMemorySeedSource` said *"Cancellation … is always propagated"* one sentence after *"it must not throw for
a transient fault"* — which an `HttpClient` timeout is both of. Each now states the TEST
(`ct.IsCancellationRequested`) rather than the type.

**Verify.** `MemoryFailOpenCancellationTests` — 17 facts, one per fixed path plus an end-to-end chain test
and five caller-cancel controls. **Mutation-tested twice**: against the unfixed tree 12 of 17 fail and only
the 5 controls pass. The first probe caught a **vacuous** test of its own — the subject-index fact passed
either way, because with no annotator registered the engine has no subjects and never calls
`RecordSubjectsAsync`. `verify` green. `Lyntai.Core/Memory` now holds 21 of these catches, 20 guarded and
**0** bare.

**Out of scope and filed, not swept:** `JobRunner`'s heartbeat loop has the same shape
(`catch (OperationCanceledException) { return; }` over `_store.HeartbeatSlotsAsync`), where per **D73** a
lost heartbeat is a lost cross-process job slot. Different subsystem, different promise, its own answer.

---

## 2026-09-09 — the same defect in three more places, and a control that could not fail <!-- keeps: the three sites, the fix, and the caller-cancel control that PASSED under the wrong repair; NOT the census or the "two remaining candidates" filing -->

> **PARTLY SUPERSEDED — the census and the filing below were closed by the entry above, the same day.**
> <br>**KEEPS — and it is the reusable half:** both seams' caller-cancel twins, the controls that exist to
> stop the wrong repair, **passed under the wrong repair**. A control that cannot fail is worth nothing,
> and neither one could until it was made to MARK the exception the seam throws and assert on the marker.
> <br>**DOES NOT KEEP — the census** (`5` guarded, `16` bare) and **"two remaining candidates are recorded
> in `TASKS.md` rather than swept"**. The entry above swept all 16, having found the premise that filed
> them — that their cancellation semantics differ — was false. The census is now 21 catches, 20 guarded,
> **0** bare.

**Symptom.** None observed. This is the entry below's own open question, answered by asking rather than
waiting: it closed by fixing `GraphMemoryEngine.VerifyAsync` and filing whether the ANNOTATION seam — the
other opt-in model-in-the-loop policy, and the other one documented fail-open — had the same defect.

**Root cause.** It did, and so did two more. Three sites carried `catch (OperationCanceledException)
{ throw; }` ahead of a fail-open handler: `LlmMemoryAnnotationPolicy.AnnotateAsync`
("**Fail-open, always**" in its own type doc), `GraphMemoryEngine.AnnotateAsync` (BEST-EFFORT: "the write
proceeds exactly as it would have"), and — not named in the filing — **`LlmMemoryVerificationPolicy.VerifyAsync`
itself**, which the entry below did not touch because the engine's outer catch masks it on the shipped
path. It is reachable for a BYO engine or a direct caller, and it is a written promise the type does not
keep. The write path is the worse half: annotation runs BEFORE `store.UpsertAsync`, so a slow annotator
lost the FACT, not merely its subject edges.

**Fix.** `catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }` at all three,
and the promise moved to where every implementation is held to it: `MemoryAnnotationPolicyContract` and
`MemoryVerificationPolicyContract` each gained "a policy timing out on its own yields no opinion", driven
by a `TimingOutClient` that throws what `HttpClient` throws while the caller's token stays uncancelled.

**The second defect was in the first fix's own test, and it is the reusable half.** Both seams' caller-cancel
twins — the controls that stop the wrong repair, "swallow every cancellation" — **passed under the wrong
repair**. `RecallAsync` checks the token before anything else, so a pre-cancelled token never reaches the
verifier; on the write path the annotator's exception was swallowed, the write continued, and
`store.UpsertAsync` (outside every `try`) threw its own `OperationCanceledException`. Both now MARK the
exception the seam throws and assert on the marker, and the verification twin cancels MID-CALL because a
pre-cancelled token cannot reach it at all.

**Verify.** Four new tests fail on the old catches and pass on the new ones; both rewritten caller-cancel
twins were **mutation-tested** — with the guard deleted they go red, which the versions they replace did
not. Census, run rather than assumed: `Lyntai.Core/Memory` holds 21 of these catches, **5** guarded
and **16** bare, <!-- count-ok: the census AS OF THIS FIX; the entry above closed the 16 --> the bare ones wrapping store work, an embedder, or a whole recall. Two remaining
candidates are recorded in `TASKS.md` rather than swept, because a sweeping edit is what the filing warned
against. **The guarded idiom was not new**: `SemanticMemory.cs:50` has carried it over an embedder since
2026-07-18 (`8a2cde6`), so what this fixed was unevenness, not a missing technique.

---

## 2026-09-09 — a fail-open seam failed CLOSED on the one failure a model-backed policy actually has <!-- keeps: the symptom, root cause and fix — the only statement of them anywhere; NOT the "both tests fail" claim, the "20 other sites" census, or the open question at the foot -->

> **PARTLY SUPERSEDED — two claims below are wrong, and this entry is still not skippable.** Corrected the
> same day by the two entries above rather than left to be inherited.
> <br>**KEEPS — and it lives only here:** the symptom, the root cause and the fix. An `HttpClient` timeout
> arrives as `TaskCanceledException`, which **is** an `OperationCanceledException`, so a fail-open seam
> that rethrows the base type fails closed on exactly the failure a model-backed policy has.
> <br>**DOES NOT KEEP — *"Both tests fail on the old catch"*, which is FALSE of the second.**
> `A_CALLER_cancelling_still_propagates` passed under the old catch and under the wrong fix alike, because
> `RecallAsync` checks the token before the verifier is ever reached. It has since been rewritten to
> discriminate, and mutation-tested.
> <br>**DOES NOT KEEP — *"20 other sites"*, which is 19.** The census counts 21 in all, and one of the 20
> (`SemanticMemory.cs:50`) already carried the filter, having done so since 2026-07-18 (`8a2cde6`).
> <br>**The open question at the foot is ANSWERED:** yes, the annotation seam had the same defect, in two
> more places — and the remaining bare sites were swept by the newest entry, which found their "cancellation
> semantics differ" premise was false.

**Symptom.** A `memory-longmemeval --haystack --trigger` run died ~40 minutes in, after ingesting 34,242
turns, with `TaskCanceledException: The request was canceled due to the configured HttpClient.Timeout of 300
seconds elapsing`, thrown from a judge call and propagating all the way out of
`GraphMemoryEngine.RecallAsync`. The recall did not degrade — it failed, and took the run with it.

**Root cause.** `GraphMemoryEngine.VerifyAsync` is documented fail-open and catches everything, returning
`MemoryVerification.NoOpinion` and logging: *"memory verification failed; reinforcing what was returned"*.
But it rethrows `OperationCanceledException` FIRST, which is correct for a caller's cancellation — and an
`HttpClient` timeout surfaces as `TaskCanceledException`, **which is an `OperationCanceledException`**. So
the two are indistinguishable at the catch site, and the seam failed closed on precisely the failure a
model-backed policy is most likely to have: a slow model. A verifier is opt-in and defaults to none, which
is why this survived — the shipped path never registers one.

**Fix.** `catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }` — rethrow only
when the CALLER actually cancelled; anything else falls through to the fail-open handler. Both halves are
pinned, because the wrong fix here is to swallow every cancellation, which would make a cancelled recall
look like a successful one: `MemoryVerificationTimeoutTests` asserts that a timing-out verifier still
returns items AND that a cancelled caller still gets an `OperationCanceledException`.

**Verify.** Both tests fail on the old catch and pass on the new one; <!-- both this sentence and the count below are corrected at this entry's HEAD --> `verify` green. **The same idiom
appears at 20 other sites in `Lyntai.Core/Memory`** <!-- count-ok: the figure AS CLAIMED here; it is 19, corrected at this entry's HEAD --> and was deliberately NOT changed in this fix: the
evidence is for the verification seam, and the store-facing sites wrap work whose cancellation semantics
are different. Whether the annotation seam — the other opt-in model-in-the-loop policy, and the other one
documented fail-open — has the same defect is an open question, filed rather than assumed.

---

## 2026-09-02 — the LoCoMo oracle arm could not run at full sample, and a 200-question ceiling hid it

**Symptom.** `node devtools/dev.mjs memory-locomo --retrieval --n 1540` dies partway through the eighth
conversation with `System.ArgumentException: An item with the same key has already been added. Key: What are
the names of Jolene's snakes?`, thrown from `Ladder()` while building the `+forget0+oracle` arm. Nothing was
wrong with the engine; the harness could not construct one of its own arms. The wrapper reported `EXIT=0`
because the shell line ended in an `echo` — the lying-exit-code shape `.claude/rules/windows-machine.md`
records — so the crash had to be read out of the output file rather than the status.

**Root cause.** `EvidenceOracleVerifier` was constructed as
`mine.ToDictionary(q => q.Text, q => q.Evidence.ToHashSet())` (introduced with the verdict arms in
`47de408`), which assumes question text is unique within a conversation. It is not: **LoCoMo repeats 11 QA
rows verbatim inside `conv-48`** — measured, not inferred — every one category 4, and every pair
byte-identical in both evidence and gold. Text is nevertheless the only key available, because
`MemoryVerificationRequest` carries the query and nothing else.

**The reason it survived four months of use is the interesting half.** Every retrieval ladder on record ran
`--n 200`, and the stratified sample never drew both copies of any duplicate. So the arm whose 77.5% ceiling
is quoted in the backlog, `docs/memory-measurements.md` §5 and `docs/task-archive.md` Part 235's framing had
**never been run at full sample and could not be** — a defect reachable only at a size nobody had used. The
QA path carries the same assumption and is silent about it: `recalled[(arm, q.Text)] = …` OVERWRITES where
`ToDictionary` throws, which is why the n = 1,540 QA run earlier the same day completed normally. That
silence is benign only because the duplicates are exact.

**Fix.** `EvidenceByQuery(questions, convId)` groups by text and unions the evidence. The union is the
honest resolution rather than first-wins: two questions sharing one text are indistinguishable to a judge
shown only that text, so their combined evidence is the ceiling a perfect one could reach. Because the
duplicates are exact here it changes no score — and rather than leave that as a measured assumption that can
rot, the helper WARNS when duplicated texts declare different evidence, naming the conversation and calling
the oracle generous to those questions.

**Verify.** The full run completes: 1,540 of 1,540 questions, all ten conversations, `conv-48`'s 191
questions probed, 9,611.4s, and **the divergence warning did not fire**, which is the fix's own control
reporting that the duplicates are identical. The oracle is demonstrably firing rather than silently
inert — 65.6% multi-hop against `+forget0`'s 51.4% — so the arm was not repaired into a no-op. Table:
`docs/memory-measurements.md` §5.

## 2026-08-30 — `memory-salience`'s OFF arm was never off, so its whole table measured one consumer

**Symptom.** `node devtools/dev.mjs memory-salience` (and both its ladders) reports a paired difference
against an arm labelled `SalienceOff`. Nothing failed, every control was green, and the tables have been
quoted in the measurement record (now `docs/archive/memory-measurements-retired.md`, `salience-consumers-retention-only`) and cited by `docs/task-archive.md` Part 216 since 2026-08-28. The defect surfaced only
when the `--novelty` ladder was widened from two corpus shapes to six on 2026-08-30: the `NW0` arm — which
provably emits no salience at all, `0/51330` writes judged and 0 distinct values — came back
**significantly worse** than `SalienceOff` on `high-reuse` (+0.0401 [0.0145, 0.0656]) and `high-noise`
(+0.0493 [0.0280, 0.0707]). Two arms that both emit nothing cannot differ by more than the entire spread of
the arms they were being used to rank.

**Root cause.** The off arm passed `saliencePolicies: null`, and
`GraphMemoryEngine.NormalizeSaliencePolicies` substitutes a fresh shipped `StructuralSaliencePolicy` for a
null OR empty collection — the deliberate "empty does NOT mean off" contract, which `docs/task-archive.md` Part 216
states in as many words ("registering an empty collection does NOT — that takes the shipped default"). So
the off arm judged every write at the shipped `NoveltyWeight = 1.5` and wrote the salience signal that store
admission reads. What actually differed between the arms was the **retention policy alone**, with salience's
admission consumer ON in both — while the sweep's own preamble, its class doc and `docs/memory.md` all
describe it as measuring "retention and store admission, the two consumers that actually ship ON".
Wrong from this sweep's first run; never a regression.

**This is the second time the trap bit, and the first time is why `NeutralSaliencePolicy` exists.**
`MemorySalienceInversionTests` records it: *"The first three-arm run here asserted the control judged nothing
salient and got 255 — the 'control' was a second copy of the treatment"*, and concludes that a trap costing a
measurement its control belongs fixed in the library. By 2026-08-30 the rule was written in four places —
that type, the test `An_empty_policy_collection_leaves_salience_ON_and_only_the_neutral_policy_turns_it_off`,
`docs/task-archive.md` Part 216 verbatim, and two sibling sweeps that build their off arm correctly
(`MemoryEnrichmentSweep`, `MemoryImportanceSweep`) — and a harness written after all of them still got it
wrong. **What differed was the control, not the knowledge:** the test tier reports `SalientWrites` per arm
and asserts the control's is zero, so it caught its version in one run; the sweep counted salient writes on
treatment arms only, so its off arm contributed no row and nothing could be non-zero.

**Fix.** The off arm registers `NeutralSaliencePolicy` explicitly, and EVERY arm — off included — is wrapped
in the counting double, so "salient" and "distinct" mean the same thing in every row of the controls
(`bench/Lyntai.Benchmarks/MemorySalienceSweep.cs`). The ladder additionally re-pairs each rung against its
TIED rung rather than against off, because holding registration constant is the contrast a ladder claims to
draw; both contrasts print, since the vs-off table is where a confound of this kind is visible at all.

**Verify.** A positive control that throws: the off arm must have been **consulted** (`Judged > 0`) AND have
declined every write (`Salient == 0`). Asserting `Salient == 0` alone would pass on an arm that was never
asked — which is precisely the shape that shipped, since the old off arm was not wrapped and contributed no
row at all. The figures in `docs/archive/memory-measurements-retired.md` (`salience-consumers-retention-only`) taken through the old arm are marked rather than deleted;
they measure retention, which is a real quantity, just not the one they are labelled with.

## 2026-08-30 — ComfyUI promised the router it took inputs, then dropped them

**Symptom.** Hand `ComfyUiProvider` a `GenerationRequest` carrying a `GenerationInput` — a chained first <!-- drift-ok: the record names the types AS THEY WERE; D154 renamed them after -->
frame, an init image — and the render runs as if you had passed none. No error, no warning, nothing in the
result saying the image was discarded. The graph executes exactly as authored, so the output comes back
plausible and is simply not what was asked for. Found while surveying whether a 3D stage could feed the
video backends (`docs/task-archive.md` Part 124), not from a report.

**Root cause.** The backend declared `SupportsInputs = true` and never read `request.Inputs` — the
identifier occurred exactly once in the file, in the declaration. **The flag is not advisory:**
`GenerationCapabilities.Supports` uses it as an ADMISSION filter <!-- drift-ok: a dated entry naming the type AS IT WAS; D125 renamed it afterwards -->
(`if (request.Inputs.Count > 0 && !SupportsInputs) return false;`), so declaring it is a promise to the
router that this backend consumes inputs, and the router acts on it by SELECTING this backend for
input-carrying work. The submit path substitutes the prompt into the graph and posts it; there is no
branch that could have consumed an input, because a ComfyUI init image is a node the caller authored and
the platform cannot know which node that is. Introduced by `a0efbe6` (2026-08-04), the commit that added
the backend — never a regression, wrong from the first line.

`FalQueueProvider` had the same defect on its own side and fixed it, leaving the reasoning in a comment: <!-- drift-ok: the provider's name when this was recorded -->
dropping a bytes-only input "submitted — and billed — a text-to-video render against a caller who asked
for image→video, and the result looked plausible". ComfyUI kept it for 26 days after fal's cure was in the
tree, because nothing generalised the cure.

**Fix.** Stop declaring the capability, and refuse rather than drop. `SupportsInputs` is no longer set
(`src/Lyntai.Generation/ComfyUiProvider.cs`), so `Supports` filters the backend out of input-carrying
requests and the router routes elsewhere; and `SubmitCoreAsync` now returns a `Failed` operation naming the
workflow-graph route if an input arrives anyway, which is reachable by a caller holding the provider
directly and bypassing the router. Nothing is posted, so nothing is billed. The flag bought the backend
nothing even charitably: a caller who bakes the image into the graph sends no `Inputs` at all, and
`Supports` only filters when there are some.

**Verify.** A new backend-agnostic contract fact —
`GenerationProviderContract.A_handed_input_is_consumed_or_refused`, wired into
`HttpGenerationProviderContractFacts` so every HTTP backend takes it. It hands the provider an input whose
bytes carry a marker and asserts that either nothing was sent (a refusal) or the marker appears in what was
sent, in raw or base64 form. On the unfixed tree it failed for ComfyUI alone — **1 failed, 3 passed**, so
OpenAI, Automatic1111 and fal already honoured it and the fact isolates the defect rather than describing
it. Plus two per-backend tests pinning the honest capability and the refusal. 35 passed after the fix.

## 2026-08-26 — an authored `Headline` was replaced by a truncation on a re-remember that omitted it

**Symptom.** Remember a fact with an authored headline (`"prod DB"`), then refresh the same content without
restating one, and the store came back with a machine-made truncation of the content in its place. The
application's own one-line summary was gone, with no error and no way back.

**Root cause.** `MemoryWrite.Headline` is null-means-unstated. `GraphMemoryEngine` turns a null into a
TRUNCATION of the content, and every backend's upsert then wrote the headline unconditionally — so "the
caller said nothing" and "the caller said this truncation" reached the store as the same value. The third
instance that day of one defect, after the grade and metadata entries below (**D91** names it as one).

**Fix.** `GraphNodeWrite.HeadlineStated`, the shape of `GradeStated`: the engine passes
`write.Headline is not null`, and every backend keeps the stored headline when it is false. Naming a
headline still applies it.

**Verification.** `MemoryGraphStoreContract.An_unstated_headline_keeps_the_stored_one_and_a_stated_one_overwrites`
on every backend, asserting both directions — a store that simply never updated the headline would pass the
keep-it half and break corrections. Confirmed failing on the unfixed tree before being claimed.

**Introduced by.** The graph store's first upsert; `headline` was written unconditionally since the column
existed. Found the same day by grepping the grade and metadata fixes for the other places the distinction
applies; fixed in `34c743d2`.

---

## 2026-08-26 — a corrected `Metadata` bag was silently ignored on a re-remember

**Symptom.** Write a fact with `Metadata`, then write the same content again with a corrected bag — a fixed
`source_ref`, a field learned later — and the store kept the original. No error, no signal. The only route
to a correction was delete-and-rewrite, which discards the entry's id, its edges, its decay state and its
subject links.

**Root cause.** `metadata` was in every backend's INSERT column list and absent from `DO UPDATE SET`. Not a
decision: the neighbours that are *deliberately* absent from that clause (`stability`,
`provenance_retrievability`) each carry a comment saying so, and this one carried nothing. It was pinned as
"write-once" earlier the same day (**D90** recorded whether that was right as an open question) precisely
because the omission was indistinguishable from an intent.

**Fix.** `metadata = COALESCE(@metadata, …)` in both SQL backends and the equivalent in the in-process one —
**the rule its sibling `Signals` already had, written one line above it in the same statement.** An absent
(null or empty) bag is "no opinion" and keeps what is stored; a supplied bag replaces it. Replace and not
merge, exactly as signals does: a supplied bag is the caller's whole opinion, and merging would make
removing a key impossible, which is this defect's mirror image.

No API changed — `MemoryWrite.Metadata` is nullable and `CuratedMetadataJson.Serialize` returns null for
null-or-empty, so the distinction was already on the wire. Unlike the grade fix an hour earlier, nothing new
had to reach the store.

**Verification.** `MemoryGraphStoreContract.Metadata_keeps_the_stored_bag_when_none_is_supplied_and_replaces_it_when_one_is`
on all three backends, asserting both directions and that an unrestated key is GONE rather than merged, plus
two engine facts. The contract fact that previously pinned write-once was inverted and is the RED test.
`verify` 15/15.

**What it invalidated, recorded rather than quietly dropped.** The prototype resolver reported deriving an
assertion's `ValidTo` as FORCED by write-once — "the store's constraint and an append-only ledger are the
same thing". That convergence is gone. The derivation stays because it is right on its own terms, and the
record now says chosen rather than forced.

**Introduced by.** The graph store's first upsert; `metadata` has been absent from the update since the
column existed. Found by asking what a re-remember overwrites, not by a consumer.

---

## 2026-08-26 — re-remembering a fact without restating its grade silently demoted it

**Symptom.** `RememberAsync` an entry as `MemoryGrade.Authoritative`, then write the same content again
without naming a grade — the ordinary way an application refreshes a fact — and it came back
`Associative`. It then decayed like anything else, lost its reserved recall slot, could be truncated to a
headline, and became eligible for `PruneAsync`. No error, no warning, and the entry still there.

**Root cause.** `MemoryWrite.Grade` defaults to `MemoryGrade.Inherit`, meaning "take the engine's role".
`GraphMemoryEngine.RememberAsync` resolved that to `Associative` (absent an annotator suggestion) *before*
the store saw it, and every backend's upsert did `grade = @grade` unconditionally on conflict. **So "the
caller said nothing" and "the caller said Associative" arrived as the same value**, and the store had no
way to tell them apart.

Not a store bug and not an engine bug on its own — a distinction that was destroyed in between. Design
§5.7.0's objective (1) and **D90**'s invariant 2 are about exactly the entry it destroyed.

**Fix.** `GraphNodeWrite` gains `bool GradeStated = true`; the engine passes
`write.Grade != MemoryGrade.Inherit`; all three backends overwrite the stored grade only when it is true —
the same "only when the caller meant it" conditional `Signals`, salience and difficulty already had, which
is why the shape was already in the SQL beside it.

`Inherit` now inherits from the ENTRY on a re-remember and from the engine's role on a genuine first write.
An annotator's **suggested** grade counts as unstated, extending `RememberAsync`'s existing "a model may
advise what matters, never overrule the application" across time rather than only within one call.

**Verification.** `MemoryReRememberTests` (the fact that pinned the demotion was inverted, and is the RED
test) plus
`MemoryGraphStoreContract.An_unstated_grade_keeps_the_stored_one_and_a_stated_one_overwrites`, wired to all
three backends and asserting **both directions in one fact** — a store that simply never updated the grade
would pass the first half and break promotion, which is the capability the overwrite exists for.
`verify` 15/15.

**Introduced by.** The graph engine's first write path; `grade = @grade` has been unconditional since the
column existed. Found 2026-08-26 by asking what a re-remember overwrites, not by a consumer.

---

## 2026-08-26 — one transient `where.exe` failure made an installed CLI look absent for the life of the process

**Symptom.** Chased from the other end: `verify`'s test step intermittently failed **exactly 9** tests — 3
occurrences in 14 runs — while a standalone `dotnet test` passed every time, including immediately before
and after a failing run. The nine were `ProcessRunnerTests.Resolve_command_path_finds_node_and_caches`,
three `RouterEndToEndTests`, two `CortexIntegrationTests` and three CLI-provider facts. **Every one spawns
a process or resolves a command on PATH**, and they all reach the deterministic provider-stub through
`node`.

**Root cause.** `ProcessRunner.ResolveCommandPath` memoized `Locate(cmd) ?? cmd` into a **process-wide
static** `ConcurrentDictionary` — the fallback included. So a single transient locator failure (a spawn that
could not start under load, an AV hook, a dead PATH entry; `where.exe` is itself a process spawn) cached the
**unresolved bare name permanently**. `CommandExists` reads a resolved name with no directory part as NOT
FOUND, so from that moment every provider's `IsAvailable` reported an installed CLI as absent, for the
lifetime of the process.

That is why it looked like a test flake and is not one: it is reachable in a shipped application, and the
first probe of a provider's availability is exactly when a machine is busiest. The failure is silent,
permanent, and indistinguishable from "the CLI is not installed".

**Fix.** `src/Lyntai.Core/Processes/ProcessRunner.cs` — look the cache up first, resolve on a miss, and
cache **only a successful** resolution. A genuinely missing command now costs one locator spawn per call,
which is the right trade: a command that is absent is absent once, while a command wrongly believed absent
stays wrong until the process restarts.

**Verification.** `ProcessRunnerTests.A_FAILED_path_lookup_is_not_cached_so_one_transient_locator_failure_is_not_permanent`,
mutation-checked — restoring the old one-line body fails it with its own message. It carries a **positive
control** asserting a SUCCESSFUL lookup is still cached, because otherwise the fact passes on an
implementation that caches nothing, which would "fix" the bug by deleting the optimization the cache exists
for. `verify` 15/15.

**Not proven to be the flake's cause.** The mechanism explains every observation — intermittent,
all-or-nothing, constant count, only under `verify`'s process churn — but the flake was never reproduced on
demand (11 of 14 runs green, twice consecutively while trying). If it recurs, this was not it; `TASKS.md`
Part 99 keeps the entry open on those terms.

**Introduced by.** The commit that added the resolved-path cache; the `?? cmd` fallback has been inside the
`GetOrAdd` factory since.

---

## 2026-08-26 — a failing similarity index threw out of `PruneAsync` after the nodes were already deleted

**Symptom.** With a vector store that refuses writes, `GraphMemoryEngine.PruneAsync` removed the entries
from the graph store and then threw — so the caller got an exception instead of the count, and no way to
tell that the prune had in fact succeeded. `IPrunableMemory.PruneAsync` documents itself as best-effort
capacity management, where "removing fewer entries than hoped is a deferred cost rather than a defect".

**Root cause.** Introduced by the fix directly above it, on the same day. That change ordered the two
removal verbs deliberately opposite ways — a forget clears the index FIRST so a failure is retryable, a
prune clears it AFTER because there the cheap failure is an orphan — and then gave both the same uncaught
propagation. The ORDER was asymmetric and the ERROR HANDLING was not. The doc comment had already argued
the asymmetry in as many words; the `try`/`catch` simply did not implement it.

**Fix.** `RemoveVectorsAsync` (the prune-side cleanup, and its only two callers are prune paths) is now
best-effort: it logs a warning naming how many entries were removed and left as orphans, and rethrows only
`OperationCanceledException`. <!-- drift-ok: what this fix DID on its own day; that rule was itself retired 2026-09-10, and this very site is one of the 21 the entries above repaired --> `ForgetVectorsAsync` is unchanged and still fails loudly, which is the whole
point of the split.

**Verification.** `MemoryRemovalCompletenessTests`, two facts written RED-first against a vector store whose
every removal throws: a forget FAILS and leaves the nodes intact so the call is retryable (already correct),
and a prune REPORTS its count rather than throwing (was red). `verify` 15/15, 3293 passed / 3314 total.

**Introduced by.** `c458ace`, the entry below — found by reviewing what that commit documented and never
tested, rather than by a consumer.

---

## 2026-08-26 — graph memory's removal verbs never reached the similarity index, so `ForgetAsync` left the content readable

**Symptom.** With an `IEmbedder` and an `IVectorStore` wired, `GraphMemoryEngine.ForgetAsync("t", "s")` —
the path `IForgettableMemory`'s own doc calls *"the deletion path an application uses when a user withdraws
consent"* — removed the nodes and left each entry's **full content, verbatim**, retrievable from the vector
store. `PruneAsync` left the same payloads as orphans. Observed directly: the first RED run printed the
leaked text back (`Collection: ["the recovery key is written on the blue card"]`).

**Root cause.** `EnrichAsync` indexes every write as
`vectors.UpsertAsync(collection, id, vector, write.Content)` — the payload is the content, not a hash —
into a collection the engine addresses itself (`{Name}|{taskKey}|{scope}`). Neither removal verb touched
that store: `ForgetAsync` was a single `store.ForgetAsync(...)` and `PruneAsync` ended at
`store.PruneAsync`/`store.DeleteAsync`. **The vector store is not `IMemoryGraphStore`**, so no
`MemoryGraphStoreContract` fact could see it — which is exactly why the identical defect was caught for
SUBJECT rows (2026-08-14) and missed here: subjects live inside the graph store's own contract, and this
projection lives outside it. `pitfalls.md` §Second doors, and the tell is shared STATE rather than shared
code.

Two things kept it invisible. `IVectorStore` has always had `DeleteAsync` and `RemoveCollectionAsync`, so
nothing was missing to notice; and an orphaned vector cannot surface as a recall ITEM — `GatherAsync` drops
an id `store.GetAsync` no longer resolves — so the only symptoms were data at rest plus a silently wasted
`SemanticSeedOptions.K` slot.

**Fix.** `src/Lyntai.Core/Memory/Engines/GraphMemoryEngine.cs`.

- `ForgetAsync` drops the collections first, then the nodes. **That order is the promise**: a failure
  leaves the nodes intact and the call retryable, where the reverse reports success over surviving content.
- Addresses are **derived from the nodes**, never prefix-matched. A collection name embeds task and scope
  with a separator either may contain, so a prefix sweep for task `"t"` also matches task `"t|x"` — and
  over-deleting is the one direction a removal must never err in. Deriving is also why no
  `IListableVectorStore` is required: that member is optional, and a consent withdrawal must not degrade to
  what a BYO index can enumerate.
- `PruneAsync` orders the other way (store, then vectors), because there the cheap failure is an orphan
  rather than a residue.
- Prune's **cheap path** reports only a COUNT, so the removed ids are recovered by a before/after census,
  paid only when a vector store is wired. Re-deriving the store's criterion in C# was rejected: it would be
  a second copy of one rule, and `CandidateCutoff` is deliberately CONSERVATIVE (widened by
  `MaxConnectionBoost`), so an engine-side evaluation would delete strictly **more** than that path does
  today — a behaviour change smuggled inside a residue fix.
- The collection address is now one private `VectorCollection(taskKey, scope)`; it was spelled inline at
  three sites, and two spellings of one address is how a removal misses the collection a write created.

**Verification.** `MemoryRemovalCompletenessTests`, eight facts — RED first, with five of the six original
facts failing and the payload printed. Both later facts were mutation-checked: disabling the census kills
`Pruning_removes_the_payloads_on_the_store_s_OWN_prune_path_too` and nothing else; making it unconditional
kills `Pruning_with_no_vector_store_makes_no_extra_store_reads` and nothing else. Full suite with the
Postgres leg live (Docker up, 21 skipped): **3272 passed / 3293 total**. `verify` 15/15.

**Introduced by.** `e98e44c` (the graph engine, 2026-08-08) wrote the one-line `ForgetAsync`; `6216c22`
(similarity enrichment, same day) gave it something to leave behind. Neither commit was wrong on its own —
the second added a projection the first's removal path could not know about, which is the shape.

---

## 2026-08-17 — a pre-commit connection failure escaped the generation stream door raw

**Symptom.** With two stream candidates where the first is unreachable, `IMediaRouter.StreamAsync`
threw a raw `SocketException` out of the enumerable instead of falling over: the healthy candidate was
never tried, no cooldown was recorded, and the caller got an exception where the contract promises exactly
one terminal chunk.

**Root cause.** The per-chunk catch carried `when (!NeverReachedTheBackend(ex))` — the SUBMIT door's
billing-ambiguity filter, whose own XML doc says it is used only on the submit path. On the stream door
nothing is charged by the act of asking, so the filter's one job (let a provably-undelivered submit
propagate to the durable-job retry) inverted into "let a provably-undelivered stream skip fallback". The
same round that articulated the never-reached-the-backend distinction copied it onto the door it does not
belong to — `pitfalls.md` §"Copying a rule copies its assumptions", fourth instance.

**Fix.** The stream door's catch is unconditional, with a comment saying why the submit door's filter must
not come back.

**Verification.**
`MediaRouterStreamTests.A_connection_class_THROW_before_any_data_falls_over_like_any_other_pre_commit_failure`
— red with the raw `SocketException` before the fix. The existing post-commit throw fact still holds (a
throw after data stays final).

**Introduced by.** The commit that opened the stream door (D67); the filter arrived with the door.

---

## 2026-08-17 — the local diffusion ceiling could violate the engine's own multiple-of-64 rule, and the advertised ceiling went stale

**Symptom.** Two corners of the same D68 configurability pass. `MaxDimension = 1000` with a large request
put `1000` into `sd-cli`'s argv — 1000 % 64 = 40, against a requirement the class documents as the
engine's own. And a host following the registration doc's late-provisioning pattern (flip `Accelerator`
after a runtime probe) moved the ENFORCED ceiling while `Capabilities.Limits` kept advertising the old one
forever.

**Root cause.** `Round64` clamped to the host's cap verbatim — nothing validates the cap, so the clamp
outranked the rounding for any non-64-multiple value; every shipped and tested value happened to be a
multiple of 64. `Capabilities` was a `{ get; }` property initialized once at construction while
`GenerateAsync` reads `options.EffectiveMaxDimension` live — the D68 stale-advertisement class
reintroduced through the mutable-options path its own entry warns about.

**Fix.** The cap is floored to a multiple of 64 before it can win (never below the 256 floor), and
`Capabilities` is derived per access.

**Verification.** `LocalDiffusionProviderTests.A_cap_that_is_not_a_multiple_of_64_cannot_defeat_the_engines_rounding`
and `The_ADVERTISED_ceiling_follows_a_LATE_provisioned_option_change` — both red before.

**Introduced by.** The D68 commit that made the ceiling configurable; both corners shipped with it.

---

## 2026-08-17 — a global job slot leaked forever when the claim that followed it threw

**Symptom.** With `GlobalMaxConcurrency` configured, a shutdown cancellation or one transient store fault
landing between `TryAcquireSlotAsync` and `ClaimNextAsync` shrank the deployment's effective cap by one —
permanently, because `HeartbeatSlotsAsync` renews EVERY slot its worker id holds, so the orphan was renewed
for the life of the process and lease expiry never reclaimed it.

**Root cause.** No `try`/`finally` covered the acquire→claim window (or the previously-claimed slots in the
same pass): `ReleaseSlotAsync` was reached only on the clean `job is null` branch. `RunAndReleaseAsync`,
four lines below, already guaranteed release on every path — the guarantee was owed one window earlier and
not written there. D73 records the acquire-then-claim ordering and covers only the clean branch.

**Fix.** The claim loop hands back the in-flight slot when the claim throws and every already-claimed slot
on the pass's throw paths, through the same never-cancelled quiet release `RunAndReleaseAsync` uses. The
abandoned claims need no help — a claim's own lease expires unrenewed.

**Verification.** `JobRunnerTests.A_slot_is_released_when_the_claim_that_followed_it_THROWS` — red before
(the follow-up pass could never acquire the leaked slot).

**Introduced by.** The D73 commit that added the cross-process cap.

---

## 2026-08-17 — a hung locator froze the first CLI call forever

**Symptom.** The first `ProcessRunner` call for a bare command name (any CLI provider's first completion or
`IsAvailable` probe) could hang indefinitely when `where.exe`/`which` hangs — a dead network drive on PATH
or an AV hook is enough — ahead of every inactivity clock `RunAsync` arms, with no token in the chain to
break out.

**Root cause.** `Locate` read the locator's stdout synchronously and unbounded BEFORE its
`WaitForExit(5000)`, so the only bound sat behind the unbounded read — and the code's own comment already
said so while explaining a different problem (stderr drain).

**Fix.** Both pipes drain asynchronously; `WaitForExit(5000)` bounds the whole call, the tree is killed on
expiry, and both drains are observed under a short bound so a grandchild holding a pipe open cannot re-open
the hang.

**Verification.** `ProcessRunnerTests.A_locator_that_hangs_is_killed_at_the_bound_rather_than_hanging_the_caller`,
against a real hanging child — red before (30s bound hit). The RED run also demonstrated a second trap: the
orphaned child inherited the test host's console handles and wedged `dotnet test` itself past the failure,
which is why the fixture self-exits at 60s.

**Introduced by.** The commit that added the resolved-path cache; the ordering was original.

---

## 2026-08-17 — prose + an unassemblable tool call still reported a clean `Ok`

**Symptom.** An OpenAI-compatible stream carrying content deltas AND `finish_reason: "tool_calls"` whose
tool-call deltas never produced an assemblable call (a `function.name` that never arrives) ended in a
benign `Final` — the model asked for a tool and the caller was handed the prose as the answer. The exact
silent discard D71 was written to eliminate, surviving in one branch.

**Root cause.** The D71 guard ("finished for tool calls and assembled none is a real failure") was gated
`&& !sawContent`, closing only the no-content cell of the 2×2. The adjacent comment's own reasoning holds
regardless of content; the tests covered content+well-formed and no-content+unassemblable, and the fourth
cell was the untested one.

**Fix.** The guard fires whenever the stream stopped FOR tool calls and none could be assembled; the prose
already streamed and stays, and the `Error` is the terminal chunk (which the router passes through
unchanged post-commit).

**Verification.** `OpenAiCompatibleProviderTests.Content_AND_a_finish_for_tool_calls_that_assembles_NONE_is_still_a_failure`
— red before (clean `Final`).

**Introduced by.** The D71 fix commit — it repaired the no-content branch and left this one.

---

## 2026-08-17 — the engine factory's "only one registered" fallback was unreachable

**Symptom.** `services.AddLyntai(b => b.AddMemoryEngine("project", e => e.UseLexical()))` — exactly one
engine — then `factory.Get()` threw `KeyNotFoundException` "No engine named 'default', and 2 are
registered", against the interface doc "the one named 'default', or the only one when exactly one is
registered".

**Root cause.** The fallback checked `_byName.Count == 1`, and the index deliberately holds a composite's
MEMBERS alongside it (so `"project"` and `"project/lexical"` are two entries for one engine). Every
standard registration wraps in a composite with at least one member, so the only way to reach the fallback
was to name the sole engine `"default"` — where the first branch already answers.

**Fix.** The factory tracks top-level registrations apart from the index; the fallback (and the refusal's
count) reads engines, not index entries.

**Verification.** `MemoryEngineRegistrationTests.A_single_engine_under_any_name_is_the_default_the_parameterless_Get_returns`
(red with exactly the reported message) and `Two_engines_and_no_default_still_refuse_the_parameterless_Get_by_the_TOP_LEVEL_count`.

**Introduced by.** The 2.5.0 commit that added named engines; member indexing and the fallback arrived
together, never able to coexist.

---

## 2026-08-17 — concurrent prompt-version saves raced `MAX(version)+1` on Postgres

**Symptom.** Two concurrent `SaveAsync` for one prompt name could both compute the same next version; the
loser threw a raw `PostgresException` 23505 at the caller.

**Root cause.** Under READ COMMITTED, two transactions can read the same `MAX(version)` before either
commits; `UNIQUE(name, version)` then rejects the loser, and nothing retried. The identical race shape is
retried three files away (`PostgresConversationStore.AppendMessageAsync`, bounded 23505 retry) — the
precedent existed and was not applied here. The SQLite half of the reviewed finding was a FALSE POSITIVE,
measured: `BeginTransaction()` issues an immediate transaction, so SQLite serializes the whole save —
which is precisely the pair divergence `storage.md`'s table records for the conversation store.

**Fix.** `PostgresPromptVersionStore.SaveAsync` retries a 23505 in a fresh transaction, bounded, recomputing
against what the winner committed — mirroring the conversation store. SQLite unchanged.

**Verification.** `PromptVersionStoreContract.Concurrent_saves_of_one_name_get_distinct_consecutive_versions`,
wired on all three backends — red on Postgres only (raw 23505), green on SQLite/InMemory before AND after,
which is what measured the false-positive half.

**Introduced by.** The commit that added the prompt version store; the conversation-store retry postdates it
and was never back-ported.

---

## 2026-08-17 — a tied subject list truncated differently on Postgres

**Symptom.** `KnownSubjectsAsync` — the reuse list the annotation model consumes — orders by `COUNT(*)`
with the subject as tie-break. On a locale-collated Postgres (the Docker default), ties sorted under the
locale while SQLite (BINARY) and InMemory (`StringComparer.Ordinal`) sort byte-wise — so with more tied
subjects than the limit, WHICH handles survived differed by backend, silently, worst for CJK.

**Root cause.** The tie-break lacked `COLLATE "C"` — the one text ordering in the graph-store family
without it. The sibling stores (`PostgresVectorStore`, `PostgresCuratedMemoryStore`) carry it with comments
stating the rule; the existing subject test asserted only survivor COUNT, so the divergence was
unobservable.

**Fix.** `COLLATE "C"` on the tie-break, with the family's standard comment.

**Verification.** `MemoryGraphStoreContract.Tied_subjects_order_and_truncate_byte_ordinally`, driven on all
three backends with a pair a locale reverses (`zeta` / `état`) — red on Postgres only.

**Introduced by.** The commit that added the subject pair; the sibling precedent predates it.

---

## 2026-08-17 — one store-wide gate serialized every job's step reporting

**Symptom.** Not a crash: `ReportStepAsync` on both relational job stores held a single `SemaphoreSlim`
across two database round-trips, so concurrent jobs' step reports queued behind whichever got there first —
real contention on Postgres under parallel agentic handlers, against `JobRunner`'s own promise that
parallel lanes truly run in parallel.

**Root cause.** The read-modify-write on the capped step log needs serialization per JOB (cross-process
interleaving is already safe via the fenced write); the gate was per store because that was the smallest
thing that was correct, and nothing measured the collateral serialization.

**Fix.** `Lyntai.Storage.KeyedLock<TKey>` (new, beside `JobStoreSql`, reusable by BYO relational backends
the same way): an async lock per key with the table bounded by keys in flight — the same shape
`ProviderAdmission`'s gate table carries. Both stores key it by job id.

**Verification.** `KeyedLockTests` (peak-overlap property for same-key, deterministic overlap for
different-key, bounded table, cancelled-wait hygiene) and
`SqliteJobStoreTests.Step_reports_for_DIFFERENT_jobs_do_not_serialize_behind_one_gate`, whose clock is
called inside the gate so overlap is observable — red before, and mutation-checked (pinning the key back to
a single value re-reddens it). The mutation check itself tripped the `windows-machine.md` revert trap: the
`git checkout --` that removed the mutation also removed the fix, which had to be re-applied.

**Introduced by.** The commit that added `ReportStepAsync`.

---

## 2026-08-17 — both job backends reported a rejected credential as a failed RENDER

**Symptom.** A host running ComfyUI or fal behind an authenticating proxy, or with a bad key, was told the
render FAILED. That is wrong, unactionable, and expensive in a way the verdict taxonomy exists to prevent:
`Failed` makes the router advance AND take a dead-host strike against a backend whose only problem is a
missing credential, so a deployment one config line from working benches itself instead.

**Root cause.** The typed status was thrown away before anyone could classify it. Both
`ComfyUiProvider.HistoryAsync` and `FalQueueProvider.GetAsync` collapse a failed response into <!-- drift-ok: the provider's name when this was recorded -->
`$"{(int)StatusCode}: {body}"` and return it as a string, so their fetch paths could not call <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
`GenerationVerdictClassifier.FromHttpFailure` — the entry point the classifier's own doc names as better <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
("typed status wins over body text"). ComfyUI then hardcoded `GenerationVerdict.Failed`; fal called <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
`FromErrorText`, which reads a `"401: …"` status line as ordinary prose and also answers `Failed`.

**Why nothing caught it, and the interesting half.** The divergence was already WRITTEN DOWN, in `TASKS.md`'s
then-`Startable` section (closed as `docs/task-archive.md` Part 87) — and its description was wrong. It recorded ComfyUI as hardcoding `Failed` "while <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
`FalQueueProvider` routes the same class of failure through `GenerationVerdictClassifier`", i.e. fal was <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
believed correct. Nobody had run it. This is the second time in two days that a claim recorded in a
maintained file, by someone who had read the code, turned out false when measured.

**Fix.** Both readers carry `HttpStatusCode?` back, and both fetch paths classify with
`FromHttpFailure(code, body, hasCredentials)`. fal passes `hasCredentials: true` (it has a key that was
rejected → `AuthFailed`); ComfyUI passes `false`, because it has no credential surface at all, so a 401 can
only mean something in front of it wants one → `NotConfigured`, the verdict that tells a host to go and set
it up. The poll paths are untouched: their transport/terminal split is a separate, deliberately different
rule.

**Verification.** `GenerationProviderContract.An_authentication_failure_is_classified_rather_than_flattened`,
driven on every HTTP backend's verdict-bearing doors. It failed for BOTH job backends before the fix.
A first draft of the fetch fact passed a bare operation id, which fal rejects before calling out — so it
failed for the wrong reason and would have "confirmed" the defect without reaching it.

**Introduced by.** The commits that added each backend; neither ever classified this door.

---

## 2026-08-17 — `generate_backends` could block an agent for ~20 minutes, and one bad backend took the listing

**Symptom.** The tool an agent is told to call FIRST hangs. With two HTTP backends that accept a connection
and then stall, it returns nothing for about twenty minutes; with one BYO backend that throws from
`ProbeAsync`, it returns nothing at all — the exception reaches the tool loop, and the listing of every
healthy backend is lost with it.

**Root cause.** `GenerationBackendsTool.InvokeAsync` awaited `ProbeAsync` on every registered provider in
sequence, with no aggregate bound and no `try`. Each probe was capped only by that backend's own `Timeout`,
and the same option governs a RENDER — `Automatic1111Options` and `OpenAiImageOptions` both default it to ten
minutes, correctly, since a render routinely outlives `HttpClient`'s own default. Every backend disclosed its
timeout honestly; the COMPOSITION disclosed nothing, and serial execution multiplied it.

**Why nothing caught it.** No test registered a backend that stalls, and the per-backend suites each assert
their own probe in isolation — the failure is a property of the composition, which nothing owned.
`MediaRouter` names itself the trust boundary for a backend that throws instead of returning a verdict
(**D64**); this is a SECOND reader of the same registered collection and applied none of it. `pitfalls.md`
§"Second doors" again.

**Fix.** Probes run concurrently under one `MediaOptions.ProbeDeadline` (new; 20s, non-positive means
none), each wrapped so a throw or an overrun becomes `usable: false` WITH the reason rather than an
exception or an omission — omitting the backend would tell the model it does not exist, which is a different
and worse answer than "it is not answering". The caller's own cancellation still propagates, told apart from
the deadline the way `GenerationDeadline` does it.

**Verification.** `GenerationBackendsToolTests` — seven facts covering the deadline binding, the stalled
backend still being listed, a throwing probe becoming an observation, concurrency (asserted on the clock),
caller cancellation, and the no-deadline escape.

**Introduced by.** The commit that added `AddGenerationTools`.

---

## 2026-08-17 — `SalienceRetentionPolicy` could return `NaN` from a method that promises a bounded multiplier

**Symptom.** None observable, and that is the whole entry: `ModulatedRetrievability` coerces a non-finite
factor to 1, so no ranking and no prune ever saw it.

**Root cause — and it is a DUPLICATED READ, not a missing check.** `MemorySignals.Salience(in MemorySignals)`
exists precisely to be the one coercion every reader shares, and it already handled non-finite values
(`double.IsFinite(raw) ? Math.Max(1, raw) : 1`). Its own summary says **"every read site calls this"**, and
names the three that do — the two SQL stores' promoted `salience` column, the in-process store's admission
ordering, and the engine's rank boost — because they "once normalized the same value three different ways,
which made identical data admit differently on different backends".
`SalienceRetentionPolicy` was a FOURTH read site that spelled it out itself, as
`Math.Clamp(signals.Get(Salience, fallback: 1), 1, MaxSalience)` — and `Math.Clamp` PROPAGATES `NaN` rather
than clamping it. A `NaN` salience is reachable: the bag is written by `IMemorySaliencePolicy`, a PUBLIC and
PLURAL seam, and a row stored before `SalienceOptions.NoveltyWeight` was guarded may already hold one.

**Why it is worth fixing anyway.** The decorator's clamp is documented as defence against a BYO policy being
dishonest — "soundness must not depend on an implementation being honest about itself" — and a SHIPPED policy
must not be the thing it is defending against. `NoveltyWeight`'s own doc had already stated the rule this
violates: **the guard belongs to the VALUE, not to whoever reads it last.**

**Fix.** Read through `MemorySignals.Salience` and apply only this policy's own ceiling on top
(`Math.Min(MemorySignals.Salience(state.Signals), MaxSalience)`), which restores the helper's "every read
site" claim to being true.

**Verification.** `MemoryRetentionPolicyContract.The_factor_never_exceeds_the_declared_maximum`, whose state
set includes a `NaN` salience signal. It failed before the fix, naming the value and the declared bound.

**Introduced by.** The commit that added the retention seam; the read side never had the guard.

---

## 2026-08-16 — a configured generation budget could never fire, because the second door never billed

**Symptom.** None visible. `IUsageTracker.TotalAsync()` under-reported by the full cost of every
tool-driven async render, and a `Budget.PerConsumer` cap on those renders never triggered — so the
observable behaviour was "the cap is generous", which looks like working software.

**Root cause.** `GenerationFetchTool.InvokeAsync` called `backend.FetchAsync` directly — correct in itself,
since nothing remains to route once an operation id exists — and passed `result.Usage` to the artifact sink
without recording it. `GenerationRenderJobHandler`, the OTHER consumer of the same fetch, bills it. A queue
backend prices at fetch because that is the only point the total is known, so the unbilled path was the one
carrying the money.

The compounding half: `GenerationSubmitTool` re-checks the cap on every submit, against a total the fetch
never grew. So an agent looping submit → status → fetch spent without bound underneath a cap that was
configured, enforced on paper, and read a number that could not move. Within ONE `AddGenerationTools()`
registration, the inline `generate` tool billed correctly and the async pair did not.

**Why nothing caught it.** `GenerationToolsTests` already exercised submit → status → fetch end to end and
asserted nothing about usage — the path was covered, the accounting was not. `BudgetedMediaRouter`
names the job handler as *the* recorder for the submit path and never mentions that `AddGenerationTools`
ships a second fetch door. Textbook `pitfalls.md` §"Second doors".

**Fix.** `GenerationFetchTool` takes an optional `IUsageTracker` and a `consumer` (defaulting to the
`"agent"` tag its sibling tools already use) and records before delivery, matching the job handler's own
documented ordering — the money is spent either way, and a sink that throws would lose the record.

**Verification.** A new test configures `AddMediaUsageBudget` and drives submit → fetch against a
backend that prices the render at $0.50. It failed with `Expected: 0.5, Actual: 0` before the fix.

**Introduced by.** The commit that added `AddGenerationTools`; the asymmetry has existed for as long as both
doors have.

---

## 2026-08-16 — three storage invariants were written down for ONE backend and held by no contract

**Symptom.** None observable, and two of the three could not be observed by any test in the suite. The
third was observable only as "the same call destroyed a memory on one backend and kept it on the other two".

**Root cause.** One shape, three times: an invariant was DOCUMENTED, in prose, on the backend that first
needed it — and never promoted to the cross-backend contract, so the other implementations were free to
disagree and nothing asked them.

1. **Vector top-k had no tiebreaker on either persistent backend.** `InMemoryVectorStore` carries
   `.ThenBy(m => m.Id, StringComparer.Ordinal)` and a doc calling that tiebreak *"load-bearing, not
   tidiness … the same defect `storage.md` records for an `ORDER BY` on a non-unique column"* — and it was
   the only backend that had one. Its test lived in `InMemoryVectorStoreTiebreakTests`, a single-backend
   file, rather than in `VectorStoreContract` beside the seven facts all three backends run. Ties are not
   hypothetical: `VectorMath.Cosine` returns exactly `0` for a zero vector or a dimension mismatch, and
   identical embeddings score exactly equal. The blast radius is permanent rather than cosmetic — those
   top-k hits become similarity EDGES and a novelty→salience score, so an arbitrary tie-break is written
   into the graph rather than merely displayed.
2. **The zero-stability floor had a third copy with different SEMANTICS.** `MemoryGraphSql.MinimumStability`
   was hoisted for exactly this reason, its own doc saying *"a floor that differed between them would make
   the same corpus prune differently on each, and two literals is how that happens"* — and
   `InMemoryMemoryGraphStore` was the second literal, spelling `stability > 0 ? stability : 1e-6`
   (SUBSTITUTE) where SQL spells `MAX`/`GREATEST` (FLOOR). Identical at stability `0`, which is the value
   the guard was written for, and different for every value strictly between zero and the floor — on the
   DELETE path. Stability `1e-7`, age 1, cutoff `5e6`: kept on both relational backends, deleted in process.
3. **`Math.Max(0, x)` was standing in for a finiteness guard on the WRITE path.** `Math.Max` PROPAGATES
   `NaN` per IEEE 754. `IMemoryAgePolicy.Age` documents at length that a non-finite return cannot corrupt
   the store because *"everything downstream that would otherwise persist the poison"* is defended — true
   of `Age`, which is never persisted, and false of `Advance`, whose result IS. A BYO policy returning
   `NaN` poisoned the Postgres position column permanently (every later entry then reports a non-finite
   age, so nothing ranks and nothing prunes) while SQLite refused the bind and failed loudly — the two
   backends disagreeing about a poisoned write, which is worse than either answer alone.

**Fix.** Promote the invariant to the contract in each case, rather than patch the backend that lacked it.
The three tiebreak facts moved into `VectorStoreContract` (and the single-backend file was deleted, not
left as a second door); `MemoryGraphSql.MinimumStabilityValue` derives the number from the one literal and
the in-process store floors through it; `GraphMemoryEngine.Ordinary` coerces a non-finite tick component to
`1`, which `MemoryTick.One` already defines as an ordinary write rather than being a value invented here.

**Verification.** The tiebreak facts fail on Postgres before the fix (`["id-15","id-14","id-16"]` for a
query whose answer must be `["id-01","id-02","id-03"]`) and pass on all three after. SQLite PASSED the
tiebreak facts before the fix — worth recording, because it passes for a reason nobody chose: `PRIMARY KEY
(collection, vec_id)` gives it an autoindex the plan happens to walk in `vec_id` order, which a rewrite,
an `ANALYZE` or a different plan changes silently. A new contract fact,
`A_stability_under_the_floor_is_floored_not_substituted`, was confirmed to fail on the in-process backend
with the fix reverted and to pass on all three with it restored; because `MemoryGraphStoreCoverageTests`
makes contract coverage structural, it enrolled on all three backends without being wired anywhere.

**Introduced by.** Each at the commit that added its backend; none is a regression from a working state.

---

## 2026-08-16 — a comment sweep stranded punctuation inside XML docs that ship to consumers

**Symptom.** Two public members' IntelliSense read *"…reads as the neutral 5 instead ( was the floor 1 —
see…)"* and *"…field instead . This exists so…"*. Confirmed present in the generated
`Lyntai.Core.xml`, so it reached consumers rather than stopping at the source.

**Root cause.** A sweep deleted work-log parentheticals — `corrected 2026-08-11;` from inside a `(`, and
`(2026-08-10, plan Task 2)` — and left their surrounding punctuation behind. The deletions were correct;
the edits were not complete.

**Why nothing caught it.** Every gate was green and none of them could have been otherwise:
`check-comments` measures block LENGTH, `check-docs` scans prose files and deliberately excludes `src/`,
`check-encoding` looks for mojibake, and the compiler has no opinion about a sentence. A person reading the
diff found them. That is the same shape as `check-encoding`'s own origin — a rule that is written down and
still violated is a missing gate, not a knowledge problem.

**Fix.** Repaired both sentences, and added a stranded-punctuation rule to `check-comments`.

**Verification.** Both rules are pinned by the ACTUAL shipped text as fixtures, and mutation-checked
against the repaired version so they match the defect rather than its neighbourhood. The narrow forms were
chosen by measurement: across `src`, `tests`, `devtools` and `bench` the obvious broad rules ("a comment
line starting with punctuation", "a line ending in `(`") give 5 hits and 0 defects — a `.cmd` extension, a
wrapped `: 1e-6</c>)`, a wrapped `services.AddHttpClient(`, two ellipsis continuations — while the shipped
rules give 0 hits and still fire on both real defects. The distinguishing feature is the SPACE: a deleted
parenthetical leaves `instead (`, a wrapped call leaves `AddHttpClient(`. There is deliberately no escape
token, because nothing in the tree legitimately matches and an allowance would be a hole opened for a case
that does not exist.

**Introduced by.** `0c1e703`, the comment/cref sweep, this session.

---

## 2026-08-16 — the release notes could not see a breaking change, on the eve of a major release

**Symptom.** None observable, which is the point: the generator ran green every release and published a
plausible document. Found by asking a question the pre-release checklist did not contain — *can this
workflow actually cut a 3.0, and what will it say?*

**Root cause.** `.github/workflows/release.yml` categorized commits with `^feat(\([^)]+\))?:` and
`^fix(\([^)]+\))?:`, dropping `^(chore|docs|refactor|style|perf|test|ci|build)(\([^)]+\))?:` as
non-user-facing. A complete-looking vocabulary that omits conventional commits' one modifier — the
BREAKING `!`. `feat(memory)!:` matches none of the three (each expects `:` where the `!` sits), so every
breaking change fell to the catch-all headed **"Other changes"**: 29 commits of history, and **11 of 11**
in the `v2.5.0..HEAD` range. The 3.0 notes would have read *"New features: 1"* above a bucket holding
every change that breaks a consumer's build.

Its sharpest form: plain `refactor:` is *dropped*, so a breaking refactor — the most important line a
consumer can read — was one regex away from deletion rather than misfiling. **The only reason it survived
is that the drop pattern also failed to match the `!`.** Correctness rested on a second rule failing.

Two things kept it alive. It lived as ~40 lines of inline `pwsh` in a YAML step, so `test-devtools` — which
runs FIRST in `verify` precisely because a component whose failure mode is a false PASS cannot be validated
by running it — had no seam to reach. And its failure mode is *plausible output*: nothing errors, nothing is
dropped, no count disagrees, every commit appears somewhere.

**Fix.** Extracted to `devtools/scripts/release-notes.mjs` behind pure functions (`categorize`,
`previousTag`, `renderNotes`), with the workflow step reduced to one `node` call — the shape this
repository already uses for every guard. Rules: the `!` **outranks the kind**, so a breaking `refactor!:`
is kept while `refactor:` is dropped; breaking changes lead the body and carry their scope, because "which
package breaks" is the first thing a reader needs; `bench` and `tasks` joined the non-user-facing list from
a census of the real history. `node devtools/dev.mjs release-notes --tag vX.Y.Z` previews it — the notes
are the one release output a consumer reads, and nothing could look at them before publication.

**The honest limit, stated rather than discovered.** Breaking-ness is read from the `!` in the SUBJECT.
Conventional Commits also allows a `BREAKING CHANGE:` body footer, and this reads `%s`; a commit using only
the footer is categorized by its kind. Every one of this repository's 29 breaking commits uses `!`.

**Verification.** 16 tests, mutation-checked — neutering the `!` branch fails 6 of them, including the
regression case. The last is pinned against the REAL log as a property ("no breaking commit lands in Other
or is dropped") rather than a count, since a count fails on the next commit. `test-devtools` 329 → 345,
`verify` 14/14. Previewed against the actual range: all 11 breaking changes now lead the notes.

**Commit that introduced it.** The generator has had this shape since the workflow was written; the `!`
convention arrived later and nothing revisited the categorizer, which is the ordinary way a vocabulary list
goes stale.

---

## 2026-08-16 — two round-2 findings that were recorded rather than fixed, closed

Round 2 raised both and the pass logged them as observations. Both are the same species as the defects the
review existed to find, so leaving them written down would have been the failure `check-encoding` and
`check-links` were each created after: **a rule that is written down and still violated is a missing gate,
not a knowledge problem.**

**1. D63's constraint was a sentence in a document.** Its remedy for the composite silently dropping
`IForgettableMemory` read *"when a capability interface is added anywhere in this library, the wrapper over
it gets a line in the same change"* — while its own diagnosis of the original defect was that **a comment
asserting an invariant is not the invariant**. The class docblock had claimed "It never guesses about
capabilities" while implementing two of three, and nothing but that sentence stopped the fourth capability
going the same way.

*Fix.* `The_composite_implements_every_capability_interface_its_richest_member_does` derives the expected
set by reflection — every interface `GraphMemoryEngine` implements, `CompositeMemoryEngine` must implement
— so it cannot go stale the way a hand-listed set would. The graph engine is the right yardstick because it
is the richest member and the one every `UseGraph` blend wraps. Mutation-checked by removing
`IForgettableMemory` from the composite's declaration while keeping its members, which is exactly the shape
that shipped: the fact fails, and no other test does.

**2. `check-links`' escape unit did not match its match unit.** The Part half was given a soft-joined
two-line window earlier in this same review, and the `link-ok` check was left reading one line. So an
annotation on line *i+1* — the line where a reader actually SEES `Part 53` — was invisible, and the gate
would fire on prose somebody had deliberately annotated. The fix a maintainer reaches for in that situation
is duplicating the token onto both lines, which is how an escape quietly becomes noise.

*Fix.* `link-ok` on either line silences the pair, which is the rule `check-docs` carries in the same breath
as its own window — `pitfalls.md` states it verbatim, *"drift-ok on either line silences the pair"*, and
this gate copied the window without it. **Copying a rule copies its assumptions; here it copied the
mechanism and left the half that makes it usable.** Three guard tests: an annotation on the second line, on
the first, and — the control that stops the widening becoming a hole — an unannotated wrapped reference
still failing.

**Verification.** `test-devtools` 326 → 329, `verify` 14/14, 2,932 passed / 2,953. Latent when found, both
of them: no defect was live in the tree. That is the point at which a gate is cheapest to fix and the point
at which it is easiest to leave alone.

---

## 2026-08-15 — a memory blend dropped the judge's abstention signal, and let every member spend the whole char budget

**Symptom.** `MemoryRecall.Answered` came back `null` on every DI-registered engine, even when a judge had
returned `false`, so `docs/memory.md`'s own "know when the memory has nothing useful" sample could never
fire. Separately, an N-member blend returned up to N × `MemoryQuery.CharBudget` — a budget the caller set
for a prompt.

**Root cause.** `CompositeMemoryEngine`, which `MemoryEngineBuilder.Build` returns for every registration,
built `new MemoryRecall(items, ran)` and dropped the third positional argument; and it passed `CharBudget` to
every member unchanged and never reconciled it at the blend — the two-scopes shape the `Limit` cut beside it
had been added for.

**Fix.** `Answered` folds as a three-value lattice — any `true` wins; `false` if some member judged and none
answered; `null` only when nothing judged — so the no-verifier default never synthesises `false`. The blend
applies `GraphMemoryEngine`'s own char-budget rule verbatim, so a blend and a bare engine cannot answer one
query differently (`docs/DECISIONS.md` **D63**).

**Verification.** `CompositeMemoryEngineTests.A_blend_reports_the_abstention_signal_a_member_produced`,
`A_blend_whose_only_judge_found_nothing_reports_false_not_null`, `A_blend_with_no_judge_anywhere_reports_null`
and `A_blend_honours_the_query_char_budget`.

**Introduced by.** The composite's recall path, which predates both fields' consumers; found by the pre-3.0
review that produced D63.

---

## 2026-08-15 — round 2 of the pre-3.0 review: four regressions round 1 introduced, and the reasoning error under one of them

**Symptom.** All fourteen gates green, 2,923 tests passing, e2e 3/3 — over four behaviour regressions and one
false claim. Round 1's own author verified every finding it acted on and still shipped these, which is the
case for having a round 2 at all: this repository's last comparable pass found five the same way.

---

**1. A rate limit dead-lettered an already-paid render.** `FalQueueProvider.GetAsync` classified <!-- drift-ok: the provider's name when this was recorded -->
`transport = status >= 500`, copied from `ComfyUiProvider.HistoryAsync`. `GenerationRenderJobHandler` turns a
`Failed` poll into `JobOutcome.Fail`, so ONE `429` from fal permanently dead-lettered a render that was still
running and already billed — as would a `401` mid key-rotation, a `403` WAF challenge, or a `408`.

*Root cause is the copy, not the code.* ComfyUI is a loopback server that never rate-limits; fal is a hosted,
paid, rate-limiting API. **A rule copied between two backends inherits the assumptions of the one it came
from**, and those were never stated because on ComfyUI they are always true. Terminal now means a `404` (the
queue does not know this id) or the unconfigured pre-check, and nothing else. The new tests covered `404` and
unconfigured only — the two regimes where terminal IS right, which is `pitfalls.md`'s "pick fixture values
from the regime where they DISAGREE" exactly.

**2. A transport blip dead-lettered a durable job.** `MediaRouter.SubmitAsync`'s new catch mapped EVERY
throw to `Inconclusive`, which surfaces, which the handler fails. Before round 1 the throw propagated and
`JobRunner` retried it. A connection-refused during a deploy went from "retries and succeeds" to "dead-
lettered, permanently". The duplicate-charge reasoning was right for an ambiguous failure and wrong for one
that provably never left the process — **the same distinction round 1 taught `FalQueueProvider` one file <!-- drift-ok: the provider's name when this was recorded -->
over, and did not apply to its own catch.** `NeverReachedTheBackend` now decides it, and such a throw
propagates untouched.

**3. Narrowing removed a capability, on a misreading of the contract.** Round 1 confined SQLite's FTS
expression to `content` so the three backends would agree, reading `IMemoryGraphStore.SeedAsync`'s portable
guarantee as content-only. **That guarantee states a MINIMUM** — *"a node whose content contains … is found
on every backend"* — not a ceiling. SQLite was not exceeding a contract; it was the only backend that could
match an authored `MemoryWrite.Headline`, which is a summary a caller writes precisely so the entry can be
found by it. After the fix, a headline-only match was found by no path on any backend, and `memory-sweep`
could not have seen it because no corpus entry authors a headline disjoint from its content.

Converged by WIDENING instead: `SearchTerms.LikeClause` gained a multi-column overload (per-column
disjuncts, so each trigram index stays usable), Postgres gained `M202608152310_MemoryHeadlineSearch`, the
in-process store reads both, and SQLite's expression is unconfined again. The contract fact is inverted and
still runs on all three backends. **The lesson is about the reading, not the code: a floor and a ceiling look
identical in a sentence that starts "is found".**

**4. The composite removed SOME members and reported success.** `PruneAsync`/`ForgetAsync` fanned out to
whichever members implemented `IForgettableMemory` and silently skipped the rest — the exact outcome the
fan-out exists to prevent, written one paragraph above it. Only `GraphMemoryEngine` implements it, so
`UseCurated("glossary").UseGraph()` — a blend from this library's own README — cleared the graph half, kept
the AUTHORITATIVE half, and returned normally. For the call an application makes when a user withdraws
consent, that is the worst available answer.

**And round 1's own test pinned it**: it put a non-forgettable member in the blend and asserted success. The
composite now refuses unless every member can remove, **checked before anything is removed** — a mid-fan-out
refusal would be a partial remove AND an exception. This takes nothing away: through 2.5.x the interface was
unreachable through a composite at all.

---

**Verification.** Nine new tests across the four, each pinning the regime the original fixture missed: four
retryable fal statuses; both directions of the submit-throw distinction; the headline fact inverted on three
backends; and two composite facts asserting that the capable member is NOT removed when a sibling cannot be.
`verify` green at 14/14, 2,930 passed / 2,952, e2e 3/3. The Postgres schema golden was regenerated and its
diff reviewed line by line: exactly one index added.

**What generalises, and it is not "review harder".** Three of the four are one shape — **a rule moved from
where it was true to where it was not**: ComfyUI's status policy onto fal, a contract floor read as a
ceiling, and a fan-out justification that stopped applying the moment a member could not serve it. The
fourth is the same shape aimed inward: round 1 wrote the transport-versus-ambiguous distinction and then did
not apply it to the code it was writing at the time. **Copying a rule copies its assumptions, and the
assumptions are the part nobody writes down** — because where the rule came from, they were always true.

---

## 2026-08-15 — `check-links` was green over a stale reference in the design CONTRACT, because two blind spots cancelled

**Symptom.** `check-links` reported *"every in-repo reference resolves ✓"* while
`docs/2026-07-17-lyntai-design.md` — the document this repository tells a reader to open first — said a
shipped router rule was *"the open call — `TASKS.md` **Part 40**"* and *"must not be revisited on its own <!-- link-ok: QUOTING the defect this entry is about -->
before it lands"*. Part 40 landed and lives in the archive. This is precisely the defect the gate's Part
half was built for.

**Root cause — two of them, with opposite signs.**

1. **The Part half matched one line at a time.** `check-docs` builds a soft-joined two-line window and its
   comment generalises the rule — *"the unit you match must be the unit the claim is written in… worth
   carrying to any future text gate."* `check-links` was written **three days later** and did not carry it.
   These documents wrap at ~110 columns and a Part reference spans a backtick, a filename and a bold
   marker, so it is among the likeliest claims to straddle a break. This one did: line 804 ended
   `` `TASKS.md` `` and line 805 opened `**Part 40**`.
2. **`declaredParts` read `##`/`###` headings only.** Parts 40 and 42 are filed in the archive as
   `- [x] **Part N — …**` list items, so both were invisible to the record scan.

**The cancellation is the interesting part.** (1) is a false NEGATIVE and (2) a false POSITIVE. Had the
reference not wrapped, (2) would have reported it as *"in NEITHER record"* — wrong, but loud. Had the Parts
been headings, (1) would still have hidden it. **Fixing either alone surfaces the defect; having both kept
the gate quiet for a release.** A measured instance of the shape `pitfalls.md` records for filter chains: a
clean run proves nothing about the stage you did not check.

**Fix.** The Part half matches a soft-joined window, keeping only matches that BEGIN in the current line so
a reference is never double-counted; `declaredParts` recognises the list-item shape alongside both heading
levels. The path half deliberately keeps `line` as its unit — a target is a single token and cannot wrap
mid-name.

**Verification.** Three guard tests — a wrapped reference is caught, a bullet-declared Part counts as
present, and a Part declared in NEITHER shape is still reported (the control that stops the widening making
the check vacuous). On the real tree the fixed gate immediately found three references: the design
contract's, now corrected, and two in `CLAUDE.md`/`CHANGELOG.md` that quote `` `TASKS.md` Part 53 `` as an <!-- link-ok: quoting the illustration, same reason those two carry it -->
ILLUSTRATION of what the gate matches — prose about data, now annotated `link-ok`, which is the case the
gate's own header describes.

**Introduced by.** `check-links` itself (2026-08-14), which was built from the lesson of one incident and
not from the lesson written down for the gate before it.

---

## 2026-08-15 — two of the fourteen `verify` gates had no CLI-entry test, in the file whose premise is that all of them do

**Symptom.** Latent. `cli-entry.test.mjs` exists because a guard whose entry wrapper stops matching
*"starts, scans nothing, prints nothing, and exits 0"* — a green line over an unscanned tree. It drove
eleven of the thirteen scripts that carry such a wrapper; `check-counts` and `check-encoding` were absent.

**Root cause.** The roster is hand-written, one `it(...)` per script, with nothing deriving it from the
scripts on disk. `check-counts` was added by `273d4e0` — the sweep that fixed seven other gates for
reporting success without having checked — and was not entered into it.

**Why these two matter most.** Both are `verify` steps, and `check-encoding`'s own header states that
mojibake *"is silent by construction, so no other gate can see it"*: a dead entry point there means nothing
is scanned for it in `verify` **or** in the pre-commit hook, with a tick printed either way. The exported
`checkCounts`/`checkEncoding` functions are unit-tested and would keep passing throughout.

**Fix.** Both added to the roster. **Not** derived from disk, deliberately: several scripts need arguments
or a hostile environment to produce observable output (`--tree`, `--list`, `LYNTAI_RELEASE=1`), so a
derived roster would either invoke them wrongly or need a per-script exception table — which is the same
hand-maintained list with an extra step. Recorded so the next reader does not re-derive the tradeoff.

**Verification.** `test-devtools` 321 → 326.

---

## 2026-08-15 — a headline-only query found the fact on SQLite and nowhere else

**Symptom.** A node written with an authored headline carrying a word its content does not contain was
returned by `SeedAsync` on SQLite and not on Postgres or the in-process store. Same call, same data, three
backends, two answers.

**Root cause.** `lyntai_memory_node_fts` declares `fts5(headline, content, …)`, and an unconfined FTS5
expression matches ANY indexed column — so SQLite's FTS branch matched headlines. Postgres's GIN index is
`gin (content gin_trgm_ops)` and `InMemoryMemoryGraphStore.Matches` reads `node.Content`; both are
content-only, as is SQLite's own LIKE fallback. So SQLite also disagreed with ITSELF depending on whether
the trigram index happened to hit.

**Why this is a defect and not a divergence.** `storage.md` states the rule: *an ORDERING difference between
backends is a divergence; a different answer to "is the fact found" is a defect.* And
`IMemoryGraphStore.SeedAsync`'s own portable guarantee is written content-only — *"a node whose CONTENT
contains a single ≥3-character query token as a substring is found on every backend"* — so SQLite was the
outlier EXCEEDING the contract rather than the other two falling short of it.

**Fix.** `FtsQuery.Build` takes an optional column and emits `{content} : (…)`; the graph store passes
`content`. No migration, no index, no released schema touched. **The parentheses are load-bearing**: an
FTS5 column filter binds tighter than `OR`, so `content : "a" OR "b"` would confine only the first term —
correct-looking in a single-term test and wrong for every real multi-token query.

**Deliberately NOT done: widening the other two to match headlines.** That is a legitimate, additive change
and a different decision — it needs a Postgres index on `headline` and a recall-quality measurement, and a
divergence fix should not smuggle in a behaviour change nobody measured. If it lands, the contract fact
below is what has to be rewritten on purpose.

**Verification.** Two facts on `MemoryGraphStoreContract`, so they run on all three backends by
construction: a word only in the headline matches nowhere, and — the control that keeps the first honest —
a word in the content matches everywhere. Mutation-checked by removing the confinement: **exactly one of
the 157 cases fails, SQLite's**, which is the proof that the divergence was one-sided and the fix is
targeted.

**Introduced by.** The 2.5.0 memory-graph migration, which indexed both columns while the contract promised
one.

---

## 2026-08-15 — the in-process stores ranked by recency where their own interface docs promise match count

**Symptom.** `RecallAsync(task, "deploy pipeline", limit: 1)` returned a different ENTRY on
`InMemoryMemoryStore` than on SQLite or Postgres: an entry matching one term displaced one matching both,
simply by being newer.

**Root cause.** Both SQL stores order by `{kw.MatchCount} DESC, created_at DESC, id DESC`. The two
in-process stores ordered by `CreatedAt`, `Id` only — while `IMemoryStore.RecallAsync`,
`ICuratedMemoryStore.SearchAsync` and `storage.md` all state that Postgres **and InMemory** rank by matched
terms then recency. With a `limit`, an ordering difference becomes a different answer.

**Fix.** `SearchTerms.MatchCount` — the in-process twin of the `MatchCount` expression `LikeClause` already
builds for SQL — used by both in-process stores. Put beside the tokenization that produced the terms on
purpose: a store that splits a query with `SubstringTerms` and then counts matches its own way is two rules
for one question, which is the shape `MemorySignals.Salience` exists to prevent. With no query every count
is 0, so the documented "most recent first" is unchanged.

**Introduced by.** D55's tokenization convergence, which made admission agree across backends and declared
ranking backend-specific — but declared InMemory's ranking to be term-count, which it never was.

---

## 2026-08-15 — the Postgres graph store opened every connection synchronously, alone among twelve

**Symptom.** No wrong data; a liveness defect. Under concurrent recalls each call blocked a thread-pool
thread for a whole TCP connect plus authentication.

**Root cause.** `PostgresMemoryGraphStore` used `factory.Open()` at all **fourteen** sites, plus a
synchronous `BeginTransaction`/`Commit`. Every other Postgres store in the package uses
`await factory.OpenAsync(ct)`, and `PostgresUsageTracker`'s own docblock states the reason: a network
round-trip inside the async front door must not block a pool thread. On a cold pool, or one at
`MaxPoolSize`, this is thread-pool starvation rather than a slow query. `SeedAsync` runs on every recall.
The cancellation token also could not reach the connect, since `Open()` takes none.

**Fix.** All fourteen converted to `await using … await factory.OpenAsync(ct)`, with the transaction pair
converted alongside; the class docblock now states the rule and why the SQLite twin may open synchronously
(its "connect" is a file handle).

**Verification.** The full Postgres leg, 172/172 green against a real container, and a clean build with zero
warnings. No behavioural assertion is possible for the liveness property itself — stated rather than papered
over.

**Introduced by.** The 2.5.0 graph-store work, which was written from the SQLite store's shape rather than
from its Postgres siblings'.

---

## 2026-08-15 — the hosted MCP endpoint ran the app's tools with no guard gating, reopening a hole closed for the tool loop

**Symptom.** An application that registered an `IGuard` had it enforced when the model drove a tool through
`IToolLoop`, and silently not enforced when a CLI's own agent invoked the same tool through the hosted MCP
endpoint. No error, no log: the tool ran and its output went straight back to the model.

**Root cause.** `ToolFunction` — the `ITool` → `AIFunction` bridge the host exposes — took only the tool and
called `tool.InvokeAsync(...)` directly. `ToolLoop.GatedInvokeAsync` wraps the identical call in
`InspectToolCallAsync` / `InspectToolResultAsync`, and its own docblock states why: *"the tool-loop guard
hook (guards otherwise only cover the chat boundary, not model-driven tool calls)"*. Both paths receive the
same instances from `sp.GetServices<ITool>()`. Neither `ChatOrchestrator` gate covers it either — gate 1 saw
the user message, gate 2 sees only the final answer.

**Why it survived.** `docs/task-archive.md` records item R2, *"Guards don't cover the agent tool loop
(security)"*, closed 2026-07-20 — for `ToolLoop`. MCP hosting shipped later, as a separate package, and
nothing asked the same question of it. A grep for `guard` across both MCP packages returned one unrelated
comment.

**Fix.** The rail is resolved optionally in `AddMcpToolHost` and travels with the tools into
`McpToolHost.StartAsync` and on into `ToolFunction`, which now gates both ways. A Block cannot abort the
CLI's own agent loop the way it aborts this library's, so it is reported to the model as a refusal
observation — the tool does not run and its payload is never produced, which is the enforcement available
from this side. With no rail registered, nothing changes.

**Verification.** Three facts in `McpToolHostTests` driven through a real in-process host and Lyntai's own
MCP client: a blocking rail leaves the tool unexecuted and the payload absent; a replacing rail redacts the
observation; and a host with no rail behaves exactly as before. Mutation-checked — disabling either gate
fails the corresponding fact. **The first mutation attempt reported "applied" and the tests still passed,
because the replacement string never matched**; asserting on the intermediate (the count of sites replaced)
is what caught that, and it is the same lesson `pitfalls.md` records for filter chains.

**Introduced by.** The MCP tool-hosting work, which added a second door onto the tools without asking what
already guarded the first.

---

## 2026-08-15 — MCP tool-host args landed in codex's PROMPT, where a swallowed flag is a spent turn
 <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
**Symptom.** An app registering `AddCodexCliProvider()` together with `AddMcpToolHost(...)` spawned <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
`codex exec … - -c mcp_servers.…`, with the config overrides AFTER the `-` stdin positional. Everything
after `-` is read as prompt text, so the tools the provisioner exists to expose were absent and the turn was
spent on a prompt made of config strings.

**Root cause.** `ICliProviderDialect.BuildCompletionArgs` took only the request, so `CliProviderEngine` <!-- drift-ok: the record names the seam of its day; D159 renamed it after -->
appended the provisioner's args after the dialect's argv. That is correct for a CLI whose argv ends in
options and wrong for one that ends in a positional. `CodexExecArgs` already had the right shape — an
`extraOptions` parameter, with a comment explaining that appending afterwards is exactly what must not
happen — and the agent path used it. The completion path had no way to.

**Why it never bit.** `claude` is the only CLI that has driven the tool-hosting path, and its argv ends in
options, so appending happens to be correct there. The second implementation is where a rule that was
really a coincidence shows up.

**Fix.** The seam carries the args (`docs/DECISIONS.md` **D65**); `CodexCliDialect` passes them to <!-- drift-ok: the record names the seam of its day; D159 renamed it after -->
`CodexExecArgs` as `extraOptions`, `ClaudeCliDialect` appends them and says why it may. <!-- drift-ok: the record names the seam of its day; D159 renamed it after -->

**Verification.** `Tool_host_args_land_before_the_stdin_positional_not_after_it` asserts the `-c` index is
below the `-` index, mutation-checked by making the codex dialect append; plus a control that a dialect
given no tool args builds exactly what it always did.

**Introduced by.** The CLI tool-hosting generalization (1.1), which added the provisioner without giving the
dialect a say in where its args go.

---

## 2026-08-15 — an OpenAI-compatible backend that reported its failure at HTTP 200 was re-sent the same request, then blamed for a malformed body

**Symptom.** A gateway answering `200` with `{"error":{"code":429,"message":"Rate limit exceeded"}}` — the <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
shape aggregators and proxies use — produced `LlmVerdict.Failed` with the detail *"malformed or empty <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
response after retry"*, after the identical request had been sent a second time to the host that had just
said it was rate-limited. The operator was pointed at the response shape; the actual problem was quota.

**Root cause.** `OpenAiCompatibleProvider` read the failure channel only when the STATUS was non-2xx <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
(`if (!response.IsSuccessStatusCode) return MapHttpFailure(...)`). On a 2xx the body went to `TryExtract`,
which returns false for a body carrying no `choices`/`message`/`finish_reason` — so an error-only body fell
into the malformed-body path, which retries once and then reports `Failed`. Streaming had the same shape:
`ParseStreamLine` yields nothing for an error-only SSE line, so the stream ended `Failed: no output
produced` — the right verdict CLASS with no reason.

**Why it matters beyond the message.** `Failed` and `RateLimited` route differently: `Failed` ADVANCES and
takes a dead-host strike, `RateLimited` COOLS the host. So a backend answering honestly in band was
penalised toward being benched, and a second billable request was sent first.

**This is the THIRD instance of one class.** The same "two answer channels, precedence pinned on one" defect
shipped in `CliProviderEngine.CompleteAsync` (2026-08-05, this log) and again on the claude agent session
(`8dac87f`). Both sweeps checked the CLI seams; neither checked the HTTP provider.
 <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
**Fix.** `OpenAiHttp.InBandError(body)` — one reader of the in-band channel for every OpenAI-compatible <!-- drift-ok: the PRE-RENAME name this incident was recorded under -->
surface in the package — consulted BEFORE the retry on the buffered path, and on the zero-content path when <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
streaming. The verdict comes from the shared corpus (`LlmVerdictClassifier.FromErrorText`), never a local <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
heuristic, and carries the same `AuthFailed → NotConfigured` promotion `FromHttpFailure` makes, restated
because that overload needs a failed status to key on and this path has none.
<br>Deliberately narrow: it reports only that an `error` member is present and what it says. It does not
read a `code` as an HTTP status — that mapping is not measured across the aggregators this provider serves.
<br>And on the streaming path it is consulted ONLY when no content arrived, because the mirror-image trap is
real and measured: a bare `{"error":"Reconnecting... 2/5"}` appeared in codex runs that went on to succeed,
so treating every error-ish line as terminal kills healthy calls that recovered.

**Verification.** Five facts in `OpenAiCompatibleProviderTests`: the 429 classifies AND `handler.Requests`
holds exactly one entry (no resend); an in-band 401 with no key is `NotConfigured`; the same WITH a key
stays `AuthFailed` (the control that stops the promotion swallowing every auth error); the streamed twin;
and an error line arriving AFTER content leaves a delivering stream alone. The last was green before the fix
and is what keeps the mirror trap closed.

**Introduced by.** The provider as originally written — the status check has gated the failure channel since
it shipped.

---

## 2026-08-15 — a durable render polled a backend that could never answer, forever

**Symptom.** A `GenerationRenderJob` against fal whose key was rotated out of configuration, or whose
request id fal no longer knew, polled every 15 seconds for the life of the process. The job was never
dead-lettered, never failed and never completed; the reason — *"not configured: BaseUrl and ApiKey are both
required"* — sat in `QueuedOperation.Detail`, where nothing acts on it.

**Root cause.** `FalQueueProvider.PollCoreAsync` mapped EVERY `GetAsync` failure to <!-- drift-ok: the provider's name when this was recorded -->
`QueuedOperationStatus.Running`, and `GetAsync` produces a failure for three unrelated things: an
unconfigured backend, any non-2xx, and any exception. The method's own `<remarks>` justified only the narrow
case — *"the same treatment a transport failure already gets here"* — so the code was broader than the
reasoning written above it. `GenerationRenderJobHandler` reads `Running` as "re-checkpoint and poll again",
which is correct behaviour on an incorrect input.

**Why no test caught it.** The suite pinned the 500 case (`A_transport_failure_while_polling_keeps_the_render
_alive`), which is the regime where the bug is invisible — that case SHOULD report `Running`. No fixture
exercised a 4xx or an unconfigured backend on the poll path.

**Fix.** `GetAsync` now returns a `Transport` flag and `PollCoreAsync` branches on it: a failure that never
reached the queue (5xx, `HttpRequestException`) leaves the render alive; one the queue ANSWERED — a 4xx for
an id it does not know — or a backend with no key at all is terminal. This is `ComfyUiProvider.HistoryAsync`'s
shape verbatim, whose docblock had already reasoned the case through: *"A 4xx or an unconfigured BaseUrl IS
terminal — that id will never resolve, and polling it forever strands the job."* Two sibling backends in one
package answered the same question opposite ways, and only one had written down why.
<br>The fetch path takes the flag and discards it deliberately: a fetch that cannot be completed is a result
the caller acts on now, where a poll is a question that can be asked again.

**Verification.** `A_4xx_while_polling_is_TERMINAL_rather_than_polled_forever` and
`An_unconfigured_backend_polling_is_TERMINAL_rather_than_polled_forever`, with the pre-existing 500 fact
still green — it is the control that stops the fix over-firing into "abandon a render that is still running".

**Introduced by.** `FalQueueProvider` as first written (the 2026-08-04 durable-renders work); the surface is <!-- drift-ok: the provider's name when this was recorded -->
one of the two GEN-VERIFY names as documented-not-measured, though this half is control flow rather than
wire format and needed no key to settle.

---

## 2026-08-15 — a CLI turn that finished cleanly was reported as a stall, and paid for twice

**Symptom.** A buffered `ProcessRunner.RunAsync` whose child exited `0` at the instant its inactivity (or
max-duration) clock fired returned `ProcessResult(-1, <the complete stdout>, …, Inactivity)`. Because
`CliProviderEngine.CompleteAsync` branches on `result.TimedOut` BEFORE it parses stdout, a complete, <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
successful, already-billed CLI turn was discarded as `LlmVerdict.Timeout` — *"stalled, no output for …"* — <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
and the router fell over to the next candidate and paid for a second turn.

**Root cause.** The buffered path decided on the cancellation flag alone
(`if (killCts.IsCancellationRequested)`). `KillTree` is a no-op against a process that has already gone, so
the flag being set does not mean the kill BEAT the child. `StreamLinesAsync`, forty lines away, asked the
fuller question and named the race in a comment — *"unless the child actually finished cleanly first: the
kill can race a clean exit"* — so the guard existed on one path and was absent from the other for a whole
release. The window widens for any child that closes stdout and then lingers (a flush, an atexit hook, a
telemetry upload) while still exiting `0`.

**Fix.** The decision is now one internal function, `ProcessRunner.TimedOut(killRequested, exitCode)`, called
by both paths — the `MemorySignals.Salience` prescription (`pitfalls.md`: one thing read at N sites grows N
rules) applied to a decision rather than a coercion. Two copies kept in step by review is what produced the
divergence; one function makes it unrepresentable.

**Verification.** A four-case `[Theory]` over the truth table, including the case that was wrong
(`killRequested: true, exitCode: 0 → false`). **The race itself cannot be driven deterministically from
outside the class**, which is exactly why the copy that DID carry the guard never had a test either —
extracting the decision is what made it observable at all. Stated rather than papered over: a timing test
here would be flaky, and a flaky test is worse than none.

**Introduced by.** The buffered path's inactivity-clock work; it has never had the exit-code half.

---

## 2026-08-14 — a recall returned more entries than its own `Limit`, because a per-ENGINE bound was never reconciled with a per-QUERY one

**Symptom.** `RecallAsync` returned three items for `Limit: 2`, and none of them was an ordinary hit. No
error and no warning: the caller simply got a larger result than it asked for, which downstream shows up as
a prompt that overruns its budget rather than as anything identifiable as a memory defect.

**Root cause.** `GraphMemoryEngine.RecallAsync` computed
`reserve = Math.Min(authoritative.Count, Math.Max(0, AuthoritativeReserve ?? limit))`. The `?? limit` caps
the DEFAULT; an explicitly configured value was never compared against the limit at all. The line that
follows, `ordinary.Take(Math.Max(0, limit - reserve))`, floors at zero — so once `reserve > limit` the
ordinary half contributes nothing and `reserved` is concatenated whole.

The two numbers live on different scopes and nothing else reconciled them: `AuthoritativeReserve` is an
engine option, sized against `GraphMemoryOptions.DefaultLimit`; `Limit` arrives per query. So the trigger is
the ordinary case — a reserve of `5` against a default limit of `10`, and any caller that passes something
smaller for a tight prompt budget.

**Why no test caught it.** Both existing reserve facts use a reserve BELOW the limit (`1` against `3` and
`4`), which is the only regime where the missing cap is unobservable. Nothing exercised reserve > limit, and
nothing anywhere asserted the plain property that a recall returns at most `Limit` items.

**Fix.** `Math.Min(limit, …)` around the whole expression, so the option can only ever REDUCE displacement —
the only direction its own documentation describes. Objective (1) is unaffected: the default was already
unbounded-within-the-limit and still is. `AuthoritativeReserve`'s XML doc was corrected in the same change; its
last paragraph still described the rejected first version of the mechanism ("applies only to entries
re-admitted BY GRADE"), three lines from the engine comment that says the opposite in capitals.

**Verification.** `GraphMemoryRankingGoldenTests.A_reserve_larger_than_the_query_limit_still_returns_at_most_the_limit`
— red before the fix (3 items), green after, with the eight pre-existing golden facts unchanged.

**Introduced by.** The 3.0 authoritative-reserve work (D56); the option was born with the gap.

---

## 2026-08-14 — a non-finite age poisoned an entry's persisted `Difficulty`, on the reinforcement path the docs recommend

**Symptom.** With a `IMemoryAgePolicy` reporting a non-finite age, `ExpandAsync` persisted
`MemoryDecayState.Difficulty` as `NaN` on the in-process store; on a SQL backend the write threw and
`ReinforceAsync`'s deliberate catch-all swallowed it, so the reinforcement was silently lost instead. Either
way the review log — the artifact that exists to make FSRS parameter fitting possible — recorded a `NaN` row.

**Root cause.** `DsrRetrievability.Reinforce` guards the STABILITY half (`double.IsFinite(increase)`) and its
own comment explains why it must: the increase term depends on `Age`/`Strength`/`StrengthAge`, which arrive
per-call in the caller's state and so cannot be validated at construction the way `DsrOptions` validates its
constants. The DIFFICULTY half, added later by the fsrs-properly work, asserted the opposite in
`NextDifficulty`'s own doc — "every term feeding `D''` is provably finite before the clamp runs".

Both cannot be true. The derived grade is `2 + 2 × Retrievability(state)`, and `Retrievability` is a function
of exactly the age the stability half declines to trust. `Math.Clamp` PROPAGATES `NaN` (IEEE-754), so
`Retrievability` returned `NaN`, `DerivedGrade` returned `NaN`, `NextDifficulty`'s final
`Math.Clamp(_, 1, 10)` returned `NaN`, and `GraphMemoryEngine` wrote it straight to `TouchAsync`.
`DerivedGrade(double)`'s own summary carried the same false premise — "already clamped to `[0,1]` by
`Retrievability` itself".

**Why the recall path looked fine.** It is covered by accident: `MemoryRankingContract.Rankable` drops a
candidate whose retrievability is non-finite, so the poisoned entry never reaches reinforcement.
`ExpandAsync` reinforces a node the caller named with no ranking in between — and
`ReinforceOn = MemoryReinforcementActs.Expansion` is what `docs/memory.md` and this release's changelog
recommend as the measurably better setting, so the unguarded route is the one the documentation points at.

**Fix.** `DerivedGrade(in MemoryDecayState)` reports NO JUDGEMENT for a non-finite retrievability, reusing the
meaning `null` already carries for the Δt=0 bypass: nothing computable happened, so nothing should move.
`Reinforce`'s existing `grade is null` branch then leaves difficulty at its already-coerced, finite value.
Both over-claiming doc paragraphs corrected in the same change.

**A distinction the first attempt got wrong.** Only `NaN` is uncomputable. `+Infinity` age gives
`Math.Pow(+Infinity, decay)` with a negative exponent — exactly `0`, "fully forgotten" — and derives a real
Hard grade; `-Infinity` was always caught by `Age <= 0`. A first test asserted `null` for all three and failed
on `+Infinity`, which was the TEST being wrong rather than the fix. The pinning fact now says which is which.

**Verification.** `DsrPathologyTests.A_non_finite_age_never_produces_a_non_finite_grade_or_difficulty` and
`Expanding_under_a_non_finite_age_policy_never_persists_a_non_finite_difficulty` — both red before, green
after. The second uses `InMemoryMemoryGraphStore` deliberately: on a SQL backend the poisoned write throws and
is swallowed, so the stored value stays finite and the fact would pass while the defect was live.

**Introduced by.** The fsrs-properly difficulty work (D49's follow-up), which added a second consumer of
`Retrievability` without carrying the finiteness reasoning the first one already had.

---

## 2026-08-14 — a multi-word CJK query produced NO search terms, on every backend, because one short-circuit skipped the short grams

**Symptom.** A keyword recall whose tokens are all short CJK words — `"配偶 客户"` ("spouse", "client"), two
ordinary two-character Chinese words — matched nothing on any storage backend. No error, no exception: the
query simply returned no keyword hits, which is indistinguishable from "nothing was stored". Found
2026-08-14 by a code-review agent reading `SearchTerms`, and confirmed by executing the method rather than
by reasoning about it.

**Root cause.** `SearchTerms.SubstringTerms` short-circuited on the index pass:

<!-- compile-skip: the defective body AS IT WAS, quoted from inside SearchTerms — `Extract` and
     `ShortGrams` are private statics of that class, so the fragment cannot stand alone, and supplying a
     context for it would mean re-declaring the very method this entry is about. -->
```csharp
var terms = Extract(raw);
return terms.Count == 0 ? terms : [.. terms, .. ShortGrams(raw)];
```

`Extract` emits 3-grams (the trigram-index floor), so a token of exactly two Han characters yields nothing.
With EVERY token below that floor, `Extract` returns empty and the ternary returns immediately — never
calling `ShortGrams`, which exists precisely to carry those two-character words and would have returned
`["配偶", "客户"]`. `LikeClause`'s own `terms.Count == 0` fallback then substituted the whole trimmed query
as a single pattern, `%配偶 客户%`, demanding that exact phrase *including the space* — which ordinary prose
never contains.

**Why it hid for so long.** Three coincidences.
1. **The single-token case works by accident.** `"配偶"` alone also yields no terms, and the whole-query
   fallback is then `%配偶%` — exactly what the term-based clause would have produced. Every existing test
   used one token.
2. **A long neighbour masks it.** `"配偶 叫什么名字"` makes `Extract` non-empty, so the short grams ARE
   appended and `配偶` survives. The same token was kept or dropped according to its neighbours — which is
   the tell, and no design would choose it.
3. **The rescue built for this case defeated itself.** Postgres runs a narrow pass, then consults
   `HasShortSpacelessTerms` — which calls `ShortGrams` DIRECTLY and correctly answered `true` — and paid a
   second round trip to widen. That widening called `SubstringTerms`, hit the same short-circuit, and
   returned the same empty list. The pass that exists to rescue short CJK words rescued nothing while
   costing the sequential scan it was budgeted for.

**Fix.** Union the two sources unconditionally, de-duplicated across the union (every shipped
`ScriptProfile` uses index 3 / substring 2 so no gram can repeat today, but `ScriptProfile` is public and
consumer-constructible, and equal lengths would otherwise double-count a gram in `LikeTermClause.MatchCount`
and distort the ordering that expression exists to provide). Single-token and all-ASCII behaviour is
byte-identical: `Spaced` does not expand, so an English query gains nothing.

**Verification.** `SearchTermsTests.Short_grams_survive_when_every_token_is_below_the_index_floor` pins the
multi-token case and the neighbour asymmetry; two sibling facts pin the single-token and ASCII paths that
must NOT change. Executed before and after against the real method:
`"配偶 客户"` → `[]` before, `[配偶, 客户]` after. Full affected suites green (1386 passed), including the
corpus goldens, the CJK recall tests and the Postgres leg.

**Introduced by** the D55 tokenization work that added `ShortGrams` — the short-circuit was carried over
from when `SubstringTerms` had only one source and empty meant empty. Unreleased, so no shipped version
carries it.

---

## 2026-08-14 — the one-line memory path ignored two registered policies, because one engine had two constructors' worth of call site

**Symptom.** None that surfaces as an error. `services.AddLyntai(cfg => cfg.UseSqliteStorage(…).AddMemory()
.AddMemoryVerification())` builds, resolves, remembers and recalls — and the verification policy is never
called. The only observable is recall QUALITY, which a consumer has no baseline for: they enabled the
feature, saw results, and had no way to learn it was inert. The identical registration behind
`AddMemoryEngine("m", e => e.UseGraph())` worked, so the difference was invisible unless someone compared
the two paths. Found 2026-08-14 during the 3.0 pre-freeze whole-repo review, by reading the two call sites
side by side rather than by any failing test.

**Root cause.** `MemoryEngineBuilder` constructed `GraphMemoryEngine` in TWO places — `UseGraph` (the
configured path) and `UseBestAvailable` (what `AddMemory()` resolves to) — each with its own copy of a
fourteen-argument list. `annotation:` and `verification:` were added to the first when those seams shipped
and never to the second, so the zero-configuration path passed neither and the engine took its documented
model-free floor for both. Nothing could catch it: the parameters are optional, so omitting them compiles;
the engine's fallback is a real, supported behaviour, so it does not throw; and every existing wiring test
exercised `UseGraph`. This is `.agents/knowledge/pitfalls.md` §DI/config's *"a documented option that isn't
wired"* for the third recorded time, and the first where the unwired option is the one its own registration
doc calls **the single largest recall-quality lever the subsystem has**.

**Fix.** One construction site — a private `BuildGraph(sp, full, store, …)` carrying the DI reads and the
five per-engine overrides. `UseGraph` passes its overrides; `UseBestAvailable`, which has no configuration
surface to name one with, passes none, and null already means "take the container registration" for every
one of them. The behaviour change is exactly that the one-line path now honours those two registrations;
nothing else moves. Fixing the SHAPE rather than adding the two missing arguments is the point: a second
copy kept in step by memory is how this happened, and the next engine parameter would have done it again.

**Verification.**
`GraphMemoryWiringTests.The_one_line_AddMemory_path_honours_a_registered_annotation_and_verification_policy`
registers recording policies through the container, drives `AddMemory("m")`, and asserts BOTH were consulted
— red against the old wiring (`Expected: ["the spouse is called Alice"]  Actual: []`), green after. Full
`verify` green: 13 gates, 2727 passed / 2748.

**Introduced by** the commits that added each seam — `annotation:` with the subject-linking work (D55) and
`verification:` with D59 — neither of which touched `UseBestAvailable`. Both are unreleased, so no shipped
version carries the defect.

---

## 2026-08-11 — the version-authorship guard reported "no problems" whenever git could not answer

**Symptom.** None, again by construction: `check-version-bump` exits 0 and prints nothing on a clean index,
which is byte-for-byte the output it produced when it could not read the index at all. A corrupt
`.git/index`, a missing `git`, or a cwd with no repository anywhere above it each yielded a passing
pre-commit guard. The pre-commit hook only masked it because `check-sensitive` runs first and fails closed
on the same condition, so the hook path usually stopped anyway — `node devtools/dev.mjs check-version` did
not. Found 2026-08-11 while writing that guard's tests (`docs/task-archive.md` Part 60), filed as Part 62, fixed here.

**Root cause.** `stagedDiff` wrapped `git diff --cached` in `try { … } catch { return '' }`. The empty
string is exactly what a file with no staged changes produces, so every failure was laundered into the
benign case and the three rules above it saw "nothing staged". The comment above it named the benign case
it was written for and the catch was never narrowed to it — this is fail-OPEN on the one check standing
between a hand-authored `<VersionPrefix>` and D19's silently-skipped release.

**Fix.** `stagedDiff` throws `StagedDiffFailure` instead; `checkVersionBump` catches it, reports it as a
problem (so every caller blocks by default) and also returns it as `gitError`, because the remediation is
the opposite one — "stop hand-editing the version" is nonsense advice for a corrupt index, and the CLI now
prints a different block for it. The benign cases were MEASURED before the catch was narrowed, not assumed:
`git diff --cached -- <file>` exits 0 with empty output for a file with no staged change, for a file that
does not exist, **and for a repository with no HEAD** (a fresh clone's first commit). All three still pass.
Not a git failure either, and worth knowing: a cwd that is not itself a repository, because git walks up.

**Verification.** `check-version-bump.test.mjs` → "when GIT ITSELF fails, the guard fails CLOSED" (6 tests:
a really corrupt index, an injected `ENOENT` for the spawn-failure branch, git's own stderr surfaced, one
problem rather than one per file, the `LYNTAI_RELEASE` hatch still short-circuiting before git is asked, and
the CLI's own exit-1 branch driven end to end through a bogus `GIT_DIR`), plus two new benign-case tests
pinned FIRST. Mutation-checked: restoring the `return ''` reddens exactly those 6 and leaves the 16 benign
ones green.

**Introduced.** `check-version-bump.mjs` at its creation; latent in every run since.

---

## 2026-08-11 — check-docs exempted the whole CHANGELOG, and the first fix for it was inert

**Symptom.** A `## Unreleased` entry asserted a behaviour the code had since changed, plus the retired
justification for it, and `check-docs` reported 39 docs clean with it present (measured 2026-08-09). A human
reviewer caught it — the exact failure `docs/DECISIONS.md` D42 created the gate to prevent. A paragraph five
lines below in the same bullet was corrected in the same editing pass, so the text was read and the stale
claim still survived.

**Root cause.** Two, one behind the other. (1) `HISTORICAL` exempted `CHANGELOG.md` wholesale on the
rationale that a record is "accurate BY using the vocabulary of its day" — true of a released section and
false of `## Unreleased`, which describes behaviour that has not shipped and can still change under the
words describing it. (2) Narrowing that exemption changed NOTHING, because `IN_SCOPE` runs first and had
never listed `CHANGELOG.md` at all: the file was excluded one stage earlier, and the gate printed the same
clean line either way. The second cause was found by probing the gate (asking what was in its file list and
how many lines it would scan) rather than by reading its exit code, which is the only way a filter-chain
edit can be verified.

**Fix.** `CHANGELOG.md` added to `IN_SCOPE`, plus a new `LIVE_PREFIX` rule that scans it down to the first
released `## <version>` heading and no further; the two-line wrap window is clipped at the same boundary so
it can never join a live line to a historical one. `check-samples` imports the same boundary rather than
keeping a second copy of the answer. One `retiredTerms` pattern was widened in the same pass, because the
first real run showed the same claim caught in one phrasing and missed, four hundred lines earlier, in
another: "only reads … never writes it back" versus "ours reads … never writes it back". <!-- drift-ok -->

**Verification.** `check-docs.test.mjs` → "CHANGELOG.md is historical only BELOW its first released heading"
(7 tests, including `IN_SCOPE('CHANGELOG.md')` itself — the assertion that fails against the inert first
attempt — a released section staying exempt, and the window not reaching across the boundary), plus
`check-samples.test.mjs` → the same split for a fenced block. Mutation-checked 4 ways (drop it from
`IN_SCOPE`; drop the `LIVE_PREFIX` rule; remove the prefix clip; move the boundary three lines) — each
reddens 1–4 tests. On the real repository the first run reported 3 stale passages: two fixed, one
`drift-ok`-annotated (it names the policy as a mutation's value, never as a default).

**Introduced.** The exemption in `6837ba3` (2026-08-08), with `check-docs` itself.

---

## 2026-08-11 — the leak guard never scanned a file whose NAME is non-ASCII, and called it a deletion

**Symptom.** None, which is the whole problem: `check-sensitive --tree` reported `clean` over a tree
containing a file with a dev-machine path in it. Reproduced by the first fixture that named a document in
CJK — `docs/灵台.md`, holding a synthesized Windows user-home path — while `docs/plain.md` with the identical <!-- link-ok: guard FIXTURE names, never files here -->
content was flagged. Found while writing this guard's first tests (`docs/task-archive.md` Part 60), not by any run.

**Root cause.** `git ls-files` C-QUOTES a path containing any non-ASCII byte: `docs/灵台.md` comes back as <!-- link-ok: guard FIXTURE names, never files here -->
the literal string `"docs/\347\201\265\345\217\260.md"`. That name matches no file on disk, so `readFileSync`
threw `ENOENT` — and the ENOENT branch of the scan classifies ENOENT as *a tracked file deleted from the
working tree*, a real and legitimate mid-refactor state that is deliberately skipped rather than
fail-closed (added earlier so a refactor did not look like a leak report). The two behaviours compose into a
false PASS: the file is silently not scanned, and the only output is a line saying one tracked file was
deleted. Staged mode had the same root cause with the opposite ending — `git show :"docs\347…"` fails, which
lands in `unreadable` and correctly fails closed, so the pre-commit hook blocked with a confusing git error
while `verify` sailed through. `check-docs` had the identical defect via `git ls-files`, ending in its bare
`catch { continue; }`: an in-scope document with a CJK name was never scanned and never reported as unscanned.

**Fix.** `-z` on every git path listing, split on NUL instead of newline — `git ls-files -z` in
`check-sensitive.mjs`'s `sources()` and in `check-docs.mjs`'s `trackedFiles()`, and
`git diff --cached --name-only --diff-filter=ACM -z` for the staged list. `-z` disables quoting entirely, so
paths arrive as raw bytes and both readers agree with git about how a name is spelled. No pattern, scope or
classification logic changed.

**Verification.** `devtools/scripts/__tests__/check-sensitive.test.mjs` → "sees a leak in a file whose NAME
is non-ASCII": a fixture repository with `docs/灵台.md`, asserting `sources()` returns the path raw, that <!-- link-ok: guard FIXTURE names, never files here -->
`checkSensitive` returns 1 naming `docs/灵台.md:1`, and that the run does NOT report it as a deletion (the <!-- link-ok: guard FIXTURE names, never files here -->
last assertion is the one that fails against the old behaviour). Twin in
`check-docs.test.mjs` → "returns a NON-ASCII path unquoted". Both fail against the pre-fix scripts.
Adjacent regression cover added at the same time: the deletion branch itself still passes (a genuinely
deleted tracked file is reported and does not block), so the fix did not simply disarm it.

**Introduced.** `check-sensitive.mjs` in `55c079b` (2026-07-17, the original scaffolding);
`check-docs.mjs` in `6837ba3` (2026-08-08). Latent in every run of both since.

---

## 2026-08-11 — check-packages crashed instead of reporting when the Baselines directory was absent

**Symptom.** `readdirSync` `ENOENT` stack trace out of `check-packages`, naming no package, when the last
file in `tests/Lyntai.Tests/Api/Baselines/` is deleted (a directory with no files does not exist in git, so a
fresh branch that deletes a package's baseline can reach this).

**Root cause.** The orphan-baseline sweep enumerated the baseline directory unconditionally, after the
per-package loop had already collected the correct `no API baseline` problems. The exception discarded them.

**Fix.** `existsSync` first; an absent directory yields an empty list, so the per-package problems are
reported instead. Fails closed either way — this only changes a stack trace into the report the operator
needed.

**Verification.** `check-packages.test.mjs` → "the API baseline file" and "returns 1 and prints every problem
with its fix", both of which delete the only baseline and assert the *reported* problem.

**Introduced.** `d9ab870` (2026-08-04), with the gate.

---

## 2026-08-09 — all three backends cut a long-quiet exact fact at the candidate LIMIT, not just the WHERE

**Symptom.** `IMemoryGraphStore.SeedAsync` documents, in prose, that authoritative material is admitted
unconditionally. The predicate half of that promise was fixed the same day (the entry directly below this
one), but a second route to the same exclusion survived it: every backend's `SeedAsync` ordered candidates by
`last_recalled_position DESC` and took a capped number of rows. A long-quiet exact fact — one nobody had
touched since it was written — has the *lowest* `last_recalled_position` in its scope, so it sorts last, and
the `LIMIT` cuts it before the engine ever ranks anything. This is D41's rejected behaviour ("faintness never
excludes") reached by ordering instead of by predicate — the row was never excluded by the `WHERE`, only by
running out of `LIMIT` before reaching it.

**Root cause.** `SqliteMemoryGraphStore.SeedAsync`'s LIKE and no-query branches, `PostgresMemoryGraphStore
.SeedAsync`'s single query, and `InMemoryMemoryGraphStore.SeedAsync`'s LINQ pipeline all ordered candidates by
recency alone (`ORDER BY n.last_recalled_position DESC, n.id DESC` / `.OrderByDescending(n =>
n.LastRecalledPosition)`) before applying the `limit`. The grade carve-out in the `WHERE`/`.Where(...)`
predicate (fixed in the entry below) guarantees an authoritative row is never *filtered out* — it says
nothing about whether the row survives the `LIMIT` that runs after the filter and before the caller ever sees
a rank.

**Fix.** Grade now leads every seed ordering, ahead of recency: `ORDER BY (n.grade = @authoritative) DESC,
n.last_recalled_position DESC, n.id DESC` on both relational backends (`SqliteMemoryGraphStore.cs`'s LIKE and
no-query branches; `PostgresMemoryGraphStore.cs`'s single query, both call sites), and
`.OrderByDescending(n => n.Grade == MemoryGrade.Authoritative).ThenByDescending(n =>
n.LastRecalledPosition).ThenByDescending(n => n.Id)` on `InMemoryMemoryGraphStore.cs`. Exact facts now occupy
the head of the candidate set regardless of how stale they are, so the `LIMIT` cuts fresher associative
material first.

**Deliberately NOT changed: `SqliteMemoryGraphStore.Merge`.** Task 1's reserved-capacity `Merge` (which
combines the FTS branch's matches with a separately-fetched exact-facts query) already guarantees survival
past ITS limit by construction — it reserves capacity for exact facts rather than relying on ordering. An
earlier draft of this fix flipped `Merge` to put exact facts first too; that was wrong, because `Merge`
renormalizes `Relevance` over the merged order, and ordering exact facts first would hand them the *top* of
the gradient and outrank every genuine match — the opposite of the intent (see `Merge`'s own XML doc and
`Exact_facts_survive_a_full_page_of_matches`, which pins the current order).

**Amended 2026-08-09 (final branch review): `Merge` DID need one change, in the other direction.** It sent
*all* of `exact` to the tail, including rows that were also a top bm25 match — the `exactIds` filter stripped
those out of the matched portion and re-appended them last. An exact fact that directly ANSWERS the query
therefore took the bottom of the gradient (`≈ 1/merged.Count` where pre-branch it kept `≈ 1.0`), and because
`GraphMemoryEngine.RecallAsync` ranks by `Relevance × Retrievability × HopAttenuation^Hop` and then
`.Take(limit)`s, it could be dropped from recall outright — strictly worse than pre-branch. The partition is
now on `matched`'s ids, so only genuine non-matches are tail-ordered; the paragraph above stands for the
*ordering of non-matches*, which is unchanged. Pinned by
`SqliteMemoryGraphStoreTests.An_exact_fact_that_matches_the_query_keeps_its_earned_position` — red at
`Relevance 0.0999…` before the change, green after — which is the case both tests named above structurally
cannot see, because each uses an exact fact matching nothing.

**Verification.** `MemoryGraphStoreContract.Seeding_admits_a_long_quiet_exact_fact_over_fresher_material`:
one authoritative fact, then 60 fresher associative writes in the same scope, `SeedAsync(..., limit: 10)`
must still return the authoritative fact. Wired against all three backends
(`SqliteMemoryGraphStoreTests.Exact_survives_the_limit`, `InMemoryMemoryGraphStoreTests
.Exact_survives_the_limit`, inline in `PostgresStorageTests.Graph_store_satisfies_the_contract`, coverage
guard bumped 19→20). Red before the fix on all three
(`node devtools/dev.mjs test --filter "Exact_survives_the_limit|Graph_store_satisfies_the_contract"`:
`Assert.Contains() Failure` — the count assertion passed (10 returned), the membership one did not — on
SQLite, InMemory, and a real Postgres container), green after (3/3). Full `--filter "MemoryGraphStore"`
regression: 43/43, including `Exact_facts_survive_a_full_page_of_matches` and
`Upsert_then_seed_by_single_token_substring` (`Assert.Single`, unaffected by the reordering). `node
devtools/dev.mjs verify` green: 1910 passed, e2e 3/3.

---

## 2026-08-09 — SQLite's FTS seed path silently dropped an authoritative fact the query didn't match

**Symptom.** `IMemoryGraphStore.SeedAsync` documents, in prose, that AUTHORITATIVE material is admitted
unconditionally — "the query does not exclude them." On SQLite this was false whenever the query's trigram
index matched *something else* in scope: an exact fact sharing no trigram with the query was silently not
seeded. Ask about "restaurant" and a stored dietary constraint never reaches the prompt.

**Root cause.** `SqliteMemoryGraphStore.SeedAsync`'s FTS branch (`src/Lyntai.Storage.Sqlite/SqliteMemoryGraphStore.cs`,
introduced in `5756755` *feat(storage): persist graph memory on SQLite*) filtered its `MATCH` query on
`engine`/`task_key`/`scope` only. The `authoritative` parameter was bound into the query's parameter object
but never referenced in the SQL. Worse, `if (hits.Count > 0) return hits;` returned as soon as the trigram
index matched anything, before ever reaching the LIKE branch further down — which *does* carry the grade
carve-out (`n.grade = @authoritative OR n.content LIKE @pattern`). So the carve-out existed in the code, just
on a branch that a matching query never reached. Postgres (`PostgresMemoryGraphStore`) and InMemory
(`InMemoryMemoryGraphStore`) apply the carve-out directly in their query/filter and were already correct.

**Fix.** When the FTS branch gets a hit, fetch the scope's authoritative facts in a second query (ordered by
`last_recalled_position DESC, id DESC`, same shape as the LIKE branch) and merge them with the matched set
via a new `Merge` helper. `Merge` gives exact facts RESERVED capacity rather than appending them after a full
page of matches and truncating the tail — `matched` is itself `LIMIT`-bound, so an append-then-truncate drops
every exact fact whenever the query alone fills `limit`, which is the same defect wearing a hit-count
condition (caught in review before it shipped). The merged list is then renormalized as one `Relevance`
gradient — matches lead, exact non-matches take the low end — because `Relevance` is a per-query rank
position, and splicing two independently-1.0-topped batches would report a fact that matched nothing as the
best hit for the query. Only runs when the trigram index matched something at all: with no match the
existing fallback to LIKE (which already carries the carve-out) still applies.

**Verification.** Two tests, at two different scopes. The backend-agnostic contract fact,
`MemoryGraphStoreContract.Seeding_admits_authoritative_material_the_query_does_not_match` (one exact fact,
one non-matching associative note — both must come back), is wired against all three backends
(`SqliteMemoryGraphStoreTests.Admits_exact_on_query_path`, `InMemoryMemoryGraphStoreTests.Admits_exact_on_query_path`,
and inline in `PostgresStorageTests.Graph_store_satisfies_the_contract`) and pins the ORIGINAL defect —
red before the fix (SQLite only; InMemory and Postgres already passed), green after on all three
(`node devtools/dev.mjs test --filter "Admits_exact_on_query_path"`: 2/2 SQLite+InMemory;
`--filter "Graph_store_satisfies_the_contract"`: 1/1 against a real Postgres container).

A second, SQLite-only test, `SqliteMemoryGraphStoreTests.Exact_facts_survive_a_full_page_of_matches`, pins
the `Merge` mechanism itself — reserved capacity and renormalized relevance — by writing 12 matching notes
against a `limit` of 10, so the query branch alone fills the page and an append-then-truncate `Merge` would
silently drop the exact fact again. It stays SQLite-only rather than joining the shared contract fact: no
other backend merges two independent queries (InMemory and Postgres admit an exact fact in the SAME
query/filter as the match, so there is nothing to merge), and `Relevance < 1` is not a portable assertion:
only SQLite computes a non-trivial relevance gradient at all. Red against the pre-fix
append-then-truncate `Merge` (`Sequence contains no matching element` — the exact fact is entirely absent),
green after
(`node devtools/dev.mjs test --filter "Exact_facts_survive_a_full_page_of_matches"`: 1/1). Full
`--filter "MemoryGraphStore"` regression run: 41/41, including `Fts_stays_in_sync_after_a_delete` and
`Cjk_substring_recall`, the two other tests exercising the same branch.

*(Whether the same reserved-capacity truncation defect exists in InMemory/Postgres when their own match count
exceeds `limit` is a separate question — tracked and fixed as part of the grade-priority ordering work, not
this fix.)*

---

## 2026-08-05 — a non-zero exit code masked a CLI backend's own account of a failed turn

**Symptom (reported by a consuming app, filed as `TASKS.md` CLI15).** A `codex` turn run against an account <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
whose login had expired came back as a bare `LlmVerdict.Failed` whose detail was <!-- drift-ok: the PRE-MERGE name this incident was recorded under -->
`exit 1: Reading prompt from stdin...`. The actual failure — a 401 — appeared nowhere, so the app told its
user the CLI was missing or not on PATH. The right remedy was "log in again".

**Root cause.** `CliProviderEngine.CompleteAsync` returned on `result.ExitCode != 0` *before* it parsed
stdout, classifying the stderr tail. The dialect's in-band `CliOutputEventKind.Failure` — which carries the
backend's own message and is what makes the verdict actionable — was therefore never read on that path.

The two halves arrived in the **same** commit, `58a5657` (*feat(cli): generic CLI provider engine + codex
backend…*), which is why nothing looked wrong: the in-band failure vocabulary was added because codex reports
a failed turn **at exit 0**, and that measured case works correctly. Nobody asked what should happen when a
backend does *both*, and no test paired them. A consumer's measurement supplied the missing case.

Two consequences, not one. The detail was wrong (chatter instead of the reason), and so was the **verdict**:
`AuthFailed` benches the host for the cooldown window, `Failed` merely advances — so a fleet-wide credential
problem kept being retried against the same backend.

**Fix.** `src/Lyntai.Core/Llm/Cli/CliProviderEngine.cs` — parse stdout first; a reported in-band failure wins <!-- link-ok: the entry names the path AS IT WAS; D154 NS-4 moved the directory to src/Lyntai.Core/Inference/Cli · drift-ok: same reason, for the slashed-path rule -->
and is classified, with the exit code kept in the detail as context (`exit {code}: {message}`). The exit-code
reply is unchanged when the backend reported nothing in band. This is the ordering `StatusAsync` already
used ("parse the answer, then fall back to the exit code"); the completion path simply never had it.

**Verification.**
- Three failing tests first, all red before the change and green after: `CliProviderEngineTests`
  `A_reported_failure_wins_over_a_NONZERO_exit_and_its_stderr_chatter` (generic seam, `FakeCliDialect`),
  `CodexCliProviderTests.An_in_band_failure_is_classified_even_when_the_process_ALSO_exits_nonzero`
  (the measured JSONL pair), and `…_over_a_real_spawn` (the same pair through `codex-stub.mjs`, so the
  ordering is pinned against a real exit code and a real stderr rather than a hand-built `ProcessResult`).
- A fourth test, `A_nonzero_exit_with_NO_reported_failure_still_reports_the_exit_and_its_stderr`, pins the
  half that must **not** change — it passed before and after.
- `devtools/scripts/codex-stub.mjs` grew the measured `AUTH_ERROR_EXIT` shape (a bare `error` line whose
  `message` is a **string**, a `turn.failed` whose `error` is an **object**, stderr chatter, non-zero exit).
  While there, its three prompt-marker branches stopped calling `process.exit()` mid-write and set
  `process.exitCode` instead — exiting with queued stdout writes can drop the very lines a test asserts on
  (`.claude/rules/windows-machine.md` §Scripts and exit codes).
- `node devtools/dev.mjs verify` green.

**Not affected, checked rather than assumed.** `CliProviderEngine.StreamAsync` already ends the stream on the
in-band `Failure` event before the runner's non-zero-exit `ProcessRunException` can surface, and both
`ClaudeAgentSession` and `CodexAgentSession` suppress a second terminal via their `sawTerminal` guard — so
the "one failure reported twice" half of the consumer's report was already handled everywhere except here.
