using Lyntai.Dreaming;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Storage;
using Lyntai.Tests.Fakes;
using Lyntai.Tests.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Lyntai.Tests.Memory;

public class DreamingTests
{
    private readonly DreamProvider _first = new("first");
    private readonly DreamProvider _second = new("second");

    private static readonly DreamSourcePolicy Observations = new(Grade: _ => MemoryGrade.Associative);
    // These tests hold the journal's invariants on the full-row recipe they were written for.
    private static readonly DreamOptions Reflect = new("reflect") { Recipe = DreamRecipe.Checked };

    [Fact]
    public async Task A_graph_fold_removes_just_the_cited_nodes_and_their_vectors()
    {
        using var db = new TempDb();
        var services = new ServiceCollection();
        var vectors = new InMemoryVectorStore();
        services.AddSingleton<IVectorStore>(vectors);
        services.AddLyntai(b =>
        {
            b.Services.AddSingleton<IModelProvider>(_first);
            b.UseSqliteStorage(db.Factory).AddProvider(_ => new FakeVectorProvider(), FakeVectorProvider.Declared)
                .AddMemoryEngine("work", e => e.UseGraph())
                .AddTextClient("reflect", c => c.UseCandidates(new ProviderCandidate("first", "small")))
                .AddDreaming();
        });
        using var host = services.BuildServiceProvider();
        var engine = host.GetRequiredService<IMemoryEngineFactory>().Get("work/graph");
        foreach (var text in new[] { "queue A", "queue B", "rare detail" })
            await engine.RememberAsync(new("t", "s", text));
        var collection = Assert.Single(await vectors.ListCollectionsAsync(""));
        async Task<int> CountVectors() => (await vectors.SearchAsync(collection, new float[64], 10)).Count;
        Assert.Equal(3, await CountVectors());
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await journal.CreateAsync(new("t", "s", GraphEngine: engine.Name));
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Two queues","reason":"pair","evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect with { DeleteOriginals = true })));
        Assert.Equal("rare detail", Assert.Single((await journal.ReadAsync(book)).Sources).Text);
        Assert.Equal(1, await CountVectors());
        var owner = (IPortableMemoryGraphStore)host.GetRequiredService<IMemoryGraphStore>();
        Assert.Single((await owner.ExportAsync(engine.Name, "t", "s")).Nodes);
    }

    private sealed class GroupVectors : FakeVectorProviderBase
    {
        internal int Calls;
        public override Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<float[]>>([.. texts.Select(t => t is "plum" or "orchard"
                ? new float[] { 1, 0 } : new float[] { 0, 1 })]);
        }
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("stored similarity")]
    [InlineData("unmatched exact")]
    [InlineData("word")]
    [InlineData("thread")]
    [InlineData("link")]
    public async Task Stored_links_and_threads_group_different_words_without_embedding_or_learning(string signal)
    {
        using var db = new TempDb();
        var services = new ServiceCollection();
        var vectors = new GroupVectors();
        services.AddLyntai(b =>
        {
            b.Services.AddSingleton<IModelProvider>(_first);
            b.AddProvider(_ => vectors, FakeVectorProviderBase.Declared);
            b.UseSqliteStorage(db.Factory)
                .AddMemoryThreadLinking(new() { Key = "session" })
                .AddMemoryEngine("group", e => e.UseGraph(linking: sp => sp.GetServices<Lyntai.Memory.Linking.IMemoryLinkingPolicy>()
                    .Where(p => signal == "stored similarity" || p is not Lyntai.Memory.Linking.SimilarityLinkingPolicy)))
                .AddTextClient("reflect", c => c.UseCandidates(new ProviderCandidate("first", "small")))
                .AddDreaming();
        });
        using var host = services.BuildServiceProvider();
        var engine = host.GetRequiredService<IMemoryEngineFactory>().Get("group/graph");
        var thread = signal == "thread" ? new Dictionary<string, string> { ["session"] = "garden" } : null;
        var first = await engine.RememberAsync(new("t", "s", "plum", Metadata: thread));
        await engine.RememberAsync(new("t", "s", "axe"));
        await engine.RememberAsync(new("t", "s", "box"));
        var grade = signal == "unmatched exact" ? MemoryGrade.Authoritative : MemoryGrade.Associative;
        await engine.RememberAsync(new("t", "s", signal == "word" ? "plum orchard" : "orchard", Grade: grade, Metadata: thread)
            { Links = signal == "link" ? [new(first.Reference, "grows-in")] : null });
        var journal = host.GetRequiredService<DreamJournal>();
        var store = (IPortableMemoryGraphStore)host.GetRequiredService<IMemoryGraphStore>();
        var before = await store.ExportAsync(engine.Name, "t", "s");
        if (signal == "stored similarity") Assert.Contains(before.Links, l => l.Kind == MemoryEdgeKinds.Resembles);
        var calls = vectors.Calls;
        Assert.True(calls > 0);
        var book = await journal.CreateAsync(new("t", "s", GraphEngine: engine.Name));
        await journal.DreamAsync(book, Reflect with { WindowSize = 2, MaxCalls = 1 });
        var data = Assert.Single(_first.Calls).Messages.Last().Content;
        Assert.Contains("plum", data);
        Assert.Equal(calls, vectors.Calls);
        if (signal is "vector" or "stored similarity" or "unmatched exact") Assert.DoesNotContain("orchard", data);
        else Assert.Contains("orchard", data);
        Assert.Equivalent(before, await store.ExportAsync(engine.Name, "t", "s"), strict: true);
    }

    [Fact]
    public async Task All_readings_keep_a_rare_detail_and_an_exact_fact_and_the_owner_keeps_history()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var owner = host.GetRequiredService<IMemoryEngineFactory>().Get("work/graph");
        var cut = DateTimeOffset.UnixEpoch;
        await owner.RememberAsync(new("t", "s", "archive address west") { ValidTo = cut });
        await owner.RememberAsync(new("t", "s", "archive address east", Grade: MemoryGrade.Authoritative) { ValidFrom = cut });
        await owner.RememberAsync(new("t", "s", "archive code KJ734"));
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await journal.CreateAsync(new("t", "s", GraphEngine: owner.Name));
        var query = new MemoryQuery("t", "s", "address", Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup };
        var historical = query with { Validity = MemoryValidityReading.AsOf(cut.AddDays(-1)) };
        Assert.Equal("archive address west", Assert.Single((await owner.RecallAsync(historical)).Items).Content);
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Archive access details","reason":"related","evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        var snapshot = await journal.ReadAsync(book);
        foreach (var arm in Enum.GetValues<DreamReading>())
        {
            var graph = await snapshot.BuildAsync(arm);
            var current = Assert.Single((await graph.RecallAsync(query)).Items);
            Assert.Equal("archive address east", current.Content);
            Assert.Equal(MemoryGrade.Authoritative, current.Grade);
            var rare = await graph.RecallAsync(query with { Query = "KJ734" });
            Assert.Contains(rare.Items, item => item.Content == "archive code KJ734");
        }
        Assert.Equal("archive address west", Assert.Single((await owner.RecallAsync(historical)).Items).Content);
        Assert.Equal("archive address east", Assert.Single((await owner.RecallAsync(query)).Items).Content);
    }

    [Fact]
    public async Task A_matching_rule_ranks_before_its_sources_and_wander_can_start_at_either_end()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        var snapshot = await journal.ReadAsync(book);
        var graph = await snapshot.BuildAsync();
        var original = Assert.Single((await graph.RecallAsync(new("task", "a", "runner")
            { Lens = MemoryLenses.Lookup })).Items);
        var near = await graph.ExpandAsync(new MemoryExpansion(original.Reference) { Lens = MemoryLenses.Wander, Chosen = false });
        var lesson = Assert.Single(near.Additions, i => i.Reach?.Kind == "refined-by" && i.Headline.Contains("resolution"));
        Assert.Equal("Inspect shared path resolution first", lesson.Headline);
        var far = await graph.ExpandAsync(new MemoryExpansion(lesson.Reference) { Lens = MemoryLenses.Wander, Chosen = false });
        Assert.Contains(far.Items, i => i.Headline.StartsWith("tests") && i.Reach?.Kind == "learns-from");
        Assert.All(snapshot.Sources, s => Assert.Contains(snapshot.Entries, e => e.Text == s.Text && e.Change is null));
        foreach (var lens in new[] { MemoryLenses.Lookup, MemoryLenses.Wander })
        {
            var page = await graph.RecallAsync(new("task", "a", "path", Limit: 12) { Lens = lens });
            var order = page.Items.Select(i => i.Reference).ToList();
            Assert.Contains(lesson.Reference, order);
            Assert.True(order.IndexOf(lesson.Reference) < order.IndexOf(original.Reference));
            Assert.All(page.Items, i => Assert.Equal(original.Reference.Engine, i.Reference.Engine));
            Assert.Empty(page.Additions);
        }
    }

    [Fact]
    public async Task A_direct_association_needs_two_real_endpoints_and_adds_no_searchable_claim()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"link","text":"Similar failures","reason":"shared path","evidence":[{"source":1},{"source":4}]},
                        {"kind":"link","text":"Extra","reason":"x","evidence":[{"source":1},{"source":2},{"source":3}]}]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, Reflect);
        Assert.Equal("link", Assert.Single(plan.After.Changes).Kind);
        Assert.True(await journal.ApplyAsync(plan));
        var snapshot = await journal.ReadAsync(book);
        Assert.Equal(4, snapshot.Entries.Length);
        var graph = await snapshot.BuildAsync();
        foreach (var term in new[] { "runner", "inspect" })
        {
            var seed = Assert.Single((await graph.RecallAsync(new("task", "a", term) { Lens = MemoryLenses.Lookup })).Items);
            var near = await graph.ExpandAsync(new MemoryExpansion(seed.Reference) { Lens = MemoryLenses.Wander });
            Assert.Contains(near.Additions, i => i.Reach?.Kind == "reminds-of");
        }
    }

    [Fact]
    public async Task A_hit_lists_its_dreamed_associations_with_the_text_the_dream_gave_them()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"link","text":"Check the path before rerunning","evidence":[{"source":1},{"source":4}]},
                        {"kind":"topic","text":"Diagnosing command discovery","evidence":[{"source":1},{"source":3}]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        var snapshot = await journal.ReadAsync(book);
        var graph = await snapshot.BuildAsync();
        async Task<MemoryItem> Hit(DreamGraph g, string term) =>
            Assert.Single((await g.RecallAsync(new("task", "a", term) { Lens = MemoryLenses.Lookup })).Items);
        var (runner, inspect) = (await Hit(graph, "runner"), await Hit(graph, "inspect"));
        var seen = Assert.Single(graph.AssociationsOf(runner.Reference));
        Assert.Equal((inspect.Reference, "Check the path before rerunning"), (seen.To, seen.Text));
        Assert.Equal(runner.Reference, Assert.Single(graph.AssociationsOf(inspect.Reference)).To);
        var refinements = await snapshot.BuildAsync(DreamReading.Refinements);
        Assert.Empty(refinements.AssociationsOf((await Hit(refinements, "runner")).Reference));
    }

    [Fact]
    public async Task A_blended_page_gives_some_places_to_the_other_lens_and_shows_no_entry_twice()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        var graph = await (await journal.ReadAsync(book)).BuildAsync();
        var wander = new MemoryQuery("task", "a", "path", Limit: 3, Detail: MemoryDetail.Full) { Lens = MemoryLenses.Wander };
        var lookup = wander with { Lens = MemoryLenses.Lookup };
        async Task<List<MemoryRef>> Page(MemoryQuery q, DreamBlend? blend = null) =>
            [.. (await graph.RecallAsync(q, blend == null ? null : new DreamArrangement { Blend = blend })).Items.Select(i => i.Reference)];
        List<MemoryRef> Expected(List<MemoryRef> first, List<MemoryRef> then) => [.. first.Concat(then).Distinct().Take(3)];
        var (own, other) = (await Page(wander), await Page(lookup));
        Assert.Equal(3, own.Count);
        Assert.Equal(own, await Page(wander, null));
        Assert.Equal(own, [.. (await graph.RecallAsync(wander, new DreamArrangement())).Items.Select(i => i.Reference)]);
        Assert.Equal(Expected([other[0]], own), await Page(wander, new(MemoryLenses.Lookup, 1, Lead: true)));
        Assert.Equal(Expected(other[..2], own), await Page(lookup, new(MemoryLenses.Wander, 1)));
        var all = await Page(wander with { Limit = 12 }, new(MemoryLenses.Lookup, 12, Lead: true));
        Assert.Equal(all.Distinct().Count(), all.Count);
        var tight = await graph.RecallAsync(wander with { CharBudget = 1 },
            new DreamArrangement { Blend = new(MemoryLenses.Lookup, 1, Lead: true) });
        Assert.Equal(other[0], Assert.Single(tight.Items).Reference);
    }

    [Fact]
    public async Task A_folding_page_gives_the_place_of_an_original_a_refinement_above_it_cites_to_the_next_entry()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", "a spare path", taskKey: "task", scope: "a");
        var graph = await (await journal.ReadAsync(book)).BuildAsync();
        var query = new MemoryQuery("task", "a", "path", Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup };
        string[] Keys(MemoryItem i) => System.Text.Json.JsonSerializer.Deserialize<string[]>(i.Metadata!["sources"])!;
        bool Refinement(MemoryItem i) => i.Metadata!.ContainsKey("dream.kind");
        bool CitedAbove(IReadOnlyList<MemoryItem> page, int at) => !Refinement(page[at]) &&
            page.Take(at).Any(r => Refinement(r) && Keys(page[at]).All(Keys(r).Contains));
        var ranked = (await graph.RecallAsync(query with { Limit = 12 })).Items;
        var changed = 0;
        foreach (var limit in new[] { 2, 3, 4, 5 })
        {
            var expected = new List<MemoryItem>();
            foreach (var item in ranked)
                if (expected.Count < limit && !CitedAbove([.. expected, item], expected.Count)) expected.Add(item);
            var plain = (await graph.RecallAsync(query with { Limit = limit })).Items;
            var folded = (await graph.RecallAsync(query with { Limit = limit }, new DreamArrangement { FoldCited = true })).Items;
            Assert.Equal(expected.Select(i => i.Reference), folded.Select(i => i.Reference));
            Assert.DoesNotContain(folded.Select((_, at) => at), at => CitedAbove(folded, at));
            if (!plain.Select(i => i.Reference).SequenceEqual(folded.Select(i => i.Reference))) changed++;
        }
        Assert.True(changed > 0);
    }

    [Fact]
    public async Task A_current_first_page_puts_the_entry_with_the_latest_dated_source_first_and_keeps_ties_in_rank()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        var snapshot = await journal.ReadAsync(book);
        var graph = await snapshot.BuildAsync();
        var query = new MemoryQuery("task", "a", "path", Limit: 6, Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup };
        string[] Keys(MemoryItem i) => System.Text.Json.JsonSerializer.Deserialize<string[]>(i.Metadata!["sources"])!;
        var day = snapshot.Sources.Select((s, n) => (s.Key, Day: s.Text.StartsWith("probe") ? 9 : n % 2))
            .ToDictionary(x => x.Key, x => DateTimeOffset.UnixEpoch.AddDays(x.Day));
        DateTimeOffset Newest(MemoryItem i) => Keys(i).Max(k => day[k]);
        var ranked = (await graph.RecallAsync(query)).Items;
        var current = (await graph.RecallAsync(query, new DreamArrangement { Dated = k => day.GetValueOrDefault(k) })).Items;
        Assert.Equal(ranked.OrderByDescending(Newest).Select(i => i.Reference), current.Select(i => i.Reference));
        Assert.Contains("probe", Keys(current[0]).Select(k => snapshot.Sources.Single(s => s.Key == k).Text).First());
        Assert.NotEqual(ranked.Select(i => i.Reference), current.Select(i => i.Reference));
    }

    [Fact]
    public async Task Grouping_brings_a_distant_entry_back_across_windows()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        foreach (var text in new[] { "quartz archive", "check bananas", "buy bananas", "quartz failed" })
            await notes.AddAsync("note", text, taskKey: "task", scope: "a");
        await journal.DreamAsync(await journal.CreateAsync(new("task", "a")), Reflect with { WindowSize = 2 });
        Assert.Contains(_first.Calls, r => r.Messages.Last().Content!.Contains("quartz archive") &&
            r.Messages.Last().Content!.Contains("quartz failed"));
    }

    private ServiceProvider Host(TempDb db, DreamSourcePolicy? policy = null, IModelProvider? first = null)
    {
        var services = new ServiceCollection();
        services.AddLyntai(b =>
        {
            b.Services.AddSingleton<IModelProvider>(first ?? _first);
            b.Services.AddSingleton<IModelProvider>(_second);
            b.UseSqliteStorage(db.Factory).AddMemoryEngine("work", e => e.UseGraph())
                .AddTextClient("reflect", c => c.UseCandidates(new ProviderCandidate("first", "small"),
                    new ProviderCandidate("second", "large")))
                .AddDreaming(policy);
        });
        return services.BuildServiceProvider();
    }

    private const string Answer = """
        {"changes":[
          {"kind":"rule","text":"Inspect shared path resolution first","reason":"Two failures shared a cause",
           "evidence":[{"source":1,"quote":"runner failed"},{"source":2,"quote":"tests failed"}]},
          {"kind":"topic","text":"Diagnosing command discovery","reason":"Related diagnostics",
           "evidence":[{"source":1,"quote":"path"},{"source":3,"quote":"probe"}]},
          {"kind":"merge","text":"Probe the command path","reason":"Same instruction",
           "evidence":[{"source":3,"quote":"probe"},{"source":4,"quote":"inspect"}]}
        ]}
        """;

    private static async Task<long> Seed(ServiceProvider host)
    {
        var chat = host.GetRequiredService<IConversationStore>();
        await chat.CreateThreadAsync("session");
        await chat.AppendMessageAsync("session", "user", "runner failed on a bad path");
        await chat.AppendMessageAsync("session", "assistant", "tests failed on a bad path");
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        await notes.AddAsync("note", "probe the command path", taskKey: "task", scope: "a");
        await notes.AddAsync("note", "inspect the command path", taskKey: "task", scope: "a");
        await notes.AddAsync("note", "excluded disabled", enabled: false, taskKey: "task", scope: "a");
        await notes.AddAsync("note", "excluded scope", taskKey: "task", scope: "b");
        await notes.AddAsync("note", "excluded task", taskKey: "other", scope: "a");
        await notes.AddAsync("note", "excluded global");
        return await host.GetRequiredService<DreamJournal>().CreateAsync(new("task", "a", ThreadId: "session"));
    }

    [Fact]
    public async Task Curated_notes_default_to_authoritative_even_when_a_merge_is_offered()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, Reflect);
        Assert.DoesNotContain(plan.After.Changes, c => c.Kind == "merge");
        Assert.True(await journal.ApplyAsync(plan));
        var graph = await (await journal.ReadAsync(book)).BuildAsync();
        var hit = Assert.Single((await graph.RecallAsync(new("task", "a", "inspect", CharBudget: 3,
            Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup })).Items, i => i.Headline == "inspect the command path");
        Assert.Equal(MemoryGrade.Authoritative, hit.Grade);
        Assert.Equal("inspect the command path", hit.Content);
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", hit.Content!, taskKey: "task", scope: "a");
        Assert.Empty((await journal.DreamAsync(book)).After.Changes);
    }

    [Fact]
    public async Task The_hosts_provenance_and_grading_policy_runs_before_review_and_again_at_approval()
    {
        using var db = new TempDb();
        var allow = true;
        using var host = Host(db, new(
            Grade: note => note.Kind == "note" ? MemoryGrade.Associative : MemoryGrade.Inherit,
            IsOriginalNote: note => note.Kind != "digest" && allow,
            IsOriginalEvent: message => message.Kind == "user",
            IsOriginalLogEntry: entry => false,
            IsOriginalNode: node => node.Metadata?.ContainsKey("report") != true));
        await Seed(host);
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        await notes.AddAsync("note", "probe the command path", taskKey: "task", scope: "a");
        await notes.AddAsync("fact", "exact", taskKey: "task", scope: "a");
        await notes.AddAsync("digest", "derived", taskKey: "task", scope: "a");
        await host.GetRequiredService<IMemoryStore>().RememberAsync("task", "a", "log projection");
        await host.GetRequiredService<IMemoryEngineFactory>().Get("work/graph").RememberAsync(
            new("task", "a", "report", Metadata: new Dictionary<string, string> { ["report"] = "1" }));
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await journal.CreateAsync(new("task", "a", "session", "work/graph", true));
        var plan = await journal.DreamAsync(book);
        Assert.Equal(5, plan.Before.Sources.Length);
        Assert.Equal(MemoryGrade.Authoritative, Assert.Single(plan.Before.Sources, s => s.Kind == "fact").Grade);
        Assert.Equal("merge", Assert.Single(plan.After.Changes).Kind);
        allow = false;
        Assert.False(await journal.ApplyAsync(plan));
    }

    [Fact]
    public async Task Summaries_and_imported_projections_never_reenter_a_window()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Reflect)));
        var reading = await (await journal.ReadAsync(book)).BuildAsync();
        using var buffer = new StringWriter();
        await reading.Index.ExportAsync("task", "a", buffer);
        var engine = host.GetRequiredService<IMemoryEngineFactory>().Get("work/graph");
        await ((IPortableMemory)engine).ImportAsync("task", "a", new StringReader(buffer.ToString()));
        await engine.RememberAsync(new("task", "a", "original observation"));
        await engine.RememberAsync(new("task", "a", "old derived rule",
            Metadata: new Dictionary<string, string> { ["dream.id"] = "old" }));
        await engine.RememberAsync(new("task", "a", "old copy",
            Metadata: new Dictionary<string, string> { ["sources"] = """["note/1"]""" }));
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        await notes.AddAsync("profile.summary", "cached story", taskKey: "task", scope: "a");
        await notes.AddAsync("note", "cached note", taskKey: "task", scope: "a",
            metadata: new Dictionary<string, string> { ["cache"] = "true" });
        var chat = host.GetRequiredService<IConversationStore>();
        await chat.AppendMessageAsync("session", "summary", "cached dialogue");
        await chat.AppendMessageAsync("session", "assistant", "cached answer", """{"cache":true}""");
        var selection = await journal.CreateAsync(new("task", "a", "session", engine.Name));
        _first.Replies.Enqueue(new("""{"changes":[]}""", ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(selection, Reflect);
        Assert.Equal(5, plan.Before.Sources.Length);
        Assert.Equal("original observation", Assert.Single(plan.Before.Sources, s => s.Kind == "graph").Text);
        var prompt = _first.Calls.Last().Messages.Last().Content;
        Assert.DoesNotContain("cached", prompt);
        Assert.DoesNotContain("Inspect shared", prompt);
        Assert.DoesNotContain("derived", prompt);
    }

    [Fact]
    public async Task A_blend_name_cannot_export_its_members_under_an_empty_partition()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await journal.CreateAsync(new("task", "a", GraphEngine: "work"));
        await Assert.ThrowsAsync<NotSupportedException>(() => journal.ReadAsync(book));
    }

    [Fact]
    public async Task A_rebuilt_graph_cannot_resolve_a_previous_readings_reference()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        var before = await (await journal.ReadAsync(book)).BuildAsync();
        var reference = Assert.Single((await before.RecallAsync(new("task", "a", "runner")
            { Lens = MemoryLenses.Lookup })).Items, i => i.Headline.StartsWith("runner")).Reference;
        await host.GetRequiredService<IConversationStore>().DeleteThreadAsync("session");
        var after = await (await journal.ReadAsync(book)).BuildAsync();
        Assert.Empty((await after.Index.ViewOf("task").ExpandAsync(reference)).Items);
        Assert.NotEqual(before.Index.Name, after.Index.Name);
    }

    [Fact]
    public async Task Approval_publishes_cited_changes_after_restart_and_undo_restores_the_previous_reading()
    {
        using var db = new TempDb();
        long book;
        Guid id;
        using (var host = Host(db, Observations))
        {
            book = await Seed(host);
            var dreams = host.GetRequiredService<DreamJournal>();
            _first.Replies.Enqueue(new("", ProviderVerdict.Failed));
            _second.Replies.Enqueue(new(Answer, ProviderVerdict.Ok, new(54, 32)));
            var plan = await dreams.DreamAsync(book, Reflect);
            var request = Assert.Single(_second.Calls);
            Assert.NotNull(request.JsonSchema);
            Assert.Equal(ProviderConsumers.Memory, request.Consumer);
            Assert.Contains("assistant", request.Messages.Last().Content);
            Assert.DoesNotContain("excluded", request.Messages.Last().Content);
            var call = Assert.Single(plan.After.Calls, c => !c.Checking);
            Assert.Single(plan.After.Calls, c => c.Checking);
            Assert.Equal("second", call.Provider);
            Assert.Equal("large", call.Model);
            Assert.Equal(54, call.Usage!.InputTokens);
            Assert.Equal(3, plan.After.Changes.Length);
            Assert.Null((await dreams.ReadAsync(book)).Active);
            id = plan.After.Id;
            Assert.True(await dreams.ApplyAsync(plan));
            Assert.False(await dreams.ApplyAsync(plan));
        }

        using var reopened = Host(db, Observations);
        var journal = reopened.GetRequiredService<DreamJournal>();
        var saved = await journal.ReadAsync(book);
        Assert.Equal(id, saved.Active!.Id);
        Assert.Equal(4, saved.Sources.Length);
        Assert.Contains("second/large", saved.Active.Tiers);
        Assert.Equal(1, saved.Sources[2].Revision);
        Assert.Equal("tests failed", saved.Active.Changes[0].Evidence[1].Quote);
        Assert.Equal(7, saved.Entries.Length);
        Assert.Contains(saved.Entries, e => e.Text == "inspect the command path");
        var graph = await saved.BuildAsync();
        var recall = await graph.RecallAsync(new("task", "a", "discovery", Detail: MemoryDetail.Full)
            { Lens = MemoryLenses.Lookup });
        var page = Assert.Single(recall.Items);
        Assert.Equal("topic", page.Metadata!["dream.kind"]);
        Assert.Equal(id.ToString(), page.Metadata["dream.id"]);
        var expanded = await graph.ExpandAsync(new(page.Reference) { TaskKey = "task", Lens = MemoryLenses.Wander });
        Assert.Contains(expanded.Items, i => i.Headline.Contains("probe") && i.Reach?.Kind == "groups");
        Assert.Contains(expanded.Items, i => i.Headline.Contains("runner"));
        Assert.Empty((await graph.ExpandAsync(new(page.Reference) { TaskKey = "other", Lens = MemoryLenses.Wander })).Additions);
        Assert.True(await journal.UndoAsync(book, id, saved.Revision));
        Assert.False(await journal.UndoAsync(book, id, saved.Revision));
        var original = await journal.ReadAsync(book);
        Assert.Null(original.Active);
        Assert.Equal(original.Sources.Select(s => s.Text), original.Entries.Select(e => e.Text));
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("""{"changes":[{"kind":"rule","text":"fake","reason":"x","evidence":[{"source":1,"quote":"path"},{"source":9,"quote":"path"}]}]}""")]
    [InlineData("""{"changes":[{"kind":"topic","text":"fake","reason":"x","evidence":[{"source":1,"quote":"path"},{"source":2,"quote":"invented"}]}]}""")]
    [InlineData("""{"changes":[{"kind":"rule","text":"fake","reason":"x","evidence":[{"source":1,"quote":"path"},{"source":1,"quote":"path"}]}]}""")]
    [InlineData("""{"changes":[{"kind":"delete","text":"fake","reason":"x","evidence":[{"source":1,"quote":"path"},{"source":2,"quote":"path"}]}]}""")]
    public async Task Untrusted_replies_cannot_install_an_unsupported_change(string text)
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(text, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(await Seed(host), Reflect);
        Assert.Empty(plan.After.Changes);
        Assert.NotNull(Assert.Single(plan.After.Calls).Issue);
        Assert.False(await journal.ApplyAsync(plan));
    }

    [Fact]
    public async Task Exact_duplicates_survive_a_provider_failure_and_a_withdrawal_invalidates_the_projection()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        var duplicate = await notes.AddAsync("note", "probe the command path", taskKey: "task", scope: "a");
        _first.Replies.Enqueue(new("", ProviderVerdict.Refused));
        var plan = await journal.DreamAsync(book, Reflect);
        Assert.Equal("merge", Assert.Single(plan.After.Changes).Kind);
        Assert.NotNull(Assert.Single(plan.After.Calls).Issue);
        Assert.True(await journal.ApplyAsync(plan));
        var second = await journal.DreamAsync(book);
        Assert.Empty(second.After.Calls);
        Assert.Equal("model-free", Assert.Single(second.After.Tiers));
        await notes.RemoveAsync(duplicate);
        Assert.False(await journal.ApplyAsync(second));
        var changed = await journal.ReadAsync(book);
        Assert.True(changed.Stale);
        Assert.Null(changed.Active);
        Assert.False(await journal.UndoAsync(book, plan.After.Id, changed.Revision));
        Assert.True(await journal.ClearAsync(book, changed.Revision));
        Assert.False((await journal.ReadAsync(book)).Stale);
    }

    [Fact]
    public async Task Current_graph_and_log_entries_are_read_without_reinforcement_or_overwriting_authority()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var log = host.GetRequiredService<IMemoryStore>();
        await log.RememberAsync("task", "a", "check command path");
        var engine = host.GetRequiredService<IMemoryEngineFactory>().Get("work/graph");
        await engine.RememberAsync(new("task", "a", "fixed path", Grade: MemoryGrade.Authoritative));
        await engine.RememberAsync(new("task", "a", "old path") { ValidTo = DateTimeOffset.UnixEpoch });
        await engine.RememberAsync(new("task", "b", "other path"));
        var book = await journal.CreateAsync(new("task", "a", GraphEngine: engine.Name, IncludeLog: true));
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"merge","text":"wrong","reason":"x","evidence":[{"source":1,"quote":"path"},{"source":2,"quote":"path"}]}]}
            """, ProviderVerdict.Ok));
        var store = (IPortableMemoryGraphStore)host.GetRequiredService<IMemoryGraphStore>();
        var before = await store.ExportAsync(engine.Name, "task", "a");
        var plan = await journal.DreamAsync(book, Reflect);
        Assert.Equal(2, plan.Before.Sources.Length);
        Assert.Contains(plan.Before.Sources, s => s.Text == "fixed path");
        Assert.Contains(plan.Before.Sources, s => s.Text == "check command path");
        Assert.Empty(plan.After.Changes);
        Assert.Equal(before.Nodes, (await store.ExportAsync(engine.Name, "task", "a")).Nodes);
    }

    [Fact]
    public async Task A_dream_distinguishes_two_accounts_of_one_event_from_a_connection_across_events()
    {
        using var db = new TempDb();
        using var host = Host(db);
        _first.Replies.Enqueue(new("""{"changes":[]}""", ProviderVerdict.Ok));
        await host.GetRequiredService<DreamJournal>().DreamAsync(await Seed(host), Reflect);
        var instructions = Assert.Single(_first.Calls).Messages.First(m => m.Role == "system").Content;
        Assert.Contains("independent episodes", instructions);
        Assert.Contains("one episode", instructions);
        Assert.Contains("one sentence", instructions);
    }

    [Fact]
    public async Task Proposal_order_creates_no_sequence_edges_but_sources_keep_theirs()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(await Seed(host), Reflect);
        Assert.True(await journal.ApplyAsync(plan));
        var graph = await (await journal.ReadAsync(plan.Before.Book)).BuildAsync();

        async Task<MemoryRecall> Open(string term)
        {
            var page = await graph.RecallAsync(new("task", "a", term) { Lens = MemoryLenses.Lookup });
            var hit = Assert.Single(page.Items.Concat(page.Additions));
            var near = await graph.ExpandAsync(new MemoryExpansion(hit.Reference) { Lens = MemoryLenses.Wander, Chosen = false });
            return new([.. near.Items, .. near.Additions], near.Original.Ran);
        }

        var source = await Open("runner");
        Assert.Contains(source.Items, i => i.Headline.StartsWith("tests") && i.Reach?.Kind == MemoryEdgeKinds.Precedes);
        var rule = await Open("resolution");
        var topic = await Open("discovery");
        Assert.Equal(2, rule.Items.Count(i => i.Reach?.Kind == "learns-from"));
        Assert.Equal(2, topic.Items.Count(i => i.Reach?.Kind == "groups"));
        Assert.DoesNotContain(rule.Items.Concat(topic.Items),
            i => i.Reach?.Kind is MemoryEdgeKinds.Precedes or MemoryEdgeKinds.Follows);
    }

    [Fact]
    public async Task Graph_members_keep_their_loose_links_inside_the_selection()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var engine = host.GetRequiredService<IMemoryEngineFactory>().Get("work/graph");
        var there = await engine.RememberAsync(new("task", "a", "whales sing"));
        await engine.RememberAsync(new("task", "a", "unrelated intervening entry"));
        var outside = await engine.RememberAsync(new("task", "b", "private"));
        await engine.RememberAsync(new("task", "a", "ballad")
        {
            Links = [new(there.Reference, "reminds-of"), new(outside.Reference, "reminds-of")],
        });
        var book = await journal.CreateAsync(new("task", "a", GraphEngine: engine.Name));
        var reading = await (await journal.ReadAsync(book)).BuildAsync();
        var seed = Assert.Single((await reading.RecallAsync(new("task", "a", "ballad") { Lens = MemoryLenses.Lookup })).Items);
        var near = await reading.Index.ViewOf("task").ExpandAsync(seed.Reference, lens: MemoryLenses.Wander);
        Assert.Contains(near.Items, i => i.Item.Headline == "whales sing" && i.Item.Reach?.Kind == "reminds-of");
        Assert.DoesNotContain(near.Items, i => i.Item.Headline == "private");
    }

    [Fact]
    public async Task A_revision_change_even_to_identical_text_refuses_the_old_review()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, Reflect);
        var note = (await notes.ListAsync(taskKey: "task", scope: "a", enabledOnly: true)).First();
        Assert.True(await notes.UpdateAsync(note.Id, content: note.Content));
        Assert.False(await journal.ApplyAsync(plan));
    }

    [Fact]
    public async Task A_whole_passage_citation_gets_its_exact_text_from_the_selected_record()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Check the path","reason":"common failure","evidence":[{"source":1},{"source":2}]},
                        {"kind":"topic","text":"Unseen","reason":"invented","evidence":[{"source":1},{"source":5}]}]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, Reflect);
        var rule = Assert.Single(plan.After.Changes);
        Assert.Equal("rule", rule.Kind);
        Assert.Equal("runner failed on a bad path", rule.Evidence[0].Quote);
        Assert.Equal("tests failed on a bad path", rule.Evidence[1].Quote);
        Assert.NotNull(Assert.Single(plan.After.Calls, c => !c.Checking).Issue);
    }

    [Fact]
    public async Task The_tier_belongs_to_the_failure_the_router_returned()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new("", ProviderVerdict.Failed, new(17, 2)));
        _second.Replies.Enqueue(new("", ProviderVerdict.NotConfigured));
        var plan = await journal.DreamAsync(await Seed(host), Reflect);
        Assert.Single(_second.Calls);
        var call = Assert.Single(plan.After.Calls);
        Assert.Equal("Failed", call.Issue);
        Assert.Equal(DreamCallStatus.Failed, call.Status);
        Assert.Equal(17, call.Usage!.InputTokens);
        Assert.Equal("first/small", Assert.Single(plan.After.Tiers));
    }

    [Fact]
    public async Task A_mistyped_citation_only_rejects_its_own_candidate()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new("""
            {"changes":[
              {"kind":"rule","text":"First","reason":"shared","evidence":[{"source":1},{"source":2}]},
              {"kind":"rule","text":"Invalid","reason":"type","evidence":[{"source":1},{"source":"2"}]},
              {"kind":"rule","text":"Invalid","reason":"twice","evidence":[{"source":1},{"source":1,"source":2}]},
              {"kind":"topic","text":"Last","reason":"related","evidence":[{"source":2},{"source":3}]}
            ]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(await Seed(host), Reflect);
        Assert.Equal(["First", "Last"], plan.After.Changes.Select(c => c.Text));
        Assert.True(await journal.ApplyAsync(plan));
        var saved = await journal.ReadAsync(plan.Before.Book);
        var call = Assert.Single(saved.Active!.Calls, c => !c.Checking);
        Assert.Equal(DreamCallStatus.Readable, call.Status);
        Assert.Equal(2, call.Rejected);
        Assert.NotNull(call.Issue);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 1)]
    public async Task A_window_needs_two_witnesses_before_spending_a_call(int window, int calls)
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var plan = await journal.DreamAsync(await Seed(host), Reflect with { WindowSize = window });
        Assert.Equal(calls, _first.Calls.Count);
        Assert.Equal(calls, plan.After.Calls.Length);
    }

    [Fact]
    public async Task Identical_witnesses_only_need_the_exact_merge()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        await notes.AddAsync("note", "same", taskKey: "task", scope: "a");
        await notes.AddAsync("note", "same", taskKey: "task", scope: "a");
        var journal = host.GetRequiredService<DreamJournal>();
        var plan = await journal.DreamAsync(await journal.CreateAsync(new("task", "a")), Reflect);
        Assert.Equal("merge", Assert.Single(plan.After.Changes).Kind);
        Assert.Empty(_first.Calls);
    }

    [Fact]
    public async Task The_default_budget_bounds_serialized_input_without_cutting_an_original()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var huge = new string('海', 8000);
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", huge, taskKey: "task", scope: "a");
        var plan = await host.GetRequiredService<DreamJournal>().DreamAsync(book, Reflect);
        Assert.Contains(plan.Before.Sources, s => s.Text == huge);
        var request = Assert.Single(_first.Calls);
        Assert.True(RequestBytes(request) <= 32768);
        Assert.DoesNotContain("\\u6D77", request.Messages.Last().Content);
        Assert.Equal(1536, request.MaxTokens);
        Assert.Equal(1, plan.After.SkippedSources);
    }

    private static int RequestBytes(TextRequest request) =>
        request.Messages.Sum(m => System.Text.Encoding.UTF8.GetByteCount(m.Content!)) +
        System.Text.Encoding.UTF8.GetByteCount(request.JsonSchema!);

    [Fact]
    public async Task Failed_windows_also_spend_the_default_call_budget()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var chat = host.GetRequiredService<IConversationStore>();
        for (int i = 0; i < 16; i++) await chat.AppendMessageAsync("session", "user", $"entry {i}");
        var plan = await host.GetRequiredService<DreamJournal>().DreamAsync(book, Reflect with { WindowSize = 2 });
        Assert.Equal(8, _first.Calls.Count);
        Assert.Equal(8, plan.After.Calls.Length);
        Assert.Equal(4, plan.After.SkippedSources);
        Assert.All(plan.After.Calls, call => Assert.Equal(DreamCallStatus.InvalidResponse, call.Status));
    }

    [Fact]
    public async Task The_host_can_bound_prompt_bytes_calls_and_output_together()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var chat = host.GetRequiredService<IConversationStore>();
        await chat.CreateThreadAsync("input");
        for (int i = 0; i < 6; i++)
            await chat.AppendMessageAsync("input", "user", $"{i} {new string('海', 100)}");
        var book = await journal.CreateAsync(new("task", "a", "input"));
        var options = Reflect with { MaxTokens = 89, MaxPromptBytes = 3400, MaxCalls = 2 };
        var plan = await journal.DreamAsync(book, options);
        Assert.Equal(2, _first.Calls.Count);
        Assert.Equal(2, plan.After.SkippedSources);
        Assert.All(_first.Calls, request =>
        {
            Assert.True(RequestBytes(request) <= options.MaxPromptBytes);
            Assert.Equal(89, request.MaxTokens);
            using var doc = System.Text.Json.JsonDocument.Parse(request.Messages.Last().Content!);
            Assert.Equal(2, doc.RootElement.GetArrayLength());
            Assert.Equal(1, doc.RootElement[0].GetProperty("source").GetInt32());
            Assert.Equal(102, doc.RootElement[1].GetProperty("text").GetString()!.Length);
        });
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => journal.DreamAsync(book, options with { MaxCalls = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => journal.DreamAsync(book, options with { MaxPromptBytes = -1 }));
        Assert.Equal(2, _first.Calls.Count);
    }

    [Fact]
    public async Task Each_window_has_its_own_numbering_and_faults_do_not_drop_other_windows()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new("malformed", ProviderVerdict.Ok));
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Command discovery","reason":"same tool","evidence":[{"source":1,"quote":"probe"},{"source":2,"quote":"inspect"}]}]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, Reflect with { WindowSize = 2 });
        Assert.Equal(3, plan.After.Calls.Length);
        Assert.NotNull(plan.After.Calls[0].Issue);
        var page = Assert.Single(plan.After.Changes);
        Assert.Equal(1, page.CallIndex);
        Assert.All(page.Evidence, e => Assert.StartsWith("note/", e.Key));
        Assert.True(await journal.ApplyAsync(plan));
    }

    [Fact]
    public async Task Compact_rows_state_a_shared_field_once_and_keep_text_unescaped()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var book = await Seed(host);
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", "海 path", taskKey: "task", scope: "a");
        await host.GetRequiredService<DreamJournal>().DreamAsync(book, new("reflect") { Recipe = DreamRecipe.CompactRows });
        var data = Assert.Single(_first.Calls).Messages.Last().Content!;
        Assert.Contains("海 path", data);
        using var doc = System.Text.Json.JsonDocument.Parse(data);
        Assert.Equal(["date"], doc.RootElement.GetProperty("same").EnumerateObject().Select(p => p.Name));
        var rows = doc.RootElement.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(5, rows.Length);
        Assert.All(rows, row => Assert.Equal(["source", "kind", "text"], row.EnumerateObject().Select(p => p.Name)));
        Assert.Equal("note", rows[4].GetProperty("kind").GetString());
        Assert.Equal(5, rows[4].GetProperty("source").GetInt32());
    }

    [Fact]
    public async Task A_self_marked_recipe_checks_only_folds_and_keeps_its_own_hunches_as_intuitions()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        const string reply = """
            {"changes":[
              {"kind":"rule","text":"Inspect shared path resolution first","evidence":[{"source":1},{"source":2}]},
              {"kind":"topic","text":"Command discovery may hide a path bug","hunch":true,"evidence":[{"source":1},{"source":3}]},
              {"kind":"merge","text":"Probe the command path","evidence":[{"source":3},{"source":4}]},
              {"kind":"link","text":"Same path","hunch":true,"evidence":[{"source":2},{"source":4}]}
            ]}
            """;
        _first.Replies.Enqueue(new(reply, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, new("reflect") { Recipe = DreamRecipe.SelfMarked });
        Assert.Contains("\"hunch\"", Assert.Single(_first.Calls).JsonSchema);
        var checkedRows = Assert.Single(_first.Checker.Calls).Messages.Last().Content!;
        Assert.Contains("Probe the command path", checkedRows);
        Assert.DoesNotContain("Inspect shared", checkedRows);
        var made = plan.After.Changes.ToDictionary(c => c.Kind);
        Assert.Equal(["rule", "topic", "merge", "link"], made.Keys);
        Assert.Null(made["rule"].IntuitionAt);
        Assert.Null(made["merge"].IntuitionAt);
        Assert.NotNull(made["topic"].IntuitionAt);
        Assert.NotNull(made["link"].IntuitionAt);
        // The default recipe keeps its strict schema: a field it never asked for refuses the candidate.
        _first.Replies.Enqueue(new(reply, ProviderVerdict.Ok));
        var strict = await journal.DreamAsync(book, Reflect);
        Assert.Equal(["rule", "merge"], strict.After.Changes.Select(c => c.Kind));
    }

    [Fact]
    public async Task Linked_rows_show_known_links_both_ways_and_a_link_needs_its_use()
    {
        using var db = new TempDb();
        var related = new Dictionary<string, string[]>();
        using var host = Host(db, Observations with { Related = s => related.GetValueOrDefault(s.Key, []) });
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        var keys = (await journal.ReadAsync(book)).Sources.Select(s => s.Key).ToArray();
        related[keys[2]] = [keys[3], "note/elsewhere"];
        _first.Replies.Enqueue(new("""
            {"changes":[
              {"kind":"link","text":"Same path","evidence":[{"source":1},{"source":4}]},
              {"kind":"link","text":"Both failed on a path","use":"Check the path before rerunning a failed job","evidence":[{"source":1},{"source":2}]}
            ]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, new("reflect") { Recipe = DreamRecipe.Understanding });
        var request = Assert.Single(_first.Calls);
        Assert.Contains("\"use\"", request.JsonSchema);
        using var doc = System.Text.Json.JsonDocument.Parse(request.Messages.Last().Content!);
        int[] Linked(int row) => doc.RootElement.GetProperty("rows")[row].TryGetProperty("linked", out var l)
            ? [.. l.EnumerateArray().Select(e => e.GetInt32())] : [];
        Assert.Equal([[], [], [4], [3]], Enumerable.Range(0, 4).Select(Linked));
        var link = Assert.Single(plan.After.Changes);
        Assert.Equal("Both failed on a path Use: Check the path before rerunning a failed job", link.Text);
    }

    [Fact]
    public async Task An_increment_dreams_only_new_entries_beside_their_neighbours_and_keeps_the_rest()
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        foreach (var text in new[] { "quartz archive", "check bananas", "buy bananas", "quartz failed" })
            await notes.AddAsync("note", text, taskKey: "task", scope: "a");
        var book = await journal.CreateAsync(new("task", "a"));
        var options = new DreamOptions("reflect", WindowSize: 2) { Recipe = DreamRecipe.Understanding };
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"link","text":"Quartz","use":"Check the archive when quartz fails","evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        _first.Replies.Enqueue(new("""{"changes":[]}""", ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, options)));
        var earlier = _first.Calls.Count;
        await notes.AddAsync("note", "quartz restored", taskKey: "task", scope: "a");
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Quartz failed, then was restored","evidence":[{"source":2},{"source":3}]}]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, options with { WindowSize = 3, Recipe = options.Recipe | DreamRecipe.Increment });
        var data = Assert.Single(_first.Calls.Skip(earlier)).Messages.Last().Content!;
        Assert.Contains("quartz restored", data);
        Assert.DoesNotContain("bananas", data);
        using var doc = System.Text.Json.JsonDocument.Parse(data);
        Assert.Equal(2, doc.RootElement.GetProperty("rows")[0].GetProperty("linked")[0].GetInt32());
        Assert.Equal(0, plan.After.SkippedSources);
        Assert.True(await journal.ApplyAsync(plan));
        Assert.Equal(["link", "topic"], (await journal.ReadAsync(book)).Active!.Outputs.Select(c => c.Kind));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_increment_can_bring_only_each_new_entrys_nearest_neighbours(bool nearest)
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        foreach (var text in new[] { "quartz archive", "plum orchard", "check bananas", "quartz failed", "plum jam", "buy bananas" })
            await notes.AddAsync("note", text, taskKey: "task", scope: "a");
        var book = await journal.CreateAsync(new("task", "a"));
        // Room for every source and the reopened topic, so only the recipe decides what a window holds.
        var options = new DreamOptions("reflect", WindowSize: 9) { Recipe = DreamRecipe.Understanding };
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Quartz archive failed","evidence":[{"source":1},{"source":4}]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, options)));
        var earlier = _first.Calls.Count;
        foreach (var text in new[] { "quartz restored", "ripe bananas" })
            await notes.AddAsync("note", text, taskKey: "task", scope: "a");
        var recipe = options.Recipe | DreamRecipe.Increment | (nearest ? DreamRecipe.NearestOnly : 0);
        var plan = await journal.DreamAsync(book, options with { Recipe = recipe });
        var data = Assert.Single(_first.Calls.Skip(earlier)).Messages.Last().Content!;
        Assert.All(new[] { "quartz restored", "ripe bananas", "quartz failed", "check bananas", "buy bananas" }, t => Assert.Contains(t, data));
        Assert.Equal(!nearest, data.Contains("plum"));
        Assert.Equal(0, plan.After.SkippedSources);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_entry_can_reopen_the_earlier_dreams_that_cite_its_neighbours_and_fold_them(bool reopen)
    {
        using var db = new TempDb();
        using var host = Host(db, Observations);
        var journal = host.GetRequiredService<DreamJournal>();
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        foreach (var text in new[] { "quartz archive", "plum orchard", "check bananas", "quartz failed", "plum jam", "buy bananas" })
            await notes.AddAsync("note", text, taskKey: "task", scope: "a");
        var book = await journal.CreateAsync(new("task", "a"));
        var options = new DreamOptions("reflect", WindowSize: 9) { Recipe = DreamRecipe.CompactRows };
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Fruit errands","evidence":[{"source":3},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, options)));
        var earlier = _first.Calls.Count;
        foreach (var text in new[] { "quartz restored", "ripe bananas" })
            await notes.AddAsync("note", text, taskKey: "task", scope: "a");
        var recipe = DreamRecipe.CompactRows | DreamRecipe.Increment | DreamRecipe.NearestOnly | DreamRecipe.Consolidate |
            (reopen ? DreamRecipe.ReopenTouched : 0);
        // The page is the last row when it is reopened; its other support (the plum orchard) stays out.
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Fruit errands, bananas now ripe","evidence":[{"source":6},{"source":7}]}]}
            """, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, options with { Recipe = recipe });
        var data = _first.Calls.Skip(earlier).First().Messages.Last().Content!;
        Assert.Equal(reopen, data.Contains("Fruit errands"));
        Assert.DoesNotContain("plum orchard", data);
        if (!reopen) return;
        var check = Assert.Single(_first.Checker.Calls.Skip(1)).Messages.Last().Content!;
        Assert.Contains("Fruit errands", check);
        Assert.True(await journal.ApplyAsync(plan));
        Assert.Equal(["Fruit errands, bananas now ripe"], (await journal.ReadAsync(book)).Active!.Outputs.Select(c => c.Text));
    }

    [Fact]
    public async Task A_later_generation_has_its_own_review_and_cannot_be_undone_by_an_old_handle()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        _first.Replies.Enqueue(new(Answer.Replace("Inspect", "Verify"), ProviderVerdict.Ok));
        _first.Replies.Enqueue(new(Answer.Replace("Inspect", "Review"), ProviderVerdict.Ok));
        var first = await journal.DreamAsync(book, Reflect);
        var competing = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(first));
        Assert.False(await journal.ApplyAsync(competing));
        var next = await journal.DreamAsync(book, Reflect);
        Assert.Equal(first.After.Id, next.Before.Active!.Id);
        Assert.Contains("Inspect shared", _first.Calls.Last().Messages.Last().Content);
        Assert.True(await journal.ApplyAsync(next));
        var saved = await journal.ReadAsync(book);
        Assert.Equal([first.After.Id, next.After.Id], saved.History.Select(g => g.Id));
        Assert.False(await journal.UndoAsync(book, first.After.Id, saved.Revision));
        Assert.False(await journal.ClearAsync(book, next.Before.Revision));
        Assert.True(await journal.UndoAsync(book, next.After.Id, saved.Revision));
        var restored = await journal.ReadAsync(book);
        Assert.Equal(first.After.Id, restored.Active!.Id);
        Assert.Equivalent(first.After.Changes[0], restored.Active.Changes[0], strict: true);
        Assert.False(await journal.UndoAsync(book, first.After.Id, next.Before.Revision));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Undo_recovers_the_valid_predecessor_when_only_the_head_lost_evidence(bool edit)
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var first = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(first));
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        var later = await notes.AddAsync("note", "temporary observation", taskKey: "task", scope: "a");
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Later rule","reason":"two incidents","evidence":[{"source":1},{"source":5}]}]}
            """, ProviderVerdict.Ok));
        var next = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(next));
        Assert.True(edit ? await notes.UpdateAsync(later, content: "revised observation") : await notes.RemoveAsync(later));
        var changed = await journal.ReadAsync(book);
        Assert.True(changed.Stale);
        Assert.Null(changed.Active);
        Assert.DoesNotContain(changed.Entries, entry => entry.Text == "Later rule");
        var head = Assert.IsType<Guid>(changed.HeadId);
        Assert.Equal(next.After.Id, head);
        Assert.Equal(first.After.Id, Assert.Single(changed.History).Id);
        Assert.False(await journal.UndoAsync(book, first.After.Id, changed.Revision));
        Assert.False(await journal.UndoAsync(book, next.After.Id, next.Before.Revision));
        Assert.True(await journal.UndoAsync(book, head, changed.Revision));
        using var reopened = Host(db);
        var restored = await reopened.GetRequiredService<DreamJournal>().ReadAsync(book);
        Assert.False(restored.Stale);
        Assert.Equal(first.After.Id, restored.Active!.Id);
        Assert.Equivalent(first.After.Changes, restored.Active.Changes, strict: true);
        Assert.DoesNotContain("temporary observation", (await notes.GetAsync(book))!.Content);
    }

    [Fact]
    public async Task A_collision_with_an_older_generation_does_not_invalidate_or_replace_the_head()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Verify shared path","reason":"clarification","revises":5,
            "evidence":[{"source":5},{"source":3}]}]}
            """, ProviderVerdict.Ok));
        var first = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(first));
        var second = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(second));
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", first.After.Changes[0].Text,
            taskKey: "task", scope: "a");
        var snapshot = await journal.ReadAsync(book);
        Assert.False(snapshot.Stale);
        Assert.Equal(second.After.Id, snapshot.Active!.Id);
        Assert.True(await journal.UndoAsync(book, second.After.Id, snapshot.Revision));
        var original = await journal.ReadAsync(book);
        Assert.Empty(original.History);
        Assert.False(original.Stale);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Writers_that_read_the_same_revision_cannot_both_publish(bool undo)
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        var book = await Seed(host);
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        _first.Replies.Enqueue(new(Answer.Replace("Inspect", "Verify"), ProviderVerdict.Ok));
        _first.Replies.Enqueue(new(Answer.Replace("Inspect", "Review"), ProviderVerdict.Ok));
        var first = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(first));
        var left = await journal.DreamAsync(book, Reflect);
        var right = await journal.DreamAsync(book, Reflect);

        // Grading the final note follows the last store read in each writer.
        using var barrier = new Barrier(2);
        var last = left.Before.Sources.Last().Key;
        using var writers = Host(db, new(Grade: note =>
        {
            if ($"note/{note.Id}" == last && !barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("The second writer never read the same revision.");
            return MemoryGrade.Authoritative;
        }));
        var writer = writers.GetRequiredService<DreamJournal>();
        var results = await Task.WhenAll(Task.Run(() => writer.ApplyAsync(left)), Task.Run(() => undo
            ? writer.UndoAsync(book, first.After.Id, right.Before.Revision) : writer.ApplyAsync(right)));
        Assert.Equal(1, barrier.CurrentPhaseNumber);
        Assert.NotEqual(results[0], results[1]);
        var saved = await journal.ReadAsync(book);
        Assert.Equal(left.Before.Revision + 1, saved.Revision);
        if (!results[0] && undo) Assert.Empty(saved.History);
        else
        {
            var winner = results[0] ? left.After : right.After;
            Assert.Equal([first.After.Id, winner.Id], saved.History.Select(g => g.Id));
            Assert.Equivalent(winner.Changes, saved.Active!.Changes, strict: true);
        }
    }

    private sealed class PausedProvider : IModelProvider
    {
        public string Id => "first";
        public ProviderCapabilities Capabilities { get; } = new FakeTextProvider("first").Capabilities;
        public List<string> Windows { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<TextResponse> CompleteAsync(TextRequest req, CancellationToken ct = default)
        {
            Windows.Add(req.Messages.Last().Content!);
            using var registration = ct.Register(() => Cancelled.TrySetResult());
            Started.TrySetResult();
            await Resume.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return new("""{"changes":[]}""", ProviderVerdict.Ok);
        }
    }

    [Fact]
    public async Task Withdrawal_cancels_and_drains_a_paused_proposal_before_the_next_window()
    {
        using var db = new TempDb();
        var paused = new PausedProvider();
        using var host = Host(db, first: paused);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        var before = await journal.ReadAsync(book);
        var pending = journal.DreamAsync(book, Reflect with { WindowSize = 2 });
        await paused.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        var removed = (await notes.ListAsync("note", true, "task", "a")).First();
        Assert.True(await notes.RemoveAsync(removed.Id));
        var clearing = journal.ClearAsync(book, before.Revision);
        await Task.WhenAny(clearing, paused.Cancelled.Task).WaitAsync(TimeSpan.FromSeconds(15));
        var drainedEarly = clearing.IsCompleted;
        var blocked = await Record.ExceptionAsync(() => journal.DreamAsync(book));
        paused.Resume.SetResult();
        Assert.True(await clearing);
        var error = await Record.ExceptionAsync(() => pending);
        Assert.DoesNotContain(paused.Windows, w => w.Contains(removed.Content));
        Assert.Single(paused.Windows);
        Assert.False(drainedEarly);
        Assert.IsType<InvalidOperationException>(blocked);
        Assert.True(paused.Cancelled.Task.IsCompleted);
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Empty((await journal.DreamAsync(book)).Before.History);
    }

    [Fact]
    public async Task A_new_source_equal_to_a_rule_cannot_silently_take_its_identity()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var plan = await journal.DreamAsync(book, Reflect);
        Assert.True(await journal.ApplyAsync(plan));
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", plan.After.Changes[0].Text,
            taskKey: "task", scope: "a");
        var changed = await journal.ReadAsync(book);
        Assert.True(changed.Stale);
        Assert.Null(changed.Active);
    }

    [Fact]
    public async Task Cancellation_during_generation_never_returns_a_partial_proposal()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        using var cancel = new CancellationTokenSource();
        _first.OnComplete = cancel.Cancel;
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var book = await Seed(host);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            journal.DreamAsync(book, Reflect, cancel.Token));
        Assert.Null((await journal.ReadAsync(book)).Active);
    }
}
