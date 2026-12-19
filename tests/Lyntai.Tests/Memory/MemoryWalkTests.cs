using Lyntai.Memory;
using Lyntai.Memory.Engines;

namespace Lyntai.Tests.Memory;

/// <summary>The merge rule, which is the part a hand-rolled walk gets wrong. Pure — no engine, no I/O.</summary>
public class MemoryWalkMergeTests
{
    private static MemoryItem Item(string engine, string id, string headline, string? content) =>
        new(new MemoryRef(engine, id), headline, content, MemoryGrade.Associative, 0.5, 0.5, 0);

    [Fact]
    public void Identity_is_the_whole_reference_so_two_engines_may_share_an_id()
    {
        // Both bench harnesses key on Reference.Id alone and get away with it because they run ONE engine.
        // On a composite, two members can each own id "1" — and collapsing them loses a fact silently.
        var state = new MemoryWalkState(10);
        state.BeginStep();

        state.Hold(Item("a", "1", "from engine a", null));
        state.Hold(Item("b", "1", "from engine b", null));

        Assert.Equal(2, state.Items.Count);
    }

    [Fact]
    public void An_arriving_item_with_content_upgrades_a_held_headline()
    {
        var state = new MemoryWalkState(10);
        state.BeginStep();
        state.Hold(Item("a", "1", "the headline", null));

        state.BeginStep();
        state.Hold(Item("a", "1", "the headline", "the full content of the entry"));

        Assert.Equal(1, state.UpgradedCount);
        Assert.Empty(state.NewItems);
        var only = Assert.Single(state.Items);
        Assert.Equal("the full content of the entry", only.Content);
    }

    [Fact]
    public void The_upgrade_is_semantic_not_by_length_so_a_longer_headline_does_not_win()
    {
        // An AUTHORED headline can be longer than the content it heads. The harnesses use
        // `body.Length > held.Length` as a proxy; the two agree on their corpora and differ here.
        var state = new MemoryWalkState(10);
        state.BeginStep();
        state.Hold(Item("a", "1", "a very long authored headline indeed", "short body"));

        state.BeginStep();
        state.Hold(Item("a", "1", "a very long authored headline indeed", null));

        Assert.Equal(0, state.UpgradedCount);
        Assert.Equal("short body", Assert.Single(state.Items).Content);
    }

    [Fact]
    public void The_cap_gates_discoveries_and_never_upgrades()
    {
        var state = new MemoryWalkState(2);
        state.BeginStep();
        state.Hold(Item("a", "1", "first", null));
        state.Hold(Item("a", "2", "second", null));

        state.BeginStep();
        state.Hold(Item("a", "3", "a third entry the cap must refuse", null));
        state.Hold(Item("a", "1", "first", "the first entry in full"));

        Assert.Equal(2, state.Items.Count);
        Assert.Empty(state.NewItems);
        Assert.Equal(1, state.UpgradedCount);
        Assert.Equal("the first entry in full", state.Items[0].Content);
    }

    [Fact]
    public void Arrival_order_is_preserved_and_nothing_is_re_ranked()
    {
        // Nothing may re-rank across steps: an expanded neighbour reaches the caller with a Relevance from a
        // read that never asked a relevance question (GraphNode.Matched is null for a graph walk), and
        // MemoryItem does not carry Matched. Ranking on it is D97 one layer out.
        var state = new MemoryWalkState(10);
        state.BeginStep();
        state.Hold(Item("a", "1", "first", null));
        state.Hold(Item("a", "2", "second", null));
        state.BeginStep();
        state.Hold(Item("a", "3", "third", null));

        Assert.Equal(["1", "2", "3"], state.Items.Select(i => i.Reference.Id));
    }
}

/// <summary>The first step is the recall, and how the walk behaves when it cannot get one.</summary>
public class MemoryWalkFirstStepTests
{
    private static GraphMemoryEngine Graph() =>
        new("graph", new Lyntai.Storage.InMemory.InMemoryMemoryGraphStore());

