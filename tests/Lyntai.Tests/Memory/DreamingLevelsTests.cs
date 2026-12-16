using Lyntai.Dreaming;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Storage;
using Lyntai.Tests.Fakes;
using Lyntai.Tests.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Lyntai.Tests.Memory;

public sealed class DreamingLevelsTests : IDisposable
{
    private readonly TempDb _db = new();
    private readonly FakeTextProvider _provider = new("reader");
    private readonly ServiceProvider _host;
    private DreamJournal Journal => _host.GetRequiredService<DreamJournal>();
    private ICuratedMemoryStore Notes => _host.GetRequiredService<ICuratedMemoryStore>();

    public DreamingLevelsTests()
    {
        var services = new ServiceCollection();
        services.AddLyntai(b =>
        {
            b.Services.AddSingleton<IModelProvider>(_provider);
            b.UseSqliteStorage(_db.Factory).AddDreaming(new(Grade: _ => MemoryGrade.Associative))
                .AddTextClient("dream", c => c.UseCandidates(new ProviderCandidate("reader", "large")));
        });
        _host = services.BuildServiceProvider();
    }

    public void Dispose() { _host.Dispose(); _db.Dispose(); }
    private Task<long> Add(string text) => Notes.AddAsync("note", text, taskKey: "t", scope: "s");
    private async Task<long> Book()
    {
        await Add("Blue job uses queue A");
        await Add("Red job uses queue A");
        return await Journal.CreateAsync(new("t", "s"));
    }

    private Task<DreamPlan> Ask(long book, string changes, bool delete = false)
    {
        _provider.Replies.Enqueue(new("{\"changes\":[" + changes + "]}", ProviderVerdict.Ok));
        return Journal.ProposeAsync(book, new("dream", DeleteOriginals: delete));
    }

    private const string Lesson = """
        {"kind":"rule","text":"Jobs use queue A","reason":"both jobs","promote":true,
         "evidence":[{"source":1},{"source":2}]}
        """;

    [Theory]
    [InlineData(MemoryRelation.Disputes)]
    [InlineData(MemoryRelation.Amends)]
    public async Task A_host_can_mark_a_link_as_a_correction_without_ending_either_original(MemoryRelation relation)
    {
        var book = await Book();
        var plan = await Ask(book, """
            {"kind":"link","text":"Check queue","reason":"another account","evidence":[{"source":2},{"source":1}]}
            """);
        Assert.True(await Journal.ApplyAsync(plan.WithRelation(0, relation)));
        var snapshot = await Journal.ReadAsync(book);
        var graph = await snapshot.BuildAsync();
        var pair = (await graph.RecallAsync(new("t", "s", "queue") { Lens = MemoryLenses.Lookup })).Items;
        Assert.Equal(2, pair.Count);
        var claim = Assert.Single(pair, i => i.Headline.StartsWith("Red"));
        var edge = Assert.Single(claim.Relations!);
        Assert.Equal(relation, edge.Relation);
        Assert.True(edge.AssertedByThis);
        Assert.Equal(2, (await Notes.ListAsync(enabledOnly: true)).Count);
    }

