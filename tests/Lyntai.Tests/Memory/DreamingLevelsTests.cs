using Lyntai.Dreaming;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Storage;
using Lyntai.Tests.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Lyntai.Tests.Memory;

public sealed class DreamingLevelsTests : IDisposable
{
    private readonly TempDb _db = new();
    private readonly DreamProvider _provider = new("reader");
    private readonly ServiceProvider _host;
    private DreamJournal Journal => _host.GetRequiredService<DreamJournal>();
    private ICuratedMemoryStore Notes => _host.GetRequiredService<ICuratedMemoryStore>();
    // These tests hold the journal's invariants on the full-row recipe they were written for.
    private static readonly DreamOptions Classic = new("dream") { Recipe = DreamRecipe.Checked };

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

    private Task<DreamPlan> Ask(long book, string changes, bool delete = false, DreamCheck check = DreamCheck.Soft)
    {
        _provider.Replies.Enqueue(new("{\"changes\":[" + changes + "]}", ProviderVerdict.Ok));
        return Journal.DreamAsync(book, Classic with { DeleteOriginals = delete, Check = check });
    }

    private const string Lesson = """
        {"kind":"rule","text":"Jobs use queue A","reason":"both jobs","promote":true,
         "evidence":[{"source":1},{"source":2}]}
        """;

    [Fact]
    public void The_host_verb_is_dream()
    {
        Assert.NotNull(typeof(DreamJournal).GetMethod("DreamAsync"));
        Assert.Null(typeof(DreamJournal).GetMethod("ProposeAsync"));
    }

    [Fact]
    public void The_default_dream_is_bounded_by_the_increment_and_checked_softly()
    {
        var options = new DreamOptions("dream");
        Assert.Equal(DreamCheck.Soft, options.Check);
        Assert.Equal(DreamRecipe.CompactRows | DreamRecipe.LinkedRows | DreamRecipe.LinkUse | DreamRecipe.Increment |
            DreamRecipe.NearestOnly, options.Recipe);
    }