    [Fact]
    public async Task The_first_step_is_the_recall_and_carries_the_tier_that_ran()
    {
        var engine = Graph();
        await engine.RememberAsync(new MemoryWrite("t", "s", "the deploy pipeline needs approval"));

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline")).ToListAsync();

        Assert.NotEmpty(steps);
        Assert.Equal(1, steps[0].Number);
        Assert.Equal(0, steps[0].UpgradedCount);
        Assert.Equal(steps[0].Items.Count, steps[0].NewItems.Count);
        Assert.True(steps[0].Ran.HasFlag(MemorySources.Graph));
    }

    [Fact]
    public async Task An_engine_that_cannot_expand_yields_exactly_one_step()
    {
        var engine = new LexicalMemoryEngine("lex", new FakeMemoryStore());
        await engine.RememberAsync(new MemoryWrite("t", "s", "a lexical fact about deployment"));

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "deployment")).ToListAsync();

        Assert.Single(steps);
    }

    [Fact]
    public async Task A_faulting_recall_still_yields_step_one_reporting_no_tier_ran()
    {
        // Recall is contractually fail-open, but a BYO engine that ignores that must not sink the walk —
        // the same posture MemoryComposition.ComposeAsync takes. MemorySources.None is what tells a caller
        // "the store did not answer" apart from "nothing matched".
        var steps = await new ThrowingEngine().WalkAsync(new MemoryQuery("t", "s", "anything")).ToListAsync();

        var only = Assert.Single(steps);
        Assert.Empty(only.Items);
        Assert.Equal(MemorySources.None, only.Ran);
    }

    [Fact]
    public async Task Cancellation_propagates_out_of_the_enumeration()
    {
        var engine = Graph();
        await engine.RememberAsync(new MemoryWrite("t", "s", "a fact about deployment"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await engine.WalkAsync(new MemoryQuery("t", "s", "deployment"), ct: cts.Token).ToListAsync());
    }

    [Fact]
    public void A_null_argument_throws_at_the_CALL_not_at_the_first_enumeration()
    {
        // An iterator's body does not run until the first MoveNextAsync, so without the eager-validation
        // split this would surface at the caller's `await foreach` instead of where the mistake was made.
        Assert.Throws<ArgumentNullException>(() => Graph().WalkAsync(null!));
    }

    private sealed class ThrowingEngine : IMemoryEngine
    {
        public string Name => "throws";

        public MemoryGrades Supported => MemoryGrades.Associative;

        public Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct = default) =>
            throw new InvalidOperationException("the store is down");

        public Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct = default) =>
            throw new InvalidOperationException("the store is down");
    }
}

/// <summary>Steps 2 and up. Two fixtures, because one cannot discriminate everything: the chain has a single
/// matching entry, so "a later step reached what the recall did not" means something; the star has three,
/// which is the only shape in which a seed COUNT is observable at all.</summary>
public class MemoryWalkExpansionTests
{
    private static GraphMemoryEngine New() =>
        new("graph", new Lyntai.Storage.InMemory.InMemoryMemoryGraphStore());

