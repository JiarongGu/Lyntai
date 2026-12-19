using Lyntai.Memory;
using Lyntai.Memory.Engines;

namespace Lyntai.Tests.Memory;

/// <summary>Backend-agnostic <see cref="IMemoryGraphStore"/> facts, run unchanged against every shipped
/// backend through <see cref="MemoryGraphStoreFacts"/>; per <c>storage.md</c> the contract IS the
/// deduplication mechanism for the backends, not a shared base class.
/// <para><b>Aging is done by WRITING</b>, not by advancing a clock: an entry's age is how far the engine's
/// position has moved since it was last used, and only writes move it. <see cref="Crowd"/> is how these
/// facts make something old.</para>
/// <para><b>MULTI-TOKEN matching is a PORTABLE guarantee</b>: an ORDERING difference between backends is a
/// divergence, a different answer to "is the fact found" is a defect. <see cref="Lyntai.Storage.SearchTerms"/>
/// is the one split, and <see cref="Seeding_matches_any_term_of_a_multi_word_query"/> holds every backend to
/// it.</para>
/// <para>What REMAINS deliberately omitted is same-match ORDERING — SQLite ranks by bm25, the others by
/// matched-term count then recency — exactly as <c>IMemoryStore.RecallAsync</c> documents.</para></summary>
public static class MemoryGraphStoreContract
{
    private const double Stability = 7;

    private static GraphNodeWrite Write(string engine, string key, string content,
        MemoryGrade grade = MemoryGrade.Associative, double advance = 1) =>
        new(engine, key, "s", content, content, grade, Stability, advance, null);

    /// <summary>Advance the engine's position by writing unrelated material in another scope — which is
    /// exactly what makes an entry stale: newer material competing with it.</summary>
    private static async Task Crowd(IMemoryGraphStore store, string engine, string key, int writes)
    {
        for (var i = 0; i < writes; i++)
            await store.UpsertAsync(new GraphNodeWrite(engine, key, "filler", $"filler {i}", $"filler {i}",
                MemoryGrade.Associative, Stability, 1, null));
    }

    /// <summary>Advance the POSITION by <paramref name="advance"/> in ONE write — for a fact that needs a large
    /// <see cref="GraphNode.Age"/> and not a large ordinal age, without paying thousands of upserts per backend.</summary>
    private static Task CrowdAtOnce(IMemoryGraphStore store, string engine, string key, double advance) =>
        store.UpsertAsync(new GraphNodeWrite(engine, key, "filler", "one large filler", "one large filler",
            MemoryGrade.Associative, Stability, advance, null));