    [Theory]
    [InlineData("merge", false)]
    [InlineData("rule", true)]
    [InlineData("topic", true)]
    public async Task A_fold_that_loses_one_deciding_reason_is_never_offered(string kind, bool delete)
    {
        await Add("Blue chose A because B timed out.");
        await Add("Red chose A because B lost writes.");
        var book = await Journal.CreateAsync(new("t", "s"));
        _provider.Replies.Enqueue(new($$"""
            {"changes":[{"kind":"{{kind}}","text":"Blue chose A because B timed out. Red also chose A.",
             "reason":"shared choice","evidence":[{"source":1},{"source":2,"quote":"Red chose A"}]}]}
            """, ProviderVerdict.Ok));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1],[2],[1,2]],"contradicts":false,"kept":[1]}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic with { DeleteOriginals = delete, Check = DreamCheck.Hard });
        Assert.Empty(plan.After.Changes);
        Assert.Contains("lost writes", Assert.Single(_provider.Checker.Calls).Messages.Last().Content);
        Assert.False(await Journal.ApplyAsync(plan));
        Assert.Equal(2, (await Journal.ReadAsync(book)).Sources.Length);
    }

    [Fact]
    public async Task A_merge_keeps_the_two_distinct_reasons_in_the_readers_text_after_deletion()
    {
        await Add("Blue chose A because B timed out.");
        await Add("Red chose A because B lost writes.");
        var book = await Journal.CreateAsync(new("t", "s"));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1],[2],[1,2]],"contradicts":false,"kept":[2,1]}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, """
            {"kind":"merge","text":"Blue chose A due to timeouts on B. Red chose A due to lost writes on B.",
             "reason":"same decision","evidence":[{"source":1},{"source":2}]}
            """, true);
        Assert.True(await Journal.ApplyAsync(plan));
        var snapshot = await Journal.ReadAsync(book);
        Assert.Empty(snapshot.Sources);
        var graph = await snapshot.BuildAsync();
        var result = await graph.RecallAsync(new("t", "s", "Blue", Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup });
        var text = Assert.Single(result.Items).Content;
        Assert.Contains("Blue chose A due to timeouts", text);
        Assert.Contains("Red chose A due to lost writes", text);
    }

    [Fact]
    public async Task An_exhausted_budget_never_publishes_an_unchecked_rule()
    {
        var book = await Book();
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic with { MaxCalls = 1 });
        Assert.Equal(1, Assert.Single(plan.After.Calls).Rejected);
        Assert.Empty(_provider.Checker.Calls);
        Assert.Empty(plan.After.Changes);
    }

    [Fact]
    public async Task A_checker_failure_keeps_the_link_and_audits_the_failed_attempt()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("", ProviderVerdict.Refused));
        var plan = await Ask(book, Lesson + """
            ,{"kind":"link","text":"shared","reason":"same queue","evidence":[{"source":1},{"source":2}]}
            """);
        Assert.Equal("link", Assert.Single(plan.After.Changes).Kind);
        Assert.Equal(DreamCallStatus.Failed, Assert.Single(plan.After.Calls, c => c.Checking).Status);
        Assert.True(await Journal.ApplyAsync(plan));
        Assert.Empty((await Journal.ReadAsync(book)).Context);
    }

    [Fact]
    public async Task A_supported_neighbour_survives_one_invented_claim_and_the_checker_sees_only_citations()
    {
        var book = await Book();
        await Add("Uncited queue C");
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Blue uses A. Red uses C.","reason":"jobs","evidence":[{"source":1},{"source":2}]},
                        {"kind":"topic","text":"Blue and Red use A","reason":"jobs","evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1],[],[1,2]],"contradicts":true,"kept":[]},
                       {"id":2,"support":[[1,2],[1,2]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic);
        Assert.Equal("Blue and Red use A", Assert.Single(plan.After.Changes).Text);
        Assert.DoesNotContain("Uncited queue C", Assert.Single(_provider.Checker.Calls).Messages.Last().Content);
        Assert.True(await Journal.ApplyAsync(plan));
        Assert.DoesNotContain((await Journal.ReadAsync(book)).Entries, e => e.Text.Contains("Red uses C"));
    }

    [Fact]
    public async Task The_checker_distinguishes_a_swapped_speaker_from_a_hunch()
    {
        await Add("Blue: I drink tea on Sundays");
        await Add("Red: Is it easy to brew?");
        var book = await Journal.CreateAsync(new("t", "s"));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[]],"wrongSpeaker":true,"contradicts":false,"kept":[]},
                       {"id":2,"support":[[]],"wrongSpeaker":false,"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, """
            {"kind":"topic","text":"Red drinks tea on Sundays","evidence":[{"source":1},{"source":2}]},
            {"kind":"topic","text":"Red may want to learn about tea","evidence":[{"source":1},{"source":2}]}
            """, check: DreamCheck.Hard);
        var offered = Assert.Single(plan.After.Changes);
        Assert.Equal("Red may want to learn about tea", offered.Text);
        Assert.NotNull(offered.IntuitionAt);
        Assert.Contains("wrongSpeaker", _provider.Checker.Calls.Single().Messages.First().Content);
    }

    [Theory]
    [InlineData(DreamCheck.Soft, "merge", false, 1, 1)]
    [InlineData(DreamCheck.Off, "merge", false, 1, 0)]
    [InlineData(DreamCheck.Soft, "rule", true, 0, 1)]
    public async Task A_lighter_check_offers_a_summary_that_drops_a_detail_unless_it_deletes_the_original(
        DreamCheck check, string kind, bool delete, int offered, int checks)
    {
        await Add("Blue chose A because B timed out.");
        await Add("Red chose A because B lost writes.");
        var book = await Journal.CreateAsync(new("t", "s"));
        _provider.Replies.Enqueue(new($$"""
            {"changes":[{"kind":"{{kind}}","text":"Blue chose A because B timed out. Red also chose A.",
             "reason":"shared choice","evidence":[{"source":1},{"source":2,"quote":"Red chose A"}]}]}
            """, ProviderVerdict.Ok));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1],[2],[1,2]],"contradicts":false,"misattributed":false,"kept":[1]}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic with { DeleteOriginals = delete, Check = check });
        Assert.Equal(offered, plan.After.Changes.Count());
        Assert.Equal(checks, _provider.Checker.Calls.Count());
    }

    [Fact]
    public async Task A_soft_check_rejects_a_misattributed_statement_and_states_its_rules_in_general_words()
    {
        await Add("Blue: I drink tea on Sundays");
        await Add("Red: Is it easy to brew?");
        var book = await Journal.CreateAsync(new("t", "s"));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1]],"misattributed":true,"contradicts":false,"kept":[]},
                       {"id":2,"support":[[1,2]],"misattributed":false,"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Red drinks tea on Sundays","evidence":[{"source":1},{"source":2}]},
                        {"kind":"topic","text":"Blue drinks tea and Red asked about brewing","evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic with { Check = DreamCheck.Soft });
        Assert.Equal("Blue drinks tea and Red asked about brewing", Assert.Single(plan.After.Changes).Text);
        var instructions = _provider.Checker.Calls.Single().Messages.First().Content;
        Assert.Contains("misattributed", instructions);
        Assert.DoesNotContain("speaker", instructions);
    }

    [Fact]
    public async Task An_association_needs_no_reason_and_no_claim_check()
    {
        var book = await Book();
        var plan = await Ask(book, """
            {"kind":"link","text":"Paired jobs","evidence":[{"source":1},{"source":2}]}
            """);
        Assert.Equal("link", Assert.Single(plan.After.Changes).Kind);
        Assert.Empty(_provider.Checker.Calls);
        Assert.True(await Journal.ApplyAsync(plan));
    }

    [Fact]
    public async Task The_reader_sees_a_dated_intuition_and_can_check_its_originals()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1,2],[]],"contradicts":false,"kept":[]},
                       {"id":2,"support":[[]],"contradicts":true,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, """
            {"kind":"rule","text":"Both jobs use A. Perhaps they share a scheduler.","promote":true,
             "evidence":[{"source":1},{"source":2}]},
            {"kind":"topic","text":"Neither job uses A","evidence":[{"source":1},{"source":2}]}
            """);
        Assert.Single(plan.After.Changes);
        Assert.Equal(1, plan.After.Calls[0].Rejected);
        Assert.True(await Journal.ApplyAsync(plan.Select([0], [0])));
        var saved = await Journal.ReadAsync(book);
        Assert.StartsWith("[intuition] ", Assert.Single(saved.Context));
        var graph = await saved.BuildAsync();
        var hit = Assert.Single((await graph.RecallAsync(new("t", "s", "scheduler", Detail: MemoryDetail.Full))).Items);
        Assert.Equal(saved.Context[0], hit.Content);
        Assert.StartsWith("[intuition] ", hit.Headline);
        Assert.Equal(plan.After.ProposedAt.ToString("O"), hit.Metadata!["dream.intuitionAt"]);
        var opened = await graph.ExpandAsync(new(hit.Reference) { Lens = MemoryLenses.Lookup, Detail = MemoryDetail.Full });
        Assert.Equal(saved.Sources.Select(s => s.Text), opened.Items.Skip(1).Select(i => i.Content));
    }

    [Fact]
    public async Task An_intuition_keeps_its_first_date_when_another_dream_is_approved()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1,2]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, Lesson.Replace("Jobs use", "A scheduler may use"));
        Assert.True(await Journal.ApplyAsync(plan));
        var next = await Ask(book, Lesson);
        Assert.Contains("[intuition]", _provider.Calls.Last().Messages.Last().Content);
        Assert.True(await Journal.ApplyAsync(next));
        var saved = await Journal.ReadAsync(book);
        Assert.Equal(plan.After.ProposedAt, Assert.Single(saved.Active!.Retained).IntuitionAt);
        Assert.Null(Assert.Single(saved.Active.Changes).IntuitionAt);
        Assert.Single(saved.History.SelectMany(g => g.Changes), c => c.IntuitionAt.HasValue);
    }

    [Fact]
    public async Task The_mark_counts_toward_the_promoted_rule_limit()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, Lesson.Replace("Jobs use queue A", new string('x', 235)));
        Assert.False(Assert.Single(plan.After.Changes).Promote);
        Assert.Throws<ArgumentException>(() => plan.Select([0], [0]));
        Assert.True(await Journal.ApplyAsync(plan));
    }

    [Fact]
    public async Task An_unsubstantiated_reason_marks_the_whole_entry()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[1,2],[]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, Lesson.Replace("both jobs", "Shared hardware"));
        Assert.True(await Journal.ApplyAsync(plan));
        var saved = await Journal.ReadAsync(book);
        Assert.StartsWith("[intuition] ", Assert.Single(saved.Entries, e => e.Change != null).Text);
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("""{"checks":[]}""")]
    [InlineData("""{"checks":[{"id":1,"support":[[1],[1]],"kept":[]}]}""")]
    [InlineData("""{"checks":[{"id":1,"support":[[1]],"contradicts":false,"kept":[]}]}""")]
    [InlineData("""{"checks":[{"id":1,"support":[[1,3],[1]],"contradicts":false,"kept":[]}]}""")]
    public async Task A_missing_or_invalid_claim_check_fails_closed(string response)
    {
        var book = await Book();
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        _provider.Checker.Replies.Enqueue(new(response, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic);
        Assert.Empty(plan.After.Changes);
        Assert.False(await Journal.ApplyAsync(plan));
    }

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
    public async Task Direct_relations_are_visible_when_the_endpoints_arrive_on_different_steps()
    {
        var book = await Book();
        await Add("Unrelated task");
        await Add("Revised schedule");
        var plan = await Ask(book, """
            {"kind":"link","text":"Correction","reason":"update","evidence":[{"source":4},{"source":1}]}
            """);
        Assert.True(await Journal.ApplyAsync(plan.WithRelation(0, MemoryRelation.Amends)));
        var graph = await (await Journal.ReadAsync(book)).BuildAsync(DreamReading.Links);
        var walk = await graph.WalkAsync(new("t", "s", "Blue"),
            new() { Lens = MemoryLenses.Wander, MaxItems = 4 }).ToListAsync();
        Assert.Single(walk[0].Items);
        Assert.Contains(walk[1].Additions, i => i.Reach?.Kind == "reminds-of");
        Assert.Empty(walk[^1].Additions);
        Assert.Equal(4, walk[^1].Items.Count);
        var blue = Assert.Single(walk[^1].Items, i => i.Headline.StartsWith("Blue"));
        var revision = Assert.Single(walk[^1].Items, i => i.Headline.StartsWith("Revised"));
        Assert.False(Assert.Single(blue.Relations ?? []).AssertedByThis);
        Assert.True(Assert.Single(revision.Relations ?? []).AssertedByThis);
    }

    [Fact]
    public async Task An_authoritative_source_cannot_be_removed_through_a_summary_of_it()
    {
        var book = await Book();
        var journal = new DreamJournal(Notes, _host.GetRequiredService<ITextClientFactory>());
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        Assert.True(await journal.ApplyAsync(await journal.DreamAsync(book, Classic)));
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"rule","text":"Queue revision","reason":"same job","evidence":[{"source":3},{"source":1}]}]}
            """, ProviderVerdict.Ok));
        var next = await journal.DreamAsync(book, Classic with { DeleteOriginals = true });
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
        var options = Classic with { WindowSize = 2, MaxCalls = 2 };
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        var first = await Journal.DreamAsync(book, options);
        Assert.Equal(2, first.After.SkippedSources);
        Assert.True(await Journal.ApplyAsync(first));
        await Journal.DreamAsync(book, options);
        var second = _provider.Calls[1].Messages.Last().Content;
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
        var plan = await journal.DreamAsync(book, Classic with { DeleteOriginals = true });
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
    public async Task A_refinement_can_earn_a_slot_even_without_a_matching_original()
    {
        var book = await Book();
        await Add("Slow transfers");
        await Add("Fast transfers");
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson + """
            ,{"kind":"topic","text":"Fast transfers bypass the queue","reason":"speed","evidence":[{"source":3},{"source":4}]}
            """)));
        var graph = await (await Journal.ReadAsync(book)).BuildAsync();
        var query = new MemoryQuery("t", "s", "bypass", 1) { Lens = MemoryLenses.Lookup };
        var page = await graph.RecallAsync(query);
        Assert.Equal("Fast transfers bypass the queue", Assert.Single(page.Items).Headline);
        Assert.Equal(page.Items, page.Original.Items);
    }

    [Fact]
    public async Task Several_ranked_refinements_can_displace_original_hits_on_a_full_page()
    {
        var book = await Book();
        await Add("Monitor queue B");
        await Add("Idle queue C");
        await Add("Another queue A");
        var many = Enumerable.Range(0, 16).Select(i => Lesson.Replace("Jobs use", $"Queue {i} jobs use"));
        Assert.True(await Journal.ApplyAsync(await Ask(book, string.Join(",", many))));
        var graph = await (await Journal.ReadAsync(book)).BuildAsync();
        var query = new MemoryQuery("t", "s", "queue", 5, 100, Detail: MemoryDetail.Full);
        foreach (var lens in new[] { MemoryLenses.Lookup, MemoryLenses.Wander })
        {
            var actual = await graph.RecallAsync(query with { Lens = lens });
            Assert.Empty(actual.Additions);
            Assert.True(actual.Items.Count(i => i.Metadata!.ContainsKey("dream.kind")) > 1);
            Assert.Equal(actual.Items.Count, actual.Items.DistinctBy(i => i.Reference).Count());
            Assert.True(actual.Items.Sum(i => i.Content!.Length) <= query.CharBudget);
        }
    }

    [Theory]
    [InlineData(MemoryLenses.Lookup)]
    [InlineData(MemoryLenses.Wander)]
    public async Task Opening_a_refinement_reaches_every_source_even_without_associations(string lens)
    {
        var book = await Book();
        await Add("Third job uses queue A");
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson.Replace("{\"source\":2}", "{\"source\":2},{\"source\":3}"))));
        var graph = await (await Journal.ReadAsync(book)).BuildAsync(DreamReading.Refinements);
        var page = await graph.RecallAsync(new("t", "s", "queue", Limit: 1) { Lens = lens });
        var hit = Assert.Single(page.Items);
        Assert.Equal("Jobs use queue A", hit.Headline);
        var request = new MemoryExpansion(hit.Reference) { Lens = lens, TaskKey = "t", Detail = MemoryDetail.Full };
        var opened = await graph.ExpandAsync(request);
        Assert.Equal(4, opened.Items.Count);
        Assert.Equal(hit.Reference, opened.Items[0].Reference);
        Assert.All(opened.Items.Skip(1), i =>
        {
            Assert.Equal("learns-from", i.Reach!.Kind);
            Assert.Equal(hit.Reference, i.Reach.From);
            Assert.Equal(graph.Index.Name, i.Reference.Engine);
            Assert.NotNull(i.Content);
        });
        Assert.Empty(opened.Additions);
        Assert.Empty((await graph.ExpandAsync(request with { TaskKey = "other" })).Items);
        Assert.Single((await graph.ExpandAsync(request with { Hops = 0 })).Items);
        Assert.Single((await graph.ExpandAsync(request with { CharBudget = 1 })).Items);
    }

    [Fact]
    public async Task The_walk_selects_the_visible_refinement_and_charges_its_citations_to_MaxItems()
    {
        var book = await Book();
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        var graph = await (await Journal.ReadAsync(book)).BuildAsync();
        var query = new MemoryQuery("t", "s", "queue", Limit: 1, Detail: MemoryDetail.Full);
        var options = new MemoryWalkOptions { Lens = MemoryLenses.Wander, MaxItems = 2,
            SeedSelector = step => step.NewItems.Where(i => i.Headline == "Jobs use queue A") };
        var steps = await graph.WalkAsync(query, options).ToListAsync();
        Assert.Equal("Jobs use queue A", Assert.Single(steps[0].Items).Headline);
        Assert.Equal(2, steps.Count);
        Assert.Equal("learns-from", Assert.Single(steps[1].Original.NewItems).Reach?.Kind);
        Assert.Equal(2, steps[1].Items.Count);
        Assert.Empty(steps[1].Additions);
    }

    [Fact]
    public async Task The_highest_ranked_refinement_keeps_the_engines_first_hit_budget_exception()
    {
        var book = await Book();
        await Add("Idle queue");
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson.Replace("Jobs use", new string('x', 60)))));
        var graph = await (await Journal.ReadAsync(book)).BuildAsync();
        var query = new MemoryQuery("t", "s", "queue", 3, 55, Detail: MemoryDetail.Full) { Lens = MemoryLenses.Lookup };
        var page = await graph.RecallAsync(query);
        var first = Assert.Single(page.Items);
        Assert.Empty(page.Additions);
        Assert.Equal("rule", first.Metadata!["dream.kind"]);
        Assert.True(first.Content!.Length > query.CharBudget);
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
            Assert.Equal(reading is DreamReading.Links or DreamReading.Both, near.Additions.Any(i => i.Reach?.Kind == "reminds-of"));
            Assert.Equal(reading == DreamReading.Both, near.Additions.Any(i => i.Reach?.Kind == "refined-by"));
            Assert.DoesNotContain(near.Items, i => i.Reach?.Kind.StartsWith("dream.") == true);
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
        var plan = await Journal.DreamAsync(book, Classic with { WindowSize = 2, MaxCalls = 1 });
        Assert.Empty(plan.After.Changes);
        Assert.DoesNotContain("Jobs use queue A", _provider.Calls.Last().Messages.Last().Content);
    }

    [Fact]
    public async Task A_host_verdict_cannot_consume_a_new_original_before_the_next_dream()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Add("Red no longer uses queue A");
        var snapshot = await Journal.ReadAsync(book);
        var key = Assert.Single(snapshot.Intuitions).Claim.Key;
        Assert.True(await Journal.ApplyAsync(snapshot.Review(key, DreamFeedback.Confirmed, "Earlier observation")));
        _provider.Reviewer.Replies.Enqueue(new("""
            {"reviews":[{"target":1,"source":1,"outcome":"corrected"}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, "");
        Assert.Equal(key, Assert.Single(plan.After.Changes).Revises);
        Assert.True(await Journal.ApplyAsync(plan));
        Assert.Equal(new IntuitionScore(0, 1, 0), (await Journal.ReadAsync(book)).Score());
    }

    [Fact]
    public async Task A_duplicate_verdict_and_a_dream_confirming_itself_settle_nothing()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson.Replace("Jobs use", "Blue might use"))));
        _provider.Reviewer.Replies.Enqueue(new("""
            {"reviews":[{"target":1,"source":1,"outcome":"confirmed"}]}
            """, ProviderVerdict.Ok));
        var plan = await Ask(book, Lesson);
        Assert.Equal(3, plan.After.Calls.Length);
        Assert.Null(Assert.Single(plan.After.Changes).Revises);
        await Add("Blue has moved");
        _provider.Reviewer.Replies.Enqueue(new("""
            {"reviews":[{"target":1,"source":1,"outcome":"corrected"},{"target":1,"source":1,"outcome":"confirmed"}]}
            """, ProviderVerdict.Ok));
        Assert.Empty((await Ask(book, "")).After.Changes);
        Assert.Equal(2, _provider.Reviewer.Calls.Count);
        Assert.Equal(new IntuitionScore(0, 0, 1), (await Journal.ReadAsync(book)).Score());
    }

    [Fact]
    public async Task Later_evidence_can_settle_an_intuition_without_proposing_a_replacement()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Add("All jobs use A");
        _provider.Replies.Enqueue(new("""{"changes":[]}""", ProviderVerdict.Ok));
        _provider.Reviewer.Replies.Enqueue(new("""
            {"reviews":[{"target":1,"source":1,"outcome":"confirmed"}]}
            """, ProviderVerdict.Ok));
        var confirm = await Journal.DreamAsync(book, Classic);
        Assert.True(await Journal.ApplyAsync(confirm));
        Assert.Equal(new IntuitionScore(1, 0, 0), (await Journal.ReadAsync(book)).Score());
        await Add("No job uses A any more");
        _provider.Replies.Enqueue(new("""{"changes":[]}""", ProviderVerdict.Ok));
        _provider.Reviewer.Replies.Enqueue(new("""
            {"reviews":[{"target":1,"source":1,"outcome":"corrected"}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic);
        var verdict = Assert.Single(plan.After.Changes);
        Assert.Contains(verdict.Evidence, e => e.Quote.StartsWith("No job"));
        Assert.True(await Journal.ApplyAsync(plan));
        var saved = await Journal.ReadAsync(book);
        Assert.Equal(new IntuitionScore(0, 1, 0), saved.Score());
        Assert.Empty(saved.Active!.Outputs);
        Assert.Equal(4, saved.Entries.Length);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(true, """{"kind":"link","text":"Both on A","evidence":[{"source":1},{"source":3}]}""")]
    public async Task A_touched_review_sends_an_intuition_only_the_new_entries_that_touch_it(bool touched, string cite)
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Add("Unrelated holiday");
        await Add("All jobs use A");
        _provider.Replies.Enqueue(new("{\"changes\":[" + cite + "]}", ProviderVerdict.Ok));
        _provider.Reviewer.Replies.Enqueue(new("""{"reviews":[]}""", ProviderVerdict.Ok));
        await Journal.DreamAsync(book, new("dream") { Recipe = touched ? DreamRecipe.TouchedReview : DreamRecipe.Checked });
        var data = Assert.Single(_provider.Reviewer.Calls).Messages.Last().Content!;
        Assert.Contains("All jobs use A", data);
        Assert.Equal(!touched || cite.Length > 0, data.Contains("holiday"));
    }

    [Fact]
    public async Task A_touched_review_makes_no_call_when_no_new_entry_touches_an_intuition()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Add("Unrelated holiday");
        _provider.Replies.Enqueue(new("""{"changes":[]}""", ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, new("dream") { Recipe = DreamRecipe.TouchedReview });
        Assert.Empty(_provider.Reviewer.Calls);
        Assert.Single(plan.After.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_consolidating_dream_retires_the_earlier_dreams_its_entry_cites(bool consolidate)
    {
        var book = await Book();
        var options = new DreamOptions("dream")
        {
            Check = DreamCheck.Off, Recipe = consolidate ? DreamRecipe.Consolidate : DreamRecipe.Checked,
        };
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Two jobs on queue A","evidence":[{"source":1},{"source":2}]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Journal.DreamAsync(book, options)));
        Assert.DoesNotContain("replaces it", _provider.Calls[0].Messages[0].Content);
        await Add("Green job uses queue A");
        _provider.Replies.Enqueue(new("""
            {"changes":[{"kind":"topic","text":"Three jobs on queue A","evidence":[{"source":3},{"source":4}]}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, options);
        Assert.Equal(consolidate, _provider.Calls[1].Messages[0].Content!.Contains("replaces it"));
        Assert.True(await Journal.ApplyAsync(plan));
        var saved = await Journal.ReadAsync(book);
        Assert.Equal(consolidate ? ["Three jobs on queue A"] : ["Two jobs on queue A", "Three jobs on queue A"],
            saved.Active!.Outputs.Select(c => c.Text));
        Assert.Equal(3, saved.Entries.Count(e => e.Change is null));
    }

    [Fact]
    public async Task A_later_checked_dream_can_itself_supply_the_revision()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson.Replace("Jobs use queue A", "Only Blue uses A"))));
        _provider.Replies.Enqueue(new("{\"changes\":[" + Lesson + "]}", ProviderVerdict.Ok));
        _provider.Reviewer.Replies.Enqueue(new("""
            {"reviews":[{"target":1,"source":1,"outcome":"corrected"}]}
            """, ProviderVerdict.Ok));
        var plan = await Journal.DreamAsync(book, Classic with { MaxCalls = 3 });
        Assert.NotNull(Assert.Single(plan.After.Changes).Revises);
        Assert.True(await Journal.ApplyAsync(plan));
        var saved = await Journal.ReadAsync(book);
        Assert.Equal("Jobs use queue A", Assert.Single(saved.Active!.Outputs).Text);
        Assert.Equal(new IntuitionScore(0, 1, 0), saved.Score());
    }

    [Fact]
    public async Task The_wrong_answer_pulls_back_only_its_named_intuition_and_keeps_a_dated_trail()
    {
        await Add("Blue: I still enjoy soda and candy");
        await Add("Red: Have you considered a substitute?");
        var book = await Journal.CreateAsync(new("t", "s"));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[]],"contradicts":false,"kept":[]},
                       {"id":2,"support":[[]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var start = await Ask(book, """
            {"kind":"rule","text":"Red wants to give up soda and candy","promote":true,"evidence":[{"source":1},{"source":2}]},
            {"kind":"topic","text":"Blue may want advice","evidence":[{"source":1},{"source":2}]}
            """);
        Assert.True(await Journal.ApplyAsync(start.Select([0, 1], [0])));
        var before = await Journal.ReadAsync(book);
        Assert.Equal(new IntuitionScore(0, 0, 2), before.Score());
        var hit = Assert.Single((await (await before.BuildAsync()).RecallAsync(
            new("t", "s", "candy", 1) { Lens = MemoryLenses.Lookup })).Items);
        var key = hit.Metadata!["dream.key"];
        Assert.Equal(start.After.Changes[0].Key, key);
        var feedback = before.Review(key, DreamFeedback.WrongAnswer, "That habit was Blue's.");
        Assert.True(await Journal.ApplyAsync(feedback));
        Assert.False(await Journal.ApplyAsync(feedback));
        var reopened = await new DreamJournal(Notes, _host.GetRequiredService<ITextClientFactory>(),
            policy: new(Grade: _ => MemoryGrade.Associative)).ReadAsync(book);
        Assert.Empty(reopened.Context);
        Assert.Equal(new IntuitionScore(0, 1, 1), reopened.Score());
        Assert.Equal(new IntuitionScore(0, 0, 2), reopened.Score(feedback.After.ProposedAt.AddTicks(-1)));
        var corrected = Assert.Single(reopened.Intuitions, i => i.CorrectedAt != null);
        Assert.Equal(start.After.ProposedAt, corrected.Claim.IntuitionAt);
        Assert.Equal(feedback.After.ProposedAt, corrected.CorrectedAt);
        Assert.Equal(2, corrected.Claim.Evidence.Length);
        Assert.Equal(key, Assert.Single(reopened.Active!.Changes).Revises);
        Assert.Equal("Blue may want advice", Assert.Single(reopened.Active.Outputs).Text);
        Assert.DoesNotContain(reopened.Entries, e => e.Text.Contains("Red wants") || e.Text.Contains("habit"));
        Assert.Throws<ArgumentException>(() => reopened.Review(key, DreamFeedback.Corrected, "again"));
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson.Replace("Jobs use queue A", "Blue might prefer tea"))));
        Assert.Equal(new IntuitionScore(0, 1, 2), (await Journal.ReadAsync(book)).Score());
    }

    [Fact]
    public async Task A_person_can_correct_a_confirmation_and_undo_just_that_review()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        var first = await Ask(book, Lesson);
        Assert.True(await Journal.ApplyAsync(first));
        var key = first.After.Changes[0].Key;
        var saved = await Journal.ReadAsync(book);
        Assert.Throws<ArgumentException>(() => saved.Review(saved.Sources[0].Key, DreamFeedback.Corrected, "original"));
        Assert.Throws<ArgumentException>(() => saved.Review(key, DreamFeedback.Confirmed, " "));
        Assert.True(await Journal.ApplyAsync(saved.Review(key, DreamFeedback.Confirmed, "Checked")));
        var held = await Journal.ReadAsync(book);
        Assert.Equal(new IntuitionScore(1, 0, 0), held.Score());
        Assert.True(await Journal.ApplyAsync(held.Review(key, DreamFeedback.Corrected, "Exception")));
        var after = await Journal.ReadAsync(book);
        Assert.Equal(new IntuitionScore(0, 1, 0), after.Score());
        Assert.Equal(new IntuitionScore(1, 0, 0), after.Score(held.Active!.ProposedAt));
        Assert.True(await Journal.UndoAsync(book, after.HeadId!.Value, after.Revision));
        Assert.Equal(held.Score(), (await Journal.ReadAsync(book)).Score());
    }

    [Fact]
    public async Task A_later_revision_rebuilds_dependents_from_originals_before_unrelated_work()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync((await Ask(book, Lesson)).Select([0], [0])));
        await Add("Retry the blue job");
        Assert.True(await Journal.ApplyAsync(await Ask(book, """
            {"kind":"topic","text":"Old retry summary","evidence":[{"source":4},{"source":3}]}
            """)));
        await Add("Blue job moved to queue B");
        var revision = await Ask(book, """
            {"kind":"topic","text":"Blue moved","revises":5,"evidence":[{"source":5},{"source":4}]}
            """);
        Assert.True(await Journal.ApplyAsync(revision));
        var saved = await Journal.ReadAsync(book);
        Assert.Empty(saved.Context);
        Assert.Equal("Blue moved", Assert.Single(saved.Active!.Outputs).Text);
        Assert.Equal(new IntuitionScore(0, 1, 0), saved.Score());
        Assert.Single(saved.Active.Rebuilds);
        await Add("Unrelated holiday");
        var limited = await Journal.DreamAsync(book, Classic with { MaxCalls = 1 });
        Assert.False(await Journal.ApplyAsync(limited));
        Assert.Single((await Journal.ReadAsync(book)).Active!.Rebuilds);
        var next = await Ask(book, """
            {"kind":"topic","text":"Retry Blue on B","evidence":[{"source":3},{"source":4}]}
            """);
        var first = _provider.Calls[4].Messages;
        Assert.Contains("Rebuild", first.First().Content);
        Assert.Contains("Retry the blue", first.Last().Content);
        Assert.Contains("moved to queue B", first.Last().Content);
        Assert.DoesNotContain("holiday", first.Last().Content);
        Assert.DoesNotContain("Old retry summary", first.Last().Content);
        Assert.True(await Journal.ApplyAsync(next));
        Assert.Contains((await Journal.ReadAsync(book)).Entries, e => e.Text == "Retry Blue on B");
        Assert.Empty((await Journal.ReadAsync(book)).Active!.Rebuilds);
    }

    [Fact]
    public async Task A_corrected_intuition_cannot_return_verbatim_or_via_a_parallel_summary()
    {
        var book = await Book();
        _provider.Checker.Replies.Enqueue(new("""
            {"checks":[{"id":1,"support":[[],[1]],"contradicts":false,"kept":[]}]}
            """, ProviderVerdict.Ok));
        Assert.True(await Journal.ApplyAsync(await Ask(book, Lesson)));
        await Add("Only Blue uses B");
        var next = await Ask(book, """
            {"kind":"topic","text":"Blue moved","revises":4,"evidence":[{"source":4},{"source":3}]},
            {"kind":"topic","text":"Still on A","evidence":[{"source":4},{"source":1}]}
            """);
        Assert.True(await Journal.ApplyAsync(next));
        var after = await Journal.ReadAsync(book);
        Assert.DoesNotContain(after.Entries, e => e.Text == "Still on A");
        Assert.Empty((await Ask(book, Lesson)).After.Changes);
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
        var plan = await journal.DreamAsync(book, Classic with { DeleteOriginals = true });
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
        var proof = _provider.Checker.Calls.Last().Messages.Last().Content;
        Assert.DoesNotContain("Jobs use queue A", proof);
        Assert.Contains("Blue job", proof);
        Assert.Contains("Red job", proof);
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
        Assert.Contains(near.Additions, i => i.Headline == "Jobs use queue A" && i.Reach?.Kind == "builds-on");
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