    private static async Task<GraphMemoryEngine> ChainAsync()
    {
        // Only the FIRST entry matches the query, so reaching the other two is the walk's doing rather than
        // the recall's — which is what makes the step-2 assertions mean anything.
        var engine = New();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "the deploy pipeline needs approval"))).Reference;
        var b = (await engine.RememberAsync(
            new MemoryWrite("t", "s", "approval is granted by the release owner"))).Reference;
        var c = (await engine.RememberAsync(
            new MemoryWrite("t", "s", "the release owner rotates each quarter"))).Reference;
        await engine.LinkAsync(a, b, symmetric: true);
        await engine.LinkAsync(b, c, symmetric: true);
        return engine;
    }

    /// <summary>A walk asked for <see cref="MemoryDetail.Full"/> returns whole entries at EVERY step, not
    /// only at the recall.
    /// <para><c>ExpandAsync</c> gives full content to the entry it is NAMED and projects its neighbours
    /// exactly as a recall does, so unless the walk passes the detail on, the caller's stated intent stops
    /// at that seam and everything DISCOVERED after the recall arrives at headline length.</para>
    /// <para>Entries are longer than the headline cap deliberately — with a short one the two projections are
    /// the same string and this cannot fail.</para></summary>
    [Fact]
    public async Task Full_detail_is_honoured_by_every_step_of_a_walk_not_only_the_recall()
    {
        // ChainAsync's shape with LONG entries and `Limit: 1`, which is what makes step 2 do the
        // discovering — the same two devices the passing expansion tests above rely on.
        const string tail = " requires two approvals before a build is promoted to production, and the "
            + "second approver may never be the author of the change that is under review.";
        var engine = New();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "the deploy pipeline" + tail))).Reference;
        var b = (await engine.RememberAsync(
            new MemoryWrite("t", "s", "the release owner grants sign-off and" + tail))).Reference;
        await engine.LinkAsync(a, b, symmetric: true);

        var steps = await engine.WalkAsync(
            new MemoryQuery("t", "s", "pipeline", Limit: 1, Detail: MemoryDetail.Full)).ToListAsync();

        Assert.True(steps.Count >= 2, $"the walk must expand or this asserts nothing; took {steps.Count}");

        // Asserted on NewItems AT THE STEP THAT DISCOVERED THEM, never on the last step's held set. The walk
        // SELF-HEALS — an entry that arrives as a headline is upgraded once a later step seeds it — so a
        // last-step assertion passes whether or not expansion honoured the request.
        var discoveries = steps.Skip(1).SelectMany(s => s.NewItems).ToList();
        Assert.NotEmpty(discoveries);
        Assert.All(discoveries, i => Assert.NotNull(i.Content));
    }

    private static async Task<GraphMemoryEngine> StarAsync()
    {
        // Three entries matching "pipeline", each linked to one leaf that does not. So the number of leaves
        // reached at step 2 IS the number of seeds expanded. A recall also co-activates the three hubs with
        // each other, so an expansion returns held hubs beside its leaf — already held, so not discoveries.
        var engine = New();
        for (var i = 1; i <= 3; i++)
        {
            var hub = (await engine.RememberAsync(new MemoryWrite("t", "s", $"pipeline stage number {i}"))).Reference;
            var leaf = (await engine.RememberAsync(
                new MemoryWrite("t", "s", $"an unrelated detail about topic {i}"))).Reference;
            await engine.LinkAsync(hub, leaf, symmetric: true);
        }
        return engine;
    }

    [Fact]
    public async Task A_later_step_reaches_entries_the_recall_did_not()
    {
        var engine = await ChainAsync();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 1)).ToListAsync();

        Assert.True(steps.Count >= 2, $"expected the walk to take a second step, took {steps.Count}");
        Assert.True(steps[^1].Items.Count > steps[0].Items.Count);
    }

    [Fact]
    public async Task Expanding_a_held_entry_upgrades_it_from_a_headline_to_full_content()
    {
        // The whole payload of expanding something you already have. A recall returns headlines for
        // associative material, so a step that only counted new entries would report this as buying nothing.
        var engine = await ChainAsync();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 1)).ToListAsync();

        Assert.Contains(steps, s => s.UpgradedCount > 0);
        Assert.Contains(steps[^1].Items, i => i.Content is not null);
    }

    [Fact]
    public async Task The_walk_ends_on_its_own_and_never_yields_a_step_that_moved_nothing()
    {
        var engine = await ChainAsync();

        // no break anywhere, and it terminates
        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 1)).ToListAsync();

        Assert.NotEmpty(steps);
        // Asserted over ALL steps past the first, not just the last: a no-op step in the middle is the same
        // defect, and a last-step-only check cannot see it.
        Assert.All(steps.Skip(1), s => Assert.True(s.NewItems.Count > 0 || s.UpgradedCount > 0,
            $"step {s.Number} moved nothing and should not have been yielded"));
    }

    [Fact]
    public async Task The_default_bound_is_DERIVED_from_what_the_first_step_returned()
    {
        var engine = await ChainAsync();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 1)).ToListAsync();

        // step 1 returned 1 item, so the derived bound is 2 — not a constant, and not the 3 available
        Assert.Single(steps[0].Items);
        Assert.All(steps, s => Assert.True(s.Items.Count <= 2,
            $"step {s.Number} held {s.Items.Count}, above the derived bound of 2"));
        Assert.Equal(2, steps[^1].Items.Count);   // it really did fill it, so the bound is what stopped it
    }

    [Fact]
    public async Task MaxItems_overrides_the_derived_bound()
    {
        // step 1 returns 3 hubs, so the DERIVED bound would be 6 and all three leaves would fit
        var derived = await (await StarAsync())
            .WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3)).ToListAsync();
        Assert.Equal(6, derived[^1].Items.Count);

        var bounded = await (await StarAsync())
            .WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
                new MemoryWalkOptions { MaxItems = 4 }).ToListAsync();

        Assert.All(bounded, s => Assert.True(s.Items.Count <= 4));
        Assert.Equal(4, bounded[^1].Items.Count);
    }

    [Fact]
    public async Task SeedsPerStep_bounds_how_many_entries_the_default_selector_expands()
    {
        var one = await (await StarAsync()).WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
            new MemoryWalkOptions { SeedsPerStep = 1 }).ToListAsync();
        var three = await (await StarAsync()).WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
            new MemoryWalkOptions { SeedsPerStep = 3 }).ToListAsync();

        // one seed reaches one leaf; three seeds reach three. Both start from the same three hubs.
        Assert.Equal(3, one[0].NewItems.Count);
        Assert.Equal(3, three[0].NewItems.Count);
        Assert.Single(one[1].NewItems);
        Assert.Equal(3, three[1].NewItems.Count);
    }

    [Fact]
    public async Task A_selector_that_never_returns_empty_still_terminates()
    {
        // The `seeds.Count == 0` guard carries termination for the DEFAULT selector only. A caller-supplied
        // one can hand back seeds forever, so what makes the walk finite is the separate rule that a step
        // moving NOTHING ends it. Without that rule this loops until the process dies.
        var engine = await StarAsync();

        var steps = new List<MemoryWalkStep>();
        await foreach (var step in engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
            new MemoryWalkOptions { SeedSelector = s => s.Items }))
        {
            steps.Add(step);
            if (steps.Count > 20) break;   // bounds the TEST, so a non-terminating walk fails instead of hanging
        }

        Assert.InRange(steps.Count, 1, 20);
    }

    [Fact]
    public async Task SeedSelector_replaces_the_default_outright_INCLUDING_its_count()
    {
        // SeedsPerStep = 1 would truncate to one seed if it applied. It must not: a supplied selector is
        // authoritative, so this walk expands all three hubs and reaches all three leaves.
        var engine = await StarAsync();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
            new MemoryWalkOptions { SeedsPerStep = 1, SeedSelector = step => step.NewItems })
            .ToListAsync();

        Assert.Equal(3, steps[1].NewItems.Count);
    }

    // ids are engine-wide, so a selector can hand back any entry: the walk's expansions stay inside its query's task (D92)
    [Fact]
    public async Task A_selector_cannot_expand_an_entry_of_another_task()
    {
        var engine = await StarAsync();
        var foreign = (await engine.RememberAsync(new MemoryWrite("other", "s", "a secret of another task"))).Reference;
        var stray = new MemoryItem(foreign, "a secret of another task", null, MemoryGrade.Associative, 1.0, 1.0, 0);

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
            new MemoryWalkOptions { SeedSelector = step => step.Number == 1 ? [stray] : [] }).ToListAsync();

        Assert.DoesNotContain(steps.SelectMany(s => s.Items), i => i.Reference == foreign);
    }

    [Fact]
    public async Task An_empty_selection_ends_the_walk_after_the_step_that_produced_it()
    {
        var engine = await StarAsync();
        var consulted = new List<int>();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 3),
            new MemoryWalkOptions { SeedSelector = step => { consulted.Add(step.Number); return []; } })
            .ToListAsync();

        Assert.Single(steps);
        Assert.Equal([1], consulted);
    }
}