    [Fact]
    public async Task An_authoritative_source_cannot_be_removed_through_a_summary_of_it()
    {
        var book = await Book();
        var journal = new DreamJournal(Notes, _host.GetRequiredService<ITextClientFactory>());
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.ProposeAsync(book, new("dream"))));
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Queue revision","reason":"same job","evidence":[{"source":3},{"source":1}]}]}
            """, ProviderVerdict.Ok));
        var next = await journal.ProposeAsync(book, new("dream", DeleteOriginals: true));
        Assert.Empty(next.After.Changes);
        Assert.False(await journal.ApplyAsync(next));
        Assert.Equal(2, (await Notes.ListAsync(enabledOnly: true)).Count);
    }

    [Fact]
    public async Task The_generation_cannot_revise_its_own_evidence_through_a_forged_kind()
    {
        var book = await Book();
        await Notes.AddAsync("dream", "untrusted", taskKey: "t", scope: "s");
        var plan = await Ask(book, """
            {"kind":"rule","text":"Overreach","reason":"bad","revises":3,"evidence":[{"source":1},{"source":3}]}
            """);
        Assert.Empty(plan.After.Changes);
    }

    [Fact]
    public async Task Two_compacted_pages_are_the_only_sources_needed_for_another_level()
    {
        var book = await Book();
        await Add("Black job uses queue B");
        await Add("Green job uses queue B");
        var other = Lesson.Replace("queue A", "queue B").Replace(":2}", ":4}").Replace(":1}", ":3}");
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson + "," + other, true)));
        Assert.Empty(await Notes.ListAsync(enabledOnly: true));
        var second = await Ask(book, Lesson.Replace("Jobs use queue A", "Two queues"), true);
        var top = Assert.Single(second.After.Changes);
        Assert.Equal(4, top.Evidence.Length);
        Assert.Equal(2, top.Parents.Length);
        Assert.All(top.Parents, key => Assert.Equal(second.Before.Active!.ProposedAt, top.ParentDates[key]));
        Assert.True(await Journal.ApplyAsync(second));
        Assert.Equal("Two queues", Assert.Single((await Journal.ReadAsync(book)).Entries).Text);
    }

    [Fact]
    public async Task A_bounded_followup_visits_older_skipped_originals_before_repeating_a_window()
    {
        var book = await Book();
        await Add("Green job paused");
        await Add("Black job paused");
        var options = new DreamOptions("dream", WindowSize: 2, MaxCalls: 1);
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        var first = await Journal.ProposeAsync(book, options);
        Assert.Equal(2, first.After.SkippedSources);
        Assert.True(await Journal.ApplyAsync(first));
        await Journal.ProposeAsync(book, options);
        var second = _provider.Calls.Last().Messages.Last().Content;
        Assert.Contains("Black job", second);
        Assert.Contains("Green job", second);
    }

    [Fact]
    public async Task An_edit_between_partial_deletion_and_resume_is_never_removed()
    {
        var book = await Book();
        var journal = new DreamJournal(Notes, _host.GetRequiredService<ITextClientFactory>(),
            policy: new(Grade: _ => MemoryGrade.Associative, RemoveOriginal: (_, _) => throw new IOException()));
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        var plan = await journal.ProposeAsync(book, new("dream", DeleteOriginals: true));
        await Assert.ThrowsAsync<IOException>(() => journal.ApplyAsync(plan));
        var note = (await Notes.ListAsync(enabledOnly: true)).First();
        await Notes.UpdateAsync(note.Id, content: "New evidence");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Journal.ResumeDeletionAsync(book, plan.After.Id));
        Assert.Equal("New evidence", (await Notes.GetAsync(note.Id))!.Content);
        Assert.Equal(2, (await Notes.ListAsync(enabledOnly: true)).Count);
    }

    [Fact]
    public async Task A_reviewer_can_withdraw_a_context_selection_without_removing_its_searchable_lesson()
    {
        var book = await Book();
        var plan = await Ask(book, Lesson);
        Assert.True(await Journal.ApplyAsync(plan.Select([0], [0])));
        var saved = await Journal.ReadAsync(book);
        Assert.Single(saved.Context);
        Assert.False(await Journal.SetContextAsync(book, plan.Before.Revision, []));
        Assert.True(await Journal.SetContextAsync(book, saved.Revision, []));
        var current = await Journal.ReadAsync(book);
        Assert.Empty(current.Context);
        Assert.Contains(current.Entries, e => e.Text == "Jobs use queue A");
        Assert.True(await Journal.SetContextAsync(book, current.Revision, [plan.After.Changes[0].Key]));
        Assert.Single((await Journal.ReadAsync(book)).Context);
    }

    [Fact]
    public async Task Approval_enforces_the_context_budget_across_generations()
    {
        var book = await Book();
        var plan = await Ask(book, string.Join(",", Enumerable.Range(0, 4).Select(i => Lesson.Replace("Jobs", $"Jobs {i}"))));
        await Assert.ThrowsAsync<ArgumentException>(() => Journal.ApplyAsync(plan.Select([0, 1, 2, 3], [0, 1, 2, 3])));
        Assert.Null((await Journal.ReadAsync(book)).Active);
        Assert.True(await Journal.ApplyAsync(plan.Select([0, 1, 2], [0, 1, 2])));
        var extra = await Ask(book, Lesson);
        await Assert.ThrowsAsync<ArgumentException>(() => Journal.ApplyAsync(extra.Select([0], [0])));
        Assert.Equal(3, (await Journal.ReadAsync(book)).Context.Length);
    }

    [Fact]
    public async Task A_changed_uncited_note_does_not_erase_supported_rules()
    {
        var book = await Book();
        var unrelated = await Add("Holiday list");
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Notes.UpdateAsync(unrelated, content: "New holiday list");
        var saved = await Journal.ReadAsync(book);
        Assert.False(saved.Stale);
        Assert.Single(saved.Active!.Outputs);
        Assert.Contains(saved.Entries, e => e.Text == "New holiday list");
    }

    [Fact]
    public async Task Association_and_refinement_arms_isolate_edges_from_searchable_entries()
    {
        var book = await Book();
        await Add("Monitor retries");
        var plan = await Ask(book, Lesson + """
            ,{"kind":"link","text":"Monitor jobs","reason":"retry queue","evidence":[{"source":1},{"source":3}]}
            """);
        Assert.True(await Journal.ApplyAsync(plan));
        var snapshot = await Journal.ReadAsync(book);
        foreach (var reading in Enum.GetValues<DreamReading>())
        {
            var graph = await snapshot.BuildAsync(reading);
            var seed = Assert.Single((await graph.RecallAsync(new("t", "s", "Blue") { Lens = MemoryLenses.Lookup })).Items);
            var near = await graph.ExpandAsync(new MemoryExpansion(seed.Reference) { Lens = MemoryLenses.Wander, Chosen = false });
            var all = await graph.RecallAsync(new("t", "s", "queue") { Lens = MemoryLenses.Lookup });
            Assert.Equal(reading is DreamReading.Refinements or DreamReading.Both, all.Items.Any(i => i.Headline == "Jobs use queue A"));
            Assert.Equal(reading is DreamReading.Links or DreamReading.Both, near.Items.Any(i => i.Reach?.Kind == "reminds-of"));
            Assert.Equal(reading == DreamReading.Both, near.Items.Any(i => i.Reach?.Kind == "refined-by"));
        }
    }

    [Fact]
    public async Task Add_mode_never_revises_a_rule_without_its_originals_in_the_prompt()
    {
        var book = await Book();
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Add("Queue B instead");
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Overreach","reason":"unsupported","revises":2,"evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.ProposeAsync(book, new("dream", WindowSize: 2, MaxCalls: 1));
        Assert.Empty(plan.After.Changes);
        Assert.DoesNotContain("Jobs use queue A", _provider.Calls.Last().Messages.Last().Content);
    }

    [Fact]
    public async Task Retiring_a_lesson_also_invalidates_its_dependents_but_keeps_unrelated_outputs()
    {
        var book = await Book();
        var first = await Ask(book, Lesson + "," + Lesson.Replace("Jobs use queue A", "Unrelated lesson"));
        Assert.True(await Journal.ApplyAsync(first));
        await Add("Queue A retries");
        Assert.True(await Journal.ApplyAsync(await Ask(book, """
            {"kind":"topic","text":"Job retries","reason":"queue policy","evidence":[{"source":4},{"source":3}]}
            """)));
        await Add("Jobs now use B");
        var plan = await Ask(book, """
            {"kind":"rule","text":"Jobs moved","reason":"later correction","revises":5,"evidence":[{"source":5},{"source":4}]}
            """);
        Assert.True(await Journal.ApplyAsync(plan));
        var saved = await Journal.ReadAsync(book);
        Assert.Equal(["Unrelated lesson", "Jobs moved"], saved.Active!.Outputs.Select(c => c.Text));
    }

    [Fact]
    public async Task A_destructive_pass_refuses_an_unsupported_source_before_removing_anything()
    {
        var chat = _host.GetRequiredService<IConversationStore>();
        await chat.CreateThreadAsync("jobs");
        await chat.AppendMessageAsync("jobs", "user", "Blue job uses queue A");
        await Add("Red job uses queue A");
        var book = await Journal.CreateAsync(new("t", "s", "jobs"));
        var plan = await Ask(book, Lesson, true);
        await Assert.ThrowsAsync<NotSupportedException>(() => Journal.ApplyAsync(plan));
        Assert.Equal(2, (await Journal.ReadAsync(book)).Sources.Length);
        Assert.Null((await Journal.ReadAsync(book)).Active);
    }

    [Fact]
    public async Task The_host_can_resume_a_partly_removed_fold_from_the_journal()
    {
        var book = await Book();
        var interrupt = true;
        var journal = new DreamJournal(Notes, _host.GetRequiredService<ITextClientFactory>(),
            policy: new(Grade: _ => MemoryGrade.Associative, RemoveOriginal: async (s, ct) =>
            {
                if (interrupt && s.Text.StartsWith("Red")) throw new IOException();
                await Notes.RemoveAsync(long.Parse(s.Key.Split('/')[1]), ct);
            }));
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        var plan = await journal.ProposeAsync(book, new("dream", DeleteOriginals: true));
        await Assert.ThrowsAsync<IOException>(() => journal.ApplyAsync(plan));
        Assert.Single(await Notes.ListAsync(enabledOnly: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.ReadAsync(book));
        interrupt = false;
        Assert.True(await journal.ResumeDeletionAsync(book, plan.After.Id));
        Assert.Empty(await Notes.ListAsync(enabledOnly: true));
        Assert.Equal("Jobs use queue A", Assert.Single((await journal.ReadAsync(book)).Entries).Text);
    }

    [Fact]
    public async Task A_higher_summary_keeps_flat_evidence_and_a_link_to_the_summary_it_used()
    {
        var book = await Book();
        var first = await Ask(book, Lesson);
        Assert.True(await Journal.ApplyAsync(first));
        Assert.Empty((await Journal.ReadAsync(book)).Context);
        await Add("Queue A retries");
        var next = await Ask(book, """
            {"kind":"topic","text":"Job retries","reason":"queue policy","evidence":[{"source":4},{"source":3}]}
            """);
        Assert.Contains("Blue job", _provider.Calls.Last().Messages.Last().Content);
        Assert.Contains("Jobs use queue A", _provider.Calls.Last().Messages.Last().Content);
        var page = Assert.Single(next.After.Changes);
        Assert.Equal(3, page.Evidence.Length);
        Assert.All(page.Evidence, e => { Assert.StartsWith("note/", e.Key); Assert.NotNull(e.CreatedAt); Assert.Equal(1, e.Revision); });
        Assert.True(await Journal.ApplyAsync(next));
        var saved = await Journal.ReadAsync(book);
        Assert.Equal(5, saved.Entries.Length);
        var graph = await saved.BuildAsync();
        var seed = (await graph.RecallAsync(new("t", "s", "retries") { Lens = MemoryLenses.Lookup })).Items.First();
        Assert.Equal("Job retries", seed.Headline);
        var near = await graph.ExpandAsync(new MemoryExpansion(seed.Reference) { Lens = MemoryLenses.Wander });
        Assert.Contains(near.Items, i => i.Headline == "Jobs use queue A" && i.Reach?.Kind == "builds-on");
    }

    [Fact]
    public async Task Only_a_reviewed_lesson_enters_context_and_its_correction_needs_new_acceptance()
    {
        var book = await Book();
        var first = await Ask(book, Lesson + "," + Lesson.Replace("Jobs use", "Other jobs use"));
        Assert.True(await Journal.ApplyAsync(first.Select([0], promote: [0])));
        Assert.Equal("Jobs use queue A", Assert.Single((await Journal.ReadAsync(book)).Context));
        await Add("Blue job moved to queue B");
        var next = await Ask(book, """
            {"kind":"rule","text":"Blue now uses B","reason":"move","revises":4,"evidence":[{"source":4},{"source":3}]},
            {"kind":"rule","text":"Erase original","reason":"bad","revises":1,"evidence":[{"source":1},{"source":3}]}
            """);
        Assert.Single(next.After.Changes);
        Assert.True(await Journal.ApplyAsync(next));
        var saved = await Journal.ReadAsync(book);
        Assert.Empty(saved.Context);
        Assert.DoesNotContain(saved.Entries, e => e.Text.Contains("Jobs use") || e.Text.Contains("Other jobs"));
        Assert.Equal(3, saved.Sources.Length);
        Assert.Equal(2, saved.History.Length);
    }

    [Fact]
    public async Task Deletion_removes_only_folded_rows_and_keeps_dated_lineage_without_their_text()
    {
        var book = await Book();
        var kept = await Add("unrelated");
        var plan = await Ask(book, Lesson, true);
        Assert.Equal(3, (await Journal.ReadAsync(book)).Sources.Length);
        Assert.True(await Journal.ApplyAsync(plan));
        Assert.Equal(kept, Assert.Single(await Notes.ListAsync(enabledOnly: true)).Id);
        Assert.DoesNotContain("Blue job", (await Notes.GetAsync(book))!.Content);
        var folded = await Journal.ReadAsync(book);
        Assert.False(folded.Stale);
        Assert.False(await Journal.UndoAsync(book, folded.HeadId!.Value, folded.Revision));
        var lesson = Assert.Single(folded.Entries, e => e.Change != null);
        Assert.Equal(2, lesson.Change!.Evidence.Length);
        Assert.All(lesson.Change.Evidence, e => Assert.NotNull(e.CreatedAt));
        var higher = await Ask(book, """
            {"kind":"topic","text":"Combined jobs","reason":"next level","evidence":[{"source":1},{"source":2}]}
            """, true);
        var data = _provider.Calls.Last().Messages.Last().Content;
        Assert.Contains("Jobs use queue A", data);
        Assert.DoesNotContain("Blue job", data);
        Assert.True(await Journal.ApplyAsync(higher));
        var last = Assert.Single((await Journal.ReadAsync(book)).Entries);
        Assert.Equal(3, last.Sources.Length);
        Assert.DoesNotContain("Jobs use queue A", (await Notes.GetAsync(book))!.Content);
    }
}
