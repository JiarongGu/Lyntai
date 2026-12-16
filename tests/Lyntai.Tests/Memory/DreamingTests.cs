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
    private readonly FakeTextProvider _first = new("first");
    private readonly FakeTextProvider _second = new("second");

    private static readonly DreamSourcePolicy Observations = new(Grade: _ => MemoryGrade.Associative);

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
        var plan = await journal.ProposeAsync(book, new("reflect"));
        Assert.DoesNotContain(plan.After.Changes, c => c.Kind == "merge");
        Assert.True(await journal.ApplyAsync(plan));
        var graph = await (await journal.ReadAsync(book)).BuildAsync();
        var hit = Assert.Single((await graph.RecallAsync(new("task", "a", "inspect", CharBudget: 3,
            Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup })).Items, i => i.Headline == "inspect the command path");
        Assert.Equal(MemoryGrade.Authoritative, hit.Grade);
        Assert.Equal("inspect the command path", hit.Content);
        await host.GetRequiredService<ICuratedMemoryStore>().AddAsync("note", hit.Content!, taskKey: "task", scope: "a");
        Assert.Empty((await journal.ProposeAsync(book)).After.Changes);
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
        var plan = await journal.ProposeAsync(book);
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
        Assert.True(await journal.ApplyAsync(await journal.ProposeAsync(book, new("reflect"))));
        var reading = await (await journal.ReadAsync(book)).BuildAsync();
        using var buffer = new StringWriter();
        await reading.ExportAsync("task", "a", buffer);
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
        var plan = await journal.ProposeAsync(selection, new("reflect"));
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
        Assert.Empty((await after.ViewOf("task").ExpandAsync(reference)).Items);
        Assert.NotEqual(before.Name, after.Name);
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
            var plan = await dreams.ProposeAsync(book, new("reflect"));
            var request = Assert.Single(_second.Calls);
            Assert.NotNull(request.JsonSchema);
            Assert.Equal(ProviderConsumers.Memory, request.Consumer);
            Assert.Contains("assistant", request.Messages.Last().Content);
            Assert.DoesNotContain("excluded", request.Messages.Last().Content);
            var call = Assert.Single(plan.After.Calls);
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
        Assert.Equal("second/large", Assert.Single(saved.Active.Tiers));
        Assert.Equal(1, saved.Sources[2].Revision);
        Assert.Equal("tests failed", saved.Active.Changes[0].Evidence[1].Quote);
        Assert.Equal(5, saved.Entries.Length);
        Assert.DoesNotContain(saved.Entries, e => e.Text == "inspect the command path");
        var graph = await saved.BuildAsync();
        var recall = await graph.RecallAsync(new("task", "a", "discovery", Detail: MemoryDetail.Full)
            { Lens = MemoryLenses.Lookup });
        var page = Assert.Single(recall.Items);
        Assert.Equal("topic", page.Metadata!["dream.kind"]);
        Assert.Equal(id.ToString(), page.Metadata["dream.id"]);
        var expanded = await ((IViewableMemory)graph).ViewOf("task").ExpandAsync(page.Reference, lens: MemoryLenses.Wander);
        Assert.Contains(expanded.Items, i => i.Item.Headline.Contains("Probe") && i.Item.Reach?.Kind == "groups");
        Assert.Contains(expanded.Items, i => i.Item.Headline.Contains("runner"));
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
        var plan = await journal.ProposeAsync(await Seed(host), new("reflect"));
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
        var plan = await journal.ProposeAsync(book, new("reflect"));
        Assert.Equal("merge", Assert.Single(plan.After.Changes).Kind);
        Assert.NotNull(Assert.Single(plan.After.Calls).Issue);
        Assert.True(await journal.ApplyAsync(plan));
        var second = await journal.ProposeAsync(book);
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
        var plan = await journal.ProposeAsync(book, new("reflect"));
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
        await host.GetRequiredService<DreamJournal>().ProposeAsync(await Seed(host), new("reflect"));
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
        var plan = await journal.ProposeAsync(await Seed(host), new("reflect"));
        Assert.True(await journal.ApplyAsync(plan));
        var graph = await (await journal.ReadAsync(plan.Before.Book)).BuildAsync();

        async Task<MemoryRecall> Open(string term)
        {
            var hit = Assert.Single((await graph.RecallAsync(new("task", "a", term) { Lens = MemoryLenses.Lookup })).Items);
            return await graph.ExpandAsync(new MemoryExpansion(hit.Reference) { Lens = MemoryLenses.Wander, Chosen = false });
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
        var near = await ((IViewableMemory)reading).ViewOf("task").ExpandAsync(seed.Reference, lens: MemoryLenses.Wander);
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
        var plan = await journal.ProposeAsync(book, new("reflect"));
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
        var plan = await journal.ProposeAsync(book, new("reflect"));
        var rule = Assert.Single(plan.After.Changes);
        Assert.Equal("rule", rule.Kind);
        Assert.Equal("runner failed on a bad path", rule.Evidence[0].Quote);
        Assert.Equal("tests failed on a bad path", rule.Evidence[1].Quote);
        Assert.NotNull(Assert.Single(plan.After.Calls).Issue);
    }

    [Fact]
    public async Task The_tier_belongs_to_the_failure_the_router_returned()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new("", ProviderVerdict.Failed, new(17, 2)));
        _second.Replies.Enqueue(new("", ProviderVerdict.NotConfigured));
        var plan = await journal.ProposeAsync(await Seed(host), new("reflect"));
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
        var plan = await journal.ProposeAsync(await Seed(host), new("reflect"));
        Assert.Equal(["First", "Last"], plan.After.Changes.Select(c => c.Text));
        Assert.True(await journal.ApplyAsync(plan));
        var saved = await journal.ReadAsync(plan.Before.Book);
        var call = Assert.Single(saved.Active!.Calls);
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
        var plan = await journal.ProposeAsync(await Seed(host), new("reflect", WindowSize: window));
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
        var plan = await journal.ProposeAsync(await journal.CreateAsync(new("task", "a")), new("reflect"));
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
        var plan = await host.GetRequiredService<DreamJournal>().ProposeAsync(book, new("reflect"));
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
        var plan = await host.GetRequiredService<DreamJournal>().ProposeAsync(book, new("reflect", WindowSize: 2));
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
        var options = new DreamOptions("reflect", MaxTokens: 89, MaxPromptBytes: 3400, MaxCalls: 2);
        var plan = await journal.ProposeAsync(book, options);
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
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => journal.ProposeAsync(book, options with { MaxCalls = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => journal.ProposeAsync(book, options with { MaxPromptBytes = -1 }));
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
        var plan = await journal.ProposeAsync(book, new("reflect", WindowSize: 2));
        Assert.Equal(2, plan.After.Calls.Length);
        Assert.NotNull(plan.After.Calls[0].Issue);
        var page = Assert.Single(plan.After.Changes);
        Assert.Equal(1, page.CallIndex);
        Assert.All(page.Evidence, e => Assert.StartsWith("note/", e.Key));
        Assert.True(await journal.ApplyAsync(plan));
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
        var first = await journal.ProposeAsync(book, new("reflect"));
        var competing = await journal.ProposeAsync(book, new("reflect"));
        Assert.True(await journal.ApplyAsync(first));
        Assert.False(await journal.ApplyAsync(competing));
        var next = await journal.ProposeAsync(book, new("reflect"));
        Assert.Equal(first.After.Id, next.Before.Active!.Id);
        Assert.DoesNotContain("Inspect shared", _first.Calls.Last().Messages.Last().Content);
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
        var first = await journal.ProposeAsync(book, new("reflect"));
        Assert.True(await journal.ApplyAsync(first));
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        var later = await notes.AddAsync("note", "temporary observation", taskKey: "task", scope: "a");
        _first.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Later rule","reason":"two incidents","evidence":[{"source":1},{"source":5}]}]}
            """, ProviderVerdict.Ok));
        var next = await journal.ProposeAsync(book, new("reflect"));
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
        _first.Replies.Enqueue(new(Answer.Replace("Inspect", "Verify"), ProviderVerdict.Ok));
        var first = await journal.ProposeAsync(book, new("reflect"));
        Assert.True(await journal.ApplyAsync(first));
        var second = await journal.ProposeAsync(book, new("reflect"));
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
        var first = await journal.ProposeAsync(book, new("reflect"));
        Assert.True(await journal.ApplyAsync(first));
        var left = await journal.ProposeAsync(book, new("reflect"));
        var right = await journal.ProposeAsync(book, new("reflect"));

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
        var pending = journal.ProposeAsync(book, new("reflect", WindowSize: 2));
        await paused.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var notes = host.GetRequiredService<ICuratedMemoryStore>();
        var removed = (await notes.ListAsync("note", true, "task", "a")).First();
        Assert.True(await notes.RemoveAsync(removed.Id));
        var clearing = journal.ClearAsync(book, before.Revision);
        await Task.WhenAny(clearing, paused.Cancelled.Task).WaitAsync(TimeSpan.FromSeconds(15));
        var drainedEarly = clearing.IsCompleted;
        var blocked = await Record.ExceptionAsync(() => journal.ProposeAsync(book));
        paused.Resume.SetResult();
        Assert.True(await clearing);
        var error = await Record.ExceptionAsync(() => pending);
        Assert.DoesNotContain(paused.Windows, w => w.Contains(removed.Content));
        Assert.Single(paused.Windows);
        Assert.False(drainedEarly);
        Assert.IsType<InvalidOperationException>(blocked);
        Assert.True(paused.Cancelled.Task.IsCompleted);
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Empty((await journal.ProposeAsync(book)).Before.History);
    }

    [Fact]
    public async Task A_new_source_equal_to_a_rule_cannot_silently_take_its_identity()
    {
        using var db = new TempDb();
        using var host = Host(db);
        var book = await Seed(host);
        var journal = host.GetRequiredService<DreamJournal>();
        _first.Replies.Enqueue(new(Answer, ProviderVerdict.Ok));
        var plan = await journal.ProposeAsync(book, new("reflect"));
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
            journal.ProposeAsync(book, new("reflect"), cancel.Token));
        Assert.Null((await journal.ReadAsync(book)).Active);
    }
}