/// <summary>A fault in a later step: a store fault ends the walk quietly, a caller's mistake does not.</summary>
public class MemoryWalkLaterStepFaultTests
{
    [Fact]
    public async Task A_store_fault_in_an_expansion_ends_the_walk_with_the_last_good_step()
    {
        var steps = await new ExpandingEngine(new InvalidOperationException("the store is down"))
            .WalkAsync(new MemoryQuery("t", "s", "anything")).ToListAsync();

        var only = Assert.Single(steps);
        Assert.Single(only.Items);
    }

    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(KeyNotFoundException))]
    public async Task A_caller_mistake_in_an_expansion_propagates_as_it_does_on_step_one(Type mistake)
    {
        var engine = new ExpandingEngine((Exception)Activator.CreateInstance(mistake, "a bad reference")!);

        await Assert.ThrowsAsync(mistake, async () =>
            await engine.WalkAsync(new MemoryQuery("t", "s", "anything")).ToListAsync());
    }

    private sealed class ExpandingEngine(Exception fault) : IMemoryEngine, IExpandableMemory
    {
        public string Name => "expands";

        public MemoryGrades Supported => MemoryGrades.Associative;

        public Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct = default) =>
            Task.FromResult(new MemoryRecall(
                [new MemoryItem(new MemoryRef(Name, "1"), "a fact", null, MemoryGrade.Associative, 1, 1, 0)],
                MemorySources.Graph));

        public Task<MemoryRecall> ExpandAsync(MemoryExpansion expansion, CancellationToken ct = default) =>
            throw fault;
    }

    /// <summary>A hit linked to twenty entries by one kind and three by another, the first kind weighed heavier so it arrives
    /// first; the engine writes no edges of its own.</summary>
    private static async Task<GraphMemoryEngine> TwoKindsAsync()
    {
        var engine = new GraphMemoryEngine("kinds", new Lyntai.Storage.InMemory.InMemoryMemoryGraphStore(),
            new GraphMemoryOptions { Hops = 1, DefaultLimit = 30 }, new GraphMemorySeams { Linking = [] });
        var hit = (await engine.RememberAsync(new MemoryWrite("t", "s", "the pipeline hub"))).Reference;
        for (var i = 0; i < 20; i++)
            await engine.LinkAsync(hit, (await engine.RememberAsync(new MemoryWrite("t", "s", $"many {i}"))).Reference, "many-of", weight: 2);
        for (var i = 0; i < 3; i++)
            await engine.LinkAsync(hit, (await engine.RememberAsync(new MemoryWrite("t", "s", $"few {i}"))).Reference, "few-of");
        return engine;
    }

    private static Dictionary<string, int> KindsHeld(IReadOnlyList<MemoryWalkStep> steps) =>
        steps[^1].Items.Where(i => i.Reach is not null).GroupBy(i => i.Reach!.Kind).ToDictionary(g => g.Key, g => g.Count());

    [Fact]
    public async Task Without_shares_the_walk_holds_as_before()
    {
        var engine = await TwoKindsAsync();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 1),
            new MemoryWalkOptions { MaxItems = 7, Lens = MemoryLenses.Wander }).ToListAsync();

        Assert.Equal(new Dictionary<string, int> { ["many-of"] = 6 }, KindsHeld(steps));
    }

    [Fact]
    public async Task A_share_stops_one_kind_filling_the_walk()
    {
        var engine = await TwoKindsAsync();

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "pipeline", Limit: 1), new MemoryWalkOptions
        {
            MaxItems = 7, Lens = MemoryLenses.Wander,
            KindShares = new Dictionary<string, double> { ["many-of"] = 0.5, ["few-of"] = 0.5 },
        }).ToListAsync();

        Assert.Equal(new Dictionary<string, int> { ["many-of"] = 3, ["few-of"] = 3 }, KindsHeld(steps));
        Assert.Null(steps[^1].Items[0].Reach);   // the hit is held whatever the shares
    }
}
