# Lyntai.Dreaming — a host recipe over one memory store

How a host reads one store three ways and dreams over it. The memory contract this stands on is
[`docs/memory.md`](../../docs/memory.md); what each dream measured is
[`docs/memory-measurements.md`](../../docs/memory-measurements.md).

## One store, three verbs — lookup, wander and dream

[Lyntai.Dreaming](Lyntai.Dreaming.csproj) is a referenceable, non-packable sample.
Reference the project or take its sources including the linked vector collection address alongside Core and Storage.Basic. The
[SQLite example in the tests](../../tests/Lyntai.Tests/Memory/DreamingTests.cs) exercises review, restart and undo.
Use `lookup` to find evidence, `wander` to follow associations and `dream` to propose refinements.
The first two are lenses. The third is an explicit host operation with a separate approval step.

**Evaluate on your own questions.** The [agent comparison](../../docs/memory-measurements.md#dreaming-with-intuition-review-2026-12-18)
measures answers, reading cost and whether the reader could reach a complete answer within budget.
The [incident benchmark](../../docs/memory-measurements.md#dreaming-over-past-incidents-2026-12-17)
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
   `Off` makes no separate check. An association needs no check, and under the default recipe it states the use
   it enables (`DreamRecipe.LinkUse`). A claim with no stated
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
The [level tests](../../tests/Lyntai.Tests/Memory/DreamingLevelsTests.cs)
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
opens a `wander` page with lookup's top hit, the arrangement every dreaming record since the sequence replay
(2026-12-18) was read with. Giving a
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
The [agent bench](../../bench/Lyntai.Benchmarks/DreamAgentBench.cs) selects a strong route at the host,
using `AddCodexCliProvider` with `-c model_reasoning_effort=high` and a single candidate
`codex-cli` with model `gpt-6.3-astra`. The deployment can change the model. The tier records the observed
attempt. The CLI does not independently report what served it. No dream has been shown to beat the originals:
on one private memory no generator's dream read above the same session's originals by more than the readings'
noise, so dreaming stays opt-in. A host that dreams for another reason, such as links or intuitions, uses
DeepSeek at effort `high`, which broke even with the originals at about half of maximum effort's output tokens;
maximum broke even too, for about five times Claude's output tokens. Which generators were read, and what is not
yet measured, is `docs/DECISIONS.md` **D399** and the two sections cited below. The recipe stays experimental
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
