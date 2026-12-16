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

    private ServiceProvider Host(TempDb db)
    {
        var services = new ServiceCollection();
        services.AddLyntai(b =>
        {
            b.Services.AddSingleton<IModelProvider>(_first);
            b.Services.AddSingleton<IModelProvider>(_second);
            b.UseSqliteStorage(db.Factory).AddMemoryEngine("work", e => e.UseGraph())
                .AddTextClient("reflect", c => c.UseCandidates(new ProviderCandidate("first", "small"),
                    new ProviderCandidate("second", "large")))
                .AddDreaming();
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
    public async Task Approval_publishes_cited_changes_after_restart_and_undo_restores_the_previous_reading()
    {
        using var db = new TempDb();
        long book;
        Guid id;
        using (var host = Host(db))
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

        using var reopened = Host(db);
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
        using var host = Host(db);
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
        Assert.StartsWith("Inspect", restored.Active.Changes[0].Text);
        Assert.False(await journal.UndoAsync(book, first.After.Id, next.Before.Revision));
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