    /// <summary>A write naming no engine is refused, on every backend: SQLite takes a NULL in a
    /// <c>TEXT PRIMARY KEY</c> column where Postgres refuses it, so the store must say no before the SQL.</summary>
    public static async Task A_write_naming_no_engine_is_refused(IMemoryGraphStore store, string key)
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.UpsertAsync(Write(null!, key, "no engine")));

        Assert.Empty(await store.SeedAsync("e", key, "s", "engine", 10));
    }

    public static async Task Upsert_then_seed_by_single_token_substring(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the deploy pipeline requires manual approval"));
        await store.UpsertAsync(Write("e", key, "rollbacks must page the on-call"));

        var hits = await store.SeedAsync("e", key, "s", "pipeline", 10);

        Assert.Single(hits);
        Assert.Contains("manual approval", hits[0].Content, StringComparison.Ordinal);
    }

    /// <summary>A cue below the index floor folds case beyond ASCII on every backend, as the memory store's recall does
    /// (<c>docs/DECISIONS.md</c> D324): <c>Да</c> seeds a node holding <c>да</c>.</summary>
    public static async Task A_short_cue_folds_case_beyond_ascii(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "да, конечно"));
        await store.UpsertAsync(Write("e", key, "unrelated entry"));

        var hits = await store.SeedAsync("e", key, "s", "Да", 10);

        Assert.Equal(["да, конечно"], hits.Select(h => h.Content));
    }

    /// <summary><b>A multi-word cue matches an entry carrying ANY of its terms, on every backend.</b> This is
    /// the shape a real recall has — a model asking "what is the user's spouse called" rather than a bare
    /// keyword — and that cue never appears verbatim in the content, so a backend requiring the whole cue
    /// leaves keyword seeding effectively dead.</summary>
    public static async Task Seeding_matches_any_term_of_a_multi_word_query(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the user's spouse is Alice"));
        await store.UpsertAsync(Write("e", key, "rollbacks must page the on-call"));

        // no entry contains this phrase; the entry shares exactly one term with it
        var hits = await store.SeedAsync("e", key, "s", "what is the spouse called", 10);

        Assert.Contains(hits, h => h.Content == "the user's spouse is Alice");
    }

    /// <summary><b>A question's punctuation does not hide its content word, on every backend</b>:
    /// <c>Who is the spouse?</c> seeds <c>my spouse is Alice</c>, which shares no other word with it, where the
    /// term <c>spouse?</c> would have needed the <c>?</c> in the stored text.</summary>
    public static async Task Seeding_ignores_punctuation_at_the_edge_of_a_word(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "my spouse is Alice"));
        await store.UpsertAsync(Write("e", key, "rollbacks must page the on-call"));

        var hits = await store.SeedAsync("e", key, "s", "Who is the spouse?", 10);

        Assert.Contains(hits, h => h.Content == "my spouse is Alice");
    }

    /// <summary><b>The same guarantee in Chinese — a script that writes no spaces at all.</b> Whitespace
    /// splitting hands back a Chinese sentence as ONE token, which would make a Chinese cue an
    /// exact-substring match only — the language deciding the recall semantics. Both backends index trigrams
    /// (SQLite <c>tokenize='trigram'</c>, Postgres <c>pg_trgm</c>), so
    /// <see cref="Lyntai.Storage.SearchTerms"/> expands a spaceless run into character trigrams and the two
    /// sentences below — neither a substring of the other — match on the shared name.</summary>
    public static async Task Seeding_matches_a_chinese_query_without_spaces(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "用户的配偶是爱丽丝"));       // "the user's spouse is Alice"
        await store.UpsertAsync(Write("e", key, "回滚必须通知值班人员"));     // an unrelated note

        var hits = await store.SeedAsync("e", key, "s", "爱丽丝是谁", 10);   // "who is Alice"

        Assert.Contains(hits, h => h.Content == "用户的配偶是爱丽丝");
        Assert.DoesNotContain(hits, h => h.Content == "回滚必须通知值班人员");
    }

    /// <summary><b>A Chinese query whose ONLY overlap with the stored text is a TWO-character word still
    /// finds it.</b> Most Chinese content words are exactly two characters (配偶 spouse, 客户 client), so this
    /// is the common case rather than a corner.
    /// <para>A trigram index cannot match a two-character term — glue it to anything and the trigrams
    /// straddle the boundary and appear in no text containing the word. The two sentences below share only
    /// 配偶: every trigram of one is absent from the other, so the full-text path finds nothing, and the
    /// whole-query fallback fails too because neither sentence contains the other.</para>
    /// <para><c>SearchTerms.LikeClause</c> carries two-character terms for spaceless scripts on the
    /// SUBSTRING path, which has no index-imposed minimum. They are deliberately not in the FTS path,
    /// which structurally cannot use them.</para></summary>
    public static async Task Seeding_matches_a_two_character_chinese_word(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "我的配偶是爱丽丝"));       // "my spouse is Alice"
        await store.UpsertAsync(Write("e", key, "回滚必须通知值班人员"));   // an unrelated note

        var hits = await store.SeedAsync("e", key, "s", "配偶叫什么名字", 10);   // overlaps ONLY on 配偶

        Assert.Contains(hits, h => h.Content == "我的配偶是爱丽丝");
        Assert.DoesNotContain(hits, h => h.Content == "回滚必须通知值班人员");
    }

    /// <summary>A query of two-character words ("配偶 客户") has no index-friendly term, so a node that holds the
    /// whole phrase must not hide the node that holds only one of its words.</summary>
    public static async Task Seeding_a_query_of_short_words_finds_a_node_holding_one_as_well_as_the_phrase(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "配偶 客户 备注"));
        await store.UpsertAsync(Write("e", key, "客户资料"));

        var hits = await store.SeedAsync("e", key, "s", "配偶 客户", 10);

        // MATCHED, not merely returned: a seed may also carry grade-admitted nodes that matched nothing
        Assert.Contains(hits, h => h.Content == "配偶 客户 备注" && h.Matched == true);
        Assert.Contains(hits, h => h.Content == "客户资料" && h.Matched == true);
    }

    /// <summary>Subjects round-trip, and the lookup is scoped to one task — a subject recorded in another
    /// task must not link across the boundary that keeps consumers isolated.</summary>
    public static async Task Subjects_round_trip_and_are_scoped_to_their_task(IMemoryGraphStore store, string key)
    {
        var mine = await store.UpsertAsync(Write("e", key, "a fact about the owner"));
        var theirs = await store.UpsertAsync(Write("e", key + "-other", "someone else's fact"));

        await store.RecordSubjectsAsync("e", mine, ["owner"]);
        await store.RecordSubjectsAsync("e", theirs, ["owner"]);

        Assert.Equal([mine], await store.NodesBySubjectAsync("e", key, "s", "owner", 10));
        Assert.Equal([theirs], await store.NodesBySubjectAsync("e", key + "-other", "s", "owner", 10));
        Assert.Empty(await store.NodesBySubjectAsync("e", key, "s", "nobody", 10));
    }

    /// <summary><b>Recording REPLACES rather than accumulates.</b> A stale subject from an earlier annotation
    /// would keep linking future facts into the wrong cluster, and nothing in the system would ever surface
    /// it — the failure would look like the memory simply being wrong about what relates to what.</summary>
    public static async Task Recording_subjects_replaces_the_previous_set(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "a fact whose annotation changes"));

        await store.RecordSubjectsAsync("e", id, ["first"]);
        await store.RecordSubjectsAsync("e", id, ["second"]);

        Assert.Empty(await store.NodesBySubjectAsync("e", key, "s", "first", 10));
        Assert.Equal([id], await store.NodesBySubjectAsync("e", key, "s", "second", 10));

        await store.RecordSubjectsAsync("e", id, []);   // an annotator that changes its mind to "no opinion"
        Assert.Empty(await store.NodesBySubjectAsync("e", key, "s", "second", 10));
    }

    /// <summary>Two recordings of one node racing leave ONE of the two sets, never both: replacing is a delete and
    /// an insert, and a store that runs them as separate statements lets the second's delete miss the first's insert.</summary>
    public static async Task Racing_recordings_of_one_node_leave_exactly_one_set(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "a fact two annotators describe at once"));

        for (var round = 0; round < 40; round++)
        {
            await Task.WhenAll(
                Task.Run(() => store.RecordSubjectsAsync("e", id, ["left"])),
                Task.Run(() => store.RecordSubjectsAsync("e", id, ["right"])));

            var left = (await store.NodesBySubjectAsync("e", key, "s", "left", 10)).Count;
            var right = (await store.NodesBySubjectAsync("e", key, "s", "right", 10)).Count;
            Assert.Equal(1, left + right);
        }
    }

    /// <summary>A handle is matched through <see cref="MemorySubject"/>'s normalization — case-insensitively
    /// AND ignoring surrounding whitespace — so an annotator that varies either between writes still links
    /// them. The mechanism rests entirely on the same entity producing the same handle, and those two are
    /// the likeliest ways for a model to break that without meaning to.
    /// <para><b>Padding is asserted in both directions.</b> Pinning case alone leaves this fact green with
    /// the <c>Trim()</c> deleted from any backend's own copy of the rule — the shape <c>pitfalls.md</c>
    /// §Testing names (mutate the behaviour and watch the test stay green). Recorded padded / looked up
    /// clean, and recorded clean / looked up padded, because a
    /// backend that trimmed on only ONE side would still satisfy either direction alone.</para>
    /// <para>De-duplication, the rule's third clause, is deliberately NOT asserted here: it is
    /// unobservable through this contract on every shipped backend (both SQL stores collapse a repeat on
    /// their unique index, and this lookup returns distinct node ids regardless), and a guard that cannot
    /// observe what it guards reads as coverage while providing none. <c>MemorySubjectTests</c> covers it
    /// where it IS observable — on the rule itself.</para></summary>
    public static async Task Subjects_match_case_insensitively(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "a fact"));

        await store.RecordSubjectsAsync("e", id, ["Spouse"]);

        Assert.Equal([id], await store.NodesBySubjectAsync("e", key, "s", "spouse", 10));
        Assert.Equal([id], await store.NodesBySubjectAsync("e", key, "s", "SPOUSE", 10));
        Assert.Equal([id], await store.NodesBySubjectAsync("e", key, "s", "  spouse\t", 10));

        var padded = await store.UpsertAsync(Write("e", key, "a second fact"));
        await store.RecordSubjectsAsync("e", padded, ["  Client  "]);

        Assert.Equal([padded], await store.NodesBySubjectAsync("e", key, "s", "client", 10));
    }

    /// <summary>A deleted node keeps no claim on its subjects — otherwise it would keep linking live facts
    /// to something that no longer exists, which is the subject-side twin of the dangling edge
    /// <see cref="DeleteAsync_takes_edges_with_the_nodes"/> guards against.</summary>
    public static async Task Deleting_a_node_takes_its_subjects_with_it(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "a fact that will be deleted"));
        await store.RecordSubjectsAsync("e", id, ["owner"]);
        Assert.Equal([id], await store.NodesBySubjectAsync("e", key, "s", "owner", 10));

        await store.DeleteAsync("e", [id]);

        Assert.Empty(await store.NodesBySubjectAsync("e", key, "s", "owner", 10));

        // ...AND through the reader that does NOT join. NodesBySubjectAsync's JOIN against the node table
        // hides an orphaned subject row, so asserted through it alone this passes on a backend that never
        // deletes the row. KnownSubjectsAsync does not
        // join, so it is the reader that can see the leak, and it is the one the annotator actually consumes:
        // GraphMemoryEngine feeds its top-N to the model as reuse candidates ordered by COUNT(*), so a fully
        // dead subject with many orphans outranks a live one and pushes real handles out of a bounded list.
        // A leak also grows the table without bound, and leaves ForgetAsync -- the user-facing erase --
        // keeping model-derived subject strings in the database.
        Assert.DoesNotContain("owner", await store.KnownSubjectsAsync("e", key, "s", 50));
    }

    /// <summary><b>Tied subjects order — and therefore truncate — byte-ordinally on every backend.</b> The
    /// reuse list the annotator consumes is <c>COUNT(*)</c>-ordered with the subject itself as the
    /// tie-break, so WHICH handles survive a bounded list must not depend on the database's locale.
    /// <see cref="Lyntai.Storage.Postgres"/>'s sibling stores (vector, curated) already carry
    /// <c>COLLATE "C"</c> for exactly this, with comments saying it exists to match SQLite's BINARY order;
    /// this fact holds the one text ordering in the graph-store family to the same rule.
    /// <para>The pair below is chosen to catch a locale collation red-handed: byte order puts <c>zeta</c>
    /// (0x7A) before <c>état</c> (0xC3…), while any linguistic collation files é with e and reverses
    /// them.</para></summary>
    public static async Task Tied_subjects_order_and_truncate_byte_ordinally(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "a fact with two handles"));
        await store.RecordSubjectsAsync("e", id, ["zeta", "état"]);

        Assert.Equal(["zeta", "état"], await store.KnownSubjectsAsync("e", key, "s", 10));
        Assert.Equal(["zeta"], await store.KnownSubjectsAsync("e", key, "s", 1)); // truncation follows the order
    }

    /// <summary>Subjects recorded through one engine on a node ANOTHER engine owns are not stored — the SQL
    /// backends' insert joins the node on its engine, so the in-process store must not offer them back.</summary>
    public static async Task Subjects_on_another_engines_node_are_not_recorded(IMemoryGraphStore store, string key)
    {
        var theirs = await store.UpsertAsync(Write("e1", key, "a fact owned by e1"));

        await store.RecordSubjectsAsync("e2", theirs, ["owner"]);

        Assert.Empty(await store.KnownSubjectsAsync("e2", key, "s", 10));
        Assert.Empty(await store.NodesBySubjectAsync("e2", key, "s", "owner", 10));
    }

    /// <summary>An edge to a node that no longer exists — pruned while a write-back was in flight — is skipped
    /// on every backend, rather than dangling in process (and counting toward <c>Degree</c>) while SQL throws a
    /// foreign-key violation part-way through the batch. The rest of the batch still lands.</summary>
    public static async Task An_edge_to_a_deleted_node_is_skipped(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "the node that stays"));
        var b = await store.UpsertAsync(Write("e", key, "its live neighbour"));
        var gone = await store.UpsertAsync(Write("e", key, "a node pruned mid-write"));
        await store.DeleteAsync("e", [gone]);

        await store.LinkAsync("e", a, gone, "k", 1, symmetric: true);
        await store.LinkManyAsync("e",
        [
            new GraphEdgeWrite(gone, a, "k", 1, Symmetric: false),
            new GraphEdgeWrite(a, b, "k", 1, Symmetric: false),
        ]);

        Assert.Equal(1, (await store.GetAsync("e", a))!.Degree);           // only a→b
        Assert.Equal([b], (await store.NeighboursAsync("e", key, [a], 10)).Select(n => n.Node.Id));
    }

    public static async Task Upserting_identical_content_refreshes_rather_than_duplicating(
        IMemoryGraphStore store, string key)
    {
        var first = await store.UpsertAsync(Write("e", key, "one fact"));
        var second = await store.UpsertAsync(Write("e", key, "one fact"));

        Assert.Equal(first, second);
        Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
    }

    public static async Task Engines_are_isolated_from_one_another(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("engine-a", key, "belongs to a"));
        await store.UpsertAsync(Write("engine-b", key, "belongs to b"));

        var hits = await store.SeedAsync("engine-a", key, "s", null, 10);

        Assert.Single(hits);
        Assert.Equal("belongs to a", hits[0].Content);
    }

    /// <summary>A quiet engine must not be aged by a busy one — the reason the position is per engine
    /// rather than global.</summary>
    public static async Task A_busy_engine_does_not_age_a_quiet_ones_memories(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("quiet", key, "a fact nobody disturbs"));
        await CrowdAtOnce(store, "busy", key, 200);

        var hits = await store.SeedAsync("quiet", key, "s", null, 10);

        Assert.Single(hits);
        Assert.Equal(0, hits[0].Age);
    }

    /// <summary>THE fact that pins the model: <b>decay buries, it does not cut.</b> A heavily crowded entry
    /// still comes back from a seed — being faint is not grounds for a store to withhold it. Hiding is the
    /// engine's job and it hides by RANK, so a faint memory alone in a quiet engine still surfaces and one
    /// under fresher material does not.
    /// <para>Also catches the silent failure a faintness bound can hide: if a backend's age arithmetic
    /// yields NULL, a predicate over it excludes every row while every other fact still passes.</para></summary>
    public static async Task Seeding_never_excludes_a_faint_entry(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "a note nobody has used in a long time"));
        await store.UpsertAsync(Write("e", key, "an exact fact", MemoryGrade.Authoritative));
        await CrowdAtOnce(store, "e", key, 5000);

        var hits = await store.SeedAsync("e", key, "s", null, 10);

        Assert.Contains(hits, h => h.Content.Contains("long time", StringComparison.Ordinal));
        Assert.Contains(hits, h => h.Content.Contains("exact fact", StringComparison.Ordinal));
        // and it reports HOW faint, so the engine can rank it — the store judges nothing
        Assert.True(hits.First(h => h.Content.Contains("long time", StringComparison.Ordinal)).Age > 4000);
    }

    /// <summary><b>A word only in the HEADLINE is found, on every backend.</b>
    /// <c>lyntai_memory_node_fts</c> declares <c>headline, content</c>, so SQLite matches one; a backend
    /// reading content alone answers the same call differently, which <c>storage.md</c> calls a defect
    /// rather than a difference.
    /// <para><b>Converged by WIDENING, never by narrowing.</b> Confining SQLite's expression to
    /// <c>content</c> would read this interface's portable guarantee as content-only.
    /// That guarantee states a MINIMUM ("is found on every backend"), not a ceiling — so matching the headline
    /// exceeds no contract, and narrowing would remove a real capability. An
    /// authored <c>MemoryWrite.Headline</c> is a summary a caller wrote so the entry could be found by it,
    /// with words that may appear nowhere in the content. Postgres has a headline trigram index
    /// (<c>M202608152310_MemoryHeadlineSearch</c>) and the in-process store reads both.</para></summary>
    public static async Task A_word_only_in_the_HEADLINE_matches_on_every_backend(
        IMemoryGraphStore store, string key)
    {
        // headline carries "kestrel"; content does not mention it at all
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "kestrel deployment notes",
            "the service listens on port 5001 behind a reverse proxy", MemoryGrade.Associative,
            Stability, 1, null));

        var seeded = await store.SeedAsync("e", key, "s", "kestrel", 10);

        Assert.Contains(seeded, n => n.Content.Contains("reverse proxy", StringComparison.Ordinal));
    }

    /// <summary>The control for the fact above: the same entry IS found by a word its content carries, so
    /// the assertion above is about the headline/content split rather than about the query failing to match
    /// anything at all. Without this, deleting the whole search path would satisfy the guarantee.</summary>
    public static async Task A_word_in_the_CONTENT_matches_on_every_backend(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "kestrel deployment notes",
            "the service listens on port 5001 behind a reverse proxy", MemoryGrade.Associative,
            Stability, 1, null));

        var seeded = await store.SeedAsync("e", key, "s", "proxy", 10);

        Assert.Contains(seeded, n => n.Content.Contains("reverse proxy", StringComparison.Ordinal));
    }

    /// <summary>The guarantee <see cref="IMemoryGraphStore.SeedAsync"/> states in prose: authoritative
    /// material is admitted whatever the query matched.
    /// <para>The QUERY path specifically — <see cref="Seeding_never_excludes_a_faint_entry"/> passes
    /// <c>query: null</c>, which takes the no-query branch on every backend and so cannot exercise the
    /// carve-out. The defect this guards: an FTS branch that filters on engine/task/scope only and returns
    /// early on any hit silently never seeds an exact fact sharing no trigram with the query — ask about
    /// "restaurant" and the dietary constraint never reaches the prompt.</para></summary>
    public static async Task Seeding_admits_authoritative_material_the_query_does_not_match(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the user is vegetarian", MemoryGrade.Authoritative));
        await store.UpsertAsync(Write("e", key, "restaurant bookings need confirming"));

        // shares no trigram with the exact fact, so ONLY the associative note matches
        var hits = await store.SeedAsync("e", key, "s", "restaurant", 10);

        Assert.Contains(hits, h => h.Content == "the user is vegetarian");
        Assert.Contains(hits, h => h.Content == "restaurant bookings need confirming");
    }

    /// <summary>A grade-admitted node the query never matched reports <c>Relevance</c> exactly 0 — the same
    /// number on every backend and on both of SQLite's paths, which can otherwise disagree with each other:
    /// the full-text path puts such a row after the authoritative facts it matched, the substring fallback at the
    /// HEAD (grade leads that ORDER BY).
    /// <para><b>Two assertions, because only the pair is discriminating.</b> Asserting 0 alone would pass
    /// against a backend that reported 0 for EVERYTHING; the matching note must still carry a positive
    /// relevance, which is what makes this a fact about grade-admission rather than about zeroing.</para>
    /// <para>The query is one token of three or more characters, so SQLite takes its full-text path here and
    /// its substring fallback is covered by the short-query fact below — the two paths that can answer
    /// this oppositely.</para></summary>
    public static async Task An_admitted_but_non_matching_exact_fact_reports_zero_relevance(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the user is vegetarian", MemoryGrade.Authoritative));
        await store.UpsertAsync(Write("e", key, "restaurant bookings need confirming"));

        var hits = await store.SeedAsync("e", key, "s", "restaurant", 10);

        var exact = Assert.Single(hits, h => h.Content == "the user is vegetarian");
        Assert.Equal(0, exact.Relevance, precision: 6);

        var matched = Assert.Single(hits, h => h.Content == "restaurant bookings need confirming");
        Assert.True(matched.Relevance > 0,
            $"the row the query DID match must keep a positive relevance; got {matched.Relevance}");
    }

    /// <summary>The same fact through the SHORT-query path — under three characters, which is below SQLite's
    /// trigram threshold and so takes its substring fallback, the path whose grade-first ordering can
    /// report a non-matching exact fact at the HEAD of the gradient (relevance 1) rather than the tail.</summary>
    public static async Task An_admitted_but_non_matching_exact_fact_reports_zero_on_the_short_query_path(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the user is vegetarian", MemoryGrade.Authoritative));
        await store.UpsertAsync(Write("e", key, "ab testing notes"));

        var hits = await store.SeedAsync("e", key, "s", "ab", 10);

        var exact = Assert.Single(hits, h => h.Content == "the user is vegetarian");
        Assert.Equal(0, exact.Relevance, precision: 6);

        var matched = Assert.Single(hits, h => h.Content == "ab testing notes");
        Assert.True(matched.Relevance > 0,
            $"the row the query DID match must keep a positive relevance; got {matched.Relevance}");
    }

    /// <summary>A fetch by id asks no relevance question, so it reports <c>Relevance 0</c> with
    /// <c>Matched null</c> on every backend (D97) — a subject or semantic seed builds its candidates from this
    /// read and relies on the null to earn no rank it never competed for.</summary>
    public static async Task A_fetch_by_id_reports_that_nobody_asked(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "a fact fetched by its id"));

        var node = await store.GetAsync("e", id);

        Assert.NotNull(node);
        Assert.Equal(0, node!.Relevance);
        Assert.Null(node.Matched);
    }

    /// <summary>A seed with no query matches everything by definition, so every node it returns reports
    /// <c>Matched true</c> — the same answer on every backend, whatever gradient each reports beside it.</summary>
    public static async Task A_query_less_seed_reports_every_node_matched(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the first note"));
        await store.UpsertAsync(Write("e", key, "the second note", MemoryGrade.Authoritative));

        var hits = await store.SeedAsync("e", key, "s", null, 10);

        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.True(h.Matched, $"'{h.Content}' reported Matched={h.Matched}"));
    }

    /// <summary>A seed WITH a query answers <c>Matched</c> per node: true for what it matched, false for an
    /// exact fact admitted by grade alone — through both the full-text and the short-query paths.</summary>
    public static async Task A_seed_reports_which_nodes_the_query_matched(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the user is vegetarian", MemoryGrade.Authoritative));
        await store.UpsertAsync(Write("e", key, "restaurant ab bookings need confirming"));

        foreach (var query in new[] { "restaurant", "ab" })
        {
            var hits = await store.SeedAsync("e", key, "s", query, 10);

            Assert.False(Assert.Single(hits, h => h.Content == "the user is vegetarian").Matched, query);
            Assert.True(Assert.Single(hits, h => h.Content.StartsWith("restaurant", StringComparison.Ordinal)).Matched, query);
        }
    }

    /// <summary>A non-positive limit asks for nothing and gets nothing on every backend, from every seed path
    /// and from a walk — left to the database, SQLite reads a negative LIMIT as no limit and Postgres
    /// rejects it.</summary>
    public static async Task A_non_positive_limit_returns_nothing(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "an ab note about recall"));
        var b = await store.UpsertAsync(Write("e", key, "its neighbour", MemoryGrade.Authoritative));
        await store.LinkAsync("e", a, b, "k", 1, symmetric: true);

        foreach (var limit in new[] { 0, -1 })
        {
            foreach (var query in new[] { null, "recall", "ab" })
                Assert.Empty(await store.SeedAsync("e", key, "s", query, limit));
            Assert.Empty(await store.NeighboursAsync("e", key, [a], limit));
        }
    }

    /// <summary>Under the candidate LIMIT, a node matching MORE of the query outranks a newer one matching
    /// less, on every backend — otherwise the limit hands the engine different ENTRIES per backend, which
    /// is a different answer rather than a different order.</summary>
    public static async Task Under_the_limit_more_matched_terms_beat_recency(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the deploy pipeline requires manual approval")); // both terms
        await store.UpsertAsync(Write("e", key, "the pipeline is unrelated to this"));            // one term, NEWER

        var hits = await store.SeedAsync("e", key, "s", "deploy pipeline", 1);

        Assert.Contains("manual approval", Assert.Single(hits).Content, StringComparison.Ordinal);
    }

    /// <summary>Admission must survive the candidate LIMIT, not merely the WHERE clause.
    /// <para>An exact fact nobody has touched has the LOWEST <c>last_recalled_position</c> in its scope, so
    /// a plain recency ordering sorts it last and the LIMIT cuts it before the engine ranks anything. That
    /// is D41's own failure reached by a different route: the predicate no longer excludes a faint memory,
    /// but the ordering does.</para></summary>
    public static async Task Seeding_admits_a_long_quiet_exact_fact_over_fresher_material(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the user's spouse is Alice", MemoryGrade.Authoritative));

        // 60 fresher nodes IN THE SAME SCOPE — Crowd() writes to scope "filler" and so would not compete
        for (var i = 0; i < 60; i++)
            await store.UpsertAsync(Write("e", key, $"fresher note {i}"));

        var hits = await store.SeedAsync("e", key, "s", null, 10);

        Assert.Equal(10, hits.Count);
        Assert.Contains(hits, h => h.Content == "the user's spouse is Alice");
    }

    /// <summary>The BOUND on unconditional admission, stated so it cannot change silently: a scope holding
    /// more authoritative facts than the candidate limit still loses some. The guarantee is that the query
    /// never excludes them and that they outrank associative material — not that a finite budget holds them
    /// all.
    /// <para>Which ones survive is by recency and deliberately unspecified, so this asserts only the shape:
    /// the page fills with exact facts and the associative note is squeezed out.</para></summary>
    public static async Task Seeding_cannot_admit_more_exact_facts_than_the_limit(
        IMemoryGraphStore store, string key)
    {
        for (var i = 0; i < 8; i++)
            await store.UpsertAsync(Write("e", key, $"an exact fact numbered {i}", MemoryGrade.Authoritative));
        await store.UpsertAsync(Write("e", key, "the meeting notes need filing"));
        await store.UpsertAsync(Write("e", key, "the meeting ran long"));

        // a query only the associative notes match, so SQLite takes its FTS branch and the exact facts
        // arrive through the separate exact-facts query that carries this bound
        var hits = await store.SeedAsync("e", key, "s", "meeting", 5);

        Assert.Equal(5, hits.Count);
        Assert.All(hits, h => Assert.Equal(MemoryGrade.Authoritative, h.Grade));
    }

    /// <summary>Within the authoritative block, MATCH QUALITY still orders: a scope holding <c>limit</c> or more
    /// exact facts the query does not match keeps the one it does, first and reported matched. The defect this
    /// guards reserved the page for the unmatched facts and dropped every match.</summary>
    public static async Task A_matching_exact_fact_survives_a_page_of_unmatched_ones(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the meeting room is booked on fridays", MemoryGrade.Authoritative));
        for (var i = 0; i < 4; i++)
            await store.UpsertAsync(Write("e", key, $"an exact fact numbered {i}", MemoryGrade.Authoritative));
        await store.UpsertAsync(Write("e", key, "the meeting notes need filing"));
        await store.UpsertAsync(Write("e", key, "the meeting ran long"));

        var hits = await store.SeedAsync("e", key, "s", "meeting", 3);

        Assert.Equal(3, hits.Count);
        Assert.All(hits, h => Assert.Equal(MemoryGrade.Authoritative, h.Grade));
        Assert.Equal("the meeting room is booked on fridays", hits[0].Content);
        Assert.True(hits[0].Matched);
        Assert.True(hits[0].Relevance > 0, $"the matching exact fact must keep a positive relevance; got {hits[0].Relevance}");
    }

    /// <summary>An exact fact the query matches is reported MATCHED however weakly it matched: one that a
    /// full-text score ranks below a page of stronger associative matches still leads the page, with a positive
    /// relevance — never the <c>Matched = false, Relevance = 0</c> of a fact admitted by grade alone.</summary>
    public static async Task A_weakly_matching_exact_fact_is_reported_matched(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key,
            "quarterly planning covers the budget, the hiring plan, the office move, the vendor review, the "
            + "release calendar, the security audit and, near the end, one meeting", MemoryGrade.Authoritative));
        for (var i = 0; i < 3; i++)
            await store.UpsertAsync(Write("e", key, $"meeting meeting meeting {i}"));

        var hits = await store.SeedAsync("e", key, "s", "meeting", 3);

        Assert.Equal(3, hits.Count);
        Assert.Equal(MemoryGrade.Authoritative, hits[0].Grade);
        Assert.True(hits[0].Matched);
        Assert.True(hits[0].Relevance > 0, $"the matching exact fact must keep a positive relevance; got {hits[0].Relevance}");
    }

    /// <summary>Signals survive a round trip, including the values a careless serializer mangles. A lost
    /// signal has no symptom: the entry simply decays as if it had never been judged.</summary>
    public static async Task Signals_round_trip_through_the_store(IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty
            .With(MemorySignals.WellKnown.Salience, 2.5)
            .With("negative", -1.25)
            .With("very.small", 0.000001)
            .With("unicode-名前", 3);

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "signals ride along",
            MemoryGrade.Associative, 7, 1, null, signals));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));

        Assert.Equal(4, node.Signals.Count);
        Assert.Equal(2.5, node.Signals.Get(MemorySignals.WellKnown.Salience), 9);
        Assert.Equal(-1.25, node.Signals.Get("negative"), 9);
        Assert.Equal(0.000001, node.Signals.Get("very.small"), 9);
        Assert.Equal(3, node.Signals.Get("unicode-名前"), 9);
    }

    /// <summary>An entry written before signals existed reads back as an empty bag, not as null and not as
    /// a throw — every row in an upgraded database is one of these.</summary>
    public static async Task A_node_with_no_signals_reads_back_empty(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "no signals here",
            MemoryGrade.Associative, 7, 1, null));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));

        Assert.Equal(0, node.Signals.Count);
        Assert.Equal(1, node.Signals.Get(MemorySignals.WellKnown.Salience, fallback: 1));
    }

    /// <summary>THE fact that pins salience's second job: it is decay resistance AND admission priority. A
    /// salient ASSOCIATIVE entry — no grade
    /// carve-out to lean on — nobody has touched in a long while must still survive the candidate LIMIT
    /// against a wall of fresher, unjudged material, exactly the way an authoritative fact survives it by
    /// grade in <see cref="Seeding_admits_a_long_quiet_exact_fact_over_fresher_material"/>.
    /// <para><b>Mutation target.</b> Deleting the <c>salience DESC</c> ordering term collapses this entry back
    /// to a plain recency order, where it holds the single lowest <c>last_recalled_position</c> in the scope
    /// and the limit cuts it before anything is ranked — this fact would then fail.</para></summary>
    public static async Task Seeding_admits_a_long_quiet_salient_entry_over_fresher_material(
        IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "a salient note", "a salient note nobody has used in a long time",
            MemoryGrade.Associative, Stability, 1, null, signals));

        // 60 fresher, unjudged (default salience 1) nodes IN THE SAME SCOPE
        for (var i = 0; i < 60; i++)
            await store.UpsertAsync(Write("e", key, $"fresher note {i}"));

        var hits = await store.SeedAsync("e", key, "s", null, 10);

        Assert.Equal(10, hits.Count);
        Assert.Contains(hits, h => h.Content == "a salient note nobody has used in a long time");
    }

    /// <summary>A NON-FINITE salience is the neutral value everywhere — the shared leg of the fact, so it is
    /// enforced on every store rather than one.
    /// <para>Reachable through the public <see cref="IMemorySaliencePolicy"/> seam, and uncoerced it fails
    /// differently on every backend: SQLite refuses to bind <c>NaN</c> and the whole WRITE throws;
    /// <see cref="Lyntai.Storage.InMemory.InMemoryMemoryGraphStore"/> orders the raw bag value, where
    /// <c>Comparer&lt;double&gt;</c> ranks <c>NaN</c> under every real number, so the entry sorts DEAD LAST
    /// and the limit cuts it; Postgres binds it happily into the promoted column, where SQL sorts <c>NaN</c>
    /// ABOVE every real number, so it silently outranks a genuinely salient entry. The two assertions below
    /// catch all three.</para>
    /// <para>Deliberately behavioural, not a column read: the two SQL backends additionally pin the coerced
    /// COLUMN content in their own test classes, which no portable fact can reach — and no store's bag keeps the
    /// raw value (<see cref="A_non_finite_signal_is_dropped_and_the_rest_kept"/>), so the entry reads as one that
    /// was never judged.</para></summary>
    public static async Task Seeding_treats_a_non_finite_salience_as_the_neutral_value(
        IMemoryGraphStore store, string key)
    {
        var salient = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a genuinely salient note",
            MemoryGrade.Associative, Stability, 1, null, salient));

        for (var i = 0; i < 12; i++) await store.UpsertAsync(Write("e", key, $"fresher note {i}"));

        // written LAST, so under the neutral value it is the FRESHEST unjudged-equivalent row and lands
        // second — which is what makes "sorted away" and "sorted to the front" both visible below
        var broken = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, double.NaN);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a non-finite judgement",
            MemoryGrade.Associative, Stability, 1, null, broken));

        var hits = await store.SeedAsync("e", key, "s", null, 5);

        var broke = hits.Select(h => h.Content).ToList();
        // not sorted below every unjudged row (the in-process failure), and not sorted above a genuinely
        // salient one (the Postgres failure)
        Assert.Contains("a non-finite judgement", broke, StringComparer.Ordinal);
        Assert.True(broke.IndexOf("a genuinely salient note") < broke.IndexOf("a non-finite judgement"),
            $"a NaN salience outranked a genuine one: {string.Join(" | ", broke)}");
    }

    /// <summary>A salience BELOW the neutral 1 is the neutral value too. Nothing in the model means "less
    /// findable than an entry nobody ever judged", so a half-judged entry must order LEVEL with an
    /// unjudged one — never beneath it.
    /// <para>The SQL backends coerce this into their promoted column; a store that orders the raw bag
    /// instead admits <c>{salience: 0.5}</c> differently on the same data, same query, different backend.
    /// <see cref="MemorySignals.Salience"/> is the one rule every backend reads through.</para></summary>
    public static async Task Seeding_treats_a_below_neutral_salience_as_the_neutral_value(
        IMemoryGraphStore store, string key)
    {
        for (var i = 0; i < 12; i++) await store.UpsertAsync(Write("e", key, $"fresher note {i}"));

        var timid = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 0.5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a half-judged note",
            MemoryGrade.Associative, Stability, 1, null, timid));

        var hits = await store.SeedAsync("e", key, "s", null, 5);

        // the freshest row in the scope, and neutral — so it leads, exactly as an unjudged row would
        Assert.Equal("a half-judged note", hits[0].Content);
    }

    /// <summary>The other half of the store-side reinforcement guarantee (see the in-process store's
    /// UpsertAsync): a salience policy that DECLINES to judge a re-remembered write
    /// — too few comparables, a novelty probe that found only the entry's own prior vector, a caught failure
    /// — reports <see cref="MemorySignals.Empty"/>, and that must never be read as "this entry is no longer
    /// salient". A blanket overwrite would let the very write that is supposed to REINFORCE an entry instead
    /// erase an earlier judgement.</summary>
    public static async Task Re_remembering_with_no_signals_keeps_the_existing_bag(
        IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced fact",
            MemoryGrade.Associative, Stability, 1, null, signals));

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced fact",
            MemoryGrade.Associative, Stability, 1, null, MemorySignals.Empty));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(5, node.Signals.Get(MemorySignals.WellKnown.Salience), 9);
    }

    /// <summary>The mutation guard against a blanket "keep whatever is already stored" implementation of
    /// the fact above: a fresh judgement that DOES report something must win, or a stale judgement could never
    /// be corrected. A store that always preserves the old value passes
    /// <see cref="Re_remembering_with_no_signals_keeps_the_existing_bag"/> but fails this one.</summary>
    public static async Task Re_remembering_with_fresh_signals_replaces_the_existing_bag(
        IMemoryGraphStore store, string key)
    {
        var first = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "rejudged fact",
            MemoryGrade.Associative, Stability, 1, null, first));

        var second = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 2);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "rejudged fact",
            MemoryGrade.Associative, Stability, 1, null, second));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(2, node.Signals.Get(MemorySignals.WellKnown.Salience), 9);
    }

    /// <summary>Both provenance columns round-trip (design doc §5.7) — read and written only
    /// through <see cref="GraphNode.ProvenanceRetrievability"/>/<see cref="GraphNode.ProvenanceSalience"/>
    /// and <see cref="GraphNodeWrite.ProvenanceRetrievability"/>/<see cref="GraphNodeWrite.ProvenanceSalience"/>,
    /// exactly like <see cref="Signals_round_trip_through_the_store"/> pins for the signals bag
    /// itself.</summary>
    public static async Task Provenance_round_trips_through_the_store(IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 2);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "provenance rides along",
            MemoryGrade.Associative, Stability, 1, null, signals,
            ProvenanceRetrievability: 0x2, ProvenanceSalience: 0x1));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));

        Assert.Equal(0x2, node.ProvenanceRetrievability);
        Assert.Equal(0x1, node.ProvenanceSalience);
    }

    /// <summary>An entry written before this domain existed — every row through the ordinary
    /// <see cref="Write"/> helper, which never sets either provenance column — reads back as
    /// <c>None</c> (0) on both, never null and never a throw, mirroring
    /// <see cref="A_node_with_no_signals_reads_back_empty"/> for the signals bag itself.</summary>
    public static async Task A_node_with_no_provenance_reads_back_as_none(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "no provenance here"));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));

        Assert.Equal(0, node.ProvenanceRetrievability);
        Assert.Equal(0, node.ProvenanceSalience);
    }

    /// <summary>A plain re-remember of identical content refreshes the node but must not pick up whatever
    /// provenance the second write happens to carry — the same "never revisited" rule
    /// <see cref="GraphNode.Stability"/> itself already gets on a refresh (neither is in a store's
    /// <c>DO UPDATE SET</c>/refresh branch). Only <see cref="IMemoryGraphStore.TouchAsync"/> may change
    /// it.</summary>
    public static async Task A_plain_re_remember_does_not_touch_retrievability_provenance(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced fact",
            MemoryGrade.Associative, Stability, 1, null, ProvenanceRetrievability: 0x1));

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced fact",
            MemoryGrade.Associative, Stability, 1, null, ProvenanceRetrievability: 0x2));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(0x1, node.ProvenanceRetrievability);
    }

    /// <summary>The provenance counterpart to <see cref="Re_remembering_with_no_signals_keeps_the_existing_bag"/>:
    /// a salience policy that declines this time (an empty incoming bag) must not blank the earlier attribution
    /// any more than it may blank the bag itself.</summary>
    public static async Task Re_remembering_with_no_signals_keeps_the_existing_salience_provenance(
        IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced fact",
            MemoryGrade.Associative, Stability, 1, null, signals, ProvenanceSalience: 0x1));

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced fact",
            MemoryGrade.Associative, Stability, 1, null, MemorySignals.Empty, ProvenanceSalience: 0x2));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(0x1, node.ProvenanceSalience);
    }

    /// <summary>The mutation guard against a blanket "keep whatever is already stored", mirroring
    /// <see cref="Re_remembering_with_fresh_signals_replaces_the_existing_bag"/>: a fresh judgement that
    /// DOES report something must replace the earlier attribution, or a stale one could never be
    /// corrected.</summary>
    public static async Task Re_remembering_with_fresh_signals_replaces_the_salience_provenance(
        IMemoryGraphStore store, string key)
    {
        var first = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "rejudged fact",
            MemoryGrade.Associative, Stability, 1, null, first, ProvenanceSalience: 0x1));

        var second = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 2);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "rejudged fact",
            MemoryGrade.Associative, Stability, 1, null, second, ProvenanceSalience: 0x2));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(0x2, node.ProvenanceSalience);
    }

    /// <summary>The one moment retrievability provenance DOES change after the first write: a touch
    /// overwrites it with whatever policy computed THIS reinforcement — the exact parallel
    /// <see cref="Touch_records_reinforcement"/> already pins for <see cref="GraphNode.Stability"/>
    /// itself.</summary>
    public static async Task Touch_updates_the_retrievability_provenance(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "reinforced",
            MemoryGrade.Associative, Stability, 1, null, ProvenanceRetrievability: 0x1));
        await Crowd(store, "e", key, 3);

        await store.TouchAsync("e", [new GraphTouch(id, 10.5, 0x2)]);

        var node = await store.GetAsync("e", id);
        Assert.NotNull(node);
        Assert.Equal(0x2, node!.ProvenanceRetrievability);
    }

    // ---- difficulty: a SECOND writer besides the salience policy exists (the retrievability policy, via
    // TouchAsync), which is what makes this different from salience
    // — see MemoryDecayState.Difficulty's own remarks for the full precedence rule between the two. ----

    /// <summary>Seeded from the incoming signal at first write, coerced the one documented way
    /// (<see cref="MemorySignals.Difficulty"/>) — the same round trip <see cref="Signals_round_trip_through_the_store"/>
    /// pins for the bag itself, now for the promoted column.</summary>
    public static async Task Difficulty_is_seeded_from_the_signal_at_first_write(IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, 7);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a judged-difficult note",
            MemoryGrade.Associative, Stability, 1, null, signals));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(7, node.Difficulty, 9);
    }

    /// <summary>An entry written before this field existed — or before it was ever judged — reads back at
    /// the neutral value (the mid-point <c>5</c>, not the floor <c>1</c> — see
    /// <see cref="Lyntai.Memory.Forgetting.DsrOptions.NeutralDifficulty"/>'s own remarks), never null, never
    /// a throw, mirroring <see cref="A_node_with_no_signals_reads_back_empty"/> for the bag itself.</summary>
    public static async Task A_node_with_no_difficulty_signal_reads_back_neutral(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "no difficulty judged here"));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(5, node.Difficulty, 9);
    }

    /// <summary>The precedence rule's first half: a salience policy that DECLINES to judge a re-remembered write
    /// (an empty incoming bag) must not blank whatever the retrievability policy has since tracked — the
    /// exact parallel <see cref="Re_remembering_with_no_signals_keeps_the_existing_bag"/> pins for the bag,
    /// and <see cref="Re_remembering_with_no_signals_keeps_the_existing_salience_provenance"/> pins for
    /// provenance.</summary>
    public static async Task Re_remembering_with_no_signals_keeps_the_existing_difficulty(
        IMemoryGraphStore store, string key)
    {
        var signals = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, 8);
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a difficulty-tracked fact",
            MemoryGrade.Associative, Stability, 1, null, signals));
        // simulate what a retrievability policy would have tracked since the first write — a plain
        // re-remember with an EMPTY bag must not reset this back toward the write-time judgement either
        await store.TouchAsync("e", [new GraphTouch(id, Stability, 0, 3.5)]);

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a difficulty-tracked fact",
            MemoryGrade.Associative, Stability, 1, null, MemorySignals.Empty));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(3.5, node.Difficulty, 9);
    }

    /// <summary>The fact the two either side of this one cannot replace, because both only ever exercise an
    /// EMPTY incoming bag. Difficulty has a SECOND writer salience does
    /// not (the retrievability policy, via <see cref="IMemoryGraphStore.TouchAsync"/>), so its precedence
    /// must key on whether THIS write's bag actually NAMES a difficulty signal — not on whether the bag is
    /// merely non-empty, which is <c>salience</c>'s own rule. A write that judges something else entirely
    /// (salience alone, here) must leave whatever <c>Reinforce</c> has since tracked exactly as it was.
    /// <para><b>Mutation target.</b> An implementation keyed on "the bag is non-empty" (matching
    /// <c>salience</c>'s own promoted-column rule exactly) fails
    /// this fact: the salience-only re-remember below would silently reset difficulty toward the write-time
    /// judgement (8) or the neutral default, not leave the tracked value (3.5) alone.</para></summary>
    public static async Task Re_remembering_with_an_unrelated_signal_does_not_touch_the_tracked_difficulty(
        IMemoryGraphStore store, string key)
    {
        var difficultySignal = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, 8);
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a difficulty-tracked fact",
            MemoryGrade.Associative, Stability, 1, null, difficultySignal));
        // simulate what a retrievability policy would have tracked since the first write
        await store.TouchAsync("e", [new GraphTouch(id, Stability, 0, 3.5)]);

        // a NON-EMPTY bag that names something else ENTIRELY — no difficulty key at all — must not touch
        // the tracked value, unlike a judgement that DOES name difficulty (the fact above this one)
        var salienceOnly = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 2);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a difficulty-tracked fact",
            MemoryGrade.Associative, Stability, 1, null, salienceOnly));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(3.5, node.Difficulty, 9);
    }

    /// <summary>The precedence rule's second half, and the mutation guard against a blanket "keep whatever
    /// is already stored" implementation of the fact above: an explicit fresh judgement on ANY write — fresh
    /// or a re-remember — must win over whatever the retrievability policy has tracked since, or a
    /// consumer's explicit correction could never take effect. Mirrors
    /// <see cref="Re_remembering_with_fresh_signals_replaces_the_existing_bag"/>.</summary>
    public static async Task Re_remembering_with_fresh_signals_replaces_the_difficulty(
        IMemoryGraphStore store, string key)
    {
        var first = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, 8);
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a rejudged fact",
            MemoryGrade.Associative, Stability, 1, null, first));
        // the retrievability policy tracked a DIFFERENT value since the first write
        await store.TouchAsync("e", [new GraphTouch(id, Stability, 0, 2)]);

        var second = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, 4);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a rejudged fact",
            MemoryGrade.Associative, Stability, 1, null, second));

        var node = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal(4, node.Difficulty, 9);
    }

    /// <summary>The one moment difficulty changes without an explicit fresh judgement: a touch overwrites it
    /// with whatever the retrievability policy computed THIS reinforcement — the exact parallel
    /// <see cref="Touch_records_reinforcement"/> pins for <see cref="GraphNode.Stability"/> and
    /// <see cref="Touch_updates_the_retrievability_provenance"/> pins for provenance.</summary>
    public static async Task Touch_updates_difficulty(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "reinforced"));
        await Crowd(store, "e", key, 3);

        await store.TouchAsync("e", [new GraphTouch(id, 10.5, 0, 6.25)]);

        var node = await store.GetAsync("e", id);
        Assert.NotNull(node);
        Assert.Equal(6.25, node!.Difficulty, 9);
    }

    /// <summary>Coercion is pinned as BEHAVIOUR here (the exact rule is
    /// <see cref="MemorySignals.Difficulty"/>, and every promotion calls it) — a non-finite or
    /// out-of-range signal must never reach the store as anything other than its clamped/neutral
    /// value, mirroring <see cref="Seeding_treats_a_non_finite_salience_as_the_neutral_value"/> and
    /// <see cref="Seeding_treats_a_below_neutral_salience_as_the_neutral_value"/> for salience.</summary>
    public static async Task Seeding_treats_a_non_finite_or_out_of_range_difficulty_signal_as_coerced(
        IMemoryGraphStore store, string key)
    {
        var high = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, 1e9);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "an absurdly hard note",
            MemoryGrade.Associative, Stability, 1, null, high));
        var low = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, -5);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a negative-difficulty note",
            MemoryGrade.Associative, Stability, 1, null, low));
        var broken = MemorySignals.Empty.With(MemorySignals.WellKnown.Difficulty, double.NaN);
        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a non-finite judgement",
            MemoryGrade.Associative, Stability, 1, null, broken));

        var hits = await store.SeedAsync("e", key, "s", null, 10);

        // High/low are EXPLICIT out-of-range judgements — clamped to the scale's own bounds; the neutral value
        // only answers "no information at all", never the clamp bounds.
        Assert.Equal(10, hits.Single(h => h.Content == "an absurdly hard note").Difficulty, 9);
        Assert.Equal(1, hits.Single(h => h.Content == "a negative-difficulty note").Difficulty, 9);
        // Non-finite is NOT an explicit judgement — it means no real information was supplied, so it reads
        // as the NEUTRAL value (5), not the floor (1).
        Assert.Equal(5, hits.Single(h => h.Content == "a non-finite judgement").Difficulty, 9);
    }

    public static async Task A_bigger_write_ages_more(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the entry being crowded"));
        // one write, but the age policy said it was worth 40 — the ContentSizeAgePolicy shape
        await store.UpsertAsync(Write("e", key, "one very large document", advance: 40));

        var hits = await store.SeedAsync("e", key, "s", "crowded", 10);

        Assert.Equal(40, hits.Single().Age, precision: 6);
    }

    /// <summary>The write-count primitive (design doc §5.7): <see cref="GraphNode.OrdinalAge"/> counts writes
    /// since this entry was last used, UNCONDITIONALLY — never scaled by whatever
    /// <see cref="GraphNodeWrite.Advance"/> a caller's currently-installed
    /// <see cref="Lyntai.Memory.Interference.IMemoryAgePolicy"/> happened to compute (contrast
    /// <see cref="A_bigger_write_ages_more"/>, which pins that <see cref="GraphNode.Age"/> — the OLDER,
    /// coexisting mechanism — still reads that scaled value).</summary>
    public static async Task Ordinal_age_counts_writes_since_last_use(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the entry being crowded"));
        // a big Advance must NOT inflate OrdinalAge — it is one write, regardless of what the caller's own
        // policy said this write was worth
        await store.UpsertAsync(Write("e", key, "one very large document", advance: 40));

        var hits = await store.SeedAsync("e", key, "s", "crowded", 10);

        Assert.Equal(1, hits.Single().OrdinalAge, precision: 6);
    }

    /// <summary>The content-volume primitive (design doc §5.7): <see cref="GraphNode.VolumeAge"/> counts
    /// characters written to the engine since this entry was last used, unconditionally — what
    /// <see cref="Lyntai.Memory.Interference.ContentSizeAgePolicy"/> projects its own age from.</summary>
    public static async Task Volume_age_counts_characters_written_since_last_use(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "the entry being crowded"));
        const string document = "a document of a known, exact length";
        await store.UpsertAsync(Write("e", key, document));

        var hits = await store.SeedAsync("e", key, "s", "crowded", 10);

        Assert.Equal(document.Length, hits.Single().VolumeAge, precision: 6);
    }

    /// <summary>The real-time primitive (design doc §5.7): <see cref="GraphNode.ElapsedAge"/> is a REAL,
    /// controllable quantity — not merely "0 unless untouched". Requires the store to be
    /// built over a controllable clock (see <paramref name="advance"/>), matching
    /// <c>MemoryStoreContract</c>'s own TTL facts.
    /// <para><b>Mutation target.</b> A store that returns a constant (or mishandles a timestamp's offset on
    /// round-trip) would report <c>0</c> here, not <c>3</c> — every other fact touching
    /// <see cref="GraphNode.ElapsedAge"/> in this file compares it against zero or against itself, so this is
    /// the one that can actually fail on that class of bug.</para></summary>
    public static async Task Elapsed_age_advances_by_real_time_between_writes(
        IMemoryGraphStore store, string key, Action<TimeSpan> advance)
    {
        await store.UpsertAsync(Write("e", key, "the entry being aged"));
        advance(TimeSpan.FromDays(3));
        await store.UpsertAsync(Write("e", key, "a later write"));

        var hits = await store.SeedAsync("e", key, "s", "aged", 10);

        Assert.Equal(3, hits.Single().ElapsedAge, precision: 6);
    }

    /// <summary>The STRENGTH-side twin of <see cref="Elapsed_age_advances_by_real_time_between_writes"/>.
    /// <para><b>Why it is needed.</b> Assertions of <c>&gt;= 0</c> on <see cref="GraphNode.StrengthElapsedAge"/>
    /// and <see cref="GraphNeighbour.EdgeElapsedAge"/>, plus one that positively REQUIRES <c>0</c> for an
    /// unconnected node, are all satisfied by a store hard-coding <c>0</c> for both — the "a guard that
    /// cannot observe the thing it guards" trap.</para>
    /// <para><b>The consequence, which is why this is a contract fact and not a per-backend test.</b>
    /// <c>GraphMemoryEngine</c> projects these through whichever age policy is installed, and
    /// <c>ElapsedAgePolicy</c> is shipped. Under it, a constant zero means every edge reads as freshly
    /// strengthened forever: <c>GraphMemoryOptions.EdgeHalfLife</c> decays nothing and a connection boost
    /// never fades.</para></summary>
    public static async Task Strength_elapsed_age_advances_by_real_time_between_strengthenings(
        IMemoryGraphStore store, string key, Action<TimeSpan> advance)
    {
        var a = await store.UpsertAsync(Write("e", key, "the connected entry being aged"));
        var b = await store.UpsertAsync(Write("e", key, "its neighbour across the edge"));
        await store.LinkAsync("e", a, b, null, 1, symmetric: true);

        advance(TimeSpan.FromDays(3));
        // a later, UNRELATED write moves the clock's reference without touching the edge
        await store.UpsertAsync(Write("e", key, "a later unrelated write"));

        var node = await store.GetAsync("e", a);
        Assert.NotNull(node);
        Assert.Equal(3, node!.StrengthElapsedAge, precision: 6);

        var neighbours = await store.NeighboursAsync("e", key, [a], 10);
        Assert.Equal(3, neighbours.Single().EdgeElapsedAge, precision: 6);
    }

    /// <summary>A quiet engine must not age on ANY of the three primitives — the reason the totals are per
    /// engine, mirroring <see cref="A_busy_engine_does_not_age_a_quiet_ones_memories"/> for
    /// <see cref="GraphNode.Age"/>.</summary>
    public static async Task A_quiet_engine_does_not_age_on_any_of_the_three_primitives(
        IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("quiet", key, "a fact nobody disturbs"));
        await Crowd(store, "busy", key, 3);

        var hits = await store.SeedAsync("quiet", key, "s", null, 10);

        Assert.Single(hits);
        Assert.Equal(0, hits[0].OrdinalAge, precision: 6);
        Assert.Equal(0, hits[0].VolumeAge, precision: 6);
        Assert.Equal(0, hits[0].ElapsedAge, precision: 6);
    }

    public static async Task Touch_records_reinforcement(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "reinforced"));
        await Crowd(store, "e", key, 3);

        await store.TouchAsync("e", [new GraphTouch(id, 10.5)]);

        var node = await store.GetAsync("e", id);
        Assert.NotNull(node);
        Assert.Equal(10.5, node!.Stability, precision: 6);
        Assert.Equal(1, node.RecallCount);
        Assert.Equal(0, node.Age); // a touch stamps the CURRENT position, so the entry is fresh again
    }

    /// <summary>Recall must not age anything: a read-only agent never forgets by reading.</summary>
    public static async Task A_touch_does_not_advance_the_position(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "the touched one"));
        var other = await store.UpsertAsync(Write("e", key, "the untouched one"));

        var before = (await store.GetAsync("e", other))!.Age;
        await store.TouchAsync("e", [new GraphTouch(id, 10)]);
        var after = (await store.GetAsync("e", other))!.Age;

        Assert.Equal(before, after);
    }

    /// <summary>A touch resets a node's age on every scale AT ONCE — the same "stamp the CURRENT position"
    /// contract <see cref="Touch_records_reinforcement"/> pins for <see cref="GraphNode.Age"/>, now covering
    /// the three coexisting primitives too.</summary>
    public static async Task Touch_resets_all_three_primitives_together_with_the_legacy_position(
        IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "reinforced"));
        await Crowd(store, "e", key, 3);

        await store.TouchAsync("e", [new GraphTouch(id, 10.5)]);

        var node = await store.GetAsync("e", id);
        Assert.NotNull(node);
        Assert.Equal(0, node!.OrdinalAge, precision: 6);
        Assert.Equal(0, node.VolumeAge, precision: 6);
        Assert.Equal(0, node.ElapsedAge, precision: 6);
    }

    /// <summary>The other half of <see cref="A_touch_does_not_advance_the_position"/>: a recall must not age
    /// an UNTOUCHED node on any of the three primitives either, not only on the legacy position.</summary>
    public static async Task A_touch_does_not_advance_any_of_the_three_primitives(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "the touched one"));
        var other = await store.UpsertAsync(Write("e", key, "the untouched one"));

        var before = await store.GetAsync("e", other);
        await store.TouchAsync("e", [new GraphTouch(id, 10)]);
        var after = await store.GetAsync("e", other);

        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.Equal(before!.OrdinalAge, after!.OrdinalAge, precision: 6);
        Assert.Equal(before.VolumeAge, after.VolumeAge, precision: 6);
        Assert.Equal(before.ElapsedAge, after.ElapsedAge, precision: 6);
    }

    public static async Task Linked_nodes_are_reachable_as_neighbours(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, null, 1, symmetric: true);

        var neighbours = await store.NeighboursAsync("e", key, [a], 10);

        Assert.Single(neighbours);
        Assert.Equal(b, neighbours[0].Node.Id);
    }

    public static async Task Linking_the_same_pair_again_strengthens_it(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, null, 1, symmetric: false);
        await store.LinkAsync("e", a, b, null, 1, symmetric: false);

        var neighbours = await store.NeighboursAsync("e", key, [a], 10);

        Assert.Single(neighbours); // one edge, not two
        Assert.Equal(2, neighbours[0].EdgeWeight, precision: 6);
    }

    public static async Task Two_kinds_between_one_pair_come_back_as_two_rows(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, "k1", 1, symmetric: false);
        await store.LinkAsync("e", a, b, "k2", 3, symmetric: false);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 10));

        Assert.Equal([("k1", 1.0, a, b), ("k2", 3.0, a, b)],
            rows.Select(r => (r.Kind, r.EdgeWeight, r.From, r.Node.Id)).OrderBy(r => r.Kind, StringComparer.Ordinal));
    }

    public static async Task A_kind_filter_returns_only_those_kinds(IMemoryGraphStore store, string key)
    {
        var (a, _) = await TwoKindsAsync(store, key);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 10) { IncludedKinds = ["k1"] });

        Assert.Equal(["k1"], rows.Select(r => r.Kind));
    }

    public static async Task An_excluded_kind_is_never_returned(IMemoryGraphStore store, string key)
    {
        var (a, _) = await TwoKindsAsync(store, key);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 10) { ExcludedKinds = ["k2"] });

        Assert.Equal(["k1"], rows.Select(r => r.Kind));
    }

    private static async Task<(long A, long B)> TwoKindsAsync(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, "k1", 1, symmetric: false);
        await store.LinkAsync("e", a, b, "k2", 1, symmetric: false);
        return (a, b);
    }

    /// <summary>The cut is per kind, so the kind with more edges cannot fill it: what the walk reaches by a rarer
    /// kind is never crowded out before the engine sees it.</summary>
    public static async Task The_limit_applies_per_kind(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "hub"));
        for (var i = 0; i < 5; i++)
            await store.LinkAsync("e", a, await store.UpsertAsync(Write("e", key, $"many {i}")), "many", 1, symmetric: false);
        await store.LinkAsync("e", a, await store.UpsertAsync(Write("e", key, "the one")), "one", 1, symmetric: false);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 2));

        Assert.Equal(2, rows.Count(r => r.Kind == "many"));
        Assert.Equal(1, rows.Count(r => r.Kind == "one"));
    }

    /// <summary>The per-kind cut cannot grow without bound when a node carries many free kinds: the total cap keeps
    /// the heaviest edges.</summary>
    public static async Task The_total_cap_keeps_the_heaviest(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "hub"));
        for (var i = 1; i <= 20; i++)
            await store.LinkAsync("e", a, await store.UpsertAsync(Write("e", key, $"leaf {i}")), $"kind{i}", i, symmetric: false);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 10) { MaxNeighbours = 5 });

        Assert.Equal([20.0, 19, 18, 17, 16], rows.Select(r => r.EdgeWeight));
    }

    public static async Task A_neighbour_reports_the_entry_it_was_reached_from(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        var c = await store.UpsertAsync(Write("e", key, "gamma"));
        await store.LinkAsync("e", a, b, "k", 1, symmetric: false);
        await store.LinkAsync("e", c, b, "k", 2, symmetric: false);

        var row = Assert.Single(await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a, c], 10)));

        Assert.Equal((b, c, 2.0), (row.Node.Id, row.From, row.EdgeWeight));
    }

    /// <summary>The walk stays inside the task: an edge a raw store link carried across tasks is never followed, and
    /// the node across it costs the per-kind cut nothing.</summary>
    public static async Task Neighbours_never_cross_a_task_key(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var across = await store.UpsertAsync(Write("e", key + "-other", "beta"));
        var inside = await store.UpsertAsync(Write("e", key, "gamma"));
        await store.LinkAsync("e", a, across, "k", 5, symmetric: false);
        await store.LinkAsync("e", a, inside, "k", 1, symmetric: false);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 1));

        Assert.Equal([inside], rows.Select(r => r.Node.Id));
    }

    public static async Task Removing_edges_by_kind_leaves_the_other_kinds(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        var c = await store.UpsertAsync(Write("e", key, "gamma"));
        await store.LinkAsync("e", a, b, "k1", 1, symmetric: false);
        await store.LinkAsync("e", a, b, "k2", 1, symmetric: false);
        await store.LinkAsync("e", a, c, "k1", 1, symmetric: true);

        var removed = await store.RemoveEdgesAsync("e", key, null, ["k1"]);

        Assert.Equal(3, removed);   // a→b, a→c and c→a
        Assert.Equal([("k2", b)], (await store.NeighboursAsync("e", key, [a, c], 10)).Select(r => (r.Kind, r.Node.Id)));
    }

    public static async Task Removing_edges_never_crosses_a_task(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        var x = await store.UpsertAsync(Write("e", key + "-other", "alpha"));
        var y = await store.UpsertAsync(Write("e", key + "-other", "beta"));
        await store.LinkAsync("e", a, b, "k", 1, symmetric: false);
        await store.LinkAsync("e", x, y, "k", 1, symmetric: false);

        Assert.Equal(1, await store.RemoveEdgesAsync("e", key, null, ["k"]));
        Assert.Equal([y], (await store.NeighboursAsync("e", key + "-other", [x], 10)).Select(r => r.Node.Id));
    }

    public static async Task The_preceding_entry_is_the_highest_id_below_in_scope(IMemoryGraphStore store, string key)
    {
        var first = await store.UpsertAsync(Write("e", key, "first"));
        await store.UpsertAsync(new GraphNodeWrite("e", key, "other", "elsewhere", "elsewhere", MemoryGrade.Associative, Stability, 1, null));
        var third = await store.UpsertAsync(Write("e", key, "third"));
        var fourth = await store.UpsertAsync(Write("e", key, "fourth"));

        Assert.Equal(third, (await store.PrecedingAsync("e", key, new GraphPrecedingRequest(fourth) { Scope = "s" }))?.Id);
        Assert.Equal(first, (await store.PrecedingAsync("e", key, new GraphPrecedingRequest(third) { Scope = "s" }))?.Id);
        Assert.Null(await store.PrecedingAsync("e", key, new GraphPrecedingRequest(first) { Scope = "s" }));
        Assert.Null(await store.PrecedingAsync("e", key + "-other", new GraphPrecedingRequest(fourth)));
    }

    public static async Task The_preceding_entry_by_metadata_skips_other_values(IMemoryGraphStore store, string key)
    {
        var (a1, b1, a2, b2) = (await Threaded(store, key, "a1", "a"), await Threaded(store, key, "b1", "b"),
            await Threaded(store, key, "a2", "a"), await Threaded(store, key, "b2", "b"));

        Assert.Equal(b1, (await store.PrecedingAsync("e", key, Thread(b2, "b")))?.Id);
        Assert.Equal(a1, (await store.PrecedingAsync("e", key, Thread(a2, "a")))?.Id);
        Assert.Null(await store.PrecedingAsync("e", key, Thread(a1, "a")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.PrecedingAsync("e", key, new GraphPrecedingRequest(b2) { MetadataKey = "thread" }));
    }

    /// <summary>The side index follows the entry: a refresh that moves an entry to another thread takes it out of the
    /// first thread's order and into the second's.</summary>
    public static async Task A_refreshed_metadata_value_moves_the_entry_between_threads(IMemoryGraphStore store, string key)
    {
        var x = await Threaded(store, key, "x", "a");
        var y = await Threaded(store, key, "y", "b");
        var z = await Threaded(store, key, "z", "a");

        Assert.Equal(x, await Threaded(store, key, "x", "b"));   // the same content: a refresh of the same entry

        Assert.Null(await store.PrecedingAsync("e", key, Thread(z, "a")));
        Assert.Equal(x, (await store.PrecedingAsync("e", key, Thread(y, "b")))?.Id);
    }

    private static Task<long> Threaded(IMemoryGraphStore store, string key, string content, string thread) =>
        store.UpsertAsync(new GraphNodeWrite("e", key, "s", content, content, MemoryGrade.Associative, Stability, 1,
            new Dictionary<string, string> { ["thread"] = thread }));

    private static GraphPrecedingRequest Thread(long before, string value) =>
        new(before) { MetadataKey = "thread", MetadataValue = value };

    /// <summary>A neighbour row says how many edges of its own kind leave the entry it reached, so a walk can tell an entry
    /// close to everything from one close to its source, kind by kind.</summary>
    public static async Task A_neighbour_row_counts_the_reached_entrys_edges_of_its_kind(IMemoryGraphStore store, string key)
    {
        var hub = await store.UpsertAsync(Write("e", key, "hub"));
        var x = await store.UpsertAsync(Write("e", key, "reached"));
        var others = new List<long>();
        for (var i = 0; i < 3; i++) others.Add(await store.UpsertAsync(Write("e", key, $"other {i}")));
        await store.LinkAsync("e", hub, x, "k", 1, symmetric: false);
        await store.LinkAsync("e", hub, x, "j", 1, symmetric: false);
        foreach (var other in others) await store.LinkAsync("e", x, other, "k", 1, symmetric: false);
        await store.LinkAsync("e", x, others[0], "j", 1, symmetric: false);

        var rows = await store.NeighboursAsync("e", key, new GraphNeighbourRequest([hub], 10));

        Assert.Equal(3, rows.Single(r => r.Kind == "k").KindDegree);
        Assert.Equal(1, rows.Single(r => r.Kind == "j").KindDegree);
    }

    public static async Task The_untyped_kind_reads_as_empty(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, null, 1, symmetric: false);

        Assert.Equal("", Assert.Single(await store.NeighboursAsync("e", key, new GraphNeighbourRequest([a], 10))).Kind);
    }

    /// <summary>The batched path must be indistinguishable from the loop it replaces. A store that overrides
    /// <see cref="IMemoryGraphStore.LinkManyAsync"/> for speed is the whole reason this exists — the default
    /// body IS the loop, so on InMemory this is a tautology and on the two relational stores it is the
    /// regression guard for their own SQL.</summary>
    public static async Task Linking_many_writes_what_linking_one_at_a_time_would(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        var c = await store.UpsertAsync(Write("e", key, "gamma"));

        await store.LinkManyAsync("e", [
            new GraphEdgeWrite(a, b, null, 1, Symmetric: true),
            new GraphEdgeWrite(a, c, null, 1, Symmetric: true),
            new GraphEdgeWrite(b, c, null, 1, Symmetric: true),
            new GraphEdgeWrite(a, a, null, 1, Symmetric: true),   // self-edge: dropped, never stored
            new GraphEdgeWrite(a, b, null, 1, Symmetric: true),   // duplicate: additive, exactly as LinkAsync
        ]);

        var neighbours = await store.NeighboursAsync("e", key, [a], 10);

        Assert.Equal(2, neighbours.Count);                       // b and c, and no self-edge
        Assert.Equal(2, neighbours.Single(n => n.Node.Id == b).EdgeWeight, precision: 6);
        Assert.Equal(1, neighbours.Single(n => n.Node.Id == c).EdgeWeight, precision: 6);
        Assert.Contains(await store.NeighboursAsync("e", key, [b], 10), n => n.Node.Id == a);  // symmetric
    }

    /// <summary>The combined write-back must be indistinguishable from the three calls it replaces — the
    /// same argument as <see cref="Linking_many_writes_what_linking_one_at_a_time_would"/> one level up. A
    /// store that overrides <see cref="IMemoryGraphStore.WriteBackAsync"/> to share one connection is the
    /// whole reason this exists; the default body IS the three calls, so on InMemory it is a tautology and
    /// on the two relational stores it is the regression guard for their own SQL.
    /// <para>It pins the ORDER too, which is contract rather than convenience: the review log goes LAST, so
    /// a store that reordered it would let a broken log cost the touch and the edges.</para></summary>
    public static async Task Writing_back_writes_what_the_three_separate_calls_would(
        IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await Crowd(store, "e", key, 3);   // so the touch has an age to reset

        await store.WriteBackAsync("e", new GraphWriteBack(
            [new GraphTouch(a, 10.5, 0x2, 6.25)],
            [new GraphEdgeWrite(a, b, null, 1, Symmetric: true)],
            [new MemoryReviewWrite(a, Guid.NewGuid(), PreAge: 3, PreStability: Stability, PreDifficulty: 5,
                PreStrength: 0, PreStrengthAge: 0, ReviewGrade: 3, PostStability: 10.5, PostDifficulty: 6.25)],
            ReviewLogCap: 100));

        // the touch, asserted exactly as Touch_records_reinforcement and its two siblings do
        var node = await store.GetAsync("e", a);
        Assert.NotNull(node);
        Assert.Equal(10.5, node!.Stability, precision: 6);
        Assert.Equal(6.25, node.Difficulty, precision: 6);
        Assert.Equal(0x2, node.ProvenanceRetrievability);
        Assert.Equal(1, node.RecallCount);
        Assert.Equal(0, node.Age);

        // the edge, symmetric exactly as LinkManyAsync writes it
        Assert.Contains(await store.NeighboursAsync("e", key, [a], 10), n => n.Node.Id == b);
        Assert.Contains(await store.NeighboursAsync("e", key, [b], 10), n => n.Node.Id == a);

        // and the log. Filtered by node rather than asserted as the engine's whole log: the review table is
        // keyed by ENGINE, and Postgres runs every fact against ONE database where SQLite gets a fresh one
        // per case — so "the only row" is true on two backends and not on the third.
        var review = Assert.Single(await store.ReviewsAsync("e"), r => r.NodeId == a);
        Assert.Equal(3, review.ReviewGrade);
    }

    /// <summary>Every part is optional, and an empty one is skipped rather than written as a no-op — the
    /// engine turns each of its own switches off by handing an EMPTY part, so a store that treated an empty
    /// touch list as "touch nothing, but still stamp" would reset an age the caller asked to hold still.
    /// <para>Reviews-only is the interesting arm on a relational store: it is the one shape that needs no
    /// position read at all.</para></summary>
    public static async Task Writing_back_skips_the_parts_that_are_empty(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "untouched"));
        await Crowd(store, "e", key, 3);
        var before = await store.GetAsync("e", id);

        await store.WriteBackAsync("e", new GraphWriteBack([], [],
            [new MemoryReviewWrite(id, Guid.NewGuid(), PreAge: 3, PreStability: Stability, PreDifficulty: 5,
                PreStrength: 0, PreStrengthAge: 0, ReviewGrade: null, PostStability: Stability, PostDifficulty: 5)],
            ReviewLogCap: 100));

        var after = await store.GetAsync("e", id);
        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.Equal(before!.Age, after!.Age, precision: 6);        // no touch: the age was NOT reset
        Assert.Equal(0, after.RecallCount);
        Assert.Equal(0, after.Degree);                              // no edges
        // the log part DID run — filtered by node for the reason the fact above records
        Assert.Single(await store.ReviewsAsync("e"), r => r.NodeId == id);

        // and the empty-everything case reaches the store without writing anything
        await store.WriteBackAsync("e", new GraphWriteBack([], [], [], ReviewLogCap: 100));
        Assert.Single(await store.ReviewsAsync("e"), r => r.NodeId == id);
    }

    public static async Task An_edge_ages_as_the_memory_moves_on(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, null, 1, symmetric: true);
        await Crowd(store, "e", key, 12);

        var neighbours = await store.NeighboursAsync("e", key, [a], 10);

        Assert.Equal(12, neighbours[0].EdgeAge, precision: 6);
    }

    public static async Task Degree_counts_connections(IMemoryGraphStore store, string key)
    {
        var hub = await store.UpsertAsync(Write("e", key, "hub"));
        foreach (var spoke in new[] { "one", "two", "three" })
        {
            var id = await store.UpsertAsync(Write("e", key, spoke));
            await store.LinkAsync("e", hub, id, null, 1, symmetric: true);
        }

        var node = await store.GetAsync("e", hub);

        Assert.Equal(3, node!.Degree);
    }

    /// <summary>An edge written as not connecting is walked but says nothing about how connected its source is: no
    /// degree, no strength, no strength age — so an edge every entry has, such as one to the entry written before it,
    /// slows nobody's forgetting.</summary>
    public static async Task An_edge_that_does_not_connect_adds_no_degree_or_strength(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkManyAsync("e", [new GraphEdgeWrite(a, b, "seq", 1) { Connects = false }]);

        var node = await store.GetAsync("e", a);

        Assert.Equal((0, 0.0), (node!.Degree, node.Strength));
        Assert.Equal(b, Assert.Single(await store.NeighboursAsync("e", key, [a], 10)).Node.Id);
    }

    /// <summary>A non-accumulating edge written again keeps its weight and restamps its marks: a write repeated says
    /// nothing new about how strongly two entries belong together.</summary>
    public static async Task A_non_accumulating_edge_written_twice_keeps_its_weight(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkManyAsync("e", [new GraphEdgeWrite(a, b, "k", 1) { Accumulate = false }]);
        await Crowd(store, "e", key, 3);
        await store.LinkManyAsync("e", [new GraphEdgeWrite(a, b, "k", 1) { Accumulate = false }]);

        var edge = Assert.Single(await store.NeighboursAsync("e", key, [a], 10));

        Assert.Equal((1.0, 0.0), (edge.EdgeWeight, edge.EdgeOrdinalAge));
    }

    public static async Task A_portable_link_carries_whether_it_connects(IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        var a = await store.UpsertAsync(Write("port-c", key, "alpha"));
        var b = await store.UpsertAsync(Write("port-c", key, "beta"));
        await store.LinkManyAsync("port-c", [new GraphEdgeWrite(a, b, "seq", 1) { Connects = false }]);

        var exported = await portable.ExportAsync("port-c", key, "s");
        var results = await portable.ImportNodesAsync("port-c-to", key, [.. exported.Nodes.Select(n => Carried(n, exported.Subjects))]);
        var map = exported.Nodes.Select((n, i) => (n.Id, results[i].Id)).ToDictionary(p => p.Item1, p => p.Item2);
        await portable.ImportLinksAsync("port-c-to", [.. exported.Links.Select(l => l with { From = map[l.From], To = map[l.To] })]);

        Assert.False(Assert.Single(exported.Links).Connects);
        Assert.Equal(0, (await store.GetAsync("port-c-to", map[a]))!.Degree);
    }

    public static async Task A_node_reports_its_connection_strength_and_freshness(
        IMemoryGraphStore store, string key)
    {
        var hub = await store.UpsertAsync(Write("e", key, "hub"));
        var one = await store.UpsertAsync(Write("e", key, "one"));
        var two = await store.UpsertAsync(Write("e", key, "two"));
        await store.LinkAsync("e", hub, one, null, 3, symmetric: false);
        await Crowd(store, "e", key, 5);
        await store.LinkAsync("e", hub, two, null, 2, symmetric: false);
        await Crowd(store, "e", key, 2);

        var node = await store.GetAsync("e", hub);

        // raw sum, and staleness measured from the MOST RECENT strengthening — the store applies no curve
        Assert.Equal(5, node!.Strength, precision: 6);
        Assert.Equal(2, node.StrengthAge, precision: 6);
    }

    /// <summary>The strength-side age primitives (design doc §5.7): a node reports how long
    /// since its freshest edge was strengthened on ALL THREE policy-independent scales, not only on the
    /// store's own <c>Advance</c>-driven position — the exact counterpart of
    /// <c>OrdinalAge</c>/<c>VolumeAge</c>/<c>ElapsedAge</c> for the encoding side.
    /// <para>The crowding writes below carry <c>advance: 40</c> precisely so the four scales cannot be
    /// confused for one another: three writes move the POSITION by 120 and the ORDINAL by 3. A backend that
    /// reports the position accumulator for the ordinal primitive reads 120 where 3 is correct, so this fact
    /// fails rather than passing by coincidence.</para></summary>
    public static async Task A_node_reports_its_connection_freshness_on_every_age_scale(
        IMemoryGraphStore store, string key)
    {
        var hub = await store.UpsertAsync(Write("e", key, "hub"));
        var one = await store.UpsertAsync(Write("e", key, "one"));
        await store.LinkAsync("e", hub, one, null, 3, symmetric: false);

        // three writes, each declaring itself worth 40 positions — the two scales diverge by construction
        var chars = 0;
        for (var i = 0; i < 3; i++)
        {
            var content = $"crowding write number {i}";
            chars += content.Length;
            await store.UpsertAsync(new GraphNodeWrite("e", key, "filler", content, content,
                MemoryGrade.Associative, Stability, 40, null));
        }

        var node = await store.GetAsync("e", hub);
        Assert.NotNull(node);

        Assert.Equal(120, node!.StrengthAge, precision: 6);         // the Advance-driven accumulator
        Assert.Equal(3, node.StrengthOrdinalAge, precision: 6);      // one per write, whatever Advance said
        Assert.Equal(chars, node.StrengthVolumeAge, precision: 6);   // the crowding content's own length
        Assert.True(node.StrengthElapsedAge >= 0);                   // wall-clock, so only its sign is fixed
    }

    /// <summary>A NEIGHBOUR reports the connecting edge's own age on all three policy-independent scales too,
    /// not only on the store's <c>Advance</c>-driven position.
    /// <para>Same <c>advance: 40</c> construction as the node-side fact above, and for the same reason: three
    /// writes move the POSITION by 120 and the ORDINAL by 3, so a backend reporting the accumulator for the
    /// ordinal primitive reads 120 where 3 is correct.</para></summary>
    public static async Task A_neighbour_reports_its_edge_age_on_every_scale(IMemoryGraphStore store, string key)
    {
        var hub = await store.UpsertAsync(Write("e", key, "hub"));
        var spoke = await store.UpsertAsync(Write("e", key, "spoke"));
        await store.LinkAsync("e", hub, spoke, null, 3, symmetric: false);

        var chars = 0;
        for (var i = 0; i < 3; i++)
        {
            var content = $"crowding write number {i}";
            chars += content.Length;
            await store.UpsertAsync(new GraphNodeWrite("e", key, "filler", content, content,
                MemoryGrade.Associative, Stability, 40, null));
        }

        var neighbour = Assert.Single(await store.NeighboursAsync("e", key, [hub], 10));

        Assert.Equal(120, neighbour.EdgeAge, precision: 6);          // the Advance-driven accumulator
        Assert.Equal(3, neighbour.EdgeOrdinalAge, precision: 6);      // one per write, whatever Advance said
        Assert.Equal(chars, neighbour.EdgeVolumeAge, precision: 6);   // the crowding content's own length
        Assert.True(neighbour.EdgeElapsedAge >= 0);                   // wall-clock, so only its sign is fixed
    }

    /// <summary>An unconnected node has no strength and nothing to measure connection freshness FROM, so
    /// every strength scale reads zero — including the three primitives, whose SQL <c>MAX</c> over no rows is
    /// NULL and must not surface as one.</summary>
    public static async Task An_unconnected_node_reports_no_connection_freshness(
        IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "alone"));
        await Crowd(store, "e", key, 3);

        var node = await store.GetAsync("e", id);
        Assert.NotNull(node);

        Assert.Equal(0, node!.Strength);
        Assert.Equal(0, node.StrengthAge, precision: 6);
        Assert.Equal(0, node.StrengthOrdinalAge, precision: 6);
        Assert.Equal(0, node.StrengthVolumeAge, precision: 6);
        Assert.Equal(0, node.StrengthElapsedAge, precision: 6);
    }

    public static async Task Prune_removes_only_what_it_is_told_to(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "faded note"));
        await store.UpsertAsync(Write("e", key, "exact note", MemoryGrade.Authoritative));
        await Crowd(store, "e", key, 40);

        var removed = await store.PruneAsync("e", key, "s", 4.32, null);

        Assert.Equal(1, removed); // the authoritative one is never eligible
        Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
    }

    /// <summary><b>An entry that states an end is history: a prune leaves it, and a touch does not keep it alive.</b>
    /// Superseded, bounded by a <c>ValidTo</c> and ended with a reason are one rule, on every backend; only the entries
    /// that state nothing are removed at a cutoff every age passes.</summary>
    public static async Task An_entry_that_states_an_end_is_neither_pruned_nor_touched(IMemoryGraphStore store, string key)
    {
        var temporal = Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-prune";
        var superseded = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var next = await store.UpsertAsync(Write(engine, key, "lives in Berlin") with { ValidFrom = Mar });
        var bounded = await store.UpsertAsync(Write(engine, key, "worked at the bank") with { ValidFrom = Jan, ValidTo = Mar });
        var ended = await store.UpsertAsync(Write(engine, key, "owns a bicycle"));
        var ordinary = await store.UpsertAsync(Write(engine, key, "likes tea"));
        await temporal.SupersedeAsync(engine, [new GraphSupersession(superseded, next, Mar)]);
        await endable.EndAsync(engine, new GraphEnd(ended, "sold it", Mar));
        await Crowd(store, engine, key, 3);
        var before = new Dictionary<long, GraphNode>();
        foreach (var id in new[] { superseded, bounded, ended, ordinary }) before[id] = (await store.GetAsync(engine, id))!;

        await store.TouchAsync(engine, [.. before.Keys.Select(id => new GraphTouch(id, 99, 0, 5))]);

        foreach (var id in new[] { superseded, bounded, ended })
        {
            var held = (await store.GetAsync(engine, id))!;
            Assert.Equal((before[id].RecallCount, before[id].Stability, before[id].Age), (held.RecallCount, held.Stability, held.Age));
        }
        var touched = (await store.GetAsync(engine, ordinary))!;
        Assert.Equal(before[ordinary].RecallCount + 1, touched.RecallCount);   // the control: a touch does reach an entry that states nothing

        var removed = await store.PruneAsync(engine, key, "s", -1, null);   // any age at all qualifies

        Assert.Equal(2, removed);   // the ordinary entry and the successor, which states no end of its own
        var left = (await store.SeedAsync(engine, key, "s", null, 10)).Select(n => n.Id).Order().ToArray();
        Assert.Equal(new[] { superseded, bounded, ended }.Order().ToArray(), left);
    }

    /// <summary>Ordinals need only be MONOTONE, not dense: a deletion must leave a harmless gap, never force
    /// a renumbering. <see cref="GraphNode.OrdinalAge"/> is not "how many rows currently exist after me" — it
    /// is "how many writes have happened since me", and the two diverge the moment a row in between is gone.
    /// <para><b>Mutation target.</b> An implementation that derived <c>OrdinalAge</c> by counting SURVIVING
    /// rows (e.g. <c>COUNT(*) WHERE created_at &gt; mine</c>) instead of reading a per-engine counter would
    /// report 1 here (only "after" survives), not 6 — this fact is what catches that shortcut.</para></summary>
    public static async Task Ordinals_are_monotone_but_not_dense_after_a_prune(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "anchor", MemoryGrade.Authoritative)); // never eligible
        // 5 associative writes IN THE SAME SCOPE as anchor and the prune below — Crowd() writes to a
        // DIFFERENT scope ("filler") specifically so it does not compete with "s", which is exactly wrong
        // here: this fact needs rows PruneAsync's own scope filter can actually reach
        for (var i = 0; i < 5; i++) await store.UpsertAsync(Write("e", key, $"doomed {i}"));

        var removed = await store.PruneAsync("e", key, "s", -1, null); // any age at all, even zero, qualifies
        Assert.Equal(5, removed);

        await store.UpsertAsync(Write("e", key, "after"));

        var anchor = (await store.SeedAsync("e", key, "s", "anchor", 10)).Single();
        // 6 writes happened after "anchor" (5 doomed + "after"), even though 5 of those rows are gone
        Assert.Equal(6, anchor.OrdinalAge, precision: 6);
    }

    /// <summary>The precise counterpart to <see cref="Prune_removes_only_what_it_is_told_to"/> — a caller
    /// (<c>GraphMemoryEngine.PruneAsync</c>, once ANY Derivable age policy is registered) that has already
    /// decided WHICH ids to remove, rather than
    /// asking the store to decide by ratio.</summary>
    public static async Task DeleteAsync_removes_exactly_the_given_ids(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        await store.UpsertAsync(Write("e", key, "beta"));
        var c = await store.UpsertAsync(Write("e", key, "gamma"));

        var removed = await store.DeleteAsync("e", [a, c]);

        Assert.Equal(2, removed);
        var survivor = Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
        Assert.Equal("beta", survivor.Content);
    }

    /// <summary>A prune of a large scope hands the store every doomed id at once; a store that sends one bound
    /// parameter per id fails past the engine's limit (32,766 on SQLite).</summary>
    public static async Task DeleteAsync_takes_a_list_past_the_engines_parameter_limit(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.UpsertAsync(Write("e", key, "gamma"));
        var ids = new List<long> { a, b };
        ids.AddRange(Enumerable.Range(1, 33_000).Select(i => 1_000_000_000L + i));

        var removed = await store.DeleteAsync("e", ids);

        Assert.Equal(2, removed);
        Assert.Equal("gamma", Assert.Single(await store.SeedAsync("e", key, "s", null, 10)).Content);
    }

    /// <summary>The two reads that take a page of ids, past the engine's parameter limit.</summary>
    public static async Task Reads_of_an_id_list_past_the_engines_parameter_limit_answer(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, "cites", 1, symmetric: false);
        List<long> padded(long first) =>
            [first, .. Enumerable.Range(1, 33_000).Select(i => 1_000_000_000L + i)];

        var neighbours = await store.NeighboursAsync("e", key, padded(a), 10);
        Assert.Equal([b], neighbours.Select(n => n.Node.Id));

        if (store is not ITypedLinkMemoryGraphStore typed) return;
        var links = await typed.LinksAmongAsync("e", key, [a, b, .. padded(a).Skip(1)], ["cites"]);
        var link = Assert.Single(links);
        Assert.Equal((a, b), (link.From, link.To));
    }

    public static async Task DeleteAsync_takes_edges_with_the_nodes(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        await store.LinkAsync("e", a, b, null, 1, symmetric: true);

        await store.DeleteAsync("e", [a]);

        var node = await store.GetAsync("e", b);
        Assert.NotNull(node);
        Assert.Equal(0, node!.Degree); // the edge to/from the deleted node did not survive as a dangling row
    }

    /// <summary>Scoped to the named engine, the same as every other member here — an id read from a
    /// DIFFERENT engine must not be removable through this one.</summary>
    public static async Task DeleteAsync_is_scoped_to_the_named_engine(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "mine"));

        var removed = await store.DeleteAsync("some-other-engine", [id]);

        Assert.Equal(0, removed);
        Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
    }

    public static async Task DeleteAsync_with_no_ids_removes_nothing(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "untouched"));

        var removed = await store.DeleteAsync("e", []);

        Assert.Equal(0, removed);
        Assert.Single(await store.SeedAsync("e", key, "s", null, 10));
    }

    /// <summary><b>An id is never reissued, not even after its node is removed.</b> A <see cref="MemoryRef"/> a
    /// caller holds and the engine's similarity index are both keyed by it and outlive the removal, so a reissued
    /// number would expand another entry through an old reference, and pass the existence re-read that keeps a
    /// write racing a forget from indexing forgotten content. The HIGHEST id is deleted first because that is the
    /// one a max-plus-one allocator hands out again; an emptied scope is the other way back to a low number.</summary>
    public static async Task An_id_is_never_reissued_after_its_node_is_removed(IMemoryGraphStore store, string key)
    {
        var first = await store.UpsertAsync(Write("e", key, "the first entry"));
        var highest = await store.UpsertAsync(Write("e", key, "the second entry"));

        await store.DeleteAsync("e", [highest]);
        var afterDelete = await store.UpsertAsync(Write("e", key, "written after a delete"));
        await store.ForgetAsync("e", key, "s");
        var afterForget = await store.UpsertAsync(Write("e", key, "written after a forget"));

        Assert.DoesNotContain(afterDelete, new[] { first, highest });
        Assert.DoesNotContain(afterForget, new[] { first, highest, afterDelete });
    }

    public static async Task Forget_clears_a_scope(IMemoryGraphStore store, string key)
    {
        await store.UpsertAsync(Write("e", key, "gone"));

        await store.ForgetAsync("e", key, "s");

        Assert.Empty(await store.SeedAsync("e", key, "s", null, 10));
    }

    /// <summary>Forgetting a scope takes every edge touching it, observed from a SURVIVING node in another
    /// scope. Re-inserting the forgotten content and reading the new row's degree cannot see a dangling edge:
    /// no backend ever reuses an id, so the stale edge points at an id nothing has any more.</summary>
    public static async Task Forgetting_a_scope_takes_its_edges_with_it(IMemoryGraphStore store, string key)
    {
        var gone = await store.UpsertAsync(Write("e", key, "alpha"));
        var keep = await store.UpsertAsync(new GraphNodeWrite("e", key, "keep", "beta", "beta",
            MemoryGrade.Associative, Stability, 1, null));
        await store.LinkAsync("e", gone, keep, null, 1, symmetric: true);
        Assert.Equal(1, (await store.GetAsync("e", keep))!.Degree);   // the edge is really there first

        await store.ForgetAsync("e", key, "s");

        Assert.Equal(0, (await store.GetAsync("e", keep))!.Degree);
        Assert.Empty(await store.NeighboursAsync("e", key, [keep], 10));
    }

    public static async Task Cancellation_propagates(IMemoryGraphStore store, string key)
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SeedAsync("e", key, "s", null, 10, cts.Token));
    }

    // ---- the review log: one row per reinforcement, carrying the
    // pre-review state, the derived grade, and the post-review state. Scoped by ENGINE alone, not by
    // task/scope like every fact above, so `key` is used as the engine name itself here — that is what keeps
    // these facts isolated from each other and from the review-free facts above when several run against
    // the SAME shared store (the Postgres suite runs every contract fact against one container). ----

    /// <summary>The write/read round trip <see cref="RecordReviewsAsync_evicts_down_to_the_cap"/> and the
    /// engine-level best-effort/no-feedback proofs both build on: every field written comes back exactly,
    /// including a NULL grade, and rows come back OLDEST FIRST.
    /// <para>The review log has TWO deliberately nullable columns — <c>grade</c> here and
    /// <c>verified</c> in <see cref="Reviews_round_trip_the_verified_tri_state"/>. They are nullable for
    /// unrelated reasons and are pinned separately.</para></summary>
    public static async Task Reviews_round_trip_through_the_store(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write(key, "t", "reviewed"));
        var batch = Guid.NewGuid();
        var graded = new MemoryReviewWrite(id, batch, PreAge: 12, PreStability: 20, PreDifficulty: 3,
            PreStrength: 5, PreStrengthAge: 2, ReviewGrade: 3.5, PostStability: 22, PostDifficulty: 3.2,
            ProvenanceRetrievability: 0x2);
        var ungraded = new MemoryReviewWrite(id, batch, PreAge: 0, PreStability: 22, PreDifficulty: 3.2,
            PreStrength: 0, PreStrengthAge: 0, ReviewGrade: null, PostStability: 22, PostDifficulty: 3.2,
            ProvenanceRetrievability: 0x2);

        await store.RecordReviewsAsync(key, [graded, ungraded], cap: 100);

        var rows = await store.ReviewsAsync(key);

        Assert.Equal(2, rows.Count);
        var first = rows[0];
        Assert.Equal(id, first.NodeId);
        Assert.Equal(batch, first.BatchId);
        Assert.Equal(12, first.PreAge, 9);
        Assert.Equal(20, first.PreStability, 9);
        Assert.Equal(3, first.PreDifficulty, 9);
        Assert.Equal(5, first.PreStrength, 9);
        Assert.Equal(2, first.PreStrengthAge, 9);
        Assert.NotNull(first.ReviewGrade);
        Assert.Equal(3.5, first.ReviewGrade!.Value, 9);
        Assert.Equal(22, first.PostStability, 9);
        Assert.Equal(3.2, first.PostDifficulty, 9);
        Assert.Equal(0x2, first.ProvenanceRetrievability);
        // the second row's own null grade — the one honest way to record "no grade-driven update happened
        // this reinforcement" (see IMemoryRetrievabilityPolicy.DerivedGrade's own remarks)
        Assert.Null(rows[1].ReviewGrade);
    }

    /// <summary><b>All THREE states of <c>verified</c> survive the round trip on every backend</b> —
    /// <c>true</c> (a judge said this answered the query), <c>false</c> (a judge said it did not), and
    /// <c>null</c> (no verifier ran).
    ///
    /// <para><b>Why this needs its own contract fact rather than an engine test.</b> The three states are
    /// load-bearing and not interchangeable: <c>false</c> is the observed failure that lets the log be
    /// FITTED at all (<c>docs/DECISIONS.md</c> <b>D51</b>/<b>D59</b>), while <c>null</c> is the absence of a
    /// judgement — collapsing them turns every deployment without a verifier into a corpus of fabricated
    /// failures. And the backends do not agree on how to store a boolean: Postgres has a native
    /// <c>BOOLEAN</c>, SQLite has none and round-trips through <c>1</c>/<c>0</c>/NULL with a hand-written
    /// mapping at the call site. A hand-written tri-state mapping that returns the WRONG state is precisely
    /// the class of defect that compiles, passes and ships.</para>
    ///
    /// <para>Distinguishes <c>false</c> from <c>null</c> explicitly rather than asserting "not true", since
    /// a mapping that folded both to null would satisfy the weaker check.</para></summary>
    public static async Task Reviews_round_trip_the_verified_tri_state(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write(key, "t", "judged"));
        var batch = Guid.NewGuid();
        MemoryReviewWrite Row(bool? verified) => new(id, batch, PreAge: 1, PreStability: 20,
            PreDifficulty: 3, PreStrength: 0, PreStrengthAge: 0, ReviewGrade: 3, PostStability: 20,
            PostDifficulty: 3, ProvenanceRetrievability: 0x2, Verified: verified);

        await store.RecordReviewsAsync(key, [Row(true), Row(false), Row(null)], cap: 100);

        var rows = await store.ReviewsAsync(key);

        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].Verified);
        Assert.False(rows[1].Verified);          // NOT null — an observed failure, which is the useful one
        Assert.Null(rows[2].Verified);           // NOT false — no judgement happened
    }

    /// <summary>An empty batch logs nothing — the same "empty is a no-op" shape
    /// <see cref="DeleteAsync_with_no_ids_removes_nothing"/> pins for deletion.</summary>
    public static async Task RecordReviewsAsync_with_no_reviews_is_a_no_op(IMemoryGraphStore store, string key)
    {
        await store.RecordReviewsAsync(key, [], cap: 10);

        Assert.Empty(await store.ReviewsAsync(key));
    }

    /// <summary>Bounded by default: the cap ACTUALLY evicts, not merely exists as a number
    /// nobody enforces. <c>cap = 3</c> makes <see cref="Lyntai.Memory.MemoryReviewLogPacing.TrimInterval"/>
    /// its own floor of 1, so every single-row write in this fact crosses a trim boundary and the table can
    /// never exceed the cap even transiently — which is what turns this into an EXACT assertion (the newest
    /// 3 survive, nothing else) rather than merely a bound.
    /// <para><b>Mutation target.</b> An implementation that only ever appends, or that trims by an unrelated
    /// rule (oldest-first by wall-clock rather than by id, say), fails either the count or the survivor
    /// identity below.</para></summary>
    public static async Task RecordReviewsAsync_evicts_down_to_the_cap(IMemoryGraphStore store, string key)
    {
        const int cap = 3;
        for (var i = 0; i < 10; i++)
        {
            var review = new MemoryReviewWrite(NodeId: i, BatchId: Guid.NewGuid(), PreAge: i,
                PreStability: 20, PreDifficulty: 1, PreStrength: 0, PreStrengthAge: 0, ReviewGrade: null,
                PostStability: 20, PostDifficulty: 1);
            await store.RecordReviewsAsync(key, [review], cap);
        }

        var rows = await store.ReviewsAsync(key);

        Assert.Equal(cap, rows.Count);
        // oldest-first, and the newest `cap` writes (PreAge 7, 8, 9) are exactly the ones that survived
        Assert.Equal([7, 8, 9], rows.Select(r => (int)r.PreAge));
    }

    /// <summary>A stability UNDER the divide-by-zero floor is FLOORED, never substituted — on every backend.
    ///
    /// <para>The distinction is invisible at stability <c>0</c>, where both spellings give the same answer,
    /// and that is why it hides: <c>MAX(stability, 1e-6)</c> and <c>stability > 0 ? stability : 1e-6</c>
    /// agree on the value the guard was written for and disagree on every value strictly between zero and the
    /// floor.</para>
    ///
    /// <para>Set up so the two answers differ in the OUTCOME rather than in a ratio nobody sees: stability
    /// <c>1e-7</c> at age 1 floors to <c>1/1e-6 = 1e6</c> (under the cutoff, kept) and substitutes to
    /// <c>1/1e-7 = 1e7</c> (over it, deleted). One <c>PruneAsync</c> call, same arguments, same data — and a
    /// store that substitutes destroys the entry a flooring store keeps.</para>
    ///
    /// <para>A prune is a DELETE, so the two behaviours are not merely different: one of them loses a memory
    /// that no later call can bring back.</para></summary>
    public static async Task A_stability_under_the_floor_is_floored_not_substituted(
        IMemoryGraphStore store, string key)
    {
        const string engine = "floor";
        // stability far below the 1e-6 guard, then ONE unrelated write so the node's age is exactly 1
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", "faint", "faint",
            MemoryGrade.Associative, InitialStability: 1e-7, Advance: 1, Metadata: null));
        await Crowd(store, engine, key, 1);

        // 1e6 (floored) is under this cutoff; 1e7 (substituted) is over it
        var removed = await store.PruneAsync(engine, key, scope: null, maxAgeOverStability: 5e6,
            olderThan: null);

        Assert.Equal(0, removed);

        // the positive control: the same entry IS prunable under a cutoff below its floored ratio (the filler
        // is age 0, so it is not), so the zero above is the floor at work rather than a prune that does nothing
        Assert.Equal(1, await store.PruneAsync(engine, key, scope: null, maxAgeOverStability: 5e5,
            olderThan: null));
    }

    /// <summary><b>An UNSTATED grade keeps the stored one; a stated grade overwrites it.</b>
    /// <para><see cref="GraphNodeWrite.GradeStated"/> exists because <c>MemoryGrade.Inherit</c> resolves to
    /// the engine's role before it ever reaches a store, so "the caller said nothing" and "the caller said
    /// Associative" would otherwise arrive as the same value — and a re-remember that did not restate the
    /// grade would silently demote an authoritative fact, against design §5.7.0's objective (1).</para>
    /// <para><b>Both directions in one fact, because the rule is a distinction and not a prohibition.</b> A
    /// store that simply never updated the grade would pass the first half and break promotion, which is the
    /// capability the overwrite exists for.</para></summary>
    public static async Task An_unstated_grade_keeps_the_stored_one_and_a_stated_one_overwrites(
        IMemoryGraphStore store, string key)
    {
        const string engine = "grades";
        const string exact = "the recovery key is on the blue card";

        var id = await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", exact, exact,
            MemoryGrade.Authoritative, Stability, 1, null));

        // UNSTATED: the caller left the grade to be resolved, so the stored one stands
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", exact, exact,
            MemoryGrade.Associative, Stability, 1, null, GradeStated: false));
        Assert.Equal(MemoryGrade.Authoritative, (await store.GetAsync(engine, id))!.Grade);

        // STATED: an explicit demotion is the caller's decision and must land
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", exact, exact,
            MemoryGrade.Associative, Stability, 1, null, GradeStated: true));
        Assert.Equal(MemoryGrade.Associative, (await store.GetAsync(engine, id))!.Grade);

        // ...and promotion, the capability the overwrite exists for
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", exact, exact,
            MemoryGrade.Authoritative, Stability, 1, null));
        Assert.Equal(MemoryGrade.Authoritative, (await store.GetAsync(engine, id))!.Grade);
    }

    /// <summary><b>An UNSTATED headline keeps the stored one; a stated headline overwrites it.</b> The same
    /// rule as <see cref="GraphNodeWrite.GradeStated"/>, on the same grounds: the engine DERIVES a headline
    /// when the caller supplies none, so overwriting unconditionally replaces an author's own one-line
    /// summary with a truncation of the content.
    /// <para>Both directions, because correcting a headline has to keep working — a store that simply never
    /// updated it would pass the first half.</para></summary>
    public static async Task An_unstated_headline_keeps_the_stored_one_and_a_stated_one_overwrites(
        IMemoryGraphStore store, string key)
    {
        const string engine = "headlines";
        const string content = "the production database is db-prod-1 and reachable from the deploy subnet";

        var id = await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", "prod DB", content,
            MemoryGrade.Associative, Stability, 1, null));

        // UNSTATED: the engine derived this one, so it must not displace the author's
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", content, content,
            MemoryGrade.Associative, Stability, 1, null, HeadlineStated: false));
        Assert.Equal("prod DB", (await store.GetAsync(engine, id))!.Headline);

        // STATED: an authored correction lands
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", "prod DB (subnet only)", content,
            MemoryGrade.Associative, Stability, 1, null));
        Assert.Equal("prod DB (subnet only)", (await store.GetAsync(engine, id))!.Headline);
    }

    /// <summary><b>A restated headline stops matching the words only the OLD headline carried.</b> The
    /// search index must follow an UPDATE, not only an insert or a delete: the row keeps its id, so an index
    /// entry left behind for the old headline still joins to a live row and keeps matching forever. On SQLite
    /// this is what the <c>AFTER UPDATE</c> FTS trigger exists for.</summary>
    public static async Task A_restated_headline_stops_matching_words_only_the_old_one_carried(
        IMemoryGraphStore store, string key)
    {
        const string engine = "reheadline";
        const string content = "the release train leaves every other thursday";

        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", "zebra crossing", content,
            MemoryGrade.Associative, Stability, 1, null));
        Assert.Single(await store.SeedAsync(engine, key, "s", "zebra", 10));   // the old headline matched

        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", "giraffe schedule", content,
            MemoryGrade.Associative, Stability, 1, null));

        Assert.Empty(await store.SeedAsync(engine, key, "s", "zebra", 10));
        Assert.Single(await store.SeedAsync(engine, key, "s", "giraffe", 10));
    }

    /// <summary><b>No read crosses a <c>taskKey</c>.</b> The isolation every other guarantee is stated
    /// inside — "an authoritative fact is returned for a query it is relevant to" means nothing if the query
    /// can reach another tenant's scope.
    /// <para><b>Asserted across every task-scoped reader at once, because they are separate queries with
    /// separate predicates</b> and a missing one is a silent leak rather than an error. Seeding is checked
    /// three ways — with a query, with none (the enumeration path), and with a null scope, which is the
    /// reading that means "every scope of THIS task" and is where a dropped <c>task_key</c> would be least
    /// visible.</para></summary>
    public static async Task No_read_crosses_a_task_key(IMemoryGraphStore store, string key)
    {
        const string engine = "tenants";
        var other = key + "-other";

        var mine = await store.UpsertAsync(Write(engine, key, "the deploy pipeline needs approval"));
        await store.UpsertAsync(Write(engine, other, "the deploy pipeline needs approval"));
        await store.RecordSubjectsAsync(engine, mine, ["shared-handle"]);

        var matched = await store.SeedAsync(engine, key, "s", "deploy", 50);
        Assert.Equal([mine], matched.Select(n => n.Id).ToList());

        // no query: the ENUMERATION path, which has no match predicate to hide behind
        var enumerated = await store.SeedAsync(engine, key, "s", null, 50);
        Assert.Equal([mine], enumerated.Select(n => n.Id).ToList());

        // null scope means "every scope of THIS task", never "every task"
        var unscoped = await store.SeedAsync(engine, key, scope: null, query: null, limit: 50);
        Assert.Equal([mine], unscoped.Select(n => n.Id).ToList());

        // the subject index is a second address space onto the same rows, with its own predicate
        Assert.Empty(await store.NodesBySubjectAsync(engine, other, "s", "shared-handle", 50));
        Assert.DoesNotContain("shared-handle", await store.KnownSubjectsAsync(engine, other, "s", 50));
    }

    /// <summary><b>A removal never reaches another <c>taskKey</c> either</b> — the same isolation asserted on
    /// the verbs that DESTROY, where over-reach is the one direction a removal must never err in
    /// (<see cref="IPrunableMemory.PruneAsync"/>'s own remarks) and the damage is unrecoverable.</summary>
    public static async Task No_removal_crosses_a_task_key(IMemoryGraphStore store, string key)
    {
        const string engine = "tenants";
        var other = key + "-keep";

        await store.UpsertAsync(Write(engine, key, "the withdrawn fact about widgets"));
        var kept = await store.UpsertAsync(Write(engine, other, "the retained fact about widgets"));

        await store.ForgetAsync(engine, key, scope: null);
        Assert.Equal([kept], (await store.SeedAsync(engine, other, "s", null, 50)).Select(n => n.Id).ToList());

        await store.PruneAsync(engine, key, scope: null, maxAgeOverStability: -1, olderThan: null);
        Assert.Equal([kept], (await store.SeedAsync(engine, other, "s", null, 50)).Select(n => n.Id).ToList());
    }

    /// <summary><b><see cref="GraphNodeWrite.Metadata"/> round-trips, through BOTH readers.</b>
    /// <para>It is the one open-ended field a caller can put anything in, which makes it the natural carrier
    /// for a prototype — and a prototype resting on an untested round-trip is resting on nothing.</para>
    /// <para>Both readers, because they are different queries: <see cref="IMemoryGraphStore.GetAsync"/>
    /// selects one row and <see cref="IMemoryGraphStore.SeedAsync"/> projects a candidate set, and a column
    /// missing from one projection is exactly the silent null <c>storage.md</c> warns about.</para></summary>
    public static async Task Metadata_round_trips_through_both_readers(IMemoryGraphStore store, string key)
    {
        const string engine = "meta";
        var metadata = new Dictionary<string, string>
        {
            ["lyntai.canonical_key"] = "project:phoenix:production-database",
            ["lyntai.valid_from"] = "2026-07-01T00:00:00Z",
        };

        var id = await store.UpsertAsync(new GraphNodeWrite(engine, key, "s",
            "the production database is db-prod-1", "the production database is db-prod-1",
            MemoryGrade.Associative, Stability, 1, metadata));

        var byId = await store.GetAsync(engine, id);
        Assert.NotNull(byId!.Metadata);
        Assert.Equal("project:phoenix:production-database", byId.Metadata!["lyntai.canonical_key"]);
        Assert.Equal("2026-07-01T00:00:00Z", byId.Metadata["lyntai.valid_from"]);

        var seeded = Assert.Single(await store.SeedAsync(engine, key, "s", "production", 10));
        Assert.NotNull(seeded.Metadata);
        Assert.Equal("project:phoenix:production-database", seeded.Metadata!["lyntai.canonical_key"]);
    }

    /// <summary><b><see cref="GraphNodeWrite.Metadata"/> follows <see cref="GraphNodeWrite.Signals"/>' rule:
    /// an ABSENT bag keeps what is stored, a SUPPLIED bag replaces it.</b>
    ///
    /// <para>The two are the record's only open-ended, caller-owned dictionaries, and they answer the same
    /// question the same way — <c>COALESCE(@incoming, stored)</c> in every backend's upsert.</para>
    ///
    /// <para><b>A column in the INSERT list but absent from <c>DO UPDATE SET</c> is silently
    /// WRITE-ONCE</b> — which is why the neighbours that are deliberately absent (<c>stability</c>,
    /// <c>provenance_retrievability</c>) each carry a comment saying so. Write-once metadata costs silently: a
    /// caller correcting a mistyped source, or attaching anything it learned later, is ignored with no error
    /// and no way to tell, and the only route to a correction is delete-and-rewrite, which discards the
    /// node's id, its edges, its decay state and its subject links. <c>docs/DECISIONS.md</c>
    /// <b>D91</b>.</para>
    ///
    /// <para><b>REPLACE, not merge</b>, exactly as signals does: a supplied bag is the caller's whole
    /// opinion, so keys it does not restate are gone. Merging would make removing a key impossible, which is
    /// the mirror of write-once.</para></summary>
    public static async Task Metadata_keeps_the_stored_bag_when_none_is_supplied_and_replaces_it_when_one_is(
        IMemoryGraphStore store, string key)
    {
        const string engine = "meta";
        const string content = "the production database is db-prod-1";

        var first = await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", content, content,
            MemoryGrade.Associative, Stability, 1,
            new Dictionary<string, string> { ["source"] = "runbook-v1", ["stale"] = "yes" }));

        // ABSENT: no opinion, so the stored bag stands
        var second = await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", content, content,
            MemoryGrade.Associative, Stability, 1, null));
        Assert.Equal(first, second);   // the same row — a re-remember, not a second fact
        Assert.Equal("runbook-v1", (await store.GetAsync(engine, first))!.Metadata!["source"]);

        // SUPPLIED: the caller's whole opinion replaces it, so `stale` is gone rather than merged
        await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", content, content,
            MemoryGrade.Associative, Stability, 1,
            new Dictionary<string, string> { ["source"] = "runbook-v2" }));

        var node = await store.GetAsync(engine, first);
        Assert.Equal("runbook-v2", node!.Metadata!["source"]);
        Assert.DoesNotContain("stale", node.Metadata.Keys);
    }

    /// <summary><b>A write whose advance is not a finite number moves the position nowhere</b>, as a negative one already does:
    /// one <c>NaN</c> would otherwise make every entry's age <c>NaN</c> for good (or, on SQLite, fail the write), and an infinite
    /// one every later age infinite or <c>NaN</c>.</summary>
    public static async Task A_non_finite_advance_moves_the_position_nowhere(IMemoryGraphStore store, string key)
    {
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        await store.UpsertAsync(Write("e", key, "beta", advance: double.NaN));
        await store.UpsertAsync(Write("e", key, "gamma", advance: double.PositiveInfinity));
        await store.UpsertAsync(Write("e", key, "delta", advance: double.NegativeInfinity));

        Assert.Equal(0, (await store.GetAsync("e", a))!.Age);
        var d = await store.UpsertAsync(Write("e", key, "epsilon"));
        Assert.Equal(1, (await store.GetAsync("e", a))!.Age);
        Assert.Equal(0, (await store.GetAsync("e", d))!.Age);
    }

    /// <summary><b>A non-finite signal is dropped on the way in</b>, on every backend as the SQL stores drop it (JSON has no
    /// spelling for one): the rest of the bag is kept, and a bag left empty is no opinion, keeping what is stored.</summary>
    public static async Task A_non_finite_signal_is_dropped_and_the_rest_kept(IMemoryGraphStore store, string key)
    {
        var bag = MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 2.5)
            .With("nan", double.NaN).With("inf", double.PositiveInfinity).With("neg-inf", double.NegativeInfinity);
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a judged note", MemoryGrade.Associative,
            Stability, 1, null, bag));

        var node = (await store.GetAsync("e", id))!;
        Assert.Equal(["salience"], node.Signals.Values.Keys);
        Assert.Equal(2.5, node.Signals.Get(MemorySignals.WellKnown.Salience), 9);

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a judged note", MemoryGrade.Associative,
            Stability, 1, null, MemorySignals.Empty.With("nan", double.NaN)));
        node = (await store.GetAsync("e", id))!;
        Assert.Equal(["salience"], node.Signals.Values.Keys);
    }

    /// <summary><b>A link whose weight is not a finite number weighs what a link stating none weighs</b> — <see cref="GraphEdgeWrite"/>'s
    /// default of 1, on a first write, an accumulating repeat, a recall's write-back, a keyed link and an import alike
    /// (<c>docs/DECISIONS.md</c> D408). One <c>NaN</c> would otherwise make the edge and every strength summed over it <c>NaN</c> for
    /// good, or, on SQLite, fail the write.</summary>
    public static async Task A_non_finite_edge_weight_weighs_what_an_unstated_one_does(IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        var a = await store.UpsertAsync(Write("e", key, "alpha"));
        var b = await store.UpsertAsync(Write("e", key, "beta"));
        var c = await store.UpsertAsync(Write("e", key, "gamma"));
        var d = await store.UpsertAsync(Write("e", key, "delta"));

        await store.LinkAsync("e", a, b, null, double.NaN, symmetric: false);
        await store.LinkAsync("e", a, b, null, double.PositiveInfinity, symmetric: false);   // accumulates one more
        await store.LinkManyAsync("e", [new GraphEdgeWrite(a, c, Weight: double.NegativeInfinity)]);
        await store.WriteBackAsync("e", new GraphWriteBack([], [new GraphEdgeWrite(b, c, Weight: double.NaN, Symmetric: true)], [], 0));
        await keyed.LinkKeyedAsync("e", a, d, "cites", double.NaN, Op("link-nan", key, MemoryOperationKind.Relate, "fp", Jun));
        Assert.Equal(1, await portable.ImportLinksAsync("e", [new GraphLink(c, d, "", double.PositiveInfinity, 0, 0, 0, 0)]));

        var weights = (await portable.ExportAsync("e", key, null)).Links.ToDictionary(l => (l.From, l.To, l.Kind), l => l.Weight);
        Assert.Equal(2, weights[(a, b, "")], 9);
        foreach (var edge in new[] { (a, c, ""), (b, c, ""), (c, b, ""), (a, d, "cites"), (c, d, "") })
            Assert.Equal(1, weights[edge], 9);
        Assert.Equal(4, (await store.GetAsync("e", a))!.Strength, 9);
    }

    /// <summary><b>A difficulty that is not a finite number is the neutral one</b>, 5 — what a touch stating none writes
    /// (<see cref="GraphTouch"/>'s default) and what <see cref="MemorySignals.Difficulty"/> makes of a bag's non-finite one — on a touch,
    /// a recall's write-back and an import alike (<c>docs/DECISIONS.md</c> D408).</summary>
    public static async Task A_non_finite_difficulty_is_the_neutral_one(IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        var id = await store.UpsertAsync(Write("e", key, "alpha"));
        await store.TouchAsync("e", [new GraphTouch(id, Stability, 0, 8)]);
        Assert.Equal(8, (await store.GetAsync("e", id))!.Difficulty, 9);

        await store.TouchAsync("e", [new GraphTouch(id, Stability, 0, double.NaN)]);
        Assert.Equal(5, (await store.GetAsync("e", id))!.Difficulty, 9);
        await store.TouchAsync("e", [new GraphTouch(id, Stability, 0, 8)]);
        await store.WriteBackAsync("e", new GraphWriteBack([new GraphTouch(id, Stability, 0, double.PositiveInfinity)], [], [], 0));
        Assert.Equal(5, (await store.GetAsync("e", id))!.Difficulty, 9);

        var imported = (await portable.ImportNodesAsync("e", key, [new GraphNodeImport("s", "imported", "imported",
            MemoryGrade.Associative, DateTimeOffset.UnixEpoch, 0, Stability, double.NegativeInfinity, MemorySignals.Empty, 0, 0, null, [],
            0, 0, 0, 0)])).Single();
        Assert.Equal(5, (await store.GetAsync("e", imported.Id))!.Difficulty, 9);
    }

    /// <summary><b>A review row reads a non-finite difficulty as its touch does</b>: the neutral 5, before and after, in a recall's
    /// write-back and in a review recorded on its own alike (<c>docs/DECISIONS.md</c> D408) — on SQLite a <c>NaN</c> would otherwise
    /// fail the write-back after its touches had landed.</summary>
    public static async Task A_non_finite_difficulty_in_a_review_row_is_the_neutral_one(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(Write("e", key, "alpha"));

        await store.WriteBackAsync("e", new GraphWriteBack([new GraphTouch(id, Stability, 0, double.NaN)], [],
            [new MemoryReviewWrite(id, Guid.NewGuid(), 1, Stability, double.PositiveInfinity, 0, 0, 3, Stability, double.NaN, 0)],
            ReviewLogCap: 100));
        await store.RecordReviewsAsync("e",
            [new MemoryReviewWrite(id, Guid.NewGuid(), 1, Stability, double.NegativeInfinity, 0, 0, null, Stability, double.NaN, 0)],
            cap: 100);

        var reviews = (await store.ReviewsAsync("e")).Where(r => r.NodeId == id).ToList();
        Assert.Equal(2, reviews.Count);
        Assert.All(reviews, r => Assert.Equal((5d, 5d), (r.PreDifficulty, r.PostDifficulty)));
        Assert.Equal(5, (await store.GetAsync("e", id))!.Difficulty, 9);
    }

    /// <summary><b>The stored metadata is the store's own copy</b>: a caller changing the bag it wrote or imported, or one it read
    /// back, changes nothing stored. A bag read back is a read-only view on the in-process stores and a fresh copy on the SQL ones,
    /// so each is changed here where it can be; what every backend shares is that the stored bag stays as written.</summary>
    public static async Task Metadata_a_caller_changes_after_writing_or_reading_it_stays_as_stored(IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        var written = new Dictionary<string, string> { ["source"] = "runbook-v1" };
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "written", "written", MemoryGrade.Associative,
            Stability, 1, written));
        var imported = new Dictionary<string, string> { ["source"] = "runbook-v1" };
        var import = (await portable.ImportNodesAsync("e", key, [new GraphNodeImport("s", "imported", "imported",
            MemoryGrade.Associative, DateTimeOffset.UnixEpoch, 0, Stability, 5, MemorySignals.Empty, 0, 0, imported, [], 0, 0, 0, 0)])).Single();

        written["source"] = "changed";
        imported["source"] = "changed";
        List<GraphNode> reads = [(await store.GetAsync("e", id))!, .. await store.SeedAsync("e", key, "s", null, 10)];
        foreach (var read in reads)
            if (read.Metadata is IDictionary<string, string> { IsReadOnly: false } bag) bag["source"] = "changed";

        foreach (var held in new[] { id, import.Id })
            Assert.Equal("runbook-v1", (await store.GetAsync("e", held))!.Metadata!["source"]);
    }

    /// <summary><b>A metadata value holding a NUL character is stored and read back</b>, on a write and on a refresh. Postgres's
    /// metadata index cannot hold one (<c>jsonb</c> refuses the <c>\u0000</c> escape), so there the entry is simply not indexed
    /// by that bag; the write must not fail for it.</summary>
    public static async Task A_metadata_value_holding_a_NUL_character_is_stored(IMemoryGraphStore store, string key)
    {
        var id = await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a note", MemoryGrade.Associative, Stability, 1,
            new Dictionary<string, string> { ["source"] = "a\0b" }));
        Assert.Equal("a\0b", (await store.GetAsync("e", id))!.Metadata!["source"]);

        await store.UpsertAsync(new GraphNodeWrite("e", key, "s", "h", "a note", MemoryGrade.Associative, Stability, 1,
            new Dictionary<string, string> { ["source"] = "c\0d" }));
        Assert.Equal("c\0d", (await store.GetAsync("e", id))!.Metadata!["source"]);
    }

    /// <summary><b>A write that keeps the stored metadata stamps a NEW entry only</b> (<see cref="GraphNodeWrite.KeepStoredMetadata"/>):
    /// on a held entry its bag lands neither over the stored one nor into an entry that holds none, as
    /// <see cref="GraphNodeWrite.GradeStated"/> keeps a grade. The write tools' stamp is the case: a model restating a host's entry
    /// must not overwrite what the host recorded on it.</summary>
    public static async Task A_write_that_keeps_the_stored_metadata_stamps_a_new_entry_only(IMemoryGraphStore store, string key)
    {
        const string engine = "keepmeta";
        const string hosts = "the production database is db-prod-1";
        const string bare = "the staging database is db-stage-2";
        var stamp = new Dictionary<string, string> { ["by"] = "agent-7" };
        GraphNodeWrite Stamped(string content) =>
            new(engine, key, "s", content, content, MemoryGrade.Associative, Stability, 1, stamp) { KeepStoredMetadata = true };

        var held = await store.UpsertAsync(new GraphNodeWrite(engine, key, "s", hosts, hosts, MemoryGrade.Associative, Stability, 1,
            new Dictionary<string, string> { ["source"] = "runbook", ["owner"] = "ops" }));
        var unstamped = await store.UpsertAsync(Write(engine, key, bare));

        Assert.Equal(held, await store.UpsertAsync(Stamped(hosts)));
        Assert.Equal(unstamped, await store.UpsertAsync(Stamped(bare)));
        var fresh = await store.UpsertAsync(Stamped("the archive database is db-old-3"));

        var kept = (await store.GetAsync(engine, held))!.Metadata!;
        Assert.Equal(["owner=ops", "source=runbook"], kept.Select(p => $"{p.Key}={p.Value}").Order(StringComparer.Ordinal));
        Assert.True((await store.GetAsync(engine, unstamped))!.Metadata is null or { Count: 0 });
        Assert.Equal("agent-7", (await store.GetAsync(engine, fresh))!.Metadata!["by"]);

        // without it, a supplied bag still replaces the stored one (D91)
        await store.UpsertAsync(Stamped(hosts) with { KeepStoredMetadata = false });
        Assert.Equal(["by"], (await store.GetAsync(engine, held))!.Metadata!.Keys);
    }

    /// <summary><b>Every shipped store can COUNT what it holds, inside one engine and task</b>
    /// (<see cref="ICountableMemoryGraphStore"/>): entries, the authoritative among them, the stored edges leaving
    /// them, and the distinct subject handles in use — the same set <see cref="IMemoryGraphStore.KnownSubjectsAsync"/>
    /// lists. A symmetric link is two edges; strengthening an existing one adds none.</summary>
    public static async Task Counts_cover_one_engine_and_task_and_a_null_scope_spans_its_scopes(
        IMemoryGraphStore store, string key)
    {
        var counting = Assert.IsAssignableFrom<ICountableMemoryGraphStore>(store);
        const string engine = "count";

        var a = await store.UpsertAsync(Write(engine, key, "the spouse is Alice"));
        var b = await store.UpsertAsync(Write(engine, key, "Alice runs the deploy"));
        var c = await store.UpsertAsync(Write(engine, key, "the production database is db-prod-2",
            MemoryGrade.Authoritative));
        var elsewhere = await store.UpsertAsync(new GraphNodeWrite(engine, key, "t", "a note in another scope",
            "a note in another scope", MemoryGrade.Associative, Stability, 1, null));
        await store.UpsertAsync(Write(engine, key + "-other", "another task's fact"));
        await store.UpsertAsync(Write("count-other", key, "another engine's fact"));

        await store.LinkAsync(engine, a, b, null, 1, symmetric: true, default);
        await store.LinkAsync(engine, a, b, null, 1, symmetric: true, default);   // strengthens, adds no edge
        await store.LinkAsync(engine, b, c, "about", 1, symmetric: false, default);
        await store.RecordSubjectsAsync(engine, a, ["alice", "family"]);
        await store.RecordSubjectsAsync(engine, b, ["alice"]);
        await store.RecordSubjectsAsync(engine, elsewhere, ["notes"]);

        Assert.Equal(new MemoryGraphCounts(3, 1, 3, 2), await counting.CountAsync(engine, key, "s"));
        Assert.Equal(new MemoryGraphCounts(4, 1, 3, 3), await counting.CountAsync(engine, key, null));
        Assert.Equal((await store.KnownSubjectsAsync(engine, key, null, int.MaxValue)).Count,
            (await counting.CountAsync(engine, key, null)).Subjects);
        Assert.Equal(new MemoryGraphCounts(0, 0, 0, 0), await counting.CountAsync(engine, key + "-none", null));
    }

    /// <summary>A removal takes its edges and subjects out of the count with it — a count that still saw them
    /// would report a graph the store no longer holds.</summary>
    public static async Task Counts_drop_what_a_forget_removed(IMemoryGraphStore store, string key)
    {
        var counting = Assert.IsAssignableFrom<ICountableMemoryGraphStore>(store);
        const string engine = "count-forget";

        var a = await store.UpsertAsync(Write(engine, key, "the spouse is Alice"));
        var b = await store.UpsertAsync(Write(engine, key, "Alice runs the deploy"));
        var kept = await store.UpsertAsync(new GraphNodeWrite(engine, key, "t", "kept", "kept",
            MemoryGrade.Associative, Stability, 1, null));
        await store.LinkAsync(engine, a, b, null, 1, symmetric: true, default);
        await store.RecordSubjectsAsync(engine, a, ["alice"]);
        await store.RecordSubjectsAsync(engine, kept, ["kept"]);

        await store.ForgetAsync(engine, key, "s");

        Assert.Equal(new MemoryGraphCounts(1, 0, 0, 1), await counting.CountAsync(engine, key, null));
    }

    private static GraphNodeImport Carried(GraphNode node, IReadOnlyDictionary<long, IReadOnlyList<string>> subjects) =>
        new(node.Scope, node.Headline, node.Content, node.Grade, node.CreatedAt, node.RecallCount, node.Stability,
            node.Difficulty, node.Signals, node.ProvenanceRetrievability, node.ProvenanceSalience, node.Metadata,
            subjects.GetValueOrDefault(node.Id) ?? [], node.Age, node.OrdinalAge, node.VolumeAge, node.ElapsedAge);

    /// <summary>Export one engine's task, import it into another engine's — whose clock stands elsewhere — and read it
    /// back: <b>every decay field arrives as it left</b>, each age the same distance behind the TARGET's head as it was
    /// behind the source's, and every link and subject with it, under ids the target allocated
    /// (<see cref="IPortableMemoryGraphStore"/>). An import advances the target's clock on no scale.</summary>
    public static async Task Portable_import_carries_decay_state_links_and_subjects_re_anchored_to_the_targets_clock(
        IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        const string source = "port-src", target = "port-dst";

        var a = await store.UpsertAsync(new GraphNodeWrite(source, key, "s", "alice", "the spouse is Alice",
            MemoryGrade.Associative, 3, 1, new Dictionary<string, string> { ["from"] = "chat" },
            MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 2), 4, 8));
        var b = await store.UpsertAsync(Write(source, key, "Alice runs the deploy"));
        var c = await store.UpsertAsync(Write(source, key, "the production database is db-prod-2", MemoryGrade.Authoritative));
        await store.LinkAsync(source, a, b, null, 2, symmetric: true, default);
        await store.LinkAsync(source, b, c, "about", 1, symmetric: false, default);
        await store.RecordSubjectsAsync(source, a, ["alice", "family"]);
        await CrowdAtOnce(store, source, key, 5);
        await store.TouchAsync(source, [new GraphTouch(b, 11, 2, 6.5)]);
        await Crowd(store, source, key, 3);

        // the target already stands far from where the source does, on every scale
        await CrowdAtOnce(store, target, key, 40);
        await Crowd(store, target, key, 2);
        var targetBefore = (await portable.ExportAsync(target, key, "filler")).Nodes;

        var exported = await portable.ExportAsync(source, key, "s");
        Assert.Equal(3, exported.Nodes.Count);
        Assert.Equal(3, exported.Links.Count);

        var results = await portable.ImportNodesAsync(target, key + "-to", [.. exported.Nodes.Select(n => Carried(n, exported.Subjects))]);
        Assert.All(results, r => Assert.True(r.Inserted));
        var map = exported.Nodes.Select((n, i) => (n.Id, results[i].Id)).ToDictionary(p => p.Item1, p => p.Item2);
        Assert.Empty(map.Values.Intersect(map.Keys));   // ids are never reissued: the target allocated its own
        var linked = await portable.ImportLinksAsync(target,
            [.. exported.Links.Select(l => l with { From = map[l.From], To = map[l.To] })]);
        Assert.Equal(3, linked);

        var imported = await portable.ExportAsync(target, key + "-to", null);
        foreach (var before in exported.Nodes)
        {
            var after = imported.Nodes.Single(n => n.Id == map[before.Id]);
            Assert.Equal((before.Headline, before.Content, before.Grade, before.RecallCount, before.Scope),
                (after.Headline, after.Content, after.Grade, after.RecallCount, after.Scope));
            Assert.Equal(before.Stability, after.Stability, 9);
            Assert.Equal(before.Difficulty, after.Difficulty, 9);
            Assert.Equal(before.Signals, after.Signals);
            Assert.Equal((before.ProvenanceRetrievability, before.ProvenanceSalience),
                (after.ProvenanceRetrievability, after.ProvenanceSalience));
            Assert.Equal(before.Age, after.Age, 9);
            Assert.Equal(before.OrdinalAge, after.OrdinalAge, 9);
            Assert.Equal(before.VolumeAge, after.VolumeAge, 9);
            Assert.Equal(before.ElapsedAge, after.ElapsedAge, 4);
            Assert.Equal(before.CreatedAt.ToUnixTimeSeconds(), after.CreatedAt.ToUnixTimeSeconds());
            Assert.Equal(before.Degree, after.Degree);
            Assert.Equal(before.Strength, after.Strength, 9);
            Assert.Equal(before.StrengthAge, after.StrengthAge, 9);
            Assert.Equal(before.StrengthOrdinalAge, after.StrengthOrdinalAge, 9);
            Assert.Equal(before.Metadata?.GetValueOrDefault("from"), after.Metadata?.GetValueOrDefault("from"));
            Assert.Equal((exported.Subjects.GetValueOrDefault(before.Id) ?? []).Order(StringComparer.Ordinal),
                (imported.Subjects.GetValueOrDefault(after.Id) ?? []).Order(StringComparer.Ordinal));
        }
        Assert.Equal(
            exported.Links.Select(l => (map[l.From], map[l.To], l.Kind, l.Weight, l.Age, l.OrdinalAge)).Order(),
            imported.Links.Select(l => (l.From, l.To, l.Kind, l.Weight, l.Age, l.OrdinalAge)).Order());

        // the import moved the target's clock on no scale: what it already held aged by nothing
        var targetAfter = (await portable.ExportAsync(target, key, "filler")).Nodes;
        Assert.Equal(targetBefore.Select(n => (n.Id, n.Age, n.OrdinalAge, n.VolumeAge)),
            targetAfter.Select(n => (n.Id, n.Age, n.OrdinalAge, n.VolumeAge)));
    }

    /// <summary><b>Dedup on <see cref="MemoryContentKey"/> never refreshes what the target holds</b>: an imported node
    /// whose identity is already there leaves that node's decay state, grade and subjects exactly as they were and
    /// reports its id, so a link to it still lands — once, and never strengthening one the target already has.</summary>
    public static async Task Portable_import_never_refreshes_a_node_it_already_holds_and_never_strengthens_a_link(
        IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        const string engine = "port-dedup";
        var held = await store.UpsertAsync(Write(engine, key, "the spouse is Alice"));
        var other = await store.UpsertAsync(Write(engine, key, "Alice runs the deploy"));
        await store.LinkAsync(engine, held, other, null, 1, symmetric: false, default);
        await store.RecordSubjectsAsync(engine, held, ["mine"]);
        await Crowd(store, engine, key, 4);
        var before = (await store.GetAsync(engine, held))!;

        var stranger = new GraphNodeImport("s", "imported headline", "the spouse is Alice", MemoryGrade.Authoritative,
            DateTimeOffset.UnixEpoch, 9, 99, 9, MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 3), 0, 0,
            new Dictionary<string, string> { ["from"] = "file" }, ["theirs"], 0, 0, 0, 0);
        var fresh = stranger with { Content = "a new fact", Headline = "a new fact", Subjects = [] };

        var results = await portable.ImportNodesAsync(engine, key, [stranger, fresh, stranger]);

        Assert.Equal([new GraphNodeImportResult(held, false), results[1], new GraphNodeImportResult(held, false)], results);
        Assert.True(results[1].Inserted);
        var after = (await store.GetAsync(engine, held))!;
        Assert.Equal((before.Headline, before.Grade, before.RecallCount, before.Stability, before.Age, before.Signals),
            (after.Headline, after.Grade, after.RecallCount, after.Stability, after.Age, after.Signals));
        Assert.Null(after.Metadata);
        Assert.Equal([held], await store.NodesBySubjectAsync(engine, key, null, "mine", 10));
        Assert.Empty(await store.NodesBySubjectAsync(engine, key, null, "theirs", 10));

        GraphLink[] links = [new(held, other, "", 5, 0, 0, 0, 0), new(held, results[1].Id, "", 5, 0, 0, 0, 0)];
        Assert.Equal(1, await portable.ImportLinksAsync(engine, links));
        Assert.Equal(0, await portable.ImportLinksAsync(engine, links));
        var strength = (await store.GetAsync(engine, held))!.Strength;
        Assert.Equal(6, strength, 9);   // the held link kept its weight of 1; the new one carries 5
    }

    /// <summary>A link lands only between two nodes the importing engine holds — never to an id it does not, another
    /// engine's included, and never a self-edge.</summary>
    public static async Task Portable_import_writes_no_link_to_a_node_the_engine_does_not_hold(
        IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        var mine = await store.UpsertAsync(Write("port-links", key, "mine"));
        var theirs = await store.UpsertAsync(Write("port-links-other", key, "theirs"));

        var written = await portable.ImportLinksAsync("port-links",
            [new(mine, theirs, "", 1, 0, 0, 0, 0), new(mine, mine, "", 1, 0, 0, 0, 0), new(mine, long.MaxValue - 1, "", 1, 0, 0, 0, 0)]);

        Assert.Equal(0, written);
        Assert.Equal(0, (await store.GetAsync("port-links", mine))!.Degree);
    }

    // ---- valid time (ITemporalMemoryGraphStore) ------------------------------------------------------------

    private static readonly DateTimeOffset Jan = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Mar = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Jun = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary><b>What a write states about valid time reads back exactly, by id and by seed, and an entry that
    /// stated none reads as untimed.</b> The interval is half-open: valid AT its start, not valid AT its end —
    /// asserted one tick either side, because an off-by-one at a boundary is the defect this axis invites. A
    /// bound stated in another offset names the same instant.</summary>
    public static async Task Temporal_store_round_trips_what_a_write_states_and_reads_untimed_as_unbounded(
        IMemoryGraphStore store, string key)
    {
        Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        const string engine = "tv-roundtrip";
        var timed = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan, ValidTo = Jun });
        var open = await store.UpsertAsync(Write(engine, key, "likes tea")
            with { ValidFrom = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.FromHours(8)) });
        var untimed = await store.UpsertAsync(Write(engine, key, "is called Alice"));

        var seeded = (await store.SeedAsync(engine, key, "s", null, 10)).ToDictionary(n => n.Id);
        foreach (var node in new[] { (await store.GetAsync(engine, timed))!, seeded[timed] })
        {
            Assert.Equal(Jan, node.ValidFrom);
            Assert.Equal(Jun, node.ValidTo);
            Assert.Null(node.SupersededAt);
            Assert.Null(node.SupersededBy);
            var validity = node.Validity!;
            Assert.False(validity.IsValidAt(Jan.AddTicks(-1)));
            Assert.True(validity.IsValidAt(Jan));
            Assert.True(validity.IsValidAt(Jun.AddTicks(-1)));
            Assert.False(validity.IsValidAt(Jun));
        }

        var started = (await store.GetAsync(engine, open))!;
        Assert.Equal(Mar, started.ValidFrom);   // 08:00 at +08:00 is midnight UTC: one instant, whatever the spelling
        Assert.Null(started.ValidTo);

        foreach (var node in new[] { (await store.GetAsync(engine, untimed))!, seeded[untimed] })
        {
            Assert.Null(node.ValidFrom);
            Assert.Null(node.ValidTo);
            Assert.Null(node.Validity);
        }
    }

    /// <summary><b>A re-remember replaces a bound the write STATES and keeps one it does not</b> — the rule every
    /// optional field follows (D91) — and <c>ValidFromIfUnset</c> never moves a start the entry already holds.</summary>
    public static async Task Temporal_refresh_replaces_a_stated_bound_and_keeps_an_unstated_one(
        IMemoryGraphStore store, string key)
    {
        Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        const string engine = "tv-refresh";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan, ValidTo = Jun });

        await store.UpsertAsync(Write(engine, key, "lives in Paris"));   // says nothing about valid time
        var kept = (await store.GetAsync(engine, id))!;
        Assert.Equal(Jan, kept.ValidFrom);
        Assert.Equal(Jun, kept.ValidTo);

        await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidTo = Mar });
        var shortened = (await store.GetAsync(engine, id))!;
        Assert.Equal(Jan, shortened.ValidFrom);
        Assert.Equal(Mar, shortened.ValidTo);

        await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFromIfUnset = Jun });
        Assert.Equal(Jan, (await store.GetAsync(engine, id))!.ValidFrom);   // a held start wins over the default

        var bare = await store.UpsertAsync(Write(engine, key, "likes tea"));
        await store.UpsertAsync(Write(engine, key, "likes tea") with { ValidFromIfUnset = Mar });
        await store.UpsertAsync(Write(engine, key, "likes tea") with { ValidFromIfUnset = Jun });
        Assert.Equal(Mar, (await store.GetAsync(engine, bare))!.ValidFrom);   // an unheld one takes the first, then keeps it
    }

    /// <summary><b>Superseding ends an entry and says by whom, and touches nothing else.</b> Age, stability, recall
    /// count and the engine's position are exactly as they were, so an ended entry is not buried or reinforced, only
    /// ended. An entry has ONE successor: the same one restates the instant, a different one is left unwritten and
    /// uncounted, and a successor-less end takes a successor without losing its instant.</summary>
    public static async Task Supersede_ends_an_entry_records_by_whom_and_moves_no_decay_state(
        IMemoryGraphStore store, string key)
    {
        var temporal = Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        const string engine = "tv-supersede";
        var old = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var next = await store.UpsertAsync(Write(engine, key, "lives in Berlin") with { ValidFrom = Mar });
        var other = await store.UpsertAsync(Write(engine, key, "lives in Rome") with { ValidFrom = Jun });
        await Crowd(store, engine, key, 3);
        var before = (await store.GetAsync(engine, old))!;
        var position = (await store.GetAsync(engine, other))!.Age;

        Assert.Equal(1, await temporal.SupersedeAsync(engine, [new GraphSupersession(old, next, Mar)]));

        var ended = (await store.GetAsync(engine, old))!;
        Assert.Equal((next, Mar), (ended.SupersededBy, ended.SupersededAt));
        Assert.Equal(Jan, ended.ValidFrom);
        Assert.Null(ended.ValidTo);   // the entry's own claim is not overwritten by being superseded
        Assert.Equal(Mar, ended.Validity!.End);
        Assert.True(ended.Validity.IsValidAt(Mar.AddTicks(-1)));
        Assert.False(ended.Validity.IsValidAt(Mar));
        Assert.Equal((before.Age, before.OrdinalAge, before.VolumeAge, before.Stability, before.RecallCount, before.Content),
            (ended.Age, ended.OrdinalAge, ended.VolumeAge, ended.Stability, ended.RecallCount, ended.Content));
        Assert.Equal(position, (await store.GetAsync(engine, other))!.Age);   // the engine's position did not move

        // the same successor restates the instant
        Assert.Equal(1, await temporal.SupersedeAsync(engine, [new GraphSupersession(old, next, Mar.AddDays(1))]));
        Assert.Equal(Mar.AddDays(1), (await store.GetAsync(engine, old))!.SupersededAt);

        // a different one is left unwritten, and the count says so
        Assert.Equal(0, await temporal.SupersedeAsync(engine, [new GraphSupersession(old, other, Jun)]));
        var still = (await store.GetAsync(engine, old))!;
        Assert.Equal((next, Mar.AddDays(1)), (still.SupersededBy, still.SupersededAt));

        // an end recorded with no successor takes one later, and a null never erases one
        var orphan = await store.UpsertAsync(Write(engine, key, "lives in Oslo"));
        Assert.Equal(1, await temporal.SupersedeAsync(engine, [new GraphSupersession(orphan, null, Jun)]));
        var ended2 = (await store.GetAsync(engine, orphan))!;
        Assert.Null(ended2.SupersededBy);
        Assert.Equal(Jun, ended2.SupersededAt);
        Assert.Equal(1, await temporal.SupersedeAsync(engine, [new GraphSupersession(orphan, other, Jun)]));
        Assert.Equal(other, (await store.GetAsync(engine, orphan))!.SupersededBy);
        Assert.Equal(1, await temporal.SupersedeAsync(engine, [new GraphSupersession(orphan, null, Jun)]));
        Assert.Equal(other, (await store.GetAsync(engine, orphan))!.SupersededBy);

        // the superseded entry is still seeded, whole: ended is not removed
        Assert.Contains(await store.SeedAsync(engine, key, "s", "Paris", 10), n => n.Id == old);
    }

    /// <summary><b>Ending with a reason records it, moves no decay state, and keeps the first end.</b> With no successor
    /// the entry's own end becomes the EARLIER of what it held and the instant; a second end changes nothing; an entry
    /// that already has a different live successor is refused; an entry the engine does not hold is missing.</summary>
    public static async Task End_records_a_reason_moves_no_decay_state_and_keeps_the_first_end(
        IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-end";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var other = await store.UpsertAsync(Write(engine, key, "lives in Rome") with { ValidFrom = Jun });
        await Crowd(store, engine, key, 3);
        var before = (await store.GetAsync(engine, id))!;

        var first = await endable.EndAsync(engine, new GraphEnd(id, "moved away", Mar));

        Assert.Equal(GraphEndOutcome.Ended, first.Outcome);
        var ended = (await store.GetAsync(engine, id))!;
        Assert.Equal(("moved away", Mar, null), (ended.EndedReason, ended.ValidTo, ended.SupersededAt));
        Assert.Equal(first.Revision, ended.Revision);
        Assert.True(ended.Revision > before.Revision);
        Assert.Equal(Mar, ended.Validity!.End);
        Assert.Equal("moved away", ended.Validity.EndedReason);
        Assert.Equal((before.Age, before.OrdinalAge, before.VolumeAge, before.Stability, before.RecallCount, before.Content),
            (ended.Age, ended.OrdinalAge, ended.VolumeAge, ended.Stability, ended.RecallCount, ended.Content));

        // a second end changes nothing, and the first reason and instant stand
        var again = await endable.EndAsync(engine, new GraphEnd(id, "a different reason", Jun));
        Assert.Equal(GraphEndOutcome.AlreadyEnded, again.Outcome);
        var kept = (await store.GetAsync(engine, id))!;
        Assert.Equal(("moved away", Mar, ended.Revision), (kept.EndedReason, kept.ValidTo, kept.Revision));

        // an interval a writer closed sooner is never reopened by a later end
        var closed = await store.UpsertAsync(Write(engine, key, "lives in Oslo") with { ValidFrom = Jan, ValidTo = Mar });
        Assert.Equal(GraphEndOutcome.Ended, (await endable.EndAsync(engine, new GraphEnd(closed, "stated", Jun))).Outcome);
        Assert.Equal(Mar, (await store.GetAsync(engine, closed))!.ValidTo);
        // and one stated for later is brought forward
        var planned = await store.UpsertAsync(Write(engine, key, "lives in Bern") with { ValidFrom = Jan, ValidTo = Jun });
        Assert.Equal(GraphEndOutcome.Ended, (await endable.EndAsync(engine, new GraphEnd(planned, "stated", Mar))).Outcome);
        Assert.Equal(Mar, (await store.GetAsync(engine, planned))!.ValidTo);

        // a successor records the supersession at the instant; a different live one then refuses
        var replaced = await store.UpsertAsync(Write(engine, key, "lives in Lima") with { ValidFrom = Jan });
        Assert.Equal(GraphEndOutcome.Ended, (await endable.EndAsync(engine, new GraphEnd(replaced, "replaced", Mar, other))).Outcome);
        var successor = (await store.GetAsync(engine, replaced))!;
        Assert.Equal((other, Mar, "replaced"), (successor.SupersededBy, successor.SupersededAt, successor.EndedReason));
        // and an entry ended WITH a reason refuses a different successor rather than call it already ended
        Assert.Equal(GraphEndOutcome.Refused, (await endable.EndAsync(engine, new GraphEnd(replaced, "again", Jun, id))).Outcome);
        Assert.Equal(GraphEndOutcome.AlreadyEnded, (await endable.EndAsync(engine, new GraphEnd(replaced, "again", Jun, other))).Outcome);
        var superseded = await store.UpsertAsync(Write(engine, key, "lives in Nice"));
        await ((ITemporalMemoryGraphStore)store).SupersedeAsync(engine, [new GraphSupersession(superseded, other, Mar)]);
        Assert.Equal(GraphEndOutcome.Refused,
            (await endable.EndAsync(engine, new GraphEnd(superseded, "replaced", Jun, id))).Outcome);
        Assert.Null((await store.GetAsync(engine, superseded))!.EndedReason);

        Assert.Equal(GraphEndOutcome.Missing, (await endable.EndAsync(engine, new GraphEnd(987654, "x", Mar))).Outcome);
        Assert.Equal(GraphEndOutcome.Missing, (await endable.EndAsync("another-engine", new GraphEnd(id, "x", Mar))).Outcome);
    }

    /// <summary><b>Typed links are read by kind among a set, inside one task, and an untyped link is not one.</b> A recall's
    /// co-activation writes untyped edges, so it can neither create nor strengthen a typed one; an endpoint outside the
    /// task, or outside the set, is never reported.</summary>
    public static async Task Typed_links_are_read_by_kind_among_a_set_inside_one_task(IMemoryGraphStore store, string key)
    {
        var typed = Assert.IsAssignableFrom<ITypedLinkMemoryGraphStore>(store);
        const string engine = "tv-typed";
        var a = await store.UpsertAsync(Write(engine, key, "alpha claim"));
        var b = await store.UpsertAsync(Write(engine, key, "beta claim"));
        var c = await store.UpsertAsync(Write(engine, key, "gamma claim"));
        var outside = await store.UpsertAsync(Write(engine, key + "-elsewhere", "delta claim"));
        await store.LinkAsync(engine, a, b, "disputes", 1, false);
        await store.LinkAsync(engine, c, a, "amends", 1, false);
        await store.LinkAsync(engine, b, c, null, 1, true);          // an association, not a relation
        await store.LinkAsync(engine, a, c, "other-kind", 1, false);   // a kind nobody asked for
        await store.LinkAsync(engine, a, outside, "disputes", 1, false);

        var found = await typed.LinksAmongAsync(engine, key, [a, b, c, outside], ["disputes", "amends"]);

        Assert.Equal([new GraphTypedLink(c, a, "amends"), new GraphTypedLink(a, b, "disputes")],
            found.OrderBy(l => l.Kind, StringComparer.Ordinal).ThenBy(l => l.From));
        // a set that leaves one end out reports nothing for it, and nothing asked for is nothing returned
        Assert.Equal([new GraphTypedLink(c, a, "amends")], await typed.LinksAmongAsync(engine, key, [a, c], ["disputes", "amends"]));
        Assert.Empty(await typed.LinksAmongAsync(engine, key, [a, b, c], []));
        Assert.Empty(await typed.LinksAmongAsync(engine, key, [], ["disputes"]));
        Assert.Empty(await typed.LinksAmongAsync("another-engine", key, [a, b, c], ["disputes"]));

        // co-activation is untyped: strengthening an association leaves the typed set as it was
        await store.LinkAsync(engine, a, b, null, 5, true);
        Assert.Equal(2, (await typed.LinksAmongAsync(engine, key, [a, b, c], ["disputes", "amends"])).Count);
    }

    /// <summary><b>A confirmation stamps and changes nothing else, and never moves backwards.</b> It advances the revision but moves no
    /// decay state, a refresh keeps both the stamp and a stored re-check that the write does not restate, an older instant is
    /// unchanged, an expected revision that is not current changes nothing, and an ended entry is left alone.</summary>
    public static async Task Confirm_stamps_forward_only_keeps_through_a_refresh_and_moves_no_decay_state(
        IMemoryGraphStore store, string key)
    {
        var confirmable = Assert.IsAssignableFrom<IConfirmableMemoryGraphStore>(store);
        const string engine = "tv-confirm";
        var id = await store.UpsertAsync(Write(engine, key, "the vault door is red") with { Recheck = "check-17" });
        await Crowd(store, engine, key, 2);
        var before = (await store.GetAsync(engine, id))!;
        Assert.Equal(("check-17", null), (before.Recheck, before.ConfirmedAt));

        var stamped = await confirmable.ConfirmAsync(engine, new GraphConfirm(id, Mar));
        Assert.Equal(GraphConfirmOutcome.Stamped, stamped.Outcome);
        var node = (await store.GetAsync(engine, id))!;
        Assert.Equal((Mar, stamped.Revision), (node.ConfirmedAt, node.Revision));
        Assert.True(node.Revision > before.Revision);
        Assert.Equal((before.Age, before.OrdinalAge, before.Stability, before.RecallCount, before.Content),
            (node.Age, node.OrdinalAge, node.Stability, node.RecallCount, node.Content));

        // never backwards, and an equal instant is not a change either
        Assert.Equal(GraphConfirmOutcome.Unchanged, (await confirmable.ConfirmAsync(engine, new GraphConfirm(id, Jan))).Outcome);
        Assert.Equal(GraphConfirmOutcome.Unchanged, (await confirmable.ConfirmAsync(engine, new GraphConfirm(id, Mar))).Outcome);
        Assert.Equal(Mar, (await store.GetAsync(engine, id))!.ConfirmedAt);
        Assert.Equal(GraphConfirmOutcome.Stamped, (await confirmable.ConfirmAsync(engine, new GraphConfirm(id, Jun))).Outcome);

        // a refresh that names no re-check keeps the stored text and the stamp; one that names a re-check replaces the text only
        await store.UpsertAsync(Write(engine, key, "the vault door is red"));
        var kept = (await store.GetAsync(engine, id))!;
        Assert.Equal(("check-17", Jun), (kept.Recheck, kept.ConfirmedAt));
        await store.UpsertAsync(Write(engine, key, "the vault door is red") with { Recheck = "check-18" });
        var replaced = (await store.GetAsync(engine, id))!;
        Assert.Equal(("check-18", Jun), (replaced.Recheck, replaced.ConfirmedAt));

        // a stale expected revision changes nothing and reports the one found
        var stale = await confirmable.ConfirmAsync(engine, new GraphConfirm(id, Jun.AddDays(30), ExpectedRevision: before.Revision));
        Assert.Equal((GraphConfirmOutcome.Changed, replaced.Revision), (stale.Outcome, stale.Revision));
        Assert.Equal(Jun, (await store.GetAsync(engine, id))!.ConfirmedAt);

        // an ended entry is left alone, and a missing one is missing
        await ((IEndableMemoryGraphStore)store).EndAsync(engine, new GraphEnd(id, "stale", Jun.AddDays(1)));
        Assert.Equal(GraphConfirmOutcome.Ended, (await confirmable.ConfirmAsync(engine, new GraphConfirm(id, Jun.AddDays(60)))).Outcome);
        Assert.Equal(GraphConfirmOutcome.Missing, (await confirmable.ConfirmAsync(engine, new GraphConfirm(987654, Mar))).Outcome);
        Assert.Equal(GraphConfirmOutcome.Missing, (await confirmable.ConfirmAsync("another-engine", new GraphConfirm(id, Mar))).Outcome);
    }

    /// <summary><b>What is due is the live entries that carry a re-check and were last confirmed before an instant or never</b>, never
    /// confirmed first, inside the task and scope, bounded by the limit, and read without writing.</summary>
    public static async Task Due_reads_live_checkable_entries_never_confirmed_first(IMemoryGraphStore store, string key)
    {
        var confirmable = Assert.IsAssignableFrom<IConfirmableMemoryGraphStore>(store);
        const string engine = "tv-due";
        var never = await store.UpsertAsync(Write(engine, key, "never checked") with { Recheck = "a" });
        var old = await store.UpsertAsync(Write(engine, key, "checked long ago") with { Recheck = "b" });
        var recent = await store.UpsertAsync(Write(engine, key, "checked lately") with { Recheck = "c" });
        await store.UpsertAsync(Write(engine, key, "no re-check at all"));
        var ended = await store.UpsertAsync(Write(engine, key, "ended") with { Recheck = "d" });
        var later = await store.UpsertAsync(Write(engine, key, "starts later") with { Recheck = "e", ValidFrom = Jun.AddYears(5) });
        await store.UpsertAsync(Write(engine, key + "-elsewhere", "another task") with { Recheck = "f" });
        await confirmable.ConfirmAsync(engine, new GraphConfirm(old, Jan));
        await confirmable.ConfirmAsync(engine, new GraphConfirm(recent, Jun));
        await confirmable.EndAsync(engine, new GraphEnd(ended, "stale", Mar));
        var before = (await store.GetAsync(engine, never))!;

        var due = await confirmable.DueAsync(engine, key, "s", Mar, Jun.AddMonths(1), 10);

        Assert.Equal([never, old], due.Select(n => n.Id));   // never-confirmed first, then the longest unconfirmed
        Assert.DoesNotContain(due, n => n.Id == later);        // not valid yet at the instant asked
        Assert.Equal(("a", null), (due[0].Recheck, due[0].ConfirmedAt));
        Assert.Equal([never], (await confirmable.DueAsync(engine, key, "s", Mar, Jun.AddMonths(1), 1)).Select(n => n.Id));
        Assert.Empty(await confirmable.DueAsync(engine, key, "s", Mar, Jun.AddMonths(1), 0));
        Assert.Empty(await confirmable.DueAsync(engine, key, "other-scope", Mar, Jun.AddMonths(1), 10));
        Assert.Equal(3, (await confirmable.DueAsync(engine, key, null, Jun.AddYears(1), Jun.AddMonths(1), 10)).Count);   // everything checked before then
        Assert.Equal((before.RecallCount, before.Revision, before.ConfirmedAt), ((await store.GetAsync(engine, never))!.RecallCount,
            (await store.GetAsync(engine, never))!.Revision, (await store.GetAsync(engine, never))!.ConfirmedAt));
    }

    /// <summary><b>An end applies only to the revision it was reviewed on.</b> A rewrite that keeps the validity and
    /// changes the headline advances the revision, so the end reviewed before it changes nothing and reports the one it
    /// found; a recall's touch and a link advance nothing; a supersession and an end do.</summary>
    public static async Task End_applies_only_to_the_revision_it_was_reviewed_on(IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-revision";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var other = await store.UpsertAsync(Write(engine, key, "lives in Rome"));
        var reviewed = (await store.GetAsync(engine, id))!.Revision!.Value;

        // what a recall does moves no revision
        await store.TouchAsync(engine, [new GraphTouch(id, 5)]);
        await store.LinkAsync(engine, id, other, null, 1, true);
        Assert.Equal(reviewed, (await store.GetAsync(engine, id))!.Revision);

        // a rewrite that keeps the validity and changes the headline does
        await store.UpsertAsync(Write(engine, key, "lives in Paris") with { Headline = "reviewed claim, since reworded" });
        var rewritten = (await store.GetAsync(engine, id))!;
        Assert.True(rewritten.Revision > reviewed);
        Assert.Equal((Jan, null), (rewritten.ValidFrom, rewritten.ValidTo));

        var stale = await endable.EndAsync(engine, new GraphEnd(id, "outdated", Mar, ExpectedRevision: reviewed));
        Assert.Equal((GraphEndOutcome.Changed, rewritten.Revision), (stale.Outcome, stale.Revision));
        var untouched = (await store.GetAsync(engine, id))!;
        Assert.Null(untouched.EndedReason);
        Assert.Null(untouched.ValidTo);
        Assert.Equal(rewritten.Revision, untouched.Revision);

        // a fresh review of the revision found applies
        var applied = await endable.EndAsync(engine, new GraphEnd(id, "outdated", Mar, ExpectedRevision: rewritten.Revision));
        Assert.Equal(GraphEndOutcome.Ended, applied.Outcome);

        // a supersession advances it too
        var before = (await store.GetAsync(engine, other))!.Revision;
        await ((ITemporalMemoryGraphStore)store).SupersedeAsync(engine, [new GraphSupersession(other, id, Mar)]);
        Assert.True((await store.GetAsync(engine, other))!.Revision > before);
    }

    /// <summary><b>A refresh that changes nothing moves no revision, on every backend</b>, so an end reviewed before an identical
    /// re-remember still applies; restating the same headline, grade, metadata (in another order) or start is no change, and a new
    /// signal bag is decay state, not the entry. A refresh that does change the entry still moves it.</summary>
    public static async Task A_refresh_that_changes_nothing_moves_no_revision(IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-revision-repeat";
        var write = Write(engine, key, "lives in Paris") with
        {
            ValidFrom = Jan, Metadata = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" },
        };
        var id = await store.UpsertAsync(write);
        var reviewed = (await store.GetAsync(engine, id))!.Revision!.Value;

        await store.UpsertAsync(write);
        await store.UpsertAsync(write with { Metadata = new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" } });
        await store.UpsertAsync(write with { Signals = MemorySignals.From([new("salience", 3)]) });
        await store.UpsertAsync(write with { Metadata = null, ValidFrom = null, GradeStated = false, HeadlineStated = false });
        Assert.Equal(reviewed, (await store.GetAsync(engine, id))!.Revision);

        var other = await store.UpsertAsync(Write(engine, key, "likes tea"));
        var before = (await store.GetAsync(engine, other))!.Revision!.Value;
        await store.UpsertAsync(Write(engine, key, "likes tea") with { Headline = "reworded" });
        var changed = (await store.GetAsync(engine, other))!.Revision!.Value;
        Assert.True(changed > before);
        await store.UpsertAsync(Write(engine, key, "likes tea") with { Headline = "reworded", ValidTo = Jun });
        Assert.True((await store.GetAsync(engine, other))!.Revision > changed);

        var ended = await endable.EndAsync(engine, new GraphEnd(id, "moved away", Mar, ExpectedRevision: reviewed));
        Assert.Equal(GraphEndOutcome.Ended, ended.Outcome);
    }

    /// <summary><b>A conditional delete removes an entry only while it reads as judged</b>, on every backend: a touch, a link, an
    /// identical re-remember and a rewrite each keep it, though only the rewrite moves its revision; a judgement read after them
    /// removes it, with its edges; an entry another engine holds is never removed.</summary>
    public static async Task A_conditional_delete_keeps_an_entry_changed_since_its_judgement(IMemoryGraphStore store, string key)
    {
        var conditional = Assert.IsAssignableFrom<IConditionalDeleteMemoryGraphStore>(store);
        const string engine = "tv-delete-judged";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris"));
        var other = await store.UpsertAsync(Write(engine, key, "likes tea"));
        await Crowd(store, engine, key, 3);

        async Task<IReadOnlyList<long>> DeleteAfter(Func<Task> write)
        {
            var judged = (await store.GetAsync(engine, id))!;
            await write();
            return await conditional.DeleteIfUnchangedAsync(engine, [judged]);
        }

        Assert.Empty(await DeleteAfter(() => store.TouchAsync(engine, [new GraphTouch(id, Stability)])));
        Assert.Empty(await DeleteAfter(() => store.LinkAsync(engine, id, other, null, 1, true)));
        Assert.Empty(await DeleteAfter(() => store.UpsertAsync(Write(engine, key, "lives in Paris"))));
        Assert.Empty(await DeleteAfter(() => store.UpsertAsync(Write(engine, key, "lives in Paris") with { Headline = "reworded" })));
        Assert.Empty(await conditional.DeleteIfUnchangedAsync("another engine", [(await store.GetAsync(engine, id))!]));
        Assert.NotNull(await store.GetAsync(engine, id));

        Assert.Equal([id], await conditional.DeleteIfUnchangedAsync(engine, [(await store.GetAsync(engine, id))!]));
        Assert.Null(await store.GetAsync(engine, id));
        Assert.Equal(0, (await store.GetAsync(engine, other))!.Degree + (await store.NeighboursAsync(engine, key,
            new GraphNeighbourRequest([other], 10))).Count);
        Assert.Empty(await conditional.DeleteIfUnchangedAsync(engine, []));
    }

    /// <summary><b>A supersession with no reason and no revision is a remember that supersedes, made one change</b>, on every
    /// backend: each predecessor takes the successor whatever revision it holds, stores no reason, keeps one it already carries, and a
    /// repeat applies again as the two steps did.</summary>
    public static async Task A_reasonless_unjudged_supersession_ends_as_a_remember_would(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        var endable = (IEndableMemoryGraphStore)store;
        const string engine = "tv-supersede-plain";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var london = await store.UpsertAsync(Write(engine, key, "works in London") with { ValidFrom = Jan });
        await endable.EndAsync(engine, new GraphEnd(london, "contract ended", Mar));
        await store.UpsertAsync(Write(engine, key, "lives in Paris") with { Headline = "reworded" });
        var rome = Write(engine, key, "lives and works in Rome") with { ValidFromIfUnset = Jun };

        var first = await atomic.SupersedeWithAsync(rome, [new GraphPredecessor(paris), new GraphPredecessor(london)], null, Jun, null);
        var again = await atomic.SupersedeWithAsync(rome, [new GraphPredecessor(paris), new GraphPredecessor(london)], null, Jun, null);

        Assert.True(first.Applied && again.Applied);
        Assert.Equal(first.SuccessorId, again.SuccessorId);
        Assert.All(first.Predecessors.Concat(again.Predecessors), p => Assert.Equal(GraphPredecessorStanding.Ended, p.Standing));
        var endedParis = (await store.GetAsync(engine, paris))!;
        Assert.Equal((first.SuccessorId, Jun, (string?)null), (endedParis.SupersededBy, endedParis.SupersededAt, endedParis.EndedReason));
        var endedLondon = (await store.GetAsync(engine, london))!;
        Assert.Equal((first.SuccessorId, "contract ended"), (endedLondon.SupersededBy, endedLondon.EndedReason));
        Assert.Null((await store.GetAsync(engine, first.SuccessorId!.Value))!.EndedReason);
    }

    /// <summary><b>A keyed supersession with no reason, repeated, answers each predecessor <c>Ended</c></b> on every backend: an
    /// entry the successor took over has ended, whether or not the end carries a reason.</summary>
    public static async Task A_keyed_reasonless_supersession_repeated_answers_its_predecessors_ended(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-supersede-plain-key";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var rome = Write(engine, key, "lives in Rome") with { ValidFrom = Mar };
        var op = Op("plain-1", key, MemoryOperationKind.Supersede, "fp-plain", Jun);

        var first = await atomic.SupersedeWithAsync(rome, [new GraphPredecessor(paris)], null, Mar, op);
        var again = await atomic.SupersedeWithAsync(rome, [new GraphPredecessor(paris)], null, Mar, op with { At = Jun.AddDays(1) });

        Assert.True(first.Applied && again.Applied && again.Replayed);
        Assert.Equal(first.SuccessorId, again.SuccessorId);
        Assert.Null((await store.GetAsync(engine, paris))!.EndedReason);
        Assert.Equal(GraphPredecessorStanding.Ended, again.Predecessors.Single().Standing);
    }

    /// <summary><b>A re-remember that states no validity keeps an end</b>, and so does a use: the end is not decay
    /// state, so nothing a recall, a touch or a refresh does restores the entry's currency.</summary>
    public static async Task An_end_survives_a_refresh_and_a_touch(IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-end-sticks";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        await endable.EndAsync(engine, new GraphEnd(id, "moved away", Mar));

        await store.UpsertAsync(Write(engine, key, "lives in Paris"));
        await store.TouchAsync(engine, [new GraphTouch(id, 50)]);

        var node = (await store.GetAsync(engine, id))!;
        Assert.Equal(("moved away", Mar), (node.EndedReason, node.ValidTo));
        Assert.False(node.Validity!.IsValidAt(Mar));
    }

    /// <summary><b>A refresh never moves the bounds of an entry an end recorded</b>: a write of its content that STATES a start, an
    /// end or a start-if-unset lands on the entry (its identity) and leaves the interval the end closed, so a restated claim never
    /// reopens it. A live entry's stated bound still replaces (<see cref="Temporal_refresh_replaces_a_stated_bound_and_keeps_an_unstated_one"/>).</summary>
    public static async Task Refresh_OfAnEndedEntry_KeepsItsEnd(IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-refresh-ended";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var untimed = await store.UpsertAsync(Write(engine, key, "likes tea"));
        await endable.EndAsync(engine, new GraphEnd(id, "moved away", Mar));
        await endable.EndAsync(engine, new GraphEnd(untimed, "stopped", Mar));

        await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Mar, ValidTo = Jun.AddMonths(6) });
        await store.UpsertAsync(Write(engine, key, "likes tea") with { ValidFromIfUnset = Jun });

        var paris = (await store.GetAsync(engine, id))!;
        Assert.Equal((Jan, Mar, "moved away"), (paris.ValidFrom, paris.ValidTo, paris.EndedReason));
        Assert.False(paris.Validity!.IsValidAt(Jun));
        var tea = (await store.GetAsync(engine, untimed))!;
        Assert.Equal(((DateTimeOffset?)null, Mar), (tea.ValidFrom, tea.ValidTo));
    }

    /// <summary><b>Two ends racing one entry land exactly one.</b> The test and the write are one statement, or one
    /// critical section, so the loser reports <see cref="GraphEndOutcome.AlreadyEnded"/> or
    /// <see cref="GraphEndOutcome.Changed"/> rather than a second write.</summary>
    public static async Task Racing_ends_apply_once(IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-end-race";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var revision = (await store.GetAsync(engine, id))!.Revision;

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            endable.EndAsync(engine, new GraphEnd(id, $"reason {i}", Mar, ExpectedRevision: revision))));

        Assert.Single(results, r => r.Outcome == GraphEndOutcome.Ended);
        Assert.All(results.Where(r => r.Outcome != GraphEndOutcome.Ended),
            r => Assert.Contains(r.Outcome, new[] { GraphEndOutcome.AlreadyEnded, GraphEndOutcome.Changed }));
        Assert.StartsWith("reason ", (await store.GetAsync(engine, id))!.EndedReason, StringComparison.Ordinal);
    }

    /// <summary>An entry another engine holds, or none, is never ended by this one — the engine name scopes it as it
    /// does every other write here.</summary>
    public static async Task Supersede_writes_nothing_for_an_entry_the_engine_does_not_hold(
        IMemoryGraphStore store, string key)
    {
        var temporal = Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        var mine = await store.UpsertAsync(Write("tv-mine", key, "mine"));
        var theirs = await store.UpsertAsync(Write("tv-theirs", key, "theirs"));

        var written = await temporal.SupersedeAsync("tv-mine",
            [new GraphSupersession(theirs, mine, Mar), new GraphSupersession(long.MaxValue - 1, mine, Mar)]);

        Assert.Equal(0, written);
        Assert.Null((await store.GetAsync("tv-theirs", theirs))!.SupersededAt);
    }

    /// <summary><b>Removing a successor does not reopen what it superseded.</b> The ended entry keeps its end — the
    /// entry that ended it is gone, not the fact that it ended — and the dangling number cannot name another entry,
    /// because ids are never reissued.</summary>
    public static async Task Removing_a_successor_leaves_the_superseded_entry_ended(IMemoryGraphStore store, string key)
    {
        var temporal = Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        const string engine = "tv-removed";
        var old = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var next = await store.UpsertAsync(Write(engine, key, "lives in Berlin") with { ValidFrom = Mar });
        await temporal.SupersedeAsync(engine, [new GraphSupersession(old, next, Mar)]);

        Assert.Equal(1, await store.DeleteAsync(engine, [next]));

        var ended = (await store.GetAsync(engine, old))!;
        Assert.Equal(Mar, ended.SupersededAt);
        Assert.False(ended.Validity!.IsValidAt(Jun));
        var reissued = await store.UpsertAsync(Write(engine, key, "lives in Rome"));
        Assert.NotEqual(next, reissued);

        // a successor that no longer exists is no successor: the entry it ended can be superseded again
        Assert.Equal(1, await temporal.SupersedeAsync(engine, [new GraphSupersession(old, reissued, Jun)]));
        var retaken = (await store.GetAsync(engine, old))!;
        Assert.Equal(reissued, retaken.SupersededBy);
        Assert.Equal(Jun, retaken.SupersededAt);
    }

    /// <summary>An entry exported with its valid time and imported into another engine arrives with the same interval,
    /// and the end a successor recorded is restored through <c>SupersedeAsync</c> — with the successor's NEW id, or none
    /// when it was not carried.</summary>
    public static async Task Portable_import_carries_valid_time_and_supersession(IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        var temporal = Assert.IsAssignableFrom<ITemporalMemoryGraphStore>(store);
        const string source = "tv-port-src", target = "tv-port-dst";
        var old = await store.UpsertAsync(Write(source, key, "lives in Paris") with { ValidFrom = Jan, ValidTo = Jun });
        var next = await store.UpsertAsync(Write(source, key, "lives in Berlin") with { ValidFrom = Mar });
        await temporal.SupersedeAsync(source, [new GraphSupersession(old, next, Mar)]);

        var exported = await portable.ExportAsync(source, key, "s");
        var carriedOld = exported.Nodes.Single(n => n.Id == old);
        Assert.Equal(next, carriedOld.SupersededBy);
        Assert.Equal(Mar, carriedOld.SupersededAt);

        var results = await portable.ImportNodesAsync(target, key + "-to",
            [.. exported.Nodes.Select(n => Carried(n, exported.Subjects)
                with { ValidFrom = n.ValidFrom, ValidTo = n.ValidTo, SupersededAt = n.SupersededAt })]);
        var map = exported.Nodes.Select((n, i) => (n.Id, results[i].Id)).ToDictionary(p => p.Item1, p => p.Item2);

        // the END lands with the insert — an import cut short here leaves it ended with none named, never open
        var ended = (await store.GetAsync(target, map[old]))!;
        Assert.Equal(Mar, ended.SupersededAt);
        Assert.Null(ended.SupersededBy);
        Assert.False(ended.Validity!.IsValidAt(Jun));

        await temporal.SupersedeAsync(target,
            [.. exported.Nodes.Where(n => n.SupersededBy is not null)
                .Select(n => new GraphSupersession(map[n.Id], map[n.SupersededBy!.Value], n.SupersededAt!.Value))]);

        var imported = (await store.GetAsync(target, map[old]))!;
        Assert.Equal(Jan, imported.ValidFrom);
        Assert.Equal(Jun, imported.ValidTo);
        Assert.Equal(Mar, imported.SupersededAt);
        Assert.Equal(map[next], imported.SupersededBy);
        var successor = (await store.GetAsync(target, map[next]))!;
        Assert.Equal(Mar, successor.ValidFrom);
        Assert.Null(successor.ValidTo);
        Assert.Null(successor.SupersededAt);
    }

    // ---- keyed calls and their receipts (docs/DECISIONS.md D242) ----------------------------------------------

    private static GraphOperationKey Op(string key, string task, MemoryOperationKind kind, string fingerprint, DateTimeOffset at,
        int days = 30) => new(key, task, kind, fingerprint, at, at.AddDays(days));

    /// <summary><b>A keyed remember repeated is answered by its receipt and moves nothing</b>: the same id, one revision step, no
    /// position advanced — the engine's other entries do not age by a write that did not happen.</summary>
    public static async Task A_keyed_remember_repeated_leaves_one_revision_step(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-remember";
        var probe = await store.UpsertAsync(Write(engine, key, "an unrelated probe"));
        var op = Op("remember-1", key, MemoryOperationKind.Remember, "fp-a", Jun);

        var first = await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"), op);

        Assert.False(first.Replayed);
        Assert.Equal(MemoryOperationOutcome.Created, first.Receipt!.Outcome);
        var held = (await store.GetAsync(engine, first.Value))!;
        Assert.Equal((first.Value, held.Revision), (first.Receipt.NodeId, first.Receipt.Revision));
        var probeAge = (await store.GetAsync(engine, probe))!.OrdinalAge;

        var again = await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"), op with { At = Jun.AddDays(2) });

        Assert.True(again.Replayed);
        Assert.Equal((first.Value, MemoryOperationOutcome.Created), (again.Value, again.Receipt!.Outcome));
        Assert.Equal(held.Revision, (await store.GetAsync(engine, first.Value))!.Revision);
        Assert.Equal(probeAge, (await store.GetAsync(engine, probe))!.OrdinalAge);
    }

    /// <summary><b>A remember that lands on content already held reports <see cref="MemoryOperationOutcome.Refreshed"/></b>, whoever
    /// wrote it first — the outcome is read from the identity the insert found, not from the caller's history.</summary>
    public static async Task A_keyed_remember_landing_on_held_content_reports_refreshed(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-refresh";
        var other = await store.UpsertAsync(Write(engine, key, "another writer's fact"));

        var landed = await keyed.UpsertKeyedAsync(Write(engine, key, "another writer's fact"),
            Op("remember-2", key, MemoryOperationKind.Remember, "fp-a", Jun));

        Assert.Equal((other, MemoryOperationOutcome.Refreshed), (landed.Value, landed.Receipt!.Outcome));
    }

    /// <summary><b>A keyed relation repeated adds no weight.</b></summary>
    public static async Task A_keyed_relation_repeated_adds_no_weight(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-relate";
        var from = await store.UpsertAsync(Write(engine, key, "the claim"));
        var to = await store.UpsertAsync(Write(engine, key, "the doubt"));
        var op = Op("relate-1", key, MemoryOperationKind.Relate, "fp-r", Jun);

        var first = await keyed.LinkKeyedAsync(engine, from, to, "disputes", 1, op);
        var again = await keyed.LinkKeyedAsync(engine, from, to, "disputes", 1, op with { At = Jun.AddDays(1) });

        Assert.True(first.Value);
        Assert.False(first.Replayed);
        Assert.True(again.Replayed);
        Assert.Equal(1, (await store.NeighboursAsync(engine, key, [from], 10)).Single().EdgeWeight);
        Assert.Equal(first.Receipt!.NodeId, from);
    }

    /// <summary><b>A keyed link names the engine that holds both its ends.</b> An id another engine holds writes no edge and leaves
    /// no receipt, from either end; the same call inside one engine still writes.</summary>
    public static async Task A_keyed_link_across_engines_writes_no_edge_and_no_receipt(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        var counting = Assert.IsAssignableFrom<ICountableMemoryGraphStore>(store);
        const string engine = "tv-link-a", other = "tv-link-b";
        var mine = await store.UpsertAsync(Write(engine, key, "held by the first engine"));
        var mate = await store.UpsertAsync(Write(engine, key, "also held by the first engine"));
        var theirs = await store.UpsertAsync(Write(other, key, "held by the second engine"));

        var toOther = await keyed.LinkKeyedAsync(engine, mine, theirs, "disputes", 1,
            Op("link-to", key, MemoryOperationKind.Relate, "fp-a", Jun));
        var fromOther = await keyed.LinkKeyedAsync(engine, theirs, mine, "disputes", 1,
            Op("link-from", key, MemoryOperationKind.Relate, "fp-b", Jun));

        Assert.False(toOther.Value);
        Assert.Null(toOther.Receipt);
        Assert.False(fromOther.Value);
        Assert.Null(fromOther.Receipt);
        Assert.Equal(0, (await counting.CountAsync(engine, key, null)).Links);
        Assert.Equal(0, (await counting.CountAsync(other, key, null)).Links);
        Assert.Null(await keyed.ReceiptAsync(engine, key, "link-to", Jun));

        var inside = await keyed.LinkKeyedAsync(engine, mine, mate, "disputes", 1,
            Op("link-in", key, MemoryOperationKind.Relate, "fp-c", Jun));
        Assert.True(inside.Value);
        Assert.Equal(1, (await counting.CountAsync(engine, key, null)).Links);
    }

    /// <summary><b>A keyed confirmation repeated stamps once</b>: the repeat reports <see cref="GraphConfirmOutcome.Unchanged"/> with
    /// the receipt's revision, and a LATER instant on the repeat is not stamped either.</summary>
    public static async Task A_keyed_confirmation_repeated_stamps_once(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-confirm";
        var id = await store.UpsertAsync(Write(engine, key, "the deploy key is in the vault") with { Recheck = "ask the vault" });
        var op = Op("confirm-1", key, MemoryOperationKind.Confirm, "fp-c", Jun);

        var first = await keyed.ConfirmKeyedAsync(engine, new GraphConfirm(id, Mar), op);
        var stamped = (await store.GetAsync(engine, id))!;
        var again = await keyed.ConfirmKeyedAsync(engine, new GraphConfirm(id, Jun), op with { At = Jun.AddDays(1) });

        Assert.Equal(GraphConfirmOutcome.Stamped, first.Value.Outcome);
        Assert.True(again.Replayed);
        Assert.Equal((GraphConfirmOutcome.Unchanged, stamped.Revision), (again.Value.Outcome, again.Value.Revision));
        var after = (await store.GetAsync(engine, id))!;
        Assert.Equal((Mar, stamped.Revision), (after.ConfirmedAt, after.Revision));
    }

    /// <summary><b>A keyed end repeated answers <see cref="GraphEndOutcome.AlreadyEnded"/> from the receipt</b> — even when the repeat
    /// carries the revision the first one was reviewed on, which an un-keyed repeat would refuse as changed.</summary>
    public static async Task A_keyed_end_repeated_answers_already_ended_from_the_receipt(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-end";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var reviewed = (await store.GetAsync(engine, id))!.Revision;
        var op = Op("end-1", key, MemoryOperationKind.End, "fp-e", Jun);

        var first = await keyed.EndKeyedAsync(engine, new GraphEnd(id, "moved away", Mar, ExpectedRevision: reviewed), op);
        var again = await keyed.EndKeyedAsync(engine, new GraphEnd(id, "moved away", Mar, ExpectedRevision: reviewed),
            op with { At = Jun.AddDays(1) });

        Assert.Equal(GraphEndOutcome.Ended, first.Value.Outcome);
        Assert.True(again.Replayed);
        Assert.Equal((GraphEndOutcome.AlreadyEnded, first.Value.Revision), (again.Value.Outcome, again.Value.Revision));
        Assert.Equal(first.Value.Revision, (await store.GetAsync(engine, id))!.Revision);
    }

    /// <summary><b>A key reused for another call is refused and applies nothing</b> — another fingerprint, or another kind.</summary>
    public static async Task A_reused_key_with_other_content_is_refused(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-conflict";
        var id = (await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"),
            Op("shared", key, MemoryOperationKind.Remember, "fp-a", Jun))).Value;
        var revision = (await store.GetAsync(engine, id))!.Revision;

        await Assert.ThrowsAsync<MemoryKeyConflictException>(() => keyed.UpsertKeyedAsync(Write(engine, key, "lives in Rome"),
            Op("shared", key, MemoryOperationKind.Remember, "fp-b", Jun)));
        await Assert.ThrowsAsync<MemoryKeyConflictException>(() => keyed.EndKeyedAsync(engine, new GraphEnd(id, "moved", Mar),
            Op("shared", key, MemoryOperationKind.End, "fp-a", Jun)));

        Assert.Equal(revision, (await store.GetAsync(engine, id))!.Revision);
        Assert.Null((await store.GetAsync(engine, id))!.EndedReason);
        Assert.Single(await store.SeedAsync(engine, key, "s", null, 10));
    }

    /// <summary><b>A call that changed nothing leaves no receipt</b>, so its key is still free for the call that will: a stale
    /// revision is not an answer.</summary>
    public static async Task A_call_that_took_no_effect_leaves_no_receipt(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-noeffect";
        var id = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var current = (await store.GetAsync(engine, id))!.Revision!.Value;
        var op = Op("end-2", key, MemoryOperationKind.End, "fp-e", Jun);

        var stale = await keyed.EndKeyedAsync(engine, new GraphEnd(id, "moved", Mar, ExpectedRevision: current + 5), op);

        Assert.Equal(GraphEndOutcome.Changed, stale.Value.Outcome);
        Assert.Null(stale.Receipt);
        Assert.Null(await keyed.ReceiptAsync(engine, key, "end-2", Jun));
        var landed = await keyed.EndKeyedAsync(engine, new GraphEnd(id, "moved", Mar, ExpectedRevision: current), op);
        Assert.Equal(GraphEndOutcome.Ended, landed.Value.Outcome);
        Assert.NotNull(landed.Receipt);
    }

    /// <summary><b>A receipt reads without effect, names its expiry, and is scoped to (engine, task)</b>.</summary>
    public static async Task A_receipt_reads_without_effect_and_is_scoped_to_its_task(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-read";
        var id = (await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"),
            Op("read-1", key, MemoryOperationKind.Remember, "fp-a", Jun, days: 7))).Value;
        var revision = (await store.GetAsync(engine, id))!.Revision;

        var read = await keyed.ReceiptAsync(engine, key, "read-1", Jun.AddDays(1));
        await keyed.ReceiptAsync(engine, key, "read-1", Jun.AddDays(1));

        Assert.Equal((MemoryOperationKind.Remember, id, Jun.AddDays(7)), (read!.Kind, read.NodeId, read.ExpiresAt));
        Assert.Equal(revision, (await store.GetAsync(engine, id))!.Revision);
        Assert.Null(await keyed.ReceiptAsync(engine, key + "-another-task", "read-1", Jun.AddDays(1)));
        Assert.Null(await keyed.ReceiptAsync("another-engine", key, "read-1", Jun.AddDays(1)));
        // the same key in another task is another key
        var elsewhere = await keyed.UpsertKeyedAsync(Write(engine, key + "-another-task", "lives in Paris"),
            Op("read-1", key + "-another-task", MemoryOperationKind.Remember, "fp-z", Jun));
        Assert.False(elsewhere.Replayed);
    }

    /// <summary><b>An expired receipt is purged by a later keyed write, and its key is a new call.</b> The library runs no timer: the
    /// receipt stops answering at its expiry, and the next keyed write of the engine removes it.</summary>
    public static async Task An_expired_receipt_is_purged_and_its_key_is_new(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-expiry";
        var first = await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"),
            Op("old", key, MemoryOperationKind.Remember, "fp-a", Jan, days: 30));
        var later = Jan.AddDays(31);

        Assert.Null(await keyed.ReceiptAsync(engine, key, "old", later));   // expired: reads as none before anything purges it
        await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Rome"), Op("newer", key, MemoryOperationKind.Remember, "fp-b", later));
        Assert.Null(await keyed.ReceiptAsync(engine, key, "old", Jan.AddDays(5)));   // purged, so even an earlier clock finds nothing

        var again = await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"),
            Op("old", key, MemoryOperationKind.Remember, "fp-a", later));

        Assert.False(again.Replayed);
        Assert.Equal(MemoryOperationOutcome.Refreshed, again.Receipt!.Outcome);
        Assert.Equal(later.AddDays(30), again.Receipt.ExpiresAt);
    }

    /// <summary><b>Racing repeats of one key land once</b>: exactly one call applies and the rest answer its receipt.</summary>
    public static async Task Racing_keyed_repeats_land_once(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-race";
        var op = Op("race", key, MemoryOperationKind.Remember, "fp-a", Jun);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"), op)));

        Assert.Single(results, r => !r.Replayed);
        Assert.Single(results.Select(r => r.Value).Distinct());
        var held = (await store.GetAsync(engine, results[0].Value))!;
        Assert.Equal(results.Single(r => !r.Replayed).Receipt!.Revision, held.Revision);
        Assert.Single(await store.SeedAsync(engine, key, "s", null, 10));
    }

    /// <summary><b>Racing repeats of a guarded end or confirmation answer the winner's receipt</b>: a loser whose revision guard no longer
    /// matches because the winner just moved the entry still answers <see cref="GraphEndOutcome.AlreadyEnded"/> or
    /// <see cref="GraphConfirmOutcome.Unchanged"/> with the receipt, never <c>Changed</c> with none.</summary>
    public static async Task Racing_keyed_ends_and_confirmations_answer_the_winners_receipt(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-race-guard";
        var ending = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var endRevision = await Revision(store, engine, ending);
        var endOp = Op("race-end", key, MemoryOperationKind.End, "fp-e", Jun);
        var ends = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            keyed.EndKeyedAsync(engine, new GraphEnd(ending, "moved", Mar, ExpectedRevision: endRevision), endOp)));

        Assert.Single(ends, r => !r.Replayed);
        Assert.All(ends, r => Assert.NotNull(r.Receipt));
        Assert.All(ends.Where(r => r.Replayed), r => Assert.Equal(GraphEndOutcome.AlreadyEnded, r.Value.Outcome));

        var checking = await store.UpsertAsync(Write(engine, key, "the deploy key is in the vault") with { Recheck = "ask the vault" });
        var confirmRevision = await Revision(store, engine, checking);
        var confirmOp = Op("race-confirm", key, MemoryOperationKind.Confirm, "fp-c", Jun);
        var confirms = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            keyed.ConfirmKeyedAsync(engine, new GraphConfirm(checking, Mar, ExpectedRevision: confirmRevision), confirmOp)));

        Assert.Single(confirms, r => !r.Replayed);
        Assert.All(confirms, r => Assert.NotNull(r.Receipt));
        Assert.All(confirms.Where(r => r.Replayed), r => Assert.Equal(GraphConfirmOutcome.Unchanged, r.Value.Outcome));
    }

    // ---- a supersession applied as one change (docs/DECISIONS.md D242) --------------------------------------------

    private static async Task<long> Revision(IMemoryGraphStore store, string engine, long id) =>
        (await store.GetAsync(engine, id))!.Revision!.Value;

    /// <summary><b>One call stores the successor and ends every predecessor, each guarded by the revision read</b>: afterwards the
    /// successor is current, every predecessor is ended by it with the reason, and none of their decay state moved.</summary>
    public static async Task A_supersession_stores_the_successor_and_ends_every_predecessor(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var london = await store.UpsertAsync(Write(engine, key, "works in London") with { ValidFrom = Jan });
        var before = (await store.GetAsync(engine, paris))!;

        var result = await atomic.SupersedeWithAsync(Write(engine, key, "lives and works in Rome") with { ValidFrom = Mar },
            [new GraphPredecessor(paris, await Revision(store, engine, paris)), new GraphPredecessor(london, await Revision(store, engine, london))],
            "relocated", Mar, null);

        Assert.True(result.Applied);
        Assert.All(result.Predecessors, p => Assert.Equal(GraphPredecessorStanding.Ended, p.Standing));
        var rome = (await store.GetAsync(engine, result.SuccessorId!.Value))!;
        Assert.Equal((Mar, null, result.SuccessorRevision), (rome.ValidFrom, rome.EndedReason, rome.Revision));
        foreach (var id in new[] { paris, london })
        {
            var ended = (await store.GetAsync(engine, id))!;
            Assert.Equal(("relocated", rome.Id, Mar), (ended.EndedReason, ended.SupersededBy, ended.SupersededAt));
            Assert.Equal(result.Predecessors.Single(p => p.Id == id).Revision, ended.Revision);
        }
        var after = (await store.GetAsync(engine, paris))!;
        Assert.Equal((before.Stability, before.RecallCount, before.Content), (after.Stability, after.RecallCount, after.Content));
        Assert.Null(result.Receipt);
    }

    /// <summary><b>One stale revision stores nothing</b>: the successor is absent, no predecessor is ended, the engine's position is
    /// where it was, and the result says which predecessors moved and their revisions.</summary>
    public static async Task One_stale_predecessor_stores_nothing_and_says_which_moved(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic-stale";
        var fresh = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var stale = await store.UpsertAsync(Write(engine, key, "works in London") with { ValidFrom = Jan });
        var reviewed = await Revision(store, engine, stale);
        await store.UpsertAsync(Write(engine, key, "works in London") with { Headline = "reworded since the review" });
        var current = await Revision(store, engine, stale);
        var probeAge = (await store.GetAsync(engine, fresh))!.OrdinalAge;
        var op = Op("atomic-stale", key, MemoryOperationKind.Supersede, "fp-s", Jun);
        var freshRevision = await Revision(store, engine, fresh);

        var result = await atomic.SupersedeWithAsync(Write(engine, key, "lives and works in Rome") with { ValidFrom = Mar },
            [new GraphPredecessor(fresh, freshRevision), new GraphPredecessor(stale, reviewed)], "relocated", Mar, op);

        Assert.False(result.Applied);
        Assert.Null(result.SuccessorId);
        Assert.Null(result.Receipt);
        Assert.Equal([(fresh, GraphPredecessorStanding.Unmoved), (stale, GraphPredecessorStanding.Changed)],
            result.Predecessors.Select(p => (p.Id, p.Standing)));
        Assert.Equal(current, result.Predecessors.Single(p => p.Id == stale).Revision);
        // an unmoved predecessor reports the revision it still has, not the one its rolled-back end would have written
        Assert.Equal(freshRevision, result.Predecessors.Single(p => p.Id == fresh).Revision);
        Assert.Equal(freshRevision, await Revision(store, engine, fresh));
        Assert.Equal(2, (await store.SeedAsync(engine, key, "s", null, 10)).Count);
        Assert.All(await store.SeedAsync(engine, key, "s", null, 10), n => Assert.Null(n.EndedReason));
        Assert.Equal(probeAge, (await store.GetAsync(engine, fresh))!.OrdinalAge);
        Assert.Null(await atomic.ReceiptAsync(engine, key, "atomic-stale", Jun));   // nothing took effect, so the key is still free
    }

    /// <summary><b>A repeat with the key answers that it applied, naming the successor, and changes nothing</b> — though every
    /// revision the repeat carries is stale by then, and the same call without the key would be refused.</summary>
    public static async Task A_keyed_supersession_repeated_answers_the_receipt_naming_the_successor(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic-key";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var reviewed = await Revision(store, engine, paris);
        var op = Op("atomic-1", key, MemoryOperationKind.Supersede, "fp-s", Jun);
        var successor = Write(engine, key, "lives in Rome") with { ValidFrom = Mar };

        var first = await atomic.SupersedeWithAsync(successor, [new GraphPredecessor(paris, reviewed)], "moved", Mar, op);
        var rome = (await store.GetAsync(engine, first.SuccessorId!.Value))!;
        var again = await atomic.SupersedeWithAsync(successor, [new GraphPredecessor(paris, reviewed)], "moved", Mar,
            op with { At = Jun.AddDays(1) });

        Assert.True(first.Applied);
        Assert.Equal((MemoryOperationKind.Supersede, rome.Id, MemoryOperationOutcome.Applied),
            (first.Receipt!.Kind, first.Receipt.NodeId, first.Receipt.Outcome));
        Assert.True(again.Applied);
        Assert.True(again.Replayed);
        Assert.Equal((rome.Id, first.SuccessorRevision), (again.SuccessorId, again.SuccessorRevision));
        Assert.Equal(GraphPredecessorStanding.Ended, again.Predecessors.Single().Standing);
        Assert.Equal(rome.Revision, (await store.GetAsync(engine, rome.Id))!.Revision);
        Assert.Equal(2, (await store.SeedAsync(engine, key, "s", null, 10)).Count);

        var unkeyed = await atomic.SupersedeWithAsync(successor, [new GraphPredecessor(paris, reviewed)], "moved", Mar, null);
        Assert.False(unkeyed.Applied);
        Assert.Equal(GraphPredecessorStanding.Changed, unkeyed.Predecessors.Single().Standing);

        await Assert.ThrowsAsync<MemoryKeyConflictException>(() => atomic.SupersedeWithAsync(
            Write(engine, key, "lives in Oslo") with { ValidFrom = Mar }, [new GraphPredecessor(paris, reviewed)], "moved", Mar,
            op with { Fingerprint = "another call" }));
    }

    /// <summary><b>A predecessor with a different live successor, a missing one, one the successor would precede, and the successor
    /// itself are each refused whole</b>: nothing is stored.</summary>
    public static async Task A_supersession_refuses_what_an_end_refuses(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic-refuse";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var london = await store.UpsertAsync(Write(engine, key, "works in London") with { ValidFrom = Mar });
        var first = await atomic.SupersedeWithAsync(Write(engine, key, "lives in Rome") with { ValidFrom = Mar },
            [new GraphPredecessor(paris, await Revision(store, engine, paris))], "moved", Mar, null);
        Assert.True(first.Applied);
        var count = (await store.SeedAsync(engine, key, "s", null, 10)).Count;

        // paris already has a different live successor (and a revision that moved with the end)
        var taken = await atomic.SupersedeWithAsync(Write(engine, key, "lives in Oslo") with { ValidFrom = Jun },
            [new GraphPredecessor(paris, await Revision(store, engine, paris))], "moved again", Jun, null);
        Assert.Equal(GraphPredecessorStanding.Changed, taken.Predecessors.Single().Standing);

        // a missing entry, and one the successor would start before
        var early = await atomic.SupersedeWithAsync(Write(engine, key, "works in Madrid") with { ValidFrom = Jan },
            [new GraphPredecessor(london, await Revision(store, engine, london)), new GraphPredecessor(987654, 0)], "moved", Jan, null);
        Assert.False(early.Applied);
        Assert.Equal([GraphPredecessorStanding.Refused, GraphPredecessorStanding.Missing], early.Predecessors.Select(p => p.Standing));
        Assert.Equal(count, (await store.SeedAsync(engine, key, "s", null, 10)).Count);

        // the successor is not its own predecessor
        var self = Write(engine, key, "lives in Rome") with { ValidFrom = Mar };
        var romeId = first.SuccessorId!.Value;
        var itself = await atomic.SupersedeWithAsync(self, [new GraphPredecessor(romeId, await Revision(store, engine, romeId))], "x", Mar, null);
        Assert.False(itself.Applied);
        // refused whatever revision the refresh left it at (one that changes the entry advances it, D409), and never ended
        Assert.Equal(GraphPredecessorStanding.Refused, itself.Predecessors.Single().Standing);
        Assert.Null((await store.GetAsync(engine, romeId))!.EndedReason);
    }

    /// <summary><b>A successor that has already ended takes nothing over</b>: a status that flips open, closed, open restates the first
    /// entry's content, which IS that entry (its identity, D241), and it was ended by the second. Each predecessor is refused, nothing is
    /// stored or ended, the refresh moves none of the ended entry's bounds, and the key stays free.</summary>
    public static async Task Supersede_WithAnEndedSuccessor_AppliesNothing(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic-ended-successor";
        var open = await store.UpsertAsync(Write(engine, key, "status open") with { ValidFrom = Jan });
        var closing = await atomic.SupersedeWithAsync(Write(engine, key, "status closed") with { ValidFrom = Mar },
            [new GraphPredecessor(open, await Revision(store, engine, open))], "closed", Mar, null);
        Assert.True(closing.Applied);
        var closed = closing.SuccessorId!.Value;
        var (openBefore, closedBefore) = ((await store.GetAsync(engine, open))!, (await store.GetAsync(engine, closed))!);

        var reopening = await atomic.SupersedeWithAsync(Write(engine, key, "status open") with { ValidFrom = Jun },
            [new GraphPredecessor(closed, closedBefore.Revision!.Value)], "reopened", Jun,
            Op("reopen", key, MemoryOperationKind.Supersede, "fp-s", Jun));

        Assert.False(reopening.Applied);
        Assert.Null(reopening.SuccessorId);
        Assert.Equal(GraphPredecessorStanding.Refused, reopening.Predecessors.Single().Standing);
        var (openAfter, closedAfter) = ((await store.GetAsync(engine, open))!, (await store.GetAsync(engine, closed))!);
        Assert.Equal((closedBefore.EndedReason, closedBefore.SupersededBy, closedBefore.Revision),
            (closedAfter.EndedReason, closedAfter.SupersededBy, closedAfter.Revision));
        Assert.Equal((Jan, "closed", closed, Mar), (openAfter.ValidFrom, openAfter.EndedReason, openAfter.SupersededBy, openAfter.SupersededAt));
        Assert.Equal(openBefore.Revision, openAfter.Revision);
        Assert.Null(await atomic.ReceiptAsync(engine, key, "reopen", Jun));
    }

    /// <summary><b>A supersession names at least one predecessor and each only once</b>: an empty list would store a successor that
    /// ends nothing and leave a receipt for it, and a repeated id would be judged against its own end and fail the call as changed.</summary>
    public static async Task A_supersession_with_no_predecessor_or_a_repeated_one_is_refused_and_stores_nothing(
        IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic-names";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var reviewed = await Revision(store, engine, paris);
        var op = Op("atomic-names", key, MemoryOperationKind.Supersede, "fp-s", Jun);
        var successor = Write(engine, key, "lives in Rome") with { ValidFrom = Mar };

        await Assert.ThrowsAsync<ArgumentException>(() => atomic.SupersedeWithAsync(successor, [], "moved", Mar, op));
        await Assert.ThrowsAsync<ArgumentException>(() => atomic.SupersedeWithAsync(successor,
            [new GraphPredecessor(paris, reviewed), new GraphPredecessor(paris, reviewed)], "moved", Mar, op));

        Assert.Single(await store.SeedAsync(engine, key, "s", null, 10));
        Assert.Null(await atomic.ReceiptAsync(engine, key, "atomic-names", Jun));
    }

    /// <summary><b>A receipt that never expires is held</b>: an expiry at the end of the clock's range is stored, answers a repeat,
    /// and is never purged.</summary>
    public static async Task A_receipt_expiring_at_the_end_of_time_is_stored_and_answers(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-forever";
        var op = Op("forever", key, MemoryOperationKind.Remember, "fp-a", Jun) with { ExpiresAt = DateTimeOffset.MaxValue };

        var first = await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"), op);
        var again = await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"), op with { At = Jun.AddYears(50) });

        Assert.False(first.Replayed);
        Assert.True(again.Replayed);
        Assert.Equal(first.Value, again.Value);
        Assert.NotNull(await keyed.ReceiptAsync(engine, key, "forever", Jun.AddYears(1000)));
    }

    /// <summary><b>Racing keyed supersessions land once</b>: one applies, the rest answer its receipt.</summary>
    public static async Task Racing_keyed_supersessions_land_once(IMemoryGraphStore store, string key)
    {
        var atomic = Assert.IsAssignableFrom<ISupersedingMemoryGraphStore>(store);
        const string engine = "tv-atomic-race";
        var paris = await store.UpsertAsync(Write(engine, key, "lives in Paris") with { ValidFrom = Jan });
        var reviewed = await Revision(store, engine, paris);
        var op = Op("atomic-race", key, MemoryOperationKind.Supersede, "fp-s", Jun);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => atomic.SupersedeWithAsync(
            Write(engine, key, "lives in Rome") with { ValidFrom = Mar }, [new GraphPredecessor(paris, reviewed)], "moved", Mar, op)));

        Assert.All(results, r => Assert.True(r.Applied));
        Assert.Single(results, r => !r.Replayed);
        Assert.Single(results.Select(r => r.SuccessorId).Distinct());
        Assert.Equal(2, (await store.SeedAsync(engine, key, "s", null, 10)).Count);
    }

    /// <summary><b>Removing an entry removes the receipts that concern it</b>: a receipt must not answer with a reference to nothing.</summary>
    public static async Task Removing_an_entry_removes_its_receipts(IMemoryGraphStore store, string key)
    {
        var keyed = Assert.IsAssignableFrom<IKeyedMemoryGraphStore>(store);
        const string engine = "tv-keyed-forget";
        await keyed.UpsertKeyedAsync(Write(engine, key, "lives in Paris"), Op("gone", key, MemoryOperationKind.Remember, "fp-a", Jun));
        Assert.NotNull(await keyed.ReceiptAsync(engine, key, "gone", Jun));

        await store.ForgetAsync(engine, key, null);

        Assert.Null(await keyed.ReceiptAsync(engine, key, "gone", Jun));
    }

    // ---- the reads a read-only view stands on (docs/DECISIONS.md D242) --------------------------------------------

    private static async Task<string[]> Held(IPortableMemoryGraphStore store, string engine, string key)
    {
        var export = await store.ExportAsync(engine, key, null);
        return [.. export.Nodes.Select(n => (n.Id, n.RecallCount, n.Stability, n.Difficulty, n.Age, n.StrengthAge, n.OrdinalAge,
                n.VolumeAge, n.ElapsedAge, n.Degree, n.Revision, n.ConfirmedAt).ToString())
            .Concat(export.Links.Select(l => l.ToString()))];
    }

    /// <summary><b>A read moves nothing the owner holds</b>: a seed, a fetch by id, a walk and a relation read leave every entry's
    /// recall count, stability, difficulty, ages, revision and degree, and every link's weight and ages, as they were. A view over a
    /// task is only read-only if the reads under it are.</summary>
    public static async Task Reads_move_nothing_the_owner_holds(IMemoryGraphStore store, string key)
    {
        var portable = Assert.IsAssignableFrom<IPortableMemoryGraphStore>(store);
        const string engine = "tv-reads";
        var a = await store.UpsertAsync(Write(engine, key, "Alice runs the deploy"));
        var b = await store.UpsertAsync(Write(engine, key, "the deploy needs approval"));
        await store.LinkAsync(engine, a, b, null, 2, symmetric: true, default);
        await store.TouchAsync(engine, [new GraphTouch(b, 11, 2, 6.5)]);
        await Crowd(store, engine, key, 2);
        var before = await Held(portable, engine, key);
        Assert.NotEmpty(before);

        await store.SeedAsync(engine, key, "s", "deploy", 10);
        await store.SeedAsync(engine, key, null, null, 10);
        await store.GetAsync(engine, a);
        await store.NeighboursAsync(engine, key, [a], 10);
        if (store is ITypedLinkMemoryGraphStore typed) await typed.LinksAmongAsync(engine, key, [a, b], ["disputes", "amends"]);

        Assert.Equal(before, await Held(portable, engine, key));
    }

    /// <summary><b>A scope dense in ended entries still returns its current ones.</b> Five current entries are written first and
    /// N ended ones after, all matching the query and the ended ones matching it better: a <c>Current</c> recall returns the five
    /// at N = 100 and 500, in the order a scope holding only them returns them, a <c>History</c> recall is the full window it
    /// always was, and a scope past <see cref="GraphMemoryOptions.WidenedCandidateLimit"/> is the one that loses them.</summary>
    public static async Task A_scope_dense_in_ended_entries_still_returns_its_current_ones(IMemoryGraphStore store, string key)
    {
        var endable = Assert.IsAssignableFrom<IEndableMemoryGraphStore>(store);
        const string engine = "tv-dense";
        var recall = new GraphMemoryEngine(engine, store, null, new GraphMemorySeams { Clock = () => Jun });

        async Task<string> Fill(string task, int ended)
        {
            for (var i = 0; i < 5; i++)
                await store.UpsertAsync(Write(engine, task, $"the client lives in current-{i}") with { ValidFrom = Jan });
            for (var i = 0; i < ended; i++)
            {
                var id = await store.UpsertAsync(Write(engine, task, $"the client lives in ended-{i} and lives") with { ValidFrom = Jan });
                Assert.Equal(GraphEndOutcome.Ended, (await endable.EndAsync(engine, new GraphEnd(id, "moved", Mar))).Outcome);
            }
            return task;
        }

        async Task<string[]> Returned(string task, MemoryValidityReading? reading = null, GraphMemoryEngine? by = null) =>
            [.. (await (by ?? recall).RecallAsync(new MemoryQuery(task, "s", "client lives") { Validity = reading ?? default }))
                .Items.Select(i => i.Headline).Order(StringComparer.Ordinal)];

        var alone = await Returned(await Fill($"{key}-0", 0));
        Assert.Equal(5, alone.Length);
        foreach (var ended in new[] { 100, 500 })
        {
            var task = await Fill($"{key}-{ended}", ended);
            Assert.Equal(alone, await Returned(task));
            Assert.Equal(10, (await Returned(task, MemoryValidityReading.History)).Length);
        }

        var capped = new GraphMemoryEngine(engine, store, new GraphMemoryOptions { WidenedCandidateLimit = 0 },
            new GraphMemorySeams { Clock = () => Jun });
        // a fresh scope, since a recall reinforces what it returns and a reinforced entry is the most recently used
        Assert.DoesNotContain(await Returned(await Fill($"{key}-off", 100), by: capped),
            h => h.Contains("current-", StringComparison.Ordinal));
    }
}
