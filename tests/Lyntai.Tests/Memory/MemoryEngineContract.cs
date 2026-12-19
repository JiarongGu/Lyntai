using Lyntai.Memory;

namespace Lyntai.Tests.Memory;

/// <summary>Engine-agnostic facts every <see cref="IMemoryEngine"/> satisfies, run by each engine's test
/// class the way <c>MemoryStoreContract</c> holds three storage backends to one contract. Every method is
/// namespaced by a caller-supplied key so implementations sharing state stay isolated.</summary>
public static class MemoryEngineContract
{
    public static async Task Remember_then_recall_finds_it(IMemoryEngine engine, string key)
    {
        await engine.RememberAsync(new MemoryWrite(key, "s", "the deploy pipeline needs approval"));

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "pipeline"));

        Assert.Contains(recall.Items, i => i.Headline.Contains("approval", StringComparison.Ordinal));
    }

    public static async Task Every_item_carries_this_engines_name(IMemoryEngine engine, string key)
    {
        await engine.RememberAsync(new MemoryWrite(key, "s", "ownership is recorded on the reference"));

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "ownership"));

        Assert.NotEmpty(recall.Items);
        // a member of a composite owns its own entries, so the name is the OWNER's, not the blend's
        Assert.All(recall.Items, i => Assert.StartsWith(engine.Name.Split('/')[0], i.Reference.Engine,
            StringComparison.Ordinal));
    }

    /// <summary>A recall returns AT MOST <see cref="MemoryQuery.Limit"/> items.
    /// <para>Written as a CONTRACT fact rather than fixed per engine on purpose: <c>pitfalls.md</c> records
    /// that "a cross-backend invariant enforced on ONE backend's test class is not enforced". Every engine
    /// answers this question, so every engine is asked it here.</para>
    /// <para>Deliberately writes MORE entries than the limit and uses a query every one of them matches, so
    /// the bound is the only thing that can cut the result. An engine that returns nothing would pass a bare
    /// upper-bound assertion vacuously, so the non-empty check is part of the fact.</para>
    /// <para><b>It writes EVERY grade the engine supports, and that is what makes it discriminating on a
    /// blend.</b> A composite routes an `Inherit`-only corpus entirely to its FIRST member, which holds
    /// everything and applies the limit itself, so the blend never has more than the limit to cut and a
    /// composite with its cut disabled still passes: a fixture sitting in the one regime where the property
    /// cannot fail, which is the trap <c>pitfalls.md</c> records for the AuthoritativeReserve fixtures.
    /// Loading every member is what forces the blend past its own bound.</para>
    /// </summary>
    public static async Task A_recall_returns_at_most_the_limit(IMemoryEngine engine, string key)
    {
        for (var i = 0; i < 6; i++)
        {
            if (engine.Supported.HasFlag(MemoryGrades.Associative))
                await engine.RememberAsync(new MemoryWrite(key, "s",
                    $"bounded entry number {i} about deployment", Grade: MemoryGrade.Associative));
            if (engine.Supported.HasFlag(MemoryGrades.Authoritative))
                await engine.RememberAsync(new MemoryWrite(key, "s",
                    $"exact deployment fact number {i}", Grade: MemoryGrade.Authoritative));
        }

        var unbounded = await engine.RecallAsync(new MemoryQuery(key, "s", "deployment"));
        Assert.NotEmpty(unbounded.Items);   // the corpus really is reachable, so the bound below means something

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "deployment", Limit: 2));

        Assert.NotEmpty(recall.Items);
        Assert.True(recall.Items.Count <= 2,
            $"{engine.Name} returned {recall.Items.Count} items for a Limit of 2");
    }

    /// <summary>A non-positive <see cref="MemoryQuery.Limit"/> asks for nothing and gets nothing, with a query and
    /// without one, never "unbounded" — the same answer on every engine, an authoritative fact included.</summary>
    public static async Task A_non_positive_limit_returns_no_items(IMemoryEngine engine, string key)
    {
        for (var i = 0; i < 3; i++)
        {
            if (engine.Supported.HasFlag(MemoryGrades.Associative))
                await engine.RememberAsync(new MemoryWrite(key, "s",
                    $"bounded entry number {i} about deployment", Grade: MemoryGrade.Associative));
            if (engine.Supported.HasFlag(MemoryGrades.Authoritative))
                await engine.RememberAsync(new MemoryWrite(key, "s",
                    $"exact deployment fact number {i}", Grade: MemoryGrade.Authoritative));
        }

        // positive control: the corpus is reachable at a positive limit, so the empty pages below are the limit's
        var reachable = await engine.RecallAsync(new MemoryQuery(key, "s", "deployment", Limit: 2));
        Assert.NotEmpty(reachable.Items);

        foreach (var limit in new[] { 0, -1, int.MinValue })
        foreach (var query in new[] { "deployment", null })
        {
            var recall = await engine.RecallAsync(new MemoryQuery(key, "s", query, Limit: limit));
            Assert.True(recall.Items.Count == 0,
                $"{engine.Name} returned {recall.Items.Count} items for a Limit of {limit} and query '{query}'");
        }
    }

    /// <summary>What a caller wrote in <see cref="MemoryWrite.Metadata"/> comes back on
    /// <see cref="MemoryItem.Metadata"/> — or is explicitly absent, never silently altered.
    /// <para><paramref name="carries"/> is the caller's declaration of which answer is correct for this
    /// engine, and BOTH branches assert positively. An engine whose store has no metadata column asserts
    /// null; one whose store has it asserts the round trip. Neither can pass by returning nothing, which is
    /// what a single "null is fine" fact would have allowed for the two engines that cannot carry it.</para>
    /// <para><b>Asked of every engine because the write side already promises it.</b>
    /// <see cref="MemoryWrite.Metadata"/> says "an engine whose store cannot hold it ignores it"; without a
    /// promise for what a READ does, metadata is writable and unreadable, and a consumer wanting it back has
    /// to keep a second copy outside the library.</para></summary>
    public static async Task Metadata_written_is_returned_or_explicitly_absent(
        IMemoryEngine engine, string key, bool carries)
    {
        var written = new Dictionary<string, string> { ["kind"] = "standing", ["source"] = "operator" };

        await engine.RememberAsync(new MemoryWrite(key, "s", "the rollback window is thirty minutes",
            Metadata: written));

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "rollback"));
        var item = Assert.Single(recall.Items,
            i => i.Headline.Contains("rollback", StringComparison.Ordinal));

        if (!carries)
        {
            Assert.Null(item.Metadata);
            return;
        }

        Assert.NotNull(item.Metadata);
        Assert.Equal("standing", item.Metadata!["kind"]);
        Assert.Equal("operator", item.Metadata["source"]);
    }

    /// <summary>The same round trip through <see cref="IExpandableMemory.ExpandAsync"/>, which
    /// <see cref="Metadata_written_is_returned_or_explicitly_absent"/> does not reach.
    /// <para><b>The recall-only fact cannot see this.</b> Expansion projects the NAMED entry and its
    /// neighbours at separate call sites, so repairing only one leaves the entry the caller asked for with
    /// null metadata beside neighbours that carry it, inside one <see cref="MemoryRecall"/>. A grep for the
    /// constructor misses a site written target-typed as <c>new(...)</c> —
    /// <c>.agents/knowledge/pitfalls.md</c> §Second doors.</para>
    /// <para><paramref name="expands"/> is the caller's declaration that expanding an entry this engine
    /// wrote returns that entry, and all three branches assert positively. An engine with no expansion
    /// surface asserts it has none; a composite whose owning member cannot expand asserts the documented
    /// fail-OPEN empty recall rather than skipping. Neither passes by quietly returning nothing.</para>
    /// </summary>
    public static async Task Metadata_survives_an_EXPANSION_not_only_a_recall(
        IMemoryEngine engine, string key, bool carries, bool expands)
    {
        var written = new Dictionary<string, string> { ["kind"] = "standing", ["source"] = "operator" };

        var reference = (await engine.RememberAsync(
            new MemoryWrite(key, "s", "the rollback window is thirty minutes", Metadata: written))).Reference;

        if (engine is not IExpandableMemory expandable)
        {
            Assert.False(expands,
                $"{engine.Name} is declared as expanding but does not implement IExpandableMemory");
            return;
        }

        var recall = await expandable.ExpandAsync(reference);

        if (!expands)
        {
            Assert.Empty(recall.Items);
            return;
        }

        var item = Assert.Single(recall.Items,
            i => string.Equals(i.Reference.Id, reference.Id, StringComparison.Ordinal));

        if (!carries)
        {
            Assert.Null(item.Metadata);
            return;
        }

        Assert.NotNull(item.Metadata);
        Assert.Equal("standing", item.Metadata!["kind"]);
        Assert.Equal("operator", item.Metadata["source"]);
    }

    public static async Task Recall_reports_the_tier_that_ran(IMemoryEngine engine, string key)
    {
        await engine.RememberAsync(new MemoryWrite(key, "s", "tiers are reported"));

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "tiers"));

        Assert.NotEqual(MemorySources.None, recall.Ran);
    }

    public static async Task An_unsupported_grade_throws_rather_than_downgrading(IMemoryEngine engine, string key)
    {
        if (engine.Supported.HasFlag(MemoryGrades.Associative) &&
            engine.Supported.HasFlag(MemoryGrades.Authoritative))
            return; // an engine that holds both has nothing to refuse

        var unsupported = engine.Supported.HasFlag(MemoryGrades.Authoritative)
            ? MemoryGrade.Associative
            : MemoryGrade.Authoritative;

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            engine.RememberAsync(new MemoryWrite(key, "s", "graded write", Grade: unsupported)));
    }

    /// <summary>A walk over ANY engine yields at least one step and never throws.
    /// <para>Asked of every engine because <c>WalkAsync</c> composes two seams and only one of them is
    /// mandatory: an engine that is not <see cref="IExpandableMemory"/> must degrade to a single step rather
    /// than failing, which is how every other recall-shaped read here behaves. A fact that asserted this of
    /// the graph engine alone would say nothing about the four that cannot expand.</para></summary>
    public static async Task A_walk_yields_at_least_one_step_and_never_throws(IMemoryEngine engine, string key)
    {
        await engine.RememberAsync(new MemoryWrite(key, "s", "the rollback window is thirty minutes"));

        var steps = new List<MemoryWalkStep>();
        await foreach (var step in engine.WalkAsync(new MemoryQuery(key, "s", "rollback"))) steps.Add(step);

        Assert.NotEmpty(steps);
        // ordinals are contiguous from 1, so a caller can index a shot curve by them
        Assert.Equal(Enumerable.Range(1, steps.Count), steps.Select(s => s.Number));
    }

    public static async Task An_inherited_grade_resolves_and_is_never_returned_as_Inherit(
        IMemoryEngine engine, string key)
    {
        await engine.RememberAsync(new MemoryWrite(key, "s", "grade resolves on read"));

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "resolves"));

        Assert.NotEmpty(recall.Items);
        Assert.All(recall.Items, i => Assert.NotEqual(MemoryGrade.Inherit, i.Grade));
    }

    public static async Task Authoritative_items_always_carry_full_content(IMemoryEngine engine, string key)
    {
        if (!engine.Supported.HasFlag(MemoryGrades.Authoritative)) return;

        await engine.RememberAsync(new MemoryWrite(key, "s", "the build gate is dev.mjs verify",
            Grade: MemoryGrade.Authoritative));

        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "gate"));

        // the filter below would pass over an empty recall, or one that mis-graded the entry
        Assert.Contains(recall.Items, i => i.Grade == MemoryGrade.Authoritative);
        Assert.All(recall.Items.Where(i => i.Grade == MemoryGrade.Authoritative),
            i => Assert.Equal("the build gate is dev.mjs verify", i.Content));
    }

    /// <summary><see cref="MemoryDetail.Full"/> populates <see cref="MemoryItem.Content"/> on EVERY returned
    /// item, on every engine.
    /// <para>Written as a contract fact because three of the four engines satisfy it already — their entries
    /// have no separate short form — so a graph-only test would pin the one implementation while leaving the
    /// PROMISE unstated. The entry is deliberately longer than <c>GraphMemoryOptions.HeadlineChars</c>, since
    /// a short one is its own headline and would pass on an engine that ignores the parameter entirely.</para>
    /// </summary>
    public static async Task Full_detail_returns_content_on_every_item(IMemoryEngine engine, string key)
    {
        var content = "the deployment pipeline requires two approvals before it will promote a build to "
            + "production, and the second approver may not be the author of the change being promoted";
        Assert.True(content.Length > 120, "the fixture must exceed the headline cap or it cannot discriminate");
        await engine.RememberAsync(new MemoryWrite(key, "s", content));

        var recall = await engine.RecallAsync(
            new MemoryQuery(key, "s", "approvals", Detail: MemoryDetail.Full));

        Assert.NotEmpty(recall.Items);
        Assert.All(recall.Items, i => Assert.NotNull(i.Content));
        Assert.Contains(recall.Items, i => i.Content == content);
    }

    public static async Task An_empty_query_does_not_throw(IMemoryEngine engine, string key)
    {
        var recall = await engine.RecallAsync(new MemoryQuery(key, "s", "   "));

        Assert.NotNull(recall.Items);
    }

    /// <summary><b>A write stating valid time is KEPT or REFUSED by every engine, never dropped.</b> An engine that
    /// holds it answers a reading by instant; one that cannot throws <see cref="NotSupportedException"/> and stores
    /// nothing, because an ended fact stored as open-ended would be returned as current.
    /// <para>Declared by the engine itself (<see cref="ITemporalMemory"/>) and asserted on BOTH branches, so
    /// neither can pass by doing nothing — the shape <see cref="Metadata_written_is_returned_or_explicitly_absent"/>
    /// has.</para></summary>
    public static async Task A_write_stating_valid_time_is_kept_or_refused_never_dropped(IMemoryEngine engine, string key)
    {
        var june = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var write = new MemoryWrite(key, "s", "the lease runs until june") { ValidTo = june };

        if (engine is not ITemporalMemory { HoldsValidity: true })
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => engine.RememberAsync(write));
            var none = await engine.RecallAsync(new MemoryQuery(key, "s", "lease"));
            Assert.Empty(none.Items);   // refused means nothing was stored, not stored without its bound
            return;
        }

        await engine.RememberAsync(write);
        var before = await engine.RecallAsync(new MemoryQuery(key, "s", "lease")
            { Validity = MemoryValidityReading.AsOf(june.AddDays(-1)) });
        var after = await engine.RecallAsync(new MemoryQuery(key, "s", "lease")
            { Validity = MemoryValidityReading.AsOf(june) });
        var history = await engine.RecallAsync(new MemoryQuery(key, "s", "lease")
            { Validity = MemoryValidityReading.History });

        Assert.Single(before.Items);
        Assert.Empty(after.Items);   // valid until June, exclusive
        Assert.Equal(june, Assert.Single(history.Items).Validity!.To);
    }

    /// <summary>A PRE-cancelled token is refused — the entry check only. It never reaches a fail-open
    /// catch, so a catch that swallowed the caller's cancellation would pass here; the mid-call, marked
    /// half is <see cref="MemoryFailOpenCancellationTests"/>.</summary>
    public static async Task Cancellation_propagates(IMemoryEngine engine, string key)
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.RecallAsync(new MemoryQuery(key, "s", "anything"), cts.Token));
    }
}
