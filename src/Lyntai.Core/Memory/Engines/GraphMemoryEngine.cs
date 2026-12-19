using System.Globalization;
using Lyntai.Inference;
using Lyntai.Memory.Annotation;
using Lyntai.Memory.Forgetting;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Linking;
using Lyntai.Memory.Modulation;
using Lyntai.Memory.Ranking;
using Lyntai.Memory.Salience;
using Lyntai.Memory.Seeding;
using Lyntai.Memory.Traversal;
using Lyntai.Memory.Verification;
using Lyntai.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lyntai.Memory.Engines;

/// <summary>
/// Memory that forgets and relinks: entries decay unless reused, connect to whatever was recalled beside
/// them, and open as a cheap index of headlines that expand on demand.
/// <para>Decay is measured in what has HAPPENED in this memory, not in elapsed time — see
/// <see cref="IMemoryAgePolicy"/>. A rarely-used engine therefore keeps everything while a busy one lets old
/// material fall behind, which is the property wall-clock time gets backwards.</para>
/// <para>Recall runs seed → spread → score → filter → touch. It is the one recall path in this library that
/// WRITES — reinforcement and co-activation are recorded for what it returned — so both writes are
/// best-effort: a failure logs and the hits still come back, and a read-only database therefore degrades to
/// "no learning" rather than to "no memory".</para>
/// </summary>
/// <param name="name">This engine's name, hierarchical when it is a member of a composite.</param>
/// <param name="store">Node and edge storage.</param>
/// <param name="options">Retrieval knobs; null takes the defaults.</param>
/// <param name="seams">The policies, similarity index and backends this engine is built from; null, or any
/// member left null, takes the engine's own default (see <see cref="GraphMemorySeams"/>).</param>
/// <param name="logger">Optional; reinforcement and recall failures are logged rather than thrown.</param>
/// <exception cref="ArgumentException">Two seed sources share a name, more than one age policy is
/// Accumulating, retention is supplied beside an already-modulated curve, or
/// <see cref="NeutralSaliencePolicy"/> is combined with another salience policy.</exception>
public sealed class GraphMemoryEngine(
    string name,
    IMemoryGraphStore store,
    GraphMemoryOptions? options = null,
    GraphMemorySeams? seams = null,
    ILogger<GraphMemoryEngine>? logger = null)
    : IMemoryEngine, IExpandableMemory, ILinkableMemory, IRelinkableMemory, IForgettableMemory, IPrunableMemory,
        IReindexableMemory, IPortableMemory, ITemporalMemory, IEndableMemory, IMemoryCandidates, IRelatableMemory, IConfirmableMemory,
        IKeyedMemory, ISupersedingMemory, IViewableMemory
{
    private readonly GraphMemoryOptions _options = options ?? new GraphMemoryOptions();
    private readonly IMemoryRetrievabilityPolicy _policy =
        ValidatedRetrievability(Modulate(seams?.Retrievability ?? new DsrRetrievability(),
            seams?.RetentionPolicies, seams?.RetentionComposition));
    private readonly MemoryAgeResolver _age = new(seams?.AgePolicies, seams?.AgeComposition);
    private readonly ILogger _logger = logger ?? NullLogger<GraphMemoryEngine>.Instance;
    // narrowed ONCE, here, so a mis-pin throws at composition and every embed — write, re-embed — sees one backend
    private readonly GraphVectorProjection _vectors = new(name,
        EmbeddingRouting.Pinned(seams?.Providers, options?.VectorProviderId,
            $"{nameof(GraphMemoryOptions)}.{nameof(GraphMemoryOptions.VectorProviderId)}"),
        seams?.Vectors, seams?.Routing, logger ?? (ILogger)NullLogger<GraphMemoryEngine>.Instance);
    private readonly IReadOnlyList<IMemorySaliencePolicy> _saliencePolicies =
        NormalizeSaliencePolicies(seams?.SaliencePolicies);
    private readonly IMemorySalienceCompositionPolicy _salienceComposition =
        seams?.SalienceComposition ?? new MaximalSalienceCompositionPolicy();
    private readonly IMemoryRankingPolicy _ranking = seams?.Ranking ?? new ReciprocalRankFusionPolicy();
    private readonly IReadOnlyDictionary<string, IMemoryRankingPolicy> _namedRanking =
        NormalizeNamedRanking(seams?.NamedRankingPolicies);
    private readonly Func<DateTimeOffset> _clock = seams?.Clock ?? (() => DateTimeOffset.UtcNow);
    // held by the removal verbs, by each re-embed WRITE step and by each write's index step, so no vector is written
    // for an entry a forget or prune removed — the content would outlive a consent withdrawal in the index
    private readonly SemaphoreSlim _removals = new(1, 1);
    private readonly IReadOnlyList<IMemorySeedSource> _seedSources = NormalizeSeedSources(seams?.SeedSources);
    private readonly IMemoryTraversalPolicy _traversal =
        seams?.Traversal ?? KindWeightedTraversal.Default;
    private readonly IReadOnlyDictionary<string, MemoryLens> _lenses = NormalizeLenses(seams?.Lenses);
    private readonly IReadOnlyList<IMemoryLinkingPolicy> _linking = NormalizeLinking(seams?.Linking, name);

    // the kinds the engine writes outside its linking policies, which no policy may own
    private static readonly HashSet<string> WrittenOtherwise = new(StringComparer.Ordinal)
    {
        MemoryEdgeKinds.Untyped, MemoryEdgeKinds.RecalledWith, MemoryEdgeKinds.Disputes, MemoryEdgeKinds.Amends,
    };

    /// <summary>Whether an app link or a declared link may not take <paramref name="kind"/>: one Lyntai writes, or one a linking
    /// policy of this engine owns, which re-linking would rewrite.</summary>
    private bool Reserves(string? kind) =>
        MemoryEdgeKinds.IsReserved(kind) || (kind is not null && _linking.Any(p => p.EdgeKinds.Contains(kind)));

    /// <summary>The policies a write is linked by: null takes the similarity, subject, sequence and (inert) thread policies at
    /// their defaults, as a container-built engine does; an empty set links nothing. Two policies claiming one edge kind are
    /// refused.</summary>
    private static IReadOnlyList<IMemoryLinkingPolicy> NormalizeLinking(IEnumerable<IMemoryLinkingPolicy>? linking, string engine)
    {
        List<IMemoryLinkingPolicy> list = linking is null
            ? [new SimilarityLinkingPolicy(), new SubjectLinkingPolicy(), new SequenceLinkingPolicy(), new ThreadLinkingPolicy()]
            : [.. linking];
        var owners = new Dictionary<string, IMemoryLinkingPolicy>(StringComparer.Ordinal);
        foreach (var policy in list)
        {
            if (policy is null)
                throw new ArgumentException($"Memory engine '{engine}' was given a null linking policy.", nameof(GraphMemorySeams.Linking));
            foreach (var kind in policy.EdgeKinds)
                if (WrittenOtherwise.Contains(kind))
                    throw new ArgumentException(
                        $"Linking policy {policy.GetType().Name} of memory engine '{engine}' claims kind '{kind}', which is written " +
                        "another way (an untyped app link, a recall's recalled-together edge, a relation); re-linking it would remove " +
                        "edges no policy writes again.", nameof(GraphMemorySeams.Linking));
                else if (!owners.TryAdd(kind, policy))
                    throw new ArgumentException(
                        $"Memory engine '{engine}' has two linking policies writing edges of kind '{kind}': " +
                        $"{owners[kind].GetType().Name} and {policy.GetType().Name}. Each kind has one writer, so a " +
                        "replaced policy is the only one writing it; choose one of the two.", nameof(GraphMemorySeams.Linking));
        }
        return list;
    }
    private readonly IMemoryAnnotationPolicy? _annotation = seams?.Annotation;
    private readonly IMemoryVerificationPolicy? _verification = seams?.Verification;

    /// <summary>Copies into a fresh, ORDINAL-compared dictionary regardless of what comparer the caller's own
    /// dictionary used — the same comparison <see cref="MemoryEngineFactory"/> uses for engine names, so a
    /// query's <see cref="MemoryQuery.RankingPolicyName"/> is resolved the same way whichever "resolve by
    /// name" seam it names.</summary>
    private static IReadOnlyDictionary<string, IMemoryRankingPolicy> NormalizeNamedRanking(
        IReadOnlyDictionary<string, IMemoryRankingPolicy>? namedRankingPolicies) =>
        namedRankingPolicies is null || namedRankingPolicies.Count == 0
            ? EmptyNamedRanking
            : new Dictionary<string, IMemoryRankingPolicy>(namedRankingPolicies, StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, IMemoryRankingPolicy> EmptyNamedRanking =
        new Dictionary<string, IMemoryRankingPolicy>(StringComparer.Ordinal);

    /// <summary>The library's ranking: the channels' ranks alone, so neither decay nor distance moves a page.</summary>
    private static readonly IMemoryRankingPolicy LookupRanking = new ReciprocalRankFusionPolicy(
        new ReciprocalRankFusionOptions { RetrievabilityWeight = 0, HopWeight = 0 });

    private static readonly MemoryLens BuiltInLookup = new()
    {
        Seeds = s => s.Kind is MemorySeedKind.Lexical or MemorySeedKind.Semantic,
        Ranking = MemoryLenses.Lookup,
        RecallHops = 0,
        ExpandHops = 0,
        Learning = MemoryLearning.None,
    };

    private static readonly MemoryLens BuiltInWander = new()
    {
        Seeds = s => s.Kind is MemorySeedKind.Lexical or MemorySeedKind.Semantic,
        Traversal = new KindWeightedTraversal(new Dictionary<string, double> { [MemoryEdgeKinds.Resembles] = 0 }),
        RecallHops = 0,
        Learning = new MemoryLearning(MemoryReinforcementActs.Expansion),
    };

    private static IReadOnlyDictionary<string, MemoryLens> NormalizeLenses(IReadOnlyDictionary<string, MemoryLens>? lenses)
    {
        var all = new Dictionary<string, MemoryLens>(StringComparer.Ordinal)
        {
            [MemoryLenses.Lookup] = BuiltInLookup,
            [MemoryLenses.Wander] = BuiltInWander,
        };
        foreach (var (name, lens) in lenses ?? new Dictionary<string, MemoryLens>())
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(GraphMemorySeams.Lenses));
            all[name] = lens ?? throw new ArgumentException($"Lens '{name}' is null.", nameof(GraphMemorySeams.Lenses));
        }
        return all;
    }

    /// <summary>
    /// Wraps the curve in the engine's own retention modulation — the ENGINE composing a plural domain it
    /// owns, exactly as it does for age and salience.
    ///
    /// <para>Retention arrives as its OWN collection, never pre-wrapped inside <c>retrievability</c>: a plural
    /// domain (<c>docs/DECISIONS.md</c> D48) reaching the engine through another domain's constructor applied
    /// on a DI-built engine and silently not on a hand-built one.</para>
    ///
    /// <para><b>No policies means no wrapper</b> — the wrapper would be exactly <c>inner</c>, but skipping it
    /// keeps that a property of construction rather than of the decorator.</para>
    ///
    /// <para><b><see cref="ModulatedRetrievability"/> stays PUBLIC and composing one yourself stays
    /// supported</b> — it implements a public seam, and a consumer with their own curve, or one not using
    /// this engine at all, has a legitimate reason to build one. What is refused is the single combination
    /// that cannot be intended: an already-modulated curve PLUS retention policies, which would apply
    /// modulation twice and multiply stability twice over. The entry would then outlive what any retention
    /// policy declared, breaking <see cref="IMemoryRetrievabilityPolicy.CandidateCutoff"/>'s superset
    /// guarantee — and that cutoff's only consumer DELETES. Reported at WIRING time (<b>D85</b>) rather than
    /// silently preferring one, because either silent choice is a stability figure nobody asked for.</para>
    /// </summary>
    /// <exception cref="ArgumentException">An already-modulated curve is supplied alongside retention
    /// policies.</exception>
    private static IMemoryRetrievabilityPolicy Modulate(IMemoryRetrievabilityPolicy inner,
        IEnumerable<IMemoryRetentionPolicy>? retentionPolicies,
        IMemoryRetentionCompositionPolicy? composition)
    {
        var list = retentionPolicies?.ToList() ?? [];
        if (list.Count == 0 && composition is null) return inner;

        if (inner is ModulatedRetrievability)
            throw new ArgumentException(
                $"'{nameof(GraphMemorySeams.Retrievability)}' is already a {nameof(ModulatedRetrievability)} "
                + $"and '{nameof(GraphMemorySeams.RetentionPolicies)}' was also supplied, which would apply "
                + "retention TWICE and multiply stability twice over. Pass the inner curve with the policies, or "
                + "the wrapped curve alone.", nameof(retentionPolicies));

        return new ModulatedRetrievability(inner, list, composition);
    }

    /// <summary>Null or empty takes a single <see cref="StructuralSaliencePolicy"/> — the engine's default.
    /// <para><b>So an empty collection does NOT disable salience</b>, which is the opposite of what
    /// "register nothing" suggests. The supported way off is to register
    /// <see cref="NeutralSaliencePolicy"/>, which judges nothing.</para>
    /// <para><b>Validates provenance across whatever is actually REGISTERED.</b> Salience
    /// is the one PLURAL seam whose provenance bits can genuinely collide — several policies coexist, so a
    /// hand-listed test array cannot see a third one a consumer adds that happens to land on an already-
    /// occupied bit. <see cref="ValidatedRetrievability"/> does the same for the single, singular retrievability
    /// seam.</para></summary>
    private static IReadOnlyList<IMemorySaliencePolicy> NormalizeSaliencePolicies(
        IEnumerable<IMemorySaliencePolicy>? saliencePolicies)
    {
        var list = saliencePolicies?.ToList() ?? [];
        if (list.Count == 0) return [new StructuralSaliencePolicy()];
        // checked BEFORE provenance: Neutral shares Structural's bit, so the collision would name the bit rather
        // than the real mistake — an off switch combined with a policy that is on
        if (list.Count > 1 && list.Any(p => p is NeutralSaliencePolicy))
            throw new ArgumentException(
                $"{nameof(NeutralSaliencePolicy)} turns salience OFF and cannot be combined with " +
                $"{string.Join(", ", list.Where(p => p is not NeutralSaliencePolicy).Select(p => p.GetType().Name))}. " +
                "AddMemoryEngine seeds the default policy unless one is already registered, so register " +
                $"{nameof(NeutralSaliencePolicy)} BEFORE AddLyntai, or remove the others.",
                nameof(saliencePolicies));
        MemoryProvenance.ValidateProvenanceBits(
            [.. list.Select(a => (long)a.Provenance)], i => list[i].GetType().Name);
        return list;
    }

    /// <summary>Null or empty takes the two channels this engine has always run — the unconditional store
    /// read and the handle lookup, on by default at <c>SubjectSeedOptions.K</c>'s own default of 5.
    /// <para><b>So an empty collection does NOT disable seeding</b>, the same rule
    /// <see cref="NormalizeSaliencePolicies"/> states for its own domain. The supported way to narrow is to
    /// pass exactly the sources wanted; the supported way to switch one OFF is its own options record.</para>
    /// <para><b>Two sources under one <see cref="IMemorySeedSource.Name"/> throws.</b>
    /// <see cref="MemorySeedRanks.TryGet"/> keys by name and reports only the first, while rank fusion sums a
    /// term for EVERY entry — so the second is evidence nothing can read that still moves the score. Reported
    /// at wiring time (<b>D85</b>) rather than silently de-duplicated, because either silent choice is a
    /// ranking nobody asked for.</para></summary>
    /// <exception cref="ArgumentException">Two sources share a name.</exception>
    private static IReadOnlyList<IMemorySeedSource> NormalizeSeedSources(
        IEnumerable<IMemorySeedSource>? seedSources)
    {
        var list = seedSources?.ToList() ?? [];
        if (list.Count == 0) return [new LexicalSeedSource(), new SubjectSeedSource()];

        var duplicate = list
            .GroupBy(s => s.Name, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException(
                $"{duplicate.Count()} seed sources are named '{duplicate.Key}' ({string.Join(", ", duplicate
                    .Select(s => s.GetType().Name))}); a name identifies one retrieval channel. Rank fusion " +
                "sums a term per matched source, so two under one name would count the same evidence twice, " +
                "and MemorySeedRanks reports only the first.", nameof(seedSources));
        return list;
    }

    /// <summary>Whether a channel of this ROLE might be registered — how the two wiring diagnostics below
    /// ask their question.
    /// <para><b>It asks <see cref="IMemorySeedSource.Kind"/>, never the NAME.</b> Matching a name meant a
    /// consumer's BYO semantic channel called anything else produced a FALSE finding on wiring that was
    /// already correct — and under <see cref="MemoryEngineBuilder.StrictWiring"/> that threw at startup.
    /// A rename of a shipped source silently MUTED the finding instead. Both are gone: a channel states its
    /// role and is counted whatever it is called.</para>
    /// <para><b>An UNDECLARED channel makes this abstain</b> — <see cref="MemorySeedKind.Custom"/> is the
    /// interface default, so a source written before the property existed may BE the channel a diagnostic
    /// would report missing, and this engine cannot tell. Returning true keeps the caller quiet, which is
    /// the direction <see cref="MemoryWiring"/>'s own class doc demands: a finding that is usually wrong is
    /// worse than no finding.</para></summary>
    private bool MightSeed(MemorySeedKind kind) =>
        _seedSources.Any(s => s.Kind == kind || s.Kind == MemorySeedKind.Custom);

    /// <summary>Validates a single retrievability policy's own declared provenance bit — real (never
    /// <c>None</c>) and single, the same two facts <see cref="NormalizeSaliencePolicies"/> checks across several
    /// salience policies, applied here to the one policy this seam ever has.</summary>
    private static IMemoryRetrievabilityPolicy ValidatedRetrievability(IMemoryRetrievabilityPolicy policy)
    {
        MemoryProvenance.ValidateProvenanceBits(
            [(long)policy.Provenance], _ => policy.GetType().Name);
        return policy;
    }

    private bool Enriches => _vectors.Enriches;

    /// <summary>What a non-empty recall reports: the graph, plus the WRITE-side tiers as configuration.</summary>
    private MemorySources RecallSources =>
        MemorySources.Graph
        | (Enriches ? MemorySources.Similarity : MemorySources.None)
        | (_annotation is not null ? MemorySources.Annotation : MemorySources.None);

    /// <summary>This engine embeds every write and no recall reads those vectors — a vector backend and a vector
    /// store are wired, so novelty and similarity linking run on the WRITE path, while no
    /// <see cref="SemanticSeedSource"/> is registered so the READ path consults none of it. Still the shipped
    /// default: the vector channel is opt-in (<c>AddMemorySemanticSeeds</c>).
    /// <para>Internal, and read only by <see cref="MemoryWiring"/>: it is a wiring diagnostic, not something
    /// a consumer branches on. Exposed as a property rather than reflected over, so a rename is a compile
    /// error instead of a sweep that throws the next time somebody runs it.</para>
    /// <para>It asks a channel's ROLE (<see cref="IMemorySeedSource.Kind"/>), never its name, so a BYO
    /// vector channel called anything at all answers it — see <see cref="MightSeed"/> for why an
    /// UNDECLARED channel silences this rather than tripping it.</para></summary>
    internal bool EmbedsWithoutSeeding => Enriches && !MightSeed(MemorySeedKind.Semantic);

    /// <summary>This engine records subject handles and no recall can reach one — an annotator is wired, so
    /// every write pays a model call to say what the fact is ABOUT, while no <see cref="SubjectSeedSource"/>
    /// is registered so the only readers left are the write path's own linking and the annotator's reuse
    /// list.
    /// <para><b>It asks about REGISTRATION, not about the source's own knob.</b>
    /// <see cref="SubjectSeedOptions.K"/> of 0 is a documented off-switch a deployment chose deliberately on
    /// the source it registered, so this reports the channel being ABSENT — the gap an adopter actually hit
    /// — and says nothing about one that is present and turned down.</para>
    /// <para>Internal and read only by <see cref="MemoryWiring"/>, exactly like
    /// <see cref="EmbedsWithoutSeeding"/> — the same defect on the other index.</para></summary>
    internal bool RecordsSubjectsWithoutSeeding => _annotation is not null && !MightSeed(MemorySeedKind.Subject);

    /// <summary>This engine pins an embedder and has no index to embed into, so the pin never applies. Read only
    /// by <see cref="MemoryWiring"/>, like the two above.</summary>
    internal bool PinsWithoutIndex => !string.IsNullOrWhiteSpace(_options.VectorProviderId) && !_vectors.Wired;

    /// <inheritdoc />
    public string Name { get; } = name;

    /// <inheritdoc />
    public MemoryGrades Supported => MemoryGrades.Associative | MemoryGrades.Authoritative;

    /// <inheritdoc />
    /// <remarks>True when the store implements <see cref="ITemporalMemoryGraphStore"/>, which every shipped store does.
    /// A BYO store without it reads every entry as untimed, so reads are right; a write stating valid time is
    /// refused instead.</remarks>
    public bool HoldsValidity => store is ITemporalMemoryGraphStore;

    /// <inheritdoc />
    public async Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        // a write returns the reference it stored, so a blank claim has no honest skip: it is refused, as the write tool refuses it
        ArgumentException.ThrowIfNullOrWhiteSpace(write.Content);

        CheckLength(write);
        // Valid time is checked FIRST, before any embed or annotation call: a refused write has cost nothing.
        var predecessors = await ResolvePredecessorsAsync(write, ct).ConfigureAwait(false);
        var relations = await ResolveRelationsAsync(write, ct).ConfigureAwait(false);
        var declared = await ResolveDeclaredLinksAsync(write, ct).ConfigureAwait(false);
        CheckRecheck(write);

        // A repeat of a keyed write answers its receipt BEFORE the embed and the annotation, which are the costly steps
        var call = await KeyedRememberAsync(write, declared, ct).ConfigureAwait(false);
        if (call.Replay is { } repeat) return await ReplayedRememberAsync(repeat, write.TaskKey, declared, ct).ConfigureAwait(false);

        DateTimeOffset? startIfUnset = predecessors.Count > 0 ? _clock() : null;
        var prepared = await PrepareAsync(write, startIfUnset, ct).ConfigureAwait(false);
        var (node, search, annotated, answered) = (prepared.Node, prepared.Search, prepared.Annotation, prepared.Answered);
        long id;
        MemoryReceipt? receipt = null;
        // a write that supersedes is one change where the store can make it one (D411); a keyed write states no Supersedes (D242)
        if (predecessors.Count > 0 && store is ISupersedingMemoryGraphStore atomic)
            id = await SupersedeInOneAsync(atomic, node, predecessors, write.ValidFrom ?? startIfUnset!.Value, ct).ConfigureAwait(false);
        else if (call.Store is { } keyedStore)
        {
            var keyed = await keyedStore.UpsertKeyedAsync(node, call.Key!, ct).ConfigureAwait(false);
            // a racing repeat found the key answered inside the store's own transaction, so nothing was applied here
            if (keyed.Replayed)
                return await ReplayedRememberAsync(ReplayedWrite(keyed.Receipt!), write.TaskKey, declared, ct).ConfigureAwait(false);
            (id, receipt) = (keyed.Value, ToReceipt(keyed.Receipt!, false));
        }
        else
            id = await store.UpsertAsync(node, ct).ConfigureAwait(false);

        if (predecessors.Count > 0 && store is not ISupersedingMemoryGraphStore)
            await EndPredecessorsAsync(id, predecessors, write.ValidFrom is not null, ct).ConfigureAwait(false);
        foreach (var (other, kind) in relations)
            await store.LinkAsync(Name, id, other, kind, 1, false, ct).ConfigureAwait(false);

        var (indexed, recorded) = await AfterStoreAsync(id, write, search, annotated, declared, ct).ConfigureAwait(false);
        return new MemoryWriteResult(new MemoryRef(Name, id.ToString(CultureInfo.InvariantCulture)),
            MemorySources.Graph
            | (indexed ? MemorySources.Similarity : MemorySources.None)
            | (answered && recorded ? MemorySources.Annotation : MemorySources.None))
        { Receipt = receipt };
    }

    /// <summary>A repeat its receipt answers still owes the declared links the first call did not write: the entry and the receipt
    /// commit before they are written, so the call that failed on them is answered here (<see cref="MemoryWrite.Links"/>).</summary>
    private async Task<MemoryWriteResult> ReplayedRememberAsync(MemoryWriteResult repeat, string taskKey,
        IReadOnlyList<(long To, string Kind, bool Symmetric)> declared, CancellationToken ct)
    {
        await WriteMissingDeclaredAsync(long.Parse(repeat.Reference.Id, CultureInfo.InvariantCulture), taskKey, declared, ct)
            .ConfigureAwait(false);
        return repeat;
    }

    /// <summary>What a write becomes before it is stored: the embed and the similarity search, the annotation, the resolved grade and
    /// headline, the age tick and the salience signals — everything costly or model-made, done BEFORE the store call so a refused
    /// or repeated write has paid for none of it. Shared by a remember and a supersession, which store the same node.</summary>
    /// <param name="write">The write.</param>
    /// <param name="startIfUnset">A start to give an entry that holds none, for a write that supersedes.</param>
    /// <param name="ct">Cancellation.</param>
    private async Task<(GraphNodeWrite Node, (float[] Vector, IReadOnlyList<VectorMatch> Near)? Search, MemoryAnnotation Annotation, bool Answered)>
        PrepareAsync(MemoryWrite write, DateTimeOffset? startIfUnset, CancellationToken ct)
    {
        // ONE embed, ONE similarity search, shared between salience judgement (which needs the comparison before
        // the node has an id) and EnrichAsync below (linking + indexing, which needs it after). Without a
        // vector store there is nothing to compare against, so nothing is judged or linked — the honest
        // answer, not a degraded one. Before the annotation, so a write that lost its vector can skip it.
        var search = await _vectors.SearchAsync(write, _options.SimilarityK, ct).ConfigureAwait(false);
        var skipAnnotation = _options.SkipAnnotationWithoutVector
            && search is null && _options.SimilarityK > 0 && _vectors.Owed;

        // BEFORE the upsert, because a suggested grade has to reach the row being written — grade is not
        // something a later update can fix up without a second write and a window where the fact is stored
        // at the wrong one.
        var (annotated, answered) = skipAnnotation
            ? (MemoryAnnotation.None, false)
            : await AnnotateAsync(write, ct).ConfigureAwait(false);

        // An explicit grade always wins: a model may advise what matters, never overrule the application.
        // `stated` carries that same rule ACROSS TIME — only a caller-named grade may overwrite what is
        // already stored, so re-remembering a fact without restating its grade no longer demotes it and an
        // annotator's suggestion cannot overrule a decision the application made on an earlier write. The
        // resolved value below is still what a genuine FIRST write is stored with, suggestion included;
        // there is simply nothing to inherit from then.
        var stated = write.Grade != MemoryGrade.Inherit;
        var grade = stated ? write.Grade : annotated.Grade ?? MemoryGrade.Associative;

        // authoritative material is NEVER passed through headline derivation — a truncated exact fact is
        // confidently wrong, which is worse than having no memory at all
        var headline = write.Headline
            ?? (grade == MemoryGrade.Authoritative
                ? write.Content
                : MemoryHeadline.Derive(write.Content, _options.HeadlineChars));

        var tick = _age.Advance(write, Name);

        var (signals, salienceProvenance) = CollectSignals(write, Probe(write, search, _options.SimilarCountFloor));

        var node = new GraphNodeWrite(Name, write.TaskKey, write.Scope, headline, write.Content, grade,
            StoredStability(tick.Encoding), Ordinary(tick.Position),
            write.Metadata, signals,
            ProvenanceRetrievability: (long)_policy.Provenance,
            ProvenanceSalience: salienceProvenance,
            // a grade the writer keeps for new entries only lands as stated there, and an entry already held keeps its own
            GradeStated: stated && !write.KeepStoredGrade, HeadlineStated: write.Headline is not null)
        {
            ValidFrom = write.ValidFrom, ValidTo = write.ValidTo,
            // a write that supersedes starts when it is written unless it says otherwise — and only where it holds
            // no start already, so repeating the same write does not move it
            ValidFromIfUnset = startIfUnset,
            Recheck = write.Recheck,
            KeepStoredMetadata = write.KeepStoredMetadata,
        };

        return (node, search, annotated, answered);
    }

    /// <summary>What a write states about valid time, checked and resolved before anything is written: the entries it
    /// supersedes, as ids. Refuses — rather than storing the write without it — when the store cannot hold valid
    /// time, a bound is reversed, or a reference does not name an entry this engine holds in this write's task.
    /// <para>An entry has ONE successor. One already ended by a different entry that still exists is refused here,
    /// naming it, so the write that would have lost the claim is not stored; the same write repeated is not
    /// "different" and passes. One whose successor was removed counts as none.</para></summary>
    /// <exception cref="NotSupportedException">The store holds no valid time.</exception>
    /// <exception cref="ArgumentException">A reversed bound, or a reference that names no usable entry.</exception>
    /// <exception cref="InvalidOperationException">A named entry has another successor.</exception>
    private async Task<IReadOnlyList<long>> ResolvePredecessorsAsync(MemoryWrite write, CancellationToken ct)
    {
        if (!write.StatesValidity) return [];
        if (store is not ITemporalMemoryGraphStore)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot hold valid time: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(ITemporalMemoryGraphStore)}, so the write would be stored without it and an ended fact would " +
                "be returned as current.");
        if (write.ValidFrom is { } from && write.ValidTo is { } to && to < from)
            throw new ArgumentException($"ValidTo ({to:O}) precedes ValidFrom ({from:O}).", nameof(write));
        if (write.Supersedes is not { Count: > 0 } named) return [];

        var ids = new List<long>(named.Count);
        foreach (var reference in named)
        {
            if (!Owns(reference))
                throw new ArgumentException(
                    $"Memory engine '{Name}' supersedes only its own entries; got one of '{reference.Engine}'. An id means " +
                    "a node only in the engine that wrote it.", nameof(write));
            if (!long.TryParse(reference.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                throw new ArgumentException(
                    $"Memory engine '{Name}' addresses nodes by numeric id; got '{reference.Id}'.", nameof(write));
            if (ids.Contains(id)) continue;
            // another task's entry reads as a missing one (see ReadOwnAsync)
            var held = await store.GetAsync(Name, id, ct).ConfigureAwait(false);
            if (held is null || !string.Equals(held.TaskKey, write.TaskKey, StringComparison.Ordinal))
                throw new ArgumentException(
                    $"Memory engine '{Name}' has no entry '{reference.Id}' in task '{write.TaskKey}' to supersede.", nameof(write));
            if (IsThisWrite(held, write))
                throw new ArgumentException($"Entry '{reference.Id}' cannot supersede itself.", nameof(write));
            // an entry cannot end before it began: its interval would be empty and no reading would ever see it. Only a
            // STATED start is known here; an unstated one is read back and checked after the write (SupersedeAsync)
            if (write.ValidFrom is { } start && held.ValidFrom is { } began && start < began)
                throw new ArgumentException(
                    $"Entry '{reference.Id}' began at {began:O}, after the {start:O} this write would end it: an entry " +
                    "cannot be superseded before it started. Correct its ValidFrom first, or this write's.", nameof(write));
            if (held.SupersededBy is { } by && await store.GetAsync(Name, by, ct).ConfigureAwait(false) is { } other
                && !IsThisWrite(other, write))
                throw new InvalidOperationException(
                    $"Entry '{reference.Id}' was already superseded by entry '{by}' (\"{other.Headline}\"), and an entry has " +
                    "one successor. Supersede that entry instead, or bound this one with ValidTo; nothing was written.");
            ids.Add(id);
        }
        return ids;
    }

    // a write's identity is (engine, task, scope, content), the dedup key; the engine is this one by construction
    private static bool IsThisWrite(GraphNode node, MemoryWrite write) =>
        string.Equals(node.TaskKey, write.TaskKey, StringComparison.Ordinal)
        && string.Equals(node.Scope, write.Scope, StringComparison.Ordinal)
        && string.Equals(node.Content, write.Content, StringComparison.Ordinal);

    /// <summary>Store the successor and end each predecessor in the store's ONE change, with no reason and no revision judged, so a
    /// failure leaves neither moved. A refusal throws as the two steps did, having written nothing.</summary>
    private async Task<long> SupersedeInOneAsync(ISupersedingMemoryGraphStore atomic, GraphNodeWrite node, IReadOnlyList<long> predecessors,
        DateTimeOffset at, CancellationToken ct)
    {
        var applied = await atomic.SupersedeWithAsync(node, [.. predecessors.Select(p => new GraphPredecessor(p))], null, at, null, ct)
            .ConfigureAwait(false);
        if (applied.Applied) return applied.SuccessorId!.Value;
        throw new InvalidOperationException(await RefusalAsync(node, applied.Predecessors, at, ct).ConfigureAwait(false) +
            " The write was not stored, so nothing was ended.");
    }

    // the store's result says which predecessor refused; the cause is read back, so the message names it as the two steps did
    private async Task<string> RefusalAsync(GraphNodeWrite node, IReadOnlyList<GraphPredecessorResult> results, DateTimeOffset at,
        CancellationToken ct)
    {
        // the entry the write's content lands on, if one exists: its identity is the content, within the task and scope
        var own = (await store.SeedAsync(Name, node.TaskKey, node.Scope, node.Content, 20, ct).ConfigureAwait(false))
            .FirstOrDefault(n => string.Equals(n.Content, node.Content, StringComparison.Ordinal));
        // the start the store took: a stated one replaces what the entry held unless an end's reason fixed its bounds (D91)
        var start = (own?.EndedReason is null ? node.ValidFrom : null) ?? own?.ValidFrom ?? at;
        if (own?.Validity is { } validity && validity.HasEndedBy(start))
            return $"This write's content is entry '{own.Id}', which has ended" +
                (validity.EndedReason is { } why ? $" (\"{why}\")" : "") + ", so it cannot supersede anything. " +
                "An ended entry stays ended: state the claim in other words, or end the entries without a successor.";
        var causes = new List<string>();
        foreach (var p in results.Where(r => r.Standing != GraphPredecessorStanding.Unmoved))
        {
            var held = p.Standing == GraphPredecessorStanding.Missing ? null : await store.GetAsync(Name, p.Id, ct).ConfigureAwait(false);
            causes.Add(held is null ? $"Entry '{p.Id}' was removed."
                : held.SupersededBy is { } by && by != own?.Id && await store.GetAsync(Name, by, ct).ConfigureAwait(false) is { } other
                    ? $"Entry '{p.Id}' was already superseded by entry '{by}' (\"{other.Headline}\"), and an entry has one successor."
                : held.ValidFrom is { } began && start < began
                    ? $"Entry '{p.Id}' began at {began:O}, after the {start:O} this write would start, so it cannot be superseded by it."
                : $"Entry '{p.Id}' could not be ended ({p.Standing}).");
        }
        return string.Join(" ", causes);
    }

    /// <summary>End each predecessor at the successor's own start, read back so a start the entry already held is the
    /// one used — for a store that cannot make the pair one change. Surfaces a failure like the write it belongs to: the successor
    /// is stored by now, and a caller told nothing would believe the old entry ended.</summary>
    private async Task EndPredecessorsAsync(long successor, IReadOnlyList<long> predecessors, bool startStated,
        CancellationToken ct)
    {
        var temporal = (ITemporalMemoryGraphStore)store;   // ResolvePredecessorsAsync refused any other
        var stored = await store.GetAsync(Name, successor, ct).ConfigureAwait(false);
        var at = stored?.ValidFrom ?? _clock();
        // the write's content may name an entry that has ended: it lands on that entry (its identity), which takes nothing over
        if (stored?.Validity is { } validity && validity.HasEndedBy(at))
            throw new InvalidOperationException(
                $"This write's content is entry '{successor}', which has ended" +
                (validity.EndedReason is { } why ? $" (\"{why}\")" : "") + ", so it cannot supersede anything; nothing was ended. " +
                "An ended entry stays ended: state the claim in other words, or end the entries without a successor.");
        // the start the write STATED was checked before it; one it did not is only known now, from the stored entry
        if (!startStated)
            foreach (var id in predecessors)
                if ((await store.GetAsync(Name, id, ct).ConfigureAwait(false))?.ValidFrom is { } began && at < began)
                    throw new InvalidOperationException(
                        $"Entry '{successor}' was stored, but starts at {at:O}, before the {began:O} entry '{id}' began, so " +
                        "it cannot supersede it; nothing was ended. Correct the start of one of them.");
        var written = await temporal.SupersedeAsync(Name,
            [.. predecessors.Select(p => new GraphSupersession(p, successor, at))], ct).ConfigureAwait(false);
        if (written != predecessors.Count)
            throw new InvalidOperationException(
                $"Entry '{successor}' was stored, but only {written} of the {predecessors.Count} entries it supersedes " +
                "were ended: another write superseded the rest first.");
    }

    /// <inheritdoc />
    /// <remarks>Lexical: the store's own seed over the write's content. Similarity: the one vector search a write
    /// makes, floored at <see cref="GraphMemoryOptions.MinSimilarity"/>. Both read the store and the index only: no
    /// reinforcement, link or write happens, and a failed embed or search leaves the lexical list.</remarks>
    public async Task<IReadOnlyList<MemoryUpdateCandidate>> FindUpdatesAsync(MemoryWrite write, int limit = 10,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return [];
        var now = _clock();
        var found = new Dictionary<long, (GraphNode Node, MemoryUpdateBasis Basis, double Score)>();

        // the window is wider than the answer, because the validity reading and the write's own entry cut it afterwards
        var window = Math.Max(limit * 5, 20);
        foreach (var node in await store.SeedAsync(Name, write.TaskKey, write.Scope, write.Content, window, ct).ConfigureAwait(false))
            if (node.Matched != false && Eligible(node, write, now))
                found.TryAdd(node.Id, (node, MemoryUpdateBasis.Lexical, node.Relevance));

        if (await _vectors.SearchAsync(write, window, ct).ConfigureAwait(false) is { } search)
            foreach (var near in search.Near)
            {
                if (near.Score < _options.MinSimilarity
                    || !long.TryParse(near.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                if (found.TryGetValue(id, out var already))
                {
                    found[id] = (already.Node, already.Basis | MemoryUpdateBasis.Similarity, Math.Max(already.Score, near.Score));
                    continue;
                }
                if (await store.GetAsync(Name, id, ct).ConfigureAwait(false) is { } node
                    && string.Equals(node.TaskKey, write.TaskKey, StringComparison.Ordinal) && Eligible(node, write, now))
                    found[id] = (node, MemoryUpdateBasis.Similarity, near.Score);
            }

        return [.. found.Values
            .OrderByDescending(f => f.Basis.HasFlag(MemoryUpdateBasis.Similarity) ? 1 : 0)
            .ThenByDescending(f => f.Score)
            .ThenByDescending(f => f.Node.Id)
            .Take(limit)
            .Select(f => new MemoryUpdateCandidate(new MemoryItem(
                new MemoryRef(Name, f.Node.Id.ToString(CultureInfo.InvariantCulture)), f.Node.Headline, f.Node.Content,
                f.Node.Grade, f.Score, Retrievability(f.Node), f.Node.Degree, f.Node.Metadata)
            { Validity = f.Node.Validity, Revision = RevisionOf(f.Node) }, f.Basis))];
    }

    // live now, in the write's own scope, and not the entry the write is
    private static bool Eligible(GraphNode node, MemoryWrite write, DateTimeOffset now) =>
        string.Equals(node.Scope, write.Scope, StringComparison.Ordinal)
        && !IsThisWrite(node, write)
        && MemoryValidityReading.Current.Admits(node.Validity, now);

    /// <summary>A write longer than <see cref="GraphMemoryOptions.MaxContentChars"/> is refused, never shortened.</summary>
    private void CheckLength(MemoryWrite write)
    {
        if (_options.MaxContentChars is { } max && write.Content.Length > max)
            throw new ArgumentException(
                $"Content is {write.Content.Length} characters and engine '{Name}' keeps entries of at most {max}; split it " +
                $"with {nameof(MemoryChunks)}.{nameof(MemoryChunks.Split)} and write each part.", nameof(write));
    }

    /// <summary>A re-check is bounded and needs a store that can hold it, or the write would lose it silently.</summary>
    private void CheckRecheck(MemoryWrite write)
    {
        if (write.Recheck is null) return;
        if (write.Recheck.Length > MemoryLimits.MaxRecheckChars)
            throw new ArgumentException(
                $"Recheck is {write.Recheck.Length} characters and at most {MemoryLimits.MaxRecheckChars} are kept; it is opaque text the host " +
                "reads back, so keep an identifier rather than a procedure.", nameof(write));
        if (store is not IConfirmableMemoryGraphStore)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot hold a re-check: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(IConfirmableMemoryGraphStore)}, so the text would be dropped.");
    }

    // ---- keyed calls (IKeyedMemory) -------------------------------------------------------------------------

    /// <summary>One keyed call: the key, which call it is, and a digest of what the caller stated.</summary>
    private readonly record struct KeyedCall(string Key, MemoryOperationKind Kind, string Fingerprint);

    /// <inheritdoc />
    public bool HoldsReceipts => store is IKeyedMemoryGraphStore;

    /// <summary>Whether the store can record a confirmation and answer what is due. Read only by <see cref="CompositeMemoryEngine"/>,
    /// which asks a member for what is due only where it can answer.</summary>
    internal bool HoldsConfirmation => store is IConfirmableMemoryGraphStore;

    /// <summary>The store that keeps the receipt, and the key stamped with this engine's clock. Refuses a bad key and a store that
    /// cannot hold one — a key dropped silently is a write nobody can settle.</summary>
    private (IKeyedMemoryGraphStore Store, GraphOperationKey Key) Keyed(KeyedCall call, string taskKey)
    {
        RequireKeyText(call.Key);
        if (store is not IKeyedMemoryGraphStore keyed)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot hold a receipt: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(IKeyedMemoryGraphStore)}, so a keyed call could not be settled after a lost answer. Send it without a key.");
        var at = _clock();
        // a retention longer than the clock can express never expires, rather than overflowing every keyed call
        var expires = _options.ReceiptRetention >= DateTimeOffset.MaxValue - at ? DateTimeOffset.MaxValue : at + _options.ReceiptRetention;
        return (keyed, new GraphOperationKey(call.Key, taskKey, call.Kind, call.Fingerprint, at, expires));
    }

    /// <summary>The key's live receipt for a keyed call, read BEFORE the checks that read the world: a later change (an entry ended or
    /// removed since) must not turn the retry the receipt exists for into a throw. A key that answered another call refuses.</summary>
    private async Task<GraphReceipt?> HeldReceiptAsync(KeyedCall call, string taskKey, CancellationToken ct)
    {
        var (keyed, key) = Keyed(call, taskKey);
        var held = await keyed.ReceiptAsync(Name, taskKey, call.Key, key.At, ct).ConfigureAwait(false);
        if (held is null) return null;
        if (held.Kind != key.Kind || !string.Equals(held.Fingerprint, key.Fingerprint, StringComparison.Ordinal))
            throw new MemoryKeyConflictException(call.Key, taskKey, held.Kind);
        return held;
    }

    // the grade as the call stated it; a grade kept for new entries only is another statement, and folding it in leaves every other
    // call's fingerprint as it was
    private static object StatedGrade(MemoryWrite write) => write.KeepStoredGrade ? $"{write.Grade}/new-only" : write.Grade;

    // the metadata bag as the call stated it, by the same rule
    private static string? StatedMetadata(MemoryWrite write) =>
        write.KeepStoredMetadata ? $"{MemoryFingerprint.Bag(write.Metadata)}/new-only" : MemoryFingerprint.Bag(write.Metadata);

    // the declared links as resolved, so two spellings of one id are one statement, in no particular order; folded in only when
    // stated, by the same rule
    private static string? StatedLinks(IReadOnlyList<(long To, string Kind, bool Symmetric)> declared) =>
        declared.Count == 0
            ? null
            : string.Join(',', declared
                .Select(l => MemoryFingerprint.Of(MemoryOperationKind.Remember, l.To, l.Kind, l.Symmetric))
                .Order(StringComparer.Ordinal));

    private static void RequireKeyText(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > MemoryLimits.MaxOperationKeyChars)
            throw new ArgumentException(
                $"An operation key is between 1 and {MemoryLimits.MaxOperationKeyChars} characters and not blank; got " +
                $"{(key is null ? "none" : $"{key.Length} characters")}.", "operationKey");
    }

    private MemoryReceipt ToReceipt(GraphReceipt held, bool replayed) =>
        new(held.Key, held.Kind, new MemoryRef(Name, held.NodeId.ToString(CultureInfo.InvariantCulture)),
            held.Revision.ToString(CultureInfo.InvariantCulture), held.Outcome, held.At, held.ExpiresAt)
        { Replayed = replayed };

    private MemoryWriteResult ReplayedWrite(GraphReceipt held) =>
        new(new MemoryRef(Name, held.NodeId.ToString(CultureInfo.InvariantCulture)), MemorySources.Graph)
        { Receipt = ToReceipt(held, true) };

    /// <summary>A keyed write's key, its store, and — when the key already answers it — the answer, read BEFORE the embed and the
    /// annotation so a repeat costs neither. A key that answered another call refuses.</summary>
    private async Task<(IKeyedMemoryGraphStore? Store, GraphOperationKey? Key, MemoryWriteResult? Replay)> KeyedRememberAsync(
        MemoryWrite write, IReadOnlyList<(long To, string Kind, bool Symmetric)> declared, CancellationToken ct)
    {
        if (write.OperationKey is not { } operationKey) return (null, null, null);
        if (write.Supersedes is { Count: > 0 } || write.Disputes is { Count: > 0 } || write.Amends is { Count: > 0 })
            throw new ArgumentException(
                "A keyed write states no supersession or relation: each is its own call with its own receipt — " +
                $"{nameof(ISupersedingMemory.SupersedeAsync)} and {nameof(IKeyedMemory.RelateKeyedAsync)}. Nothing was written.", nameof(write));
        object?[] stated = [Name, write.TaskKey, write.Scope, write.Content, write.Headline, StatedGrade(write),
            StatedMetadata(write), write.ValidFrom, write.ValidTo, write.Recheck];
        if (StatedLinks(declared) is { } links) stated = [.. stated, links];
        var (keyed, key) = Keyed(new KeyedCall(operationKey, MemoryOperationKind.Remember,
            MemoryFingerprint.Of(MemoryOperationKind.Remember, stated)), write.TaskKey);
        var held = await keyed.ReceiptAsync(Name, write.TaskKey, operationKey, key.At, ct).ConfigureAwait(false);
        if (held is null) return (keyed, key, null);
        if (held.Kind != key.Kind || !string.Equals(held.Fingerprint, key.Fingerprint, StringComparison.Ordinal))
            throw new MemoryKeyConflictException(operationKey, write.TaskKey, held.Kind);
        return (keyed, key, ReplayedWrite(held));
    }

    /// <inheritdoc />
    public bool HoldsSupersession => store is ISupersedingMemoryGraphStore;

    /// <inheritdoc />
    /// <remarks>The embed and the annotation precede the store's one transaction; the similarity index and the subject links follow it
    /// and are best-effort, as a remember's are. A store that cannot make the pair atomic refuses — this never stores then ends.</remarks>
    public async Task<MemorySupersessionResult> SupersedeAsync(MemorySupersession supersession, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(supersession);
        ArgumentNullException.ThrowIfNull(supersession.Successor);
        ArgumentNullException.ThrowIfNull(supersession.Predecessors);
        ct.ThrowIfCancellationRequested();
        var write = supersession.Successor;
        if (store is not ISupersedingMemoryGraphStore atomic)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot apply a supersession as one change: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(ISupersedingMemoryGraphStore)}, and storing the successor then ending the predecessors would leave a window in which " +
                "both are current. Nothing was written.");
        if (string.IsNullOrWhiteSpace(supersession.Reason))
            throw new ArgumentException("A supersession states why: the reason is required.", nameof(supersession));
        if (supersession.Predecessors.Count == 0)
            throw new ArgumentException("A supersession names at least one predecessor.", nameof(supersession));
        if (write.Supersedes is not null || write.Disputes is not null || write.Amends is not null || write.OperationKey is not null)
            throw new ArgumentException(
                "The successor states no supersession, relation or key of its own: the predecessors and the key belong to the " +
                $"{nameof(MemorySupersession)}. Nothing was written.", nameof(supersession));

        var declared = await ResolveDeclaredLinksAsync(write, ct).ConfigureAwait(false);
        var expected = new Dictionary<long, long>();
        var ids = new List<long>(supersession.Predecessors.Count);
        foreach (var named in supersession.Predecessors)
        {
            if (!long.TryParse(named.ExpectedRevision, NumberStyles.Integer, CultureInfo.InvariantCulture, out var revision))
                throw new ArgumentException("The expected revision is not one this engine issued.", nameof(supersession));
            if (!Owns(named.Entry) || !long.TryParse(named.Entry.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                throw new ArgumentException(
                    $"Memory engine '{Name}' supersedes only its own entries, which it addresses by numeric id; got '{named.Entry.Engine}' " +
                    $"'{named.Entry.Id}'.", nameof(supersession));
            if (!expected.ContainsKey(id)) ids.Add(id);
            expected[id] = revision;
        }
        CheckLength(write);
        CheckRecheck(write);

        // a repeat answers its receipt BEFORE the checks that read the world, which a later change (a predecessor removed since)
        // would fail; the ids are the ones ResolvePredecessorsAsync returns, in the same order, so the fingerprint is the same
        GraphOperationKey? key = null;
        if (supersession.OperationKey is { } operationKey)
        {
            object?[] stated = [Name, write.TaskKey, write.Scope, write.Content, write.Headline, StatedGrade(write),
                StatedMetadata(write), write.ValidFrom, write.ValidTo, write.Recheck, supersession.Reason.Trim(),
                string.Join(',', ids.Select(i => FormattableString.Invariant($"{i}@{expected[i]}")))];
            if (StatedLinks(declared) is { } links) stated = [.. stated, links];
            var (_, made) = Keyed(new KeyedCall(operationKey, MemoryOperationKind.Supersede,
                MemoryFingerprint.Of(MemoryOperationKind.Supersede, stated)), write.TaskKey);
            key = made;
            var held = await atomic.ReceiptAsync(Name, write.TaskKey, operationKey, key.At, ct).ConfigureAwait(false);
            if (held is not null)
            {
                if (held.Kind != key.Kind || !string.Equals(held.Fingerprint, key.Fingerprint, StringComparison.Ordinal))
                    throw new MemoryKeyConflictException(operationKey, write.TaskKey, held.Kind);
                await WriteMissingDeclaredAsync(held.NodeId, write.TaskKey, declared, ct).ConfigureAwait(false);
                return await ReplayedSupersessionAsync(held, ids, ct).ConfigureAwait(false);
            }
        }

        // the refusals a stated supersession gives, before any embed: another task, a missing or self entry, a bound reversed, an entry
        // that already has a different live successor
        await ResolvePredecessorsAsync(write with { Supersedes = [.. supersession.Predecessors.Select(p => p.Entry)] }, ct)
            .ConfigureAwait(false);

        // a stale review is judged BEFORE the embed and the age tick, which a refused call must neither pay for nor move; the store judges
        // the revisions again in its own transaction, so a change in between is still caught there
        var standing = new List<MemoryPredecessorResult>(ids.Count);
        foreach (var id in ids)
        {
            var current = await store.GetAsync(Name, id, ct).ConfigureAwait(false);
            standing.Add(new MemoryPredecessorResult(new MemoryRef(Name, id.ToString(CultureInfo.InvariantCulture)),
                current is not null && (current.Revision != expected[id] || current.EndedReason is not null)
                    ? MemoryPredecessorOutcome.Changed : MemoryPredecessorOutcome.Unmoved,
                current is null ? null : RevisionOf(current)));
        }
        if (standing.Any(p => p.Outcome == MemoryPredecessorOutcome.Changed))
            return new MemorySupersessionResult(false, null, null, standing);

        var at = _clock();
        var prepared = await PrepareAsync(write, write.ValidFrom ?? at, ct).ConfigureAwait(false);
        var applied = await atomic.SupersedeWithAsync(prepared.Node, [.. ids.Select(i => new GraphPredecessor(i, expected[i]))],
            supersession.Reason.Trim(), write.ValidFrom ?? at, key, ct).ConfigureAwait(false);

        MemoryRef Ref(long id) => new(Name, id.ToString(CultureInfo.InvariantCulture));
        var predecessors = applied.Predecessors.Select(p => new MemoryPredecessorResult(Ref(p.Id), p.Standing switch
        {
            GraphPredecessorStanding.Ended => MemoryPredecessorOutcome.Ended,
            GraphPredecessorStanding.Unmoved => MemoryPredecessorOutcome.Unmoved,
            GraphPredecessorStanding.Changed => MemoryPredecessorOutcome.Changed,
            GraphPredecessorStanding.Refused => MemoryPredecessorOutcome.Refused,
            _ => MemoryPredecessorOutcome.Missing,
        }, p.Revision?.ToString(CultureInfo.InvariantCulture))).ToList();
        if (!applied.Applied)
            return new MemorySupersessionResult(false, null, null, predecessors);
        var receipt = applied.Receipt is { } landed ? ToReceipt(landed, applied.Replayed) : null;
        if (applied.Replayed)   // a racing repeat found the key answered inside the store's own transaction
        {
            await WriteMissingDeclaredAsync(applied.SuccessorId!.Value, write.TaskKey, declared, ct).ConfigureAwait(false);
            return new MemorySupersessionResult(true, Ref(applied.SuccessorId!.Value), applied.SuccessorRevision?.ToString(CultureInfo.InvariantCulture),
                predecessors) { Receipt = receipt };
        }

        var successorId = applied.SuccessorId!.Value;
        var (indexed, recorded) = await AfterStoreAsync(successorId, write, prepared.Search, prepared.Annotation, declared, ct)
            .ConfigureAwait(false);
        return new MemorySupersessionResult(true, Ref(successorId), applied.SuccessorRevision?.ToString(CultureInfo.InvariantCulture), predecessors)
        {
            Receipt = receipt,
            Ran = MemorySources.Graph
                | (indexed ? MemorySources.Similarity : MemorySources.None)
                | (prepared.Answered && recorded ? MemorySources.Annotation : MemorySources.None),
        };
    }

    // a repeat that an existing receipt answers, built from the receipt and a read of each predecessor, before any embed
    private async Task<MemorySupersessionResult> ReplayedSupersessionAsync(GraphReceipt held, IReadOnlyList<long> ids, CancellationToken ct)
    {
        MemoryRef Ref(long id) => new(Name, id.ToString(CultureInfo.InvariantCulture));
        var predecessors = new List<MemoryPredecessorResult>(ids.Count);
        foreach (var id in ids)
        {
            var now = await store.GetAsync(Name, id, ct).ConfigureAwait(false);
            predecessors.Add(new MemoryPredecessorResult(Ref(id),
                now is null ? MemoryPredecessorOutcome.Missing
                : now.SupersededBy == held.NodeId ? MemoryPredecessorOutcome.Ended
                : MemoryPredecessorOutcome.Changed, now is null ? null : RevisionOf(now)));
        }
        return new MemorySupersessionResult(true, Ref(held.NodeId), held.Revision.ToString(CultureInfo.InvariantCulture), predecessors)
        {
            Receipt = ToReceipt(held, true),
        };
    }

    /// <inheritdoc />
    public async Task<MemoryReceipt?> ReceiptAsync(string taskKey, string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        ct.ThrowIfCancellationRequested();
        RequireKeyText(key);
        if (store is not IKeyedMemoryGraphStore keyed)
            throw new NotSupportedException(
                $"Memory engine '{Name}' holds no receipts: its store ({store.GetType().Name}) does not implement {nameof(IKeyedMemoryGraphStore)}.");
        return await keyed.ReceiptAsync(Name, taskKey, key, _clock(), ct).ConfigureAwait(false) is { } held ? ToReceipt(held, false) : null;
    }

    /// <inheritdoc />
    public async Task<MemoryConfirmResult> ConfirmKeyedAsync(string taskKey, MemoryRef entry, MemoryCheckOutcome outcome,
        string operationKey, DateTimeOffset? at = null, string? note = null, string? expectedRevision = null,
        CancellationToken ct = default)
    {
        RequireKeyText(operationKey);
        return await ConfirmCoreAsync(taskKey, entry, outcome, at, note, expectedRevision,
            new KeyedCall(operationKey, MemoryOperationKind.Confirm, MemoryFingerprint.Of(MemoryOperationKind.Confirm, Name, taskKey,
                entry.Engine, entry.Id, outcome, at, note, expectedRevision)), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>A held check stamps and moves nothing else; a failed one ends through <see cref="EndAsync"/>, at the confirmation
    /// and never an earlier instant. Nothing is run here: the host's check ran elsewhere.</remarks>
    public Task<MemoryConfirmResult> ConfirmAsync(string taskKey, MemoryRef entry, MemoryCheckOutcome outcome,
        DateTimeOffset? at = null, string? note = null, string? expectedRevision = null, CancellationToken ct = default) =>
        ConfirmCoreAsync(taskKey, entry, outcome, at, note, expectedRevision, null, ct);

    private async Task<MemoryConfirmResult> ConfirmCoreAsync(string taskKey, MemoryRef entry, MemoryCheckOutcome outcome,
        DateTimeOffset? at, string? note, string? expectedRevision, KeyedCall? call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        ct.ThrowIfCancellationRequested();
        if (store is not IConfirmableMemoryGraphStore confirmable)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot record a confirmation: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(IConfirmableMemoryGraphStore)}.");
        if (outcome == MemoryCheckOutcome.Failed && string.IsNullOrWhiteSpace(note))
            throw new ArgumentException("A failed check states why: the note is required, and becomes the entry's reason.", nameof(note));
        var instant = at ?? _clock();

        if (outcome == MemoryCheckOutcome.Failed)
        {
            var ended = await EndCoreAsync(taskKey, entry,
                new MemoryEnding(note!) { At = instant, ExpectedRevision = expectedRevision }, call, ct).ConfigureAwait(false);
            return new MemoryConfirmResult(ended.Outcome switch
            {
                MemoryEndOutcome.Ended => MemoryConfirmOutcome.Ended,
                MemoryEndOutcome.AlreadyEnded => MemoryConfirmOutcome.AlreadyEnded,
                _ => MemoryConfirmOutcome.Changed,
            }, ended.Revision) { Receipt = ended.Receipt };
        }

        var held = await ReadOwnAsync(entry, taskKey, ct, "confirms").ConfigureAwait(false);
        long? expected = null;
        if (expectedRevision is { } token)
            expected = long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new ArgumentException("The expected revision is not one this engine issued.", nameof(expectedRevision));
        var confirm = new GraphConfirm(held.Id, instant, expected);
        MemoryReceipt? receipt = null;
        GraphConfirmResult result;
        if (call is { } keyedCall)
        {
            var (keyedStore, key) = Keyed(keyedCall, taskKey);
            var keyed = await keyedStore.ConfirmKeyedAsync(Name, confirm, key, ct).ConfigureAwait(false);
            (result, receipt) = (keyed.Value, keyed.Receipt is { } landed ? ToReceipt(landed, keyed.Replayed) : null);
        }
        else
            result = await confirmable.ConfirmAsync(Name, confirm, ct).ConfigureAwait(false);
        var revision = result.Revision?.ToString(CultureInfo.InvariantCulture);
        return result.Outcome switch
        {
            GraphConfirmOutcome.Stamped => new MemoryConfirmResult(MemoryConfirmOutcome.Stamped, revision) { Receipt = receipt },
            GraphConfirmOutcome.Unchanged => new MemoryConfirmResult(MemoryConfirmOutcome.Unchanged, revision) { Receipt = receipt },
            GraphConfirmOutcome.Ended => new MemoryConfirmResult(MemoryConfirmOutcome.AlreadyEnded, revision),
            GraphConfirmOutcome.Changed => new MemoryConfirmResult(MemoryConfirmOutcome.Changed, revision),
            _ => throw new ArgumentException($"Memory engine '{Name}' has no entry '{entry.Id}' to confirm.", nameof(entry)),
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemoryItem>> DueAsync(string taskKey, string? scope, DateTimeOffset notConfirmedSince,
        int limit = 50, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        ct.ThrowIfCancellationRequested();
        if (store is not IConfirmableMemoryGraphStore confirmable)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot answer what is due: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(IConfirmableMemoryGraphStore)}.");
        var nodes = await confirmable.DueAsync(Name, taskKey, scope, notConfirmedSince, _clock(), limit, ct).ConfigureAwait(false);
        return [.. nodes.Select(n => new MemoryItem(
            new MemoryRef(Name, n.Id.ToString(CultureInfo.InvariantCulture)), n.Headline, n.Content, n.Grade, 1, Retrievability(n),
            n.Degree, n.Metadata)
        { Validity = n.Validity, Revision = RevisionOf(n), Recheck = n.Recheck, ConfirmedAt = n.ConfirmedAt })];
    }

    private const string DisputesKind = MemoryEdgeKinds.Disputes;
    private const string AmendsKind = MemoryEdgeKinds.Amends;
    private static readonly string[] RelationKinds = [DisputesKind, AmendsKind];

    private static string KindOf(MemoryRelation relation) => relation == MemoryRelation.Disputes ? DisputesKind : AmendsKind;

    /// <summary>The relations a write states, resolved and checked before anything is written: each must name a live entry
    /// of this engine and task that is not the write itself, and the store must be able to read the relation back.</summary>
    private async Task<IReadOnlyList<(long Other, string Kind)>> ResolveRelationsAsync(MemoryWrite write, CancellationToken ct)
    {
        if (write.Disputes is not { Count: > 0 } && write.Amends is not { Count: > 0 }) return [];
        RequireTypedLinks();
        var now = _clock();
        var resolved = new List<(long, string)>();
        foreach (var (named, kind) in new[] { (write.Disputes, DisputesKind), (write.Amends, AmendsKind) })
            foreach (var reference in named ?? [])
            {
                var node = await ReadOwnAsync(reference, write.TaskKey, ct, "relates").ConfigureAwait(false);
                if (IsThisWrite(node, write))
                    throw new ArgumentException($"Entry '{reference.Id}' cannot be related to itself.", nameof(write));
                if (!MemoryValidityReading.Current.Admits(node.Validity, now))
                    throw new ArgumentException(
                        $"Entry '{reference.Id}' is not valid now, and a relation holds between two live entries.", nameof(write));
                if (!resolved.Contains((node.Id, kind))) resolved.Add((node.Id, kind));
            }
        return resolved;
    }

    private void RequireTypedLinks()
    {
        if (store is not ITypedLinkMemoryGraphStore)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot hold a relation: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(ITypedLinkMemoryGraphStore)}, so the relation could be written and never read back.");
    }

    /// <inheritdoc />
    public async Task RelateAsync(string taskKey, MemoryRef from, MemoryRef to, MemoryRelation relation,
        CancellationToken ct = default) =>
        await RelateCoreAsync(taskKey, from, to, relation, null, ct).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<MemoryReceipt> RelateKeyedAsync(string taskKey, MemoryRef from, MemoryRef to, MemoryRelation relation,
        string operationKey, CancellationToken ct = default)
    {
        RequireKeyText(operationKey);
        return await RelateCoreAsync(taskKey, from, to, relation, new KeyedCall(operationKey, MemoryOperationKind.Relate,
            MemoryFingerprint.Of(MemoryOperationKind.Relate, Name, taskKey, from.Engine, from.Id, to.Engine, to.Id, relation)), ct)
            .ConfigureAwait(false) ?? throw new InvalidOperationException("A keyed relation returned no receipt.");
    }

    private async Task<MemoryReceipt?> RelateCoreAsync(string taskKey, MemoryRef from, MemoryRef to, MemoryRelation relation,
        KeyedCall? call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        ct.ThrowIfCancellationRequested();
        RequireTypedLinks();
        // a store ties a relation's receipt to its source alone, so removing the target drops the edge and leaves a receipt that would
        // replay a relation nothing holds: the repeat is answered only while the target is held, else it is a call the checks below refuse
        if (call is { } repeated && await HeldReceiptAsync(repeated, taskKey, ct).ConfigureAwait(false) is { } answered
            && Owns(to) && long.TryParse(to.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetId)
            && await store.GetAsync(Name, targetId, ct).ConfigureAwait(false) is not null)
            return ToReceipt(answered, true);
        var source = await ReadOwnAsync(from, taskKey, ct, "relates").ConfigureAwait(false);
        var target = await ReadOwnAsync(to, taskKey, ct, "relates").ConfigureAwait(false);
        if (source.Id == target.Id)
            throw new ArgumentException($"Entry '{from.Id}' cannot be related to itself.", nameof(to));
        var now = _clock();
        foreach (var (node, reference) in new[] { (source, from), (target, to) })
            if (!MemoryValidityReading.Current.Admits(node.Validity, now))
                throw new ArgumentException(
                    $"Entry '{reference.Id}' is not valid now, and a relation holds between two live entries.", nameof(from));
        if (call is { } keyedCall)
        {
            var (keyedStore, key) = Keyed(keyedCall, taskKey);
            var keyed = await keyedStore.LinkKeyedAsync(Name, source.Id, target.Id, KindOf(relation), 1, key, ct).ConfigureAwait(false);
            return keyed.Receipt is { } landed
                ? ToReceipt(landed, keyed.Replayed)
                : throw new InvalidOperationException(
                    $"An entry of the relation was removed before it was written, so nothing was recorded and key '{keyedCall.Key}' answers nothing.");
        }
        // the edge's strengthening is a LinkAsync's, so repeating it only adds weight and the read is unchanged
        await store.LinkAsync(Name, source.Id, target.Id, KindOf(relation), 1, false, ct).ConfigureAwait(false);
        return null;
    }

    /// <summary>Attach each item's relations whose other end is in the SAME page. Best-effort, like every read here: a
    /// failing store leaves the page as it was.</summary>
    private async Task<IReadOnlyList<MemoryItem>> WithRelationsAsync(string taskKey, IReadOnlyList<MemoryItem> items,
        CancellationToken ct)
    {
        if (store is not ITypedLinkMemoryGraphStore typed || items.Count < 2) return items;
        try
        {
            var ids = items
                .Select(i => long.TryParse(i.Reference.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : (long?)null)
                .Where(id => id is not null).Select(id => id!.Value).ToList();
            var links = await typed.LinksAmongAsync(Name, taskKey, ids, RelationKinds, ct).ConfigureAwait(false);
            if (links.Count == 0) return items;
            MemoryRef Ref(long id) => new(Name, id.ToString(CultureInfo.InvariantCulture));
            return [.. items.Select(item =>
            {
                var mine = long.Parse(item.Reference.Id, CultureInfo.InvariantCulture);
                var relations = links.Where(l => l.From == mine || l.To == mine)
                    .Select(l => new MemoryItemRelation(
                        l.Kind == DisputesKind ? MemoryRelation.Disputes : MemoryRelation.Amends,
                        Ref(l.From == mine ? l.To : l.From), l.From == mine))
                    .ToList();
                return relations.Count == 0 ? item : item with { Relations = relations };
            })];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "reading relations failed for {Engine}; the page is returned without them", Name);
            return items;
        }
    }

    private static string? RevisionOf(GraphNode node) => node.Revision?.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    /// <remarks>Ends through <see cref="IEndableMemoryGraphStore.EndAsync"/>, which applies it in one conditional step;
    /// every refusal is checked here first, in the order a supersession checks them.</remarks>
    public Task<MemoryEndResult> EndAsync(string taskKey, MemoryRef entry, MemoryEnding ending,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ending);
        return EndCoreAsync(taskKey, entry, ending, ending.OperationKey is { } operationKey
            ? new KeyedCall(operationKey, MemoryOperationKind.End, MemoryFingerprint.Of(MemoryOperationKind.End, Name, taskKey,
                entry.Engine, entry.Id, ending.Reason?.Trim(), ending.At, ending.Successor?.Engine, ending.Successor?.Id,
                ending.ExpectedRevision))
            : null, ct);
    }

    private async Task<MemoryEndResult> EndCoreAsync(string taskKey, MemoryRef entry, MemoryEnding ending, KeyedCall? call,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        ArgumentNullException.ThrowIfNull(ending);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(ending.Reason))
            throw new ArgumentException("An end states why: the reason is required.", nameof(ending));
        if (store is not IEndableMemoryGraphStore endable)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot end an entry with a reason: its store ({store.GetType().Name}) does not " +
                $"implement {nameof(IEndableMemoryGraphStore)}, so the end would be dropped or applied without its guard.");
        // a repeat answers as the store's replay does: AlreadyEnded at the receipt's revision, whatever revision it expected
        if (call is { } repeated && await HeldReceiptAsync(repeated, taskKey, ct).ConfigureAwait(false) is { } answered)
            return new MemoryEndResult(MemoryEndOutcome.AlreadyEnded, answered.Revision.ToString(CultureInfo.InvariantCulture))
            { Receipt = ToReceipt(answered, true) };

        var held = await ReadOwnAsync(entry, taskKey, ct).ConfigureAwait(false);
        long? by = null;
        GraphNode? successor = null;
        if (ending.Successor is { } named)
        {
            successor = await ReadOwnAsync(named, taskKey, ct).ConfigureAwait(false);
            if (successor.Id == held.Id)
                throw new ArgumentException($"Entry '{entry.Id}' cannot be its own successor.", nameof(ending));
            by = successor.Id;
        }
        var at = ending.At ?? successor?.ValidFrom ?? _clock();
        if (held.ValidFrom is { } began && at < began)
            throw new ArgumentException(
                $"Entry '{entry.Id}' began at {began:O}, after the {at:O} this would end it: an entry cannot end before it " +
                "started.", nameof(ending));
        long? expected = null;
        if (ending.ExpectedRevision is { } token)
            expected = long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new ArgumentException("The expected revision is not one this engine issued.", nameof(ending));

        var graphEnd = new GraphEnd(held.Id, ending.Reason.Trim(), at, by, expected);
        MemoryReceipt? receipt = null;
        GraphEndResult result;
        if (call is { } keyedCall)
        {
            var (keyedStore, key) = Keyed(keyedCall, taskKey);
            var keyed = await keyedStore.EndKeyedAsync(Name, graphEnd, key, ct).ConfigureAwait(false);
            (result, receipt) = (keyed.Value, keyed.Receipt is { } landed ? ToReceipt(landed, keyed.Replayed) : null);
        }
        else
            result = await endable.EndAsync(Name, graphEnd, ct).ConfigureAwait(false);
        var revision = result.Revision?.ToString(CultureInfo.InvariantCulture);
        switch (result.Outcome)
        {
            case GraphEndOutcome.Ended: return new MemoryEndResult(MemoryEndOutcome.Ended, revision) { Receipt = receipt };
            case GraphEndOutcome.AlreadyEnded: return new MemoryEndResult(MemoryEndOutcome.AlreadyEnded, revision) { Receipt = receipt };
            case GraphEndOutcome.Changed: return new MemoryEndResult(MemoryEndOutcome.Changed, revision);
            case GraphEndOutcome.Refused:
                var other = (await store.GetAsync(Name, held.Id, ct).ConfigureAwait(false))?.SupersededBy;
                throw new InvalidOperationException(
                    $"Entry '{entry.Id}' was already superseded by entry '{other}', and an entry has one successor. End it " +
                    "without a successor, or end that entry instead; nothing was written.");
            default:
                throw new ArgumentException($"Memory engine '{Name}' has no entry '{entry.Id}' to end.", nameof(entry));
        }
    }

    // an entry named by reference, refused as a supersession refuses: another engine, another task, or none
    private async Task<GraphNode> ReadOwnAsync(MemoryRef reference, string taskKey, CancellationToken ct, string verb = "ends")
    {
        if (!Owns(reference))
            throw new ArgumentException(
                $"Memory engine '{Name}' {verb} only its own entries; got one of '{reference.Engine}'. An id means a node only " +
                "in the engine that wrote it.", nameof(reference));
        if (!long.TryParse(reference.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            throw new ArgumentException($"Memory engine '{Name}' addresses nodes by numeric id; got '{reference.Id}'.", nameof(reference));
        // another task's entry reads exactly as a missing one: the message reaches a model through the write tools, and the other
        // task's key, or whether an id exists there, is not its to learn
        var node = await store.GetAsync(Name, id, ct).ConfigureAwait(false);
        if (node is null || !string.Equals(node.TaskKey, taskKey, StringComparison.Ordinal))
            throw new ArgumentException($"Memory engine '{Name}' has no entry '{reference.Id}' in task '{taskKey}'.", nameof(reference));
        return node;
    }

    /// <summary>Ask the annotator what this fact is about, showing it recent entries so a pronoun is
    /// resolvable. BEST-EFFORT: no annotator, a failing one, or one answering
    /// <see cref="MemoryAnnotation.Answered"/> false yields <see cref="MemoryAnnotation.None"/> and the write
    /// proceeds exactly as it would have — the model-free floor is not negotiable. <c>Answered</c> is false for
    /// all three, which is what <see cref="MemorySources.Annotation"/> reports.</summary>
    private async Task<(MemoryAnnotation Annotation, bool Answered)> AnnotateAsync(MemoryWrite write, CancellationToken ct)
    {
        if (_annotation is null) return (MemoryAnnotation.None, false);
        try
        {
            // Recent entries, newest first — the no-query seed path, which is enumeration rather than
            // retrieval and therefore does not reinforce anything it returns.
            var recent = _options.AnnotationContext <= 0
                ? []
                : (await store.SeedAsync(Name, write.TaskKey, write.Scope, null, _options.AnnotationContext, ct)
                    .ConfigureAwait(false))
                    .Select(n => n.Content)
                    .ToList();

            // The handles already in use, so the annotator REUSES one instead of inventing a new name for the
            // same entity. Measured to matter: without it, real models answered three facts about one person
            // with three different-but-defensible subjects and nothing linked.
            var known = _options.AnnotationKnownSubjects <= 0
                ? []
                : await store.KnownSubjectsAsync(Name, write.TaskKey, write.Scope,
                    _options.AnnotationKnownSubjects, ct).ConfigureAwait(false);

            var annotation = await _annotation.AnnotateAsync(new MemoryAnnotationRequest(write, recent, known), ct)
                .ConfigureAwait(false);
            // what an unanswered annotation carries is not an answer, so none of it is recorded
            return annotation is { Answered: true } ? (annotation, true) : (MemoryAnnotation.None, false);
        }
        // Only the CALLER's cancellation propagates, as on VerifyAsync and for the same reason: an
        // annotator's own timeout arrives as a TaskCanceledException — which IS an
        // OperationCanceledException — so a bare rethrow made this BEST-EFFORT seam fail the WRITE on the
        // likeliest failure a model-backed policy has, losing the fact rather than its subjects.
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "memory annotation failed for {Engine}; storing without it", Name);
            return (MemoryAnnotation.None, false);
        }
    }

    /// <summary>
    /// Record what this entry is about, then connect it to the entries already recorded under the same
    /// subjects.
    ///
    /// <para><b>Why a stored index rather than a search.</b> Searching for the subject was tried first and
    /// cannot reach the case that matters: it needs SOME entry to name the subject in its own text, and
    /// three facts about one owner ("the spouse is Alice", "the deploy key is in the vault", "the client is
    /// northern logistics") are all about *me* while none of them contains "me". That is exactly the
    /// corpus's attribute cluster and exactly where the measured no-graph floor comes from, so a
    /// search-based version would have looked right in a unit test and moved no measurement at all — pinned
    /// by <c>MemorySubjectLinkingTests.A_shared_subject_that_no_entry_names_links_nothing</c>.</para>
    ///
    /// <para>Recorded BEFORE the lookup, and the node's own id excluded from the results: recording second
    /// would make the first fact under a subject link to nothing while the second linked to it, so the edge
    /// count would depend on write ORDER. Symmetric edges, so a cluster is traversable from either end, and
    /// self-links are skipped — a node propping up its own Degree and Strength would prop up its own
    /// retrievability forever.</para>
    /// </summary>
    private async Task<(bool Recorded, IReadOnlyList<string> Subjects)> RecordAnnotatedSubjectsAsync(long id,
        MemoryAnnotation annotated, CancellationToken ct)
    {
        // canonical first: the store records "Alice" and " alice " as one handle, so a policy looking both up would find the
        // same entries twice
        var subjects = MemorySubject.Canonicalize(annotated.Subjects);
        if (subjects.Count == 0) return (true, []);
        try
        {
            await store.RecordSubjectsAsync(Name, id, subjects, ct).ConfigureAwait(false);
            return (true, [.. subjects]);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "subject recording failed for {Engine}; the entry is stored without its subjects", Name);
            return (false, []);
        }
    }

    /// <summary>Everything a stored write is owed after the store call, for a remember and a supersession alike: its vector
    /// indexed, its subjects recorded, then the links every linking policy asks for. Returns whether the vector was indexed
    /// and whether the subjects were recorded.</summary>
    private async Task<(bool Indexed, bool Recorded)> AfterStoreAsync(long id, MemoryWrite write,
        (float[] Vector, IReadOnlyList<VectorMatch> Near)? search, MemoryAnnotation annotated,
        IReadOnlyList<(long To, string Kind, bool Symmetric)> declared, CancellationToken ct)
    {
        var indexed = await EnrichAsync(id, write, search, ct).ConfigureAwait(false);
        // recorded BEFORE the policies run, so the first entry under a subject and the second link alike whatever the order
        var (recorded, subjects) = await RecordAnnotatedSubjectsAsync(id, annotated, ct).ConfigureAwait(false);
        await LinkWriteAsync(id, write, search, subjects, declared, ct).ConfigureAwait(false);
        return (indexed, recorded);
    }

    /// <summary>The links a write declares, each checked against this engine and task before anything is stored, so a refused
    /// write has cost nothing.</summary>
    private async Task<IReadOnlyList<(long To, string Kind, bool Symmetric)>> ResolveDeclaredLinksAsync(MemoryWrite write,
        CancellationToken ct)
    {
        if (write.Links is not { Count: > 0 } links) return [];
        var resolved = new List<(long, string, bool)>(links.Count);
        foreach (var link in links)
        {
            if (link.Kind is null)
                throw new ArgumentException("A declared link names its kind; use \"\" for an untyped one.", nameof(write));
            if (Reserves(link.Kind))
                throw new ArgumentException(
                    $"Memory engine '{Name}' writes edges of kind '{link.Kind}' itself, or one of its linking policies does, so a " +
                    "write may not declare one. Name a kind " +
                    "of your own, a verb from the write to its target (such as 'reminds-of'). Nothing was written.", nameof(write));
            var node = await ReadOwnAsync(link.To, write.TaskKey, ct, "links").ConfigureAwait(false);
            if (IsThisWrite(node, write))
                throw new ArgumentException($"Entry '{link.To.Id}' cannot be linked to itself.", nameof(write));
            resolved.Add((node.Id, link.Kind, link.Symmetric));
        }
        return resolved;
    }

    // the write's own statement holds or the write fails, as a relation does: it is never best-effort
    private async Task WriteDeclaredAsync(long id, IReadOnlyList<(long To, string Kind, bool Symmetric)> declared, CancellationToken ct)
    {
        if (declared.Count > 0)
            await store.LinkManyAsync(Name, [.. declared.Select(d => new GraphEdgeWrite(id, d.To, d.Kind, 1, d.Symmetric) { Accumulate = false })],
                ct).ConfigureAwait(false);
    }

    /// <summary>The declared links a replayed keyed call owes: only those its entry does not hold, so a repeat after a write that
    /// landed whole stamps nothing, and one after a write whose links failed heals them. Every store that holds a receipt reads
    /// typed links (<see cref="IKeyedMemoryGraphStore"/>).</summary>
    private async Task WriteMissingDeclaredAsync(long id, string taskKey, IReadOnlyList<(long To, string Kind, bool Symmetric)> declared,
        CancellationToken ct)
    {
        if (declared.Count == 0 || store is not ITypedLinkMemoryGraphStore typed) return;
        var held = (await typed.LinksAmongAsync(Name, taskKey, [id, .. declared.Select(d => d.To)],
            [.. declared.Select(d => d.Kind).Distinct(StringComparer.Ordinal)], ct).ConfigureAwait(false)).ToHashSet();
        await WriteDeclaredAsync(id, [.. declared.Where(d => !held.Contains(new GraphTypedLink(id, d.To, d.Kind))
            || (d.Symmetric && !held.Contains(new GraphTypedLink(d.To, id, d.Kind))))], ct).ConfigureAwait(false);
    }

    /// <summary>Asks every linking policy for its links and writes their union in ONE batch that restamps rather than adds, so a
    /// repeated write leaves its edges' weights as they were. A link to the entry itself, or of a kind its policy does not own,
    /// is dropped; a failing policy costs its own links, a failing batch costs the links, and neither costs the write.</summary>
    private async Task LinkWriteAsync(long id, MemoryWrite write, (float[] Vector, IReadOnlyList<VectorMatch> Near)? search,
        IReadOnlyList<string> subjects, IReadOnlyList<(long To, string Kind, bool Symmetric)> declared, CancellationToken ct)
    {
        await WriteDeclaredAsync(id, declared, ct).ConfigureAwait(false);
        if (_linking.Count == 0) return;
        // a refresh that keeps the stored bag is linked by what is stored, not by what this write carried
        if (write.KeepStoredMetadata && await store.GetAsync(Name, id, ct).ConfigureAwait(false) is { } stored)
            write = write with { Metadata = stored.Metadata };
        var self = id.ToString(CultureInfo.InvariantCulture);
        // BOTH checks: a backend that echoes back a trimmed or normalized payload slips a self-match past the content test
        IReadOnlyList<VectorMatch> nearest = search is { } found
            ? [.. found.Near.Where(m => !string.Equals(m.Payload, write.Content, StringComparison.Ordinal)
                && !string.Equals(m.Id, self, StringComparison.Ordinal))]
            : [];
        var context = new MemoryLinkingContext(Name, id, write, nearest, subjects, new LinkingReader(store, Name, write, _vectors));

        var edges = new List<GraphEdgeWrite>();
        foreach (var policy in _linking)
        {
            try
            {
                foreach (var link in await policy.LinksAsync(context, ct).ConfigureAwait(false))
                {
                    if (link.To == id) continue;   // an entry linked to itself props up its own retrievability forever
                    if (!policy.EdgeKinds.Contains(link.Kind))
                    {
                        _logger.LogWarning("linking policy {Policy} asked for an edge of kind '{Kind}' it does not own on {Engine}; dropped",
                            policy.GetType().Name, link.Kind, Name);
                        continue;
                    }
                    edges.Add(new GraphEdgeWrite(link.Inbound ? link.To : id, link.Inbound ? id : link.To, link.Kind,
                        link.Weight, link.Symmetric)
                    {
                        Connects = link.Connects,
                        Accumulate = false,
                    });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "linking policy {Policy} failed for {Engine}; the entry is stored without its links",
                    policy.GetType().Name, Name);
            }
        }
        if (edges.Count == 0) return;

        try
        {
            await store.LinkManyAsync(Name, edges, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "linking failed for {Engine}; the entry is stored with fewer links", Name);
        }
    }

    /// <inheritdoc />
    public async Task<int> RelinkAsync(string taskKey, string? scope, IReadOnlyCollection<string>? kinds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        ct.ThrowIfCancellationRequested();
        var owned = _linking.SelectMany(p => p.EdgeKinds).ToHashSet(StringComparer.Ordinal);
        var relinked = kinds is null ? owned : kinds.ToHashSet(StringComparer.Ordinal);
        // every refusal before anything is removed: a re-link that stops halfway is the one a caller must repeat
        foreach (var kind in relinked)
            if (!owned.Contains(kind))
                throw new ArgumentException(
                    $"No linking policy of memory engine '{Name}' writes edges of kind '{kind}', so re-linking it would remove " +
                    "edges nothing writes again. An app's own links and a write's declared ones are never re-linked.", nameof(kinds));
        if (relinked.Count == 0) return 0;
        // a thread, and an unscoped write's predecessor, cross scopes: a scoped pass would remove one edge of such a pair and
        // rewrite neither
        if (scope is not null && relinked.Overlaps(MemoryEdgeKinds.Adjacency))
            throw new ArgumentException(
                $"Memory engine '{Name}' re-links the write-order kinds ({string.Join(", ", MemoryEdgeKinds.Adjacency)}) for the whole " +
                "task only, since their pairs can cross scopes. Pass a null scope, or name only kinds that stay within one.", nameof(scope));
        // the probe a write would have run, read from the stored vector instead of embedding again — so it needs the index, never
        // an embedder: an engine whose backend is down still holds every vector its writes indexed
        var probe = _vectors.Wired && _options.SimilarityK > 0;
        if (probe && relinked.Contains(MemoryEdgeKinds.Resembles) && !_vectors.Readable)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot re-link '{MemoryEdgeKinds.Resembles}': its vector store does not implement " +
                $"{nameof(IReadableVectorStore)}, so a stored vector cannot be read back to find its neighbours. Nothing was removed.");
        var policies = _linking.Where(p => p.EdgeKinds.Any(relinked.Contains)).ToList();

        var nodes = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct).ConfigureAwait(false);
        var subjectsOf = new Dictionary<long, List<string>>();
        foreach (var subject in await store.KnownSubjectsAsync(Name, taskKey, scope, int.MaxValue, ct).ConfigureAwait(false))
            foreach (var id in await store.NodesBySubjectAsync(Name, taskKey, scope, subject, int.MaxValue, ct).ConfigureAwait(false))
                (subjectsOf.TryGetValue(id, out var held) ? held : subjectsOf[id] = []).Add(subject);

        // every stored vector is read BEFORE an edge is removed, so an index failing mid-pass costs the call, never the edges
        var nearestOf = new Dictionary<long, IReadOnlyList<VectorMatch>>();
        if (probe && _vectors.Readable)
            foreach (var node in nodes)
            {
                var self = node.Id.ToString(CultureInfo.InvariantCulture);
                nearestOf[node.Id] = [.. (await _vectors.NeighboursOfStoredAsync(node, _options.SimilarityK, ct).ConfigureAwait(false))
                    .Where(m => !string.Equals(m.Id, self, StringComparison.Ordinal))];
            }

        await store.RemoveEdgesAsync(Name, taskKey, scope, [.. relinked], ct).ConfigureAwait(false);
        var written = 0;
        foreach (var node in nodes.OrderBy(n => n.Id))
        {
            ct.ThrowIfCancellationRequested();
            var write = new MemoryWrite(node.TaskKey, node.Scope, node.Content) { Headline = node.Headline, Metadata = node.Metadata };
            var nearest = nearestOf.TryGetValue(node.Id, out var near) ? near : [];
            var context = new MemoryLinkingContext(Name, node.Id, write, nearest,
                subjectsOf.TryGetValue(node.Id, out var subjects) ? subjects : [], new LinkingReader(store, Name, write, _vectors));

            // unlike a write, nothing here is best-effort: a caller asked for these edges, and a policy's failure must say so
            var edges = new List<GraphEdgeWrite>();
            foreach (var policy in policies)
                foreach (var link in await policy.LinksAsync(context, ct).ConfigureAwait(false))
                    if (link.To != node.Id && relinked.Contains(link.Kind) && policy.EdgeKinds.Contains(link.Kind))
                        edges.Add(new GraphEdgeWrite(link.Inbound ? link.To : node.Id, link.Inbound ? node.Id : link.To, link.Kind,
                            link.Weight, link.Symmetric) { Connects = link.Connects, Accumulate = false });
            if (edges.Count == 0) continue;
            await store.LinkManyAsync(Name, edges, ct).ConfigureAwait(false);
            written += edges.Count;
        }
        return written;
    }

    /// <summary>Adds one to the weight of the edge a chosen expansion came by — only where that edge exists, in this engine and
    /// the entry's task, so a caller's stated reach cannot create one. Best-effort, like every write a read makes.</summary>
    private async Task StrengthenWalkedAsync(MemoryReach via, GraphNode node, CancellationToken ct)
    {
        if (!Owns(via.From) || !long.TryParse(via.From.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var from)) return;
        try
        {
            var walked = await store.NeighboursAsync(Name, node.TaskKey,
                new GraphNeighbourRequest([from], int.MaxValue) { IncludedKinds = [via.Kind] }, ct).ConfigureAwait(false);
            if (!walked.Any(n => n.Node.Id == node.Id)) return;
            // null keeps whether it connects: following a sequence edge must not make it slow anyone's forgetting (D385)
            await store.LinkManyAsync(Name, [new GraphEdgeWrite(from, node.Id, via.Kind, 1) { Connects = null }], ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "strengthening the walked edge failed for {Engine}; the expansion stands", Name);
        }
    }

    /// <summary>The store reads a linking policy may make, bounded to the write's engine and task.</summary>
    private sealed class LinkingReader(IMemoryGraphStore store, string engine, MemoryWrite write, GraphVectorProjection vectors)
        : IMemoryLinkingReader
    {
        public Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(GraphNeighbourRequest request, CancellationToken ct) =>
            store.NeighboursAsync(engine, write.TaskKey, request, ct);

        public async Task<IReadOnlyList<VectorMatch>?> NearestAsync(long id, int k, CancellationToken ct)
        {
            if (!vectors.Readable || await store.GetAsync(engine, id, ct).ConfigureAwait(false) is not { } node
                || !string.Equals(node.TaskKey, write.TaskKey, StringComparison.Ordinal)) return null;
            var self = id.ToString(CultureInfo.InvariantCulture);
            return [.. (await vectors.NeighboursOfStoredAsync(node, k, ct).ConfigureAwait(false))
                .Where(m => !string.Equals(m.Id, self, StringComparison.Ordinal)).Take(k)];
        }

        public Task<GraphNode?> PrecedingAsync(GraphPrecedingRequest request, CancellationToken ct) =>
            store.PrecedingAsync(engine, write.TaskKey, request, ct);

        public Task<IReadOnlyList<long>> BySubjectAsync(string subject, int limit, CancellationToken ct) =>
            store.NodesBySubjectAsync(engine, write.TaskKey, write.Scope, subject, limit, ct);
    }

    /// <summary>What this write can be judged against, from the write's one similarity search —
    /// how unlike its nearest neighbours it is, and how many neighbours there were to compare with, once
    /// this write's own PRIOR vector (identical content, an earlier write) is excluded. Without that
    /// exclusion a re-remember would find itself at cosine ≈ 1, be judged as minimally novel, and (via
    /// <see cref="IMemorySaliencePolicy.Signals"/> reporting the neutral value) silently erase any salience the FIRST write
    /// earned — the inverse of intent, since a re-remembered entry is the one being reinforced.
    /// <para><b>No search, or nothing left after self-exclusion, reports novelty 0 with zero comparables —
    /// not 1.</b> Nothing to compare against is no information, not "unlike everything," which is the
    /// precise failure <see cref="SalienceOptions.MinimumComparables"/> exists to prevent, and it would
    /// arrive by the one route that guard cannot see.</para>
    /// <para>The THIRD member is the same neighbour list counted against a floor: how many actually
    /// resemble this write, where the second is merely how many there were.</para></summary>
    private static (double Novelty, int Comparables, int Similar) Probe(MemoryWrite write,
        (float[] Vector, IReadOnlyList<VectorMatch> Near)? search, double minSimilarity)
    {
        if (search is null) return (0, 0, 0);
        var survivors = search.Value.Near
            .Where(m => !string.Equals(m.Payload, write.Content, StringComparison.Ordinal))
            .ToList();
        return survivors.Count == 0
            ? (0, 0, 0)
            : (Math.Clamp(1 - survivors[0].Score, 0, 1), survivors.Count,
               survivors.Count(m => m.Score >= minSimilarity));
    }

    /// <summary>Collect signals from every registered salience policy, treating each one's own failure as "no
    /// signals from THAT policy" — a broken policy degrades to unmodulated decay, never to a lost write, and
    /// never takes a healthy sibling down with it. The composition then decides how the resulting
    /// bags combine into the ONE bag a write stores — the identity when only one policy is
    /// registered.
    /// <para><b>Provenance records who PRODUCED a signal, not who merely ran.</b> A policy that declined
    /// (too few comparables) or failed contributes <see cref="MemorySignals.Empty"/> to <c>results</c> above
    /// and its own bit is excluded here — crediting it would claim this entry's signals reflect a judgement
    /// that never actually happened (design doc §5.7).</para></summary>
    private (MemorySignals Signals, long Provenance) CollectSignals(MemoryWrite write,
        (double Novelty, int Comparables, int Similar) probe)
    {
        var context = new SalienceContext(Name, probe.Novelty, probe.Comparables, probe.Similar);
        var results = new List<MemorySignals>(_saliencePolicies.Count);
        var contributions = new List<long>(_saliencePolicies.Count);
        foreach (var policy in _saliencePolicies)
        {
            MemorySignals signals;
            try
            {
                signals = policy.Signals(write, context);
            }
            // No cancellation clause: `Signals` is SYNCHRONOUS and takes no token, so nothing here can be
            // relaying a caller's cancel — and this method has no `ct` to test one against. A policy that
            // throws one anyway is a broken policy, which is exactly what the handler below is for.
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "salience policy failed for {Engine}; storing without signals from it",
                    Name);
                signals = MemorySignals.Empty;
            }
            results.Add(signals);
            if (signals.Count > 0) contributions.Add((long)policy.Provenance);
        }
        try
        {
            return (_salienceComposition.Signals(results), MemoryProvenance.Pack(contributions));
        }
        catch (Exception ex)
        {
            // a throwing composition is a broken policy too: the write stores no signals and credits no one
            _logger.LogWarning(ex,
                "salience composition failed for {Engine}; storing without signals", Name);
            return (MemorySignals.Empty, MemoryProvenance.Pack([]));
        }
    }

    /// <summary>Index a newly stored entry's own vector, from the similarity search the write already ran — no second embed.
    /// Returns whether the vector was indexed.
    /// <para>BEST-EFFORT, deliberately: enrichment sits on top of a model-free floor, so a failing vector backend or vector
    /// store must not fail the write. No vector only when the shared search, the embed or the upsert failed, or a removal
    /// took the entry first. Linking is the policies' (<see cref="LinkWriteAsync"/>), so a failed link never costs the vector
    /// (D175).</para></summary>
    private async Task<bool> EnrichAsync(long id, MemoryWrite write,
        (float[] Vector, IReadOnlyList<VectorMatch> Near)? search, CancellationToken ct) =>
        search is { } found && await IndexUnlessRemovedAsync(id, write, found.Vector, ct).ConfigureAwait(false);

    /// <summary>Index the node's vector under the removal lock, and only while the node still exists: a forget
    /// that landed since the upsert has already cleared the index, so indexing after it would leave the forgotten
    /// content readable there (<b>D90</b>). Best-effort like the index itself — a failed re-read costs the vector.
    /// <para>The lock serializes THIS instance's removals only, so the node is read again after the upsert: a
    /// removal from another instance that deleted it in between has already swept, and the vector is taken
    /// back here.</para></summary>
    private async Task<bool> IndexUnlessRemovedAsync(long id, MemoryWrite write, float[] vector, CancellationToken ct)
    {
        using var removals = await RemovalsAsync(ct).ConfigureAwait(false);
        try
        {
            if (await store.GetAsync(Name, id, ct).ConfigureAwait(false) is null) return false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "re-reading a new entry failed for {Engine}; it is stored without its vector", Name);
            return false;
        }
        if (!await _vectors.IndexAsync(id, write, vector, ct).ConfigureAwait(false)) return false;
        return !await RetractIfRemovedAsync(id, write.TaskKey, write.Scope, ct).ConfigureAwait(false);
    }

    /// <summary>After a vector upsert: whether its node was deleted meanwhile, in which case the vector is taken
    /// back. A failed re-read is read as "removed", so the vector goes rather than surviving its node.</summary>
    private async Task<bool> RetractIfRemovedAsync(long id, string taskKey, string scope, CancellationToken ct)
    {
        try
        {
            if (await store.GetAsync(Name, id, ct).ConfigureAwait(false) is not null) return false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "re-reading entry {Id} after indexing failed for {Engine}; its vector is taken back",
                id, Name);
        }
        await _vectors.RetractAsync(id, taskKey, scope, ct).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    /// <remarks><b>A bad <see cref="MemoryQuery.RankingPolicyName"/> is NOT covered by this method's own
    /// fail-open promise.</b> The name is resolved before <see cref="GatherAsync"/> ever runs, and a
    /// <see cref="KeyNotFoundException"/> from an unknown name propagates to the caller like
    /// <see cref="OperationCanceledException"/> does — a caller mistake, not a storage outage, so it must not
    /// be swallowed into an empty result the caller would read as "nothing matched".</remarks>
    public Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct = default) =>
        RecallCoreAsync(query, learn: true, ct);

    /// <summary>The one recall path. <paramref name="learn"/> false is a view's read: everything above the write-back runs, and
    /// the write-back (reinforcement, co-activation, the review log) does not.</summary>
    private async Task<MemoryRecall> RecallCoreAsync(MemoryQuery query, bool learn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        var read = Lensed(query.Lens, query.RankingPolicyName);
        var ranking = read.Ranking;
        query.Validity.ThrowIfIncoherent();   // a caller mistake, like an unknown ranking name: never fail-open

        var nothing = query.Explain ? MemoryRecall.Empty with { Candidates = [] } : MemoryRecall.Empty;
        var limit = query.Limit ?? _options.DefaultLimit;
        if (limit <= 0) return nothing;

        var now = _clock();
        var gathered = await TryGatherAsync(query, read, limit, now, ct).ConfigureAwait(false);
        if (gathered is null) return nothing;

        // THE READING, applied to the PAGE and not to the graph: an ended entry is still walked through, so what it
        // links to is reached as it always was, and it is simply not offered to the ranking. Gathering widened its
        // window where ended entries filled it (`WidenedCandidateLimit`), so only a scope past that bound can return
        // fewer than the limit for want of its current entries — and never an ended one.
        var found = query.Validity.IsHistory
            ? gathered
            : gathered.Where(f => query.Validity.Admits(f.Node.Validity, now)).ToList();
        var admitted = found.Select(f => f.Node.Id).ToHashSet();
        List<MemoryRecallCandidate> outside = query.Explain && found.Count != gathered.Count
            ? [.. gathered.Where(f => !admitted.Contains(f.Node.Id)).Select(f => new MemoryRecallCandidate(
                new MemoryRef(Name, f.Node.Id.ToString(CultureInfo.InvariantCulture)),
                MemoryCandidateOutcome.OutsideValidity, f.Ranks, f.Hop, null, null, null))]
            : [];
        if (query.Explain) nothing = MemoryRecall.Empty with { Candidates = outside };

        var candidates = found
            .Select(f => new MemoryCandidate(f.Node, Retrievability(f.Node), f.Hop) { Ranks = f.Ranks })
            .ToList();

        var ranked = PinFirst(ranking.Rank(candidates, new MemoryRankingContext(limit, Name)),
            found.Where(f => f.Pin is not null).ToDictionary(f => f.Node.Id, f => f.Pin!.Value));
        if (ranked.Count == 0 && candidates.Count == 0) return nothing;

        var (reserved, ordinary) = ReserveAuthoritative(candidates, ranked, limit);

        // THE CORRECTNESS SIGNAL, APPLIED BEFORE THE CUT — and the position is the whole value of it. A
        // verifier consulted AFTER `Take(limit)` can only observe what the ranking lost below the limit;
        // consulted here it can undo that loss.
        //
        // Bounded by `VerificationDepth`: a judge sees the top slice of the ranking rather than every
        // candidate, because showing a model every candidate's headline per recall is not a shippable cost.
        // Depth is the knob that trades judgement cost against how far down an answer may be rescued from.
        var depth = Math.Max(limit,
            _options.VerificationDepth ?? Saturating(limit, GraphMemoryOptions.DefaultVerificationDepthFactor));
        List<RankedMemory> shown = [.. ordinary.Take(depth)];
        var verdict = await VerifyAsync(query.Query ?? string.Empty, shown, ct).ConfigureAwait(false);

        ordinary = MemoryVerdicts.Apply(ordinary, verdict, _options.VerdictCombination);

        // Ordinary material leads, in the policy's order, then the reserved exact facts — the same
        // "matches lead, exact facts take the low end" shape the store's own merge uses, so the two agree.
        var page = Math.Max(0, limit - reserved.Count);
        var placed = ordinary
            .Take(page)
            .Concat(reserved)
            .ToList();
        var scored = placed;
        var recall = MemoryRecall.Empty;
        bool Endorsed(RankedMemory x) => verdict.RelevantIds.Contains(x.Candidate.Node.Id.ToString(CultureInfo.InvariantCulture));

        // A judgement never removes an answer unless a consumer asked for that separately: a mistaken
        // verdict should cost a little learning, not a lost result. Authoritative material is exempt
        // whatever the verdict — objective (1) does not defer to a judge (D56). Filtered BEFORE the cut, so a fused
        // ordering that left an endorsement below the page fills it rather than returning it short; the page as it would
        // have been stays `placed`, so a rejection on it is still logged and explained.
        if (verdict.Judged && _options.VerificationFilters)
        {
            var kept = ordinary.Where(x => x.Candidate.Node.Grade == MemoryGrade.Authoritative || Endorsed(x)).Take(page).ToList();
            scored = [.. kept, .. reserved];
            var onPage = placed.Select(x => x.Candidate.Node.Id).ToHashSet();
            // one pulled onto the page is placed where it is returned: after the page it rose into, ahead of the reserve
            placed = [.. ordinary.Take(page), .. kept.Where(x => !onPage.Contains(x.Candidate.Node.Id)), .. reserved];
        }

        if (placed.Count > 0)
        {
            var judged = placed;

            // The ABSTENTION signal. `Judged` is the only absolute quality statement available here — ranking
            // is relative by construction, so a page of uniformly-irrelevant material ranks perfectly well
            // among itself. Null when nothing judged, so the shipped default (no verifier) never reports
            // `false` and a consumer abstaining on `false` does not abstain on everything.
            // a filter that emptied the page still says a judge looked: `false`, never the null of "no judge". It speaks of the
            // RETURNED items, so an endorsement the page left out makes nothing answered.
            var items = scored.Count > 0
                ? ToItems(scored, query, MemoryQueryMatcher.Create(query.Query, [.. candidates.Select(c => (c.Node.Headline, c.Node.Content))]),
                    found.Where(f => f.Reach is not null).ToDictionary(f => f.Node.Id, f => f.Reach!))
                : [];
            bool? answered = verdict.Judged ? items.Any(i => verdict.RelevantIds.Contains(i.Reference.Id)) : null;
            recall = scored.Count > 0
                ? new MemoryRecall(await WithRelationsAsync(query.TaskKey, items, ct).ConfigureAwait(false), RecallSources, answered)
                : new MemoryRecall([], RecallSources, answered);

            // Learning follows what the recall RETURNED, so an entry the character budget cut is neither reinforced nor
            // logged. A judge's rejection stays logged: that row is the observation a fit needs, whatever the filter did.
            if (learn)
            {
                var kept = items.Select(i => i.Reference).ToHashSet();
                var budgetCut = scored.Where(x => !kept.Contains(new MemoryRef(Name, x.Candidate.Node.Id.ToString(CultureInfo.InvariantCulture))))
                    .Select(x => x.Candidate.Node.Id).ToHashSet();
                await LogAndReinforceAsync(budgetCut.Count == 0 ? judged : [.. judged.Where(x => !budgetCut.Contains(x.Candidate.Node.Id))],
                    verdict, read.Learning, ct).ConfigureAwait(false);
            }
        }

        return query.Explain
            ? recall with
            {
                Candidates =
                [
                    .. Explain(candidates, ranked, [.. placed, .. ordinary.Skip(page)], placed, scored,
                        recall.Items, shown, verdict),
                    .. outside,
                ],
            }
            : recall;
    }

    /// <summary>Entries a pinning channel matched (<see cref="IMemorySeedSource.Pins"/>) lead the ranking, best pin first, and the
    /// rest follow in the policy's order. Reorders only: the policy still decides what is dropped, and a ranking a
    /// pinning channel did not touch comes back as it was.</summary>
    private static IReadOnlyList<RankedMemory> PinFirst(IReadOnlyList<RankedMemory> ranked, Dictionary<long, double> pins) =>
        pins.Count == 0
            ? ranked
            : [.. ranked.Where(r => pins.ContainsKey(r.Candidate.Node.Id)).OrderByDescending(r => pins[r.Candidate.Node.Id]),
               .. ranked.Where(r => !pins.ContainsKey(r.Candidate.Node.Id))];

    /// <summary>What <see cref="MemoryQuery.Explain"/> attaches: each candidate's outcome, read off the sets
    /// the recall already built — in <paramref name="order"/>, the floored after it — so explaining adds no
    /// query and changes nothing it returns.</summary>
    /// <param name="candidates">Everything gathered.</param>
    /// <param name="ranked">What the policy scored; a candidate absent from it was floored.</param>
    /// <param name="order">The order the limit was applied to: the page, then what fell below it.</param>
    /// <param name="placed">The page, before a verifier filtered it.</param>
    /// <param name="kept">The page after filtering, before the character budget.</param>
    /// <param name="items">What the caller receives.</param>
    /// <param name="shown">What the verifier was asked about.</param>
    /// <param name="verdict">What it answered.</param>
    private List<MemoryRecallCandidate> Explain(IReadOnlyList<MemoryCandidate> candidates,
        IReadOnlyList<RankedMemory> ranked, IReadOnlyList<RankedMemory> order, IReadOnlyList<RankedMemory> placed,
        IReadOnlyList<RankedMemory> kept, IReadOnlyList<MemoryItem> items, IReadOnlyList<RankedMemory> shown,
        MemoryVerification verdict)
    {
        static string Id(GraphNode node) => node.Id.ToString(CultureInfo.InvariantCulture);
        var score = ranked.ToDictionary(r => r.Candidate.Node.Id, r => r.Score);
        var position = new Dictionary<long, int>(order.Count);
        foreach (var r in order) position.TryAdd(r.Candidate.Node.Id, position.Count + 1);
        var placedIds = placed.Select(r => r.Candidate.Node.Id).ToHashSet();
        var keptIds = kept.Select(r => r.Candidate.Node.Id).ToHashSet();
        var returned = items.Select(i => i.Reference.Id).ToHashSet(StringComparer.Ordinal);
        var shownIds = shown.Select(r => r.Candidate.Node.Id).ToHashSet();
        var endorsed = verdict.RelevantIds.ToHashSet(StringComparer.Ordinal);

        MemoryCandidateOutcome OutcomeOf(GraphNode node) =>
            returned.Contains(Id(node)) ? MemoryCandidateOutcome.Returned
            : keptIds.Contains(node.Id) ? MemoryCandidateOutcome.CutByBudget
            : placedIds.Contains(node.Id) ? MemoryCandidateOutcome.FilteredByVerifier
            : position.ContainsKey(node.Id) ? MemoryCandidateOutcome.CutByLimit
            : MemoryCandidateOutcome.Floored;

        return [.. candidates
            .Select(c => new MemoryRecallCandidate(new MemoryRef(Name, Id(c.Node)), OutcomeOf(c.Node), c.Ranks,
                c.Hop, score.TryGetValue(c.Node.Id, out var s) ? s : null,
                position.TryGetValue(c.Node.Id, out var p) ? p : null,
                verdict.Judged && shownIds.Contains(c.Node.Id) ? endorsed.Contains(Id(c.Node)) : null))
            .OrderBy(c => c.Position ?? int.MaxValue)];
    }

    /// <summary>The candidate set, or <c>null</c> where <see cref="RecallAsync"/>'s fail-open promise fired.
    /// <para>The CHOKE POINT of the fail-open chain: <see cref="GatherAsync"/> runs every registered
    /// <c>IMemorySeedSource</c>, so a BYO vector backend or store timing out anywhere below surfaces here. Nothing
    /// between this and the seed source catches, so a bare rethrow would break the promise whatever the
    /// sources did.</para></summary>
    private async Task<List<GatheredCandidate>?> TryGatherAsync(MemoryQuery query, LensedRead read, int limit,
        DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            return await GatherAsync(query, read, limit, now, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "graph recall failed for {Engine}/{Task}; returning nothing",
                Name, query.TaskKey);
            return null;
        }
    }

    /// <summary>Split the ranking in two: the authoritative material this engine RESERVES slots for, and the
    /// ordinary material competing for what is left. The caller cuts the ordinary half and concatenates the
    /// reserve whole.</summary>
    private (List<RankedMemory> Reserved, List<RankedMemory> Ordinary) ReserveAuthoritative(
        IReadOnlyList<MemoryCandidate> candidates, IReadOnlyList<RankedMemory> ranked, int limit)
    {
        // BURIED, NOT CUT — and trust outranks burial. An entry is hidden because something OUTRANKS it,
        // never because its own retrievability crossed a line. The policy owns the floor; the ENGINE owns
        // this exemption, because "authoritative material is never buried" must hold whatever policy is
        // installed — including a third-party one that never heard of grades.
        //
        // THE PRECISE SHAPE OF THAT PROMISE: re-admission is keyed by `Node.Id`, so it holds against a policy
        // that DROPS an authoritative candidate — even one dropping everything — but NOT against one
        // SUBSTITUTING a fabricated `RankedMemory` under that same id, which would leave the id present and
        // skip re-admission. "May floor, never invent" is what this loop enforces against a FORGETFUL policy,
        // not a fabricating one.
        //
        // RESERVED SLOTS, NOT APPENDED: appended material is cut by the caller's Take, so an exact fact the
        // query did not match — Relevance 0, therefore ranked near the bottom — is lost outright. The reserve
        // covers EVERY authoritative candidate, not only ones a policy dropped (a ranking policy does not
        // omit them, it RANKS them), and it may DISPLACE ordinary material, which is what marking a fact
        // authoritative MEANS; `AuthoritativeReserve` bounds how many slots exact facts take.
        //
        // NOT COSMETIC: this order feeds ReinforceAsync's own `nodes.Take(CoRecallCap)`, so which pairs
        // get a symmetric co-activation edge PERMANENTLY written to the store depends on it too, not just on
        // what a reader sees in the returned list.
        var position = new Dictionary<long, int>(ranked.Count);
        foreach (var r in ranked) position.TryAdd(r.Candidate.Node.Id, position.Count);
        var authoritative = candidates
            .Where(c => c.Node.Grade == MemoryGrade.Authoritative)
            // keep the policy's own scoring where it produced one, so an exact fact that ranked on merit is
            // not silently re-scored to zero by being reserved
            .Select(c => position.TryGetValue(c.Node.Id, out var at) ? ranked[at] : new RankedMemory(c, 0))
            // in the policy's order, bounded or not: the default is a cut too once exact facts outnumber the limit, and the order
            // is the one returned and co-recalled; one the policy dropped follows, in gather order
            .OrderBy(r => position.TryGetValue(r.Candidate.Node.Id, out var at) ? at : int.MaxValue)
            .ToList();

        // THE LIMIT BOUNDS THE RESERVE, and that outer Math.Min is not belt-and-braces — the two numbers live
        // on different scopes and nothing else reconciles them. `AuthoritativeReserve` is configured per
        // ENGINE; `limit` arrives per QUERY. Without the cap a reserve larger than a tighter per-call limit
        // returns more items than the caller asked for — the caller's `Take` floors at zero while the reserve
        // is concatenated whole — and "within the caller's Limit" is a promise. The `?? limit` default
        // already carried this cap; only an EXPLICIT value escaped it.
        var reserve = Math.Min(limit,
            Math.Min(authoritative.Count, _options.AuthoritativeReserve ?? limit));
        var reserved = authoritative.Take(reserve).ToList();
        var reservedIds = reserved.Select(r => r.Candidate.Node.Id).ToHashSet();

        return (reserved, ranked.Where(r => !reservedIds.Contains(r.Candidate.Node.Id)).ToList());
    }

    /// <summary>Record what a recall produced — reinforcing what the verdict endorsed, logging everything it
    /// returned.</summary>
    private Task LogAndReinforceAsync(IReadOnlyList<RankedMemory> scored,
        MemoryVerification verdict, MemoryLearning learning, CancellationToken ct)
    {
        // WHAT GETS REINFORCED vs WHAT GETS LOGGED are deliberately different sets, and that difference is
        // what makes the review log fittable at all.
        //
        // Reinforcement follows the verdict: only entries a judge said ANSWERED get their age reset and
        // stability grown, so learning follows evidence rather than the ranker's own prior.
        //
        // The LOG, though, records every entry the recall returned, verdict attached. Before this, a row
        // existed only where a touch happened — so the log could contain nothing but successes, which is
        // `docs/DECISIONS.md` D51's second and harder reason parameter fitting was called impossible. An
        // entry the judge REJECTED is the observation that was missing, and it exists only here.
        var relevantIds = verdict.RelevantIds.ToHashSet(StringComparer.Ordinal);
        bool? VerdictFor(GraphNode n) => verdict.Judged
            ? relevantIds.Contains(n.Id.ToString(CultureInfo.InvariantCulture))
            : null;   // no judgement is NOT a failure — see MemoryReviewWrite.Verified

        var returned = scored.Select(x => x.Candidate.Node).ToList();
        var reinforce = verdict.Judged
            ? returned.Where(n => relevantIds.Contains(n.Id.ToString(CultureInfo.InvariantCulture))).ToList()
            : returned;

        return ReinforceAsync(reinforce, MemoryReinforcementActs.Recall, learning, ct, returned, VerdictFor);
    }

    /// <summary>What the caller actually receives: each surviving candidate projected onto a
    /// <see cref="MemoryItem"/>, then trimmed to the query's character budget. <paramref name="matcher"/> reads the
    /// query against the whole candidate set, so a score means the same for every item of one recall; null where the query
    /// has no usable word.</summary>
    private List<MemoryItem> ToItems(IReadOnlyList<RankedMemory> scored, MemoryQuery query, MemoryQueryMatcher? matcher,
        IReadOnlyDictionary<long, MemoryReach> reach)
    {
        var items = scored
            .Select(x => new MemoryItem(
                new MemoryRef(Name, x.Candidate.Node.Id.ToString(CultureInfo.InvariantCulture)),
                x.Candidate.Node.Headline, ProjectContent(x.Candidate.Node, query.Detail),
                x.Candidate.Node.Grade, x.Candidate.Node.Relevance, x.Candidate.Retrievability,
                x.Candidate.Node.Degree, x.Candidate.Node.Metadata) { Validity = x.Candidate.Node.Validity, Revision = RevisionOf(x.Candidate.Node),
                Recheck = x.Candidate.Node.Recheck, ConfirmedAt = x.Candidate.Node.ConfirmedAt,
                Score = matcher?.Score(x.Candidate.Node.Headline, x.Candidate.Node.Content),
                Span = query.Detail == MemoryDetail.Matching ? matcher?.Span(x.Candidate.Node.Content, query.SpanChars) : null,
                Reach = reach.GetValueOrDefault(x.Candidate.Node.Id) })
            .ToList();

        // applied AFTER ranking, so the budget cuts the weakest tail rather than changing what wins
        return query.CharBudget is { } budget ? MemoryBudget.Cut(items, budget) : items;
    }

    /// <summary>What of a node's content a read returns: associative content is withheld until expansion —
    /// what makes the first load cheap — unless the caller asked for <see cref="MemoryDetail.Full"/>, and
    /// authoritative content is always present, because it is never returned truncated.</summary>
    private static string? ProjectContent(GraphNode node, MemoryDetail detail) =>
        node.Grade == MemoryGrade.Authoritative || detail == MemoryDetail.Full ? node.Content : null;

    /// <inheritdoc />
    /// <remarks>The named entry comes back whatever its validity. An ended NEIGHBOUR is left out of the result but
    /// still walked through, so the hops reach what it links to exactly as they did — the same rule a recall applies
    /// to its page.</remarks>
    public Task<MemoryRecall> ExpandAsync(MemoryExpansion expansion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expansion);
        return ExpandCoreAsync(expansion, learn: true, ct);
    }

    /// <inheritdoc />
    /// <remarks>Reads the facts valid NOW, as a recall does by default.</remarks>
    public Task<MemoryRecall> ExpandAsync(MemoryRef reference, int hops = 1, int? charBudget = null,
        MemoryDetail detail = MemoryDetail.Headline, CancellationToken ct = default) =>
        ExpandAsync(new MemoryExpansion(reference) { Hops = hops, CharBudget = charBudget, Detail = detail }, ct);

    /// <inheritdoc />
    public Task<MemoryRecall> ExpandAsync(MemoryRef reference, int hops, int? charBudget, MemoryDetail detail,
        MemoryValidityReading validity, CancellationToken ct = default) =>
        ExpandAsync(new MemoryExpansion(reference)
        {
            Hops = hops, CharBudget = charBudget, Detail = detail, Validity = validity,
        }, ct);

    private async Task<MemoryRecall> ExpandCoreAsync(MemoryExpansion expansion, bool learn, CancellationToken ct)
    {
        var (reference, onlyTask, hops, charBudget, detail, validity) = (expansion.Reference, expansion.TaskKey,
            expansion.Hops, expansion.CharBudget, expansion.Detail, expansion.Validity);
        ct.ThrowIfCancellationRequested();
        validity.ThrowIfIncoherent();
        var read = Lensed(expansion.Lens, null);
        // only what a caller chose to open teaches the engine; a walk's own selector reads
        learn &= expansion.Chosen;
        var now = _clock();
        // another engine's reference names another store's node, so a matching id here would be the wrong entry
        if (!Owns(reference) ||
            !long.TryParse(reference.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return MemoryRecall.Empty;

        var node = await store.GetAsync(Name, id, ct).ConfigureAwait(false);
        // a node of another task is refused BEFORE anything is read or reinforced, and looks like a missing one
        if (node is null || (onlyTask is not null && !string.Equals(node.TaskKey, onlyTask, StringComparison.Ordinal)))
            return MemoryRecall.Empty;

        // `hops` is CLAMPED to the engine's configured ceiling rather than honoured unbounded: this is a
        // model-facing seam (MemoryTools advertises the parameter in its tool schema), so an agent asking for
        // a large number must not be able to walk the whole graph. Zero is legal and means "just this entry".
        var depth = Math.Clamp(hops, 0, read.ExpandHops);

        // Breadth-first, level by level, each level ordered by effective edge weight. `seen` carries the seed
        // so a symmetric edge cannot walk back to it, and so a diamond yields its far node once.
        var walked = new List<(GraphNeighbour Edge, int Steps)>();
        var seen = new HashSet<long> { id };
        var frontier = new List<long> { id };
        for (var level = 0; level < depth && frontier.Count > 0; level++)
        {
            var next = await store.NeighboursAsync(Name, node.TaskKey, read.Traversal.Request(frontier, _options.DefaultLimit), ct).ConfigureAwait(false);
            frontier = [];
            foreach (var neighbour in Walked(next, read.Traversal))
            {
                if (!seen.Add(neighbour.Node.Id)) continue;
                // Forgetting gets a vote in TRAVERSAL, not only in recall. Off at the shipped default, so
                // this is the identity filter unless a deployment asks for it — see the option's own doc.
                if (_options.ExpansionRetrievabilityFloor > 0
                    && Retrievability(neighbour.Node) < _options.ExpansionRetrievabilityFloor) continue;
                if (validity.Admits(neighbour.Node.Validity, now)) walked.Add((neighbour, level + 1));
                frontier.Add(neighbour.Node.Id);
            }
        }

        // expanding a node reinforces it — digging in one direction is exactly what should make that
        // direction more retrievable next time, and it is the one act here a caller PAID for
        if (learn) await ReinforceAsync([node], MemoryReinforcementActs.Expansion, read.Learning, ct).ConfigureAwait(false);
        if (learn && read.Learning.StrengthenWalkedEdge && expansion.Via is { } via)
            await StrengthenWalkedAsync(via, node, ct).ConfigureAwait(false);

        var items = new List<MemoryItem>(walked.Count + 1)
        {
            // the expanded node carries its FULL content whatever its grade — that is what expansion IS
            new(reference, node.Headline, node.Content, node.Grade, 1, Retrievability(node), node.Degree,
                node.Metadata) { Validity = node.Validity, Revision = RevisionOf(node), Recheck = node.Recheck, ConfirmedAt = node.ConfirmedAt },
        };
        // neighbours take the recall projection's rule: the caller's stated detail decides
        // the expanded entry is the origin: a walk rebases onto the hit it descends from (MemoryWalk)
        items.AddRange(walked.Select(w => new MemoryItem(
            RefOf(w.Edge.Node.Id),
            w.Edge.Node.Headline, ProjectContent(w.Edge.Node, detail), w.Edge.Node.Grade, w.Edge.Node.Relevance,
            Retrievability(w.Edge.Node), w.Edge.Node.Degree, w.Edge.Node.Metadata)
            { Validity = w.Edge.Node.Validity, Revision = RevisionOf(w.Edge.Node), Recheck = w.Edge.Node.Recheck,
              ConfirmedAt = w.Edge.Node.ConfirmedAt, Reach = ReachOf(w.Edge, w.Steps, id) }));

        // The budget bounds the NEIGHBOURS, never the entry itself — the cut keeps its first item whatever it
        // costs. Null takes the engine's configured budget, itself null (unbounded) unless a host sets one.
        var result = (charBudget ?? _options.ExpandCharBudget) is { } budget ? MemoryBudget.Cut(items, budget) : items;
        return new MemoryRecall(result, RecallSources);
    }

    // ---- the read-only view (IViewableMemory) ---------------------------------------------------------------

    /// <inheritdoc />
    public bool HoldsView => store is IEndableMemoryGraphStore;

    /// <inheritdoc />
    public IMemoryView ViewOf(string taskKey, IMemoryViewCheck? check = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskKey);
        return HoldsView ? new GraphMemoryView(this, taskKey, check) : throw MemoryViewRefusal.For(Name);
    }

    /// <summary>The clock a view judges standing by — the one a recall admits by.</summary>
    internal DateTimeOffset Now => _clock();

    /// <summary>A recall that writes nothing back: no reinforcement, no co-activation, no review log.</summary>
    internal Task<MemoryRecall> ReadAsync(MemoryQuery query, CancellationToken ct) =>
        RecallCoreAsync(query, learn: false, ct);

    /// <summary>An in-task expansion that reinforces nothing.</summary>
    internal Task<MemoryRecall> ReadExpansionAsync(MemoryExpansion expansion, CancellationToken ct) =>
        ExpandCoreAsync(expansion, learn: false, ct);

    /// <summary>One entry's revision by id: a single store read, task-checked like an expansion, null for a missing or foreign one.</summary>
    internal async Task<string?> ReadRevisionAsync(MemoryRef reference, string taskKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Owns(reference) ||
            !long.TryParse(reference.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return null;
        var node = await store.GetAsync(Name, id, ct).ConfigureAwait(false);
        return node is not null && string.Equals(node.TaskKey, taskKey, StringComparison.Ordinal) ? RevisionOf(node) : null;
    }

    /// <inheritdoc />
    public async Task LinkAsync(MemoryRef from, MemoryRef to, string? kind = null, double weight = 1.0,
        bool symmetric = false, CancellationToken ct = default)
    {
        if (Reserves(kind))
            throw new ArgumentException(
                $"Memory engine '{Name}' writes edges of kind '{kind}' itself, or one of its linking policies does, so an app link " +
                "may not take it: its weight rule would meet the engine's on one row, and re-linking would rewrite it. Name a kind of your own (a verb from source to target, such as " +
                "'reminds-of'), or state a relation through RelateAsync.", nameof(kind));
        if (!Owns(from) || !Owns(to))
            throw new ArgumentException(
                $"Memory engine '{Name}' links only its own entries; got '{from.Engine}' and '{to.Engine}'. A " +
                "link across engines would connect whichever of this engine's nodes share those ids.");
        if (!long.TryParse(from.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var a) ||
            !long.TryParse(to.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
            throw new ArgumentException(
                $"Memory engine '{Name}' addresses nodes by numeric id; got '{from.Id}' and '{to.Id}'.");
        // an entry linked to itself counts toward its own degree and strength, as every other edge path refuses
        if (a == b)
            throw new ArgumentException($"Entry '{from.Id}' cannot be linked to itself.", nameof(to));

        // REFUSED ACROSS TASKS, and refused HERE rather than ignored later. Traversal is task-scoped, so a
        // cross-task edge could be written and would then never be walked — a thing a caller can create that
        // can never work, which is the shape D83–D86 are all about and the worst of the three options. The
        // alternative, letting the walk cross, would make `taskKey` a boundary for every read but one; a
        // half-boundary is worse than none, because consumers reason about it as a whole one.
        var left = await store.GetAsync(Name, a, ct).ConfigureAwait(false)
            ?? throw new ArgumentException($"Memory engine '{Name}' has no entry '{from.Id}'.", nameof(from));
        var right = await store.GetAsync(Name, b, ct).ConfigureAwait(false)
            ?? throw new ArgumentException($"Memory engine '{Name}' has no entry '{to.Id}'.", nameof(to));

        if (!string.Equals(left.TaskKey, right.TaskKey, StringComparison.Ordinal))
            throw new ArgumentException(
                $"Memory engine '{Name}' cannot link across tasks: '{from.Id}' is in task '{left.TaskKey}' " +
                $"and '{to.Id}' is in task '{right.TaskKey}'. A task is the isolation boundary of every " +
                "read, so an edge across one could never be traversed. Put both facts in one task, or keep " +
                "the association in your own data.", nameof(to));

        // an EXPLICIT link is a write, so it surfaces its failure — unlike the co-activation edges recall
        // records opportunistically, which are best-effort
        await store.LinkAsync(Name, a, b, kind, weight, symmetric, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para><b>Two paths, chosen by whether the store's raw accumulator is provably what
    /// <see cref="Retrievability"/> reads.</b> With every registered
    /// <see cref="IMemoryAgePolicy"/> <see cref="MemoryAgeKind.Accumulating"/> (at most one is allowed) —
    /// including the engine's shipped default — the resolved age IS
    /// <see cref="GraphNode.Age"/>, so the store's own cheap, SQL-side
    /// <see cref="IMemoryGraphStore.PruneAsync"/> stays EXACT and is what runs.</para>
    /// <para>With ANY <see cref="MemoryAgeKind.Derivable"/> policy registered, the accumulator can diverge
    /// from the resolved age — most sharply after a policy SWAP over pre-existing data, where the
    /// accumulator still carries residue built up under whichever policy governed each historical write,
    /// while a Derivable policy's own projection re-derives fresh from the swap-safe primitives every time.
    /// The store never evaluates a curve, so this method does what <see cref="RecallAsync"/> already does —
    /// fetch candidates via <see cref="IMemoryGraphStore.SeedAsync"/>, evaluate <see cref="Retrievability"/>
    /// for each — and removes precisely the ones that fail, through
    /// <see cref="IConditionalDeleteMemoryGraphStore.DeleteIfUnchangedAsync"/> where the store holds it, so a write landing after the
    /// judgement keeps the entry, else <see cref="IMemoryGraphStore.DeleteAsync"/>. <see cref="IMemoryGraphStore.SeedAsync"/> applies no
    /// faintness bound of its own, so a sufficiently large <c>limit</c> is a full scope scan, oldest entries
    /// included.</para>
    /// <para><b>That path is EXACT on BOTH age axes, not just one.</b> A store tracks the per-edge age
    /// primitives too (<see cref="GraphNode.StrengthAgeSample"/>), so the resolver projects the connection
    /// axis in the installed policy's own unit and no connected entry is exempt from
    /// deletion. Still deliberately more expensive than the cheap path: pruning is periodic maintenance, not
    /// a hot path.</para>
    /// </remarks>
    public async Task<int> PruneAsync(string taskKey, string? scope = null, double? minRetrievability = null,
        TimeSpan? olderThan = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var removals = await RemovalsAsync(ct).ConfigureAwait(false);

        // The caller's floor, else the engine's CONFIGURED one — `GraphMemoryOptions.MinRetrievability` is
        // "the retrievability below which PruneAsync may REMOVE an entry", and design §5.7 gives it to this
        // method alone. A floor of 0 is the opt-out: retrievability is never below zero.
        var floorValue = minRetrievability ?? _options.MinRetrievability;

        // Retrievability lies in [0, 1], so a floor outside it is a mistake that would remove everything on one path
        // and nothing on the other: refused, never clamped.
        if (!(floorValue >= 0 && floorValue <= 1))
            throw new ArgumentOutOfRangeException(nameof(minRetrievability), floorValue,
                "A retrievability floor lies between 0 (never prune on retrievability) and 1.");
        if (olderThan is { } span)
        {
            if (span < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(olderThan), span, "An age to prune past cannot be negative.");
            // no entry is older than this, and a larger span would overflow the cutoff arithmetic
            olderThan = span > MaxPruneAge ? MaxPruneAge : span;
        }

        if (!_age.AnyDerivable)
            return await PruneInStoreAsync(taskKey, scope, floorValue, olderThan, ct).ConfigureAwait(false);

        var createdBefore = olderThan is null ? (DateTimeOffset?)null : _clock() - olderThan.Value;
        var candidates = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct)
            .ConfigureAwait(false);

        bool Fails(GraphNode n) =>
            n.Grade != MemoryGrade.Authoritative // never eligible — retrievability fixed at 1
            && !StatesEnd(n) // history: only a forget removes it, as on the store's own path
            // both age axes are resolved through the installed policies (ResolvedState), so a connected entry's boost is
            // computed in the same unit as its age and the retrievability criterion is exact for it
            && ((floorValue > 0 && Retrievability(n) < floorValue)
                || (createdBefore is DateTimeOffset before && n.CreatedAt < before));

        // the scan is a snapshot, and nothing serializes a write with it: each entry is judged again as it stands now and deleted
        // straight after, so one promoted, ended or reinforced since is kept. A conditional store deletes it only while it still reads
        // as judged (D410); on any other the delete is unconditional, and a write between the re-read and the delete is lost.
        var conditional = store as IConditionalDeleteMemoryGraphStore;
        var doomed = new List<GraphNode>();
        var count = 0;
        foreach (var candidate in candidates.Where(Fails))
            if (await store.GetAsync(Name, candidate.Id, ct).ConfigureAwait(false) is { } now
                && string.Equals(now.TaskKey, taskKey, StringComparison.Ordinal) && Fails(now)
                && (conditional is null
                    ? await store.DeleteAsync(Name, [now.Id], ct).ConfigureAwait(false)
                    : (await conditional.DeleteIfUnchangedAsync(Name, [now], ct).ConfigureAwait(false)).Count) is var deleted and > 0)
            {
                count += deleted;
                doomed.Add(now);
            }

        if (count == 0 || !_vectors.Wired) return count;

        // what survives is read after the deletes, so a scope another instance wrote into meanwhile keeps its collection
        var surviving = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct).ConfigureAwait(false);
        await _vectors.RemoveAsync(doomed, surviving, ct).ConfigureAwait(false);
        return count;
    }

    private static readonly TimeSpan MaxPruneAge = TimeSpan.FromDays(100_000);

    // a successor, a ValidTo or an end with a reason, whether or not its instant has come
    private static bool StatesEnd(GraphNode n) => n.SupersededAt is not null || n.ValidTo is not null || n.EndedReason is not null;

    /// <summary>The cheap prune path, plus the census that keeps the similarity index in step with it.
    /// <para>The store decides alone here and reports only a COUNT, so the ids it removed have to be
    /// recovered by comparing the scope before and after. Re-deriving its criterion in C# instead would be a
    /// second copy of one rule, and it would not even agree:
    /// <see cref="IMemoryRetrievabilityPolicy.CandidateCutoff"/> is deliberately CONSERVATIVE — widened by
    /// <c>MaxConnectionBoost</c> — so an engine-side evaluation would delete strictly more than this path
    /// does today.</para>
    /// <para>The census is paid only when a vector store is wired, and pruning is periodic maintenance
    /// rather than a hot path — the same trade the derivable path above already makes.</para></summary>
    private async Task<int> PruneInStoreAsync(string taskKey, string? scope, double floorValue,
        TimeSpan? olderThan, CancellationToken ct)
    {
        double? cutoff = floorValue > 0 ? _policy.CandidateCutoff(floorValue) : null;
        if (!_vectors.Wired)
            return await store.PruneAsync(Name, taskKey, scope, cutoff, olderThan, ct).ConfigureAwait(false);

        var before = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct)
            .ConfigureAwait(false);

        var count = await store.PruneAsync(Name, taskKey, scope, cutoff, olderThan, ct).ConfigureAwait(false);
        if (count == 0) return 0;

        var surviving = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct)
            .ConfigureAwait(false);
        var survivingIds = surviving.Select(n => n.Id).ToHashSet();

        await _vectors.RemoveAsync([.. before.Where(n => !survivingIds.Contains(n.Id))], [.. surviving], ct)
            .ConfigureAwait(false);
        return count;
    }

    /// <summary>How much this engine holds under (<paramref name="taskKey"/>, <paramref name="scope"/>): the store's
    /// <see cref="ICountableMemoryGraphStore"/> counts, with <see cref="MemoryGraphCounts.Buried"/> filled in — the
    /// associative entries that state no end and whose retrievability, as a recall reports it, is below the floor. Reads only; nothing is
    /// reinforced, linked, logged or removed.
    /// <para>Burial is the exact criterion <see cref="PruneAsync"/> applies when an age policy is
    /// <see cref="MemoryAgeKind.Derivable"/>; its cheaper in-store path uses a conservative cutoff and may remove
    /// fewer. Counting it reads every entry in the scope, once, unless the floor is zero. The counts and that read
    /// are two reads, so a write landing between them can skew the two by what it changed.</para></summary>
    /// <param name="taskKey">The task to count within.</param>
    /// <param name="scope">The scope, or null for every scope of the task.</param>
    /// <param name="minRetrievability">The floor; null takes <see cref="GraphMemoryOptions.MinRetrievability"/>,
    /// and zero buries nothing.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The counts, or <c>null</c> when the store does not implement
    /// <see cref="ICountableMemoryGraphStore"/> — never a zero that reads as an empty memory.</returns>
    public async Task<MemoryGraphCounts?> CountAsync(string taskKey, string? scope = null,
        double? minRetrievability = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        if (store is not ICountableMemoryGraphStore counting) return null;

        var counts = await counting.CountAsync(Name, taskKey, scope, ct).ConfigureAwait(false);
        var floor = minRetrievability ?? _options.MinRetrievability;
        if (floor <= 0) return counts with { Buried = 0 };

        var nodes = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct)
            .ConfigureAwait(false);
        return counts with
        {
            // an ended entry is history, which no prune targets
            Buried = nodes.Count(n => n.Grade != MemoryGrade.Authoritative && !StatesEnd(n) && Retrievability(n) < floor),
        };
    }

    /// <summary>Forget everything under (<paramref name="taskKey"/>, <paramref name="scope"/>) — explicit,
    /// never a side effect of decay, which only ever ranks.
    /// <para><b>The similarity index goes FIRST, and that order is the promise.</b> Enrichment stores each
    /// entry's full content as a vector payload, so erasing the nodes alone would leave it readable in a
    /// projection — and this is the path an application calls when a user withdraws consent, which
    /// <b>D72</b> requires to be COMPLETE. Vectors first means a failure here leaves the nodes intact and the
    /// call retryable; the reverse order would report success over surviving content. <c>PruneAsync</c>
    /// deliberately orders the other way, because there the cheap failure is an orphan rather than a
    /// residue.</para>
    /// <para>A write in flight on this instance never outlives it in the index: the two exclude each other around
    /// the write's index step, which indexes only an entry that survived. <b>Another instance over the same
    /// store</b> — another process — holds no such lock, so the index is swept a SECOND time once the nodes are
    /// gone: a vector that instance upserted before this sweep is cleared by it, and one it upserts after finds
    /// its node gone and takes itself back. The cost is a vector, never content — a write landing after the node
    /// delete keeps its entry and may lose its vector to the second sweep.</para></summary>
    /// <param name="taskKey">The task to clear.</param>
    /// <param name="scope">The scope, or null for every scope of the task.</param>
    /// <param name="ct">Cancellation.</param>
    public async Task ForgetAsync(string taskKey, string? scope = null, CancellationToken ct = default)
    {
        using var removals = await RemovalsAsync(ct).ConfigureAwait(false);
        var scopes = new HashSet<string>(StringComparer.Ordinal);
        async Task<IEnumerable<string>> ReadScopesAsync()
        {
            // read live on each call, and remembered: the second sweep runs after the nodes naming them are gone
            scopes.UnionWith((await store.SeedAsync(Name, taskKey, scope: null, query: null, limit: int.MaxValue, ct)
                .ConfigureAwait(false)).Select(n => n.Scope));
            return scopes;
        }

        await _vectors.ForgetAsync(taskKey, scope, ReadScopesAsync, ct).ConfigureAwait(false);
        if (scope is null && _vectors.Wired) await ReadScopesAsync().ConfigureAwait(false);   // a scope opened since
        await store.ForgetAsync(Name, taskKey, scope, ct).ConfigureAwait(false);
        await _vectors.ForgetAsync(taskKey, scope, ReadScopesAsync, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>Enumerates the entries once, then embeds them in batches of
    /// <see cref="GraphMemoryOptions.ReindexBatchSize"/> OUTSIDE the removal lock, so a slow backend holds no removal
    /// up, and writes each batch back UNDER it, re-reading which of its entries still exist first. A batch whose
    /// embed call fails is logged and counted <see cref="MemoryReindexResult.Failed"/>; a write that fails throws, as
    /// the index itself is then broken. Entries go in id order; under a declared vector space each collection records
    /// the id through which it is re-embedded, so a rerun into the SAME space resumes after it, counted
    /// <see cref="MemoryReindexResult.Resumed"/>, and a collection is stamped once none of its entries failed
    /// (<b>D212</b>). Undeclared, a rerun re-embeds the whole task: nothing says which model wrote a stored vector.</remarks>
    public async Task<MemoryReindexResult> ReindexAsync(string taskKey, string? scope = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(taskKey);
        if (!_vectors.Wired)
            throw new InvalidOperationException(
                $"Memory engine '{Name}' has no vector index to re-embed into; register an IVectorStore.");
        if (!_vectors.Enriches) throw new InvalidOperationException(EmbeddingRouting.NothingEmbeds);

        var nodes = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct).ConfigureAwait(false);
        // a declared space marks each collection MOVING, recording how far an interrupted pass into it got (D212)
        var resumeAfter = new Dictionary<string, long>(StringComparer.Ordinal);
        await _vectors.BeginMoveAsync(nodes, resumeAfter, ct).ConfigureAwait(false);
        if (resumeAfter.Count > 0)
        {
            // re-read: an old-space write that landed before the mark is in this list, and one after it was refused
            nodes = await store.SeedAsync(Name, taskKey, scope, query: null, limit: int.MaxValue, ct).ConfigureAwait(false);
            await _vectors.BeginMoveAsync(nodes, resumeAfter, ct).ConfigureAwait(false);
        }

        var pending = new List<GraphNode>(nodes.Count);
        var resumed = 0;
        foreach (var node in nodes.OrderBy(n => n.Id))
        {
            if (resumeAfter.TryGetValue(_vectors.CollectionOf(node), out var through) && node.Id <= through) resumed++;
            else pending.Add(node);
        }

        var held = new HashSet<string>(StringComparer.Ordinal);   // a collection with a failed entry stops advancing
        var (indexed, failed) = (0, 0);
        foreach (var batch in pending.Chunk(_options.ReindexBatchSize))
        {
            ct.ThrowIfCancellationRequested();
            var collections = batch.Select(_vectors.CollectionOf).Distinct(StringComparer.Ordinal).ToList();
            IReadOnlyList<float[]> vectors;
            try
            {
                vectors = await _vectors.EmbedBatchAsync([.. batch.Select(n => n.Content)], ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "re-embedding a batch of {Count} for {Engine} failed; they keep their old vectors",
                    batch.Length, Name);
                failed += batch.Length;
                held.UnionWith(collections);
                continue;
            }

            using (await RemovalsAsync(ct).ConfigureAwait(false))
            {
                for (var i = 0; i < batch.Length; i++)
                {
                    if (await store.GetAsync(Name, batch[i].Id, ct).ConfigureAwait(false) is null) continue;   // removed mid-pass
                    await _vectors.UpsertAsync(batch[i], vectors[i], ct).ConfigureAwait(false);
                    // removed by ANOTHER instance between the read and the upsert — this lock does not reach it
                    if (await RetractIfRemovedAsync(batch[i].Id, batch[i].TaskKey, batch[i].Scope, ct).ConfigureAwait(false))
                        continue;
                    indexed++;
                }
            }
            foreach (var collection in collections.Where(c => resumeAfter.ContainsKey(c) && !held.Contains(c)))
                await _vectors.MovedThroughAsync(collection, batch[^1].Id, ct).ConfigureAwait(false);
        }
        foreach (var collection in resumeAfter.Keys.Where(c => !held.Contains(c)))
            await _vectors.ClaimSpaceAsync(collection, ct).ConfigureAwait(false);
        return new MemoryReindexResult(indexed, failed) { Resumed = resumed };
    }

    /// <summary>Whether the store can carry decay state, so this engine can export and import — read by the blend,
    /// which names a member that cannot in <see cref="MemoryExportResult.Skipped"/>.</summary>
    internal bool Carries => store is IPortableMemoryGraphStore;

    private IPortableMemoryGraphStore Portable => store as IPortableMemoryGraphStore
        ?? throw new NotSupportedException(
            $"Memory engine '{Name}' cannot carry its memory: its store ({store.GetType().Name}) does not implement " +
            $"{nameof(IPortableMemoryGraphStore)}, so an entry would travel without its decay state.");

    /// <inheritdoc />
    /// <remarks>One <c>graph</c> line per entry in id order — decay state, ages relative to this engine's head, subjects
    /// — then one <c>link</c> line per link to an entry of the same task (<b>D213</b>). A lone surrogate travels as
    /// U+FFFD, and an empty scope or headline as an empty string, which an import accepts. Reads only.</remarks>
    /// <exception cref="NotSupportedException">The store does not implement <see cref="IPortableMemoryGraphStore"/>.</exception>
    /// <exception cref="InvalidDataException">An entry or a link carries a non-finite number; nothing was written.</exception>
    public async Task<MemoryExportResult> ExportAsync(string taskKey, string? scope, TextWriter destination,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskKey);
        ArgumentNullException.ThrowIfNull(destination);
        var export = await Portable.ExportAsync(Name, taskKey, scope, ct).ConfigureAwait(false);
        await GraphPortableLines.WriteAsync(destination, Name, export, ct).ConfigureAwait(false);
        return new MemoryExportResult(export.Nodes.Count) { Links = export.Links.Count };
    }

    /// <inheritdoc />
    /// <remarks>Each entry is inserted WITH its state, under an id the store allocates, each age as far behind this
    /// engine's head as it was behind the source's; nothing advances, so nothing already held ages. An entry whose
    /// identity is held is left exactly as it is and its links attach to it — except that one held ended at the file's
    /// instant with no successor named, which an import cut short leaves, is given the file's successor; a link already held keeps its weight, and
    /// one whose endpoint is not an entry of the file is dropped and counted (<b>D213</b>). With a vector index, each
    /// inserted entry is embedded afterwards, best-effort: one whose embed fails is stored without its vector, which
    /// <see cref="ReindexAsync"/> repairs.</remarks>
    /// <exception cref="NotSupportedException">The store does not implement <see cref="IPortableMemoryGraphStore"/>.</exception>
    public async Task<MemoryImportResult> ImportAsync(string taskKey, string? scope, TextReader source,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskKey);
        if (scope is not null) ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        var portable = Portable;
        var (nodes, links) = GraphPortableLines.Read(await MemoryPortableFormat.ReadAsync(source, ct).ConfigureAwait(false),
            Name, scope);

        // refused before the first write, like every other check on the file: importing an ended fact into a store
        // that cannot hold its end would hand it back as current
        if (store is not ITemporalMemoryGraphStore && nodes.Any(n => n.IsTimed))
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot import valid time: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(ITemporalMemoryGraphStore)}, so the file's entries would arrive without it. Nothing was imported.");

        if (store is not IConfirmableMemoryGraphStore && nodes.Any(n => n.HasConfirmation))
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot import re-checks: its store ({store.GetType().Name}) does not implement " +
                $"{nameof(IConfirmableMemoryGraphStore)}, so the file's entries would arrive without them. Nothing was imported.");

        var results = await portable.ImportNodesAsync(Name, taskKey, [.. nodes.Select(n => n.Node)], ct).ConfigureAwait(false);
        var map = new Dictionary<long, long>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++) map[nodes[i].Id] = results[i].Id;

        // an entry's END landed with its insert, so an import cut short from here leaves it ended with no successor
        // named, never open. Naming the successor is what remains, for the entries this import INSERTED — a held one
        // is left exactly as it is, valid time included — now that the successor's id in this store is known; a
        // successor the file does not hold leaves the entry ended with none named. A held entry ended at the file's
        // instant with none named is what a cut attempt left, so a retry names it, and naming it again changes nothing
        if (store is ITemporalMemoryGraphStore temporal)
        {
            var named = new List<GraphSupersession>();
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].SupersededBy is not { } by || !map.TryGetValue(by, out var successor)) continue;
                var at = nodes[i].Node.SupersededAt!.Value;
                if (results[i].Inserted)
                    named.Add(new GraphSupersession(results[i].Id, successor, at));
                // matched to the microsecond, which every store keeps (Postgres keeps no finer): the file carries 100 ns ticks
                else if (await store.GetAsync(Name, results[i].Id, ct).ConfigureAwait(false) is { SupersededBy: null, SupersededAt: { } ended } held
                    && Math.Abs((ended - at).Ticks) < TimeSpan.TicksPerMicrosecond)
                    named.Add(new GraphSupersession(held.Id, successor, ended));
            }
            if (named.Count > 0) await temporal.SupersedeAsync(Name, named, ct).ConfigureAwait(false);
        }

        var remapped = new List<GraphLink>(links.Count);
        var dropped = 0;
        foreach (var link in links)
            if (map.TryGetValue(link.From, out var from) && map.TryGetValue(link.To, out var to)) remapped.Add(link with { From = from, To = to });
            else dropped++;
        var linked = remapped.Count == 0 ? 0 : await portable.ImportLinksAsync(Name, remapped, ct).ConfigureAwait(false);

        var inserted = results.Count(r => r.Inserted);
        if (inserted > 0 && _vectors.Enriches)
            await IndexImportedAsync([.. results.Where(r => r.Inserted).Select(r => r.Id)], ct).ConfigureAwait(false);
        return new MemoryImportResult(inserted, results.Count - inserted) { Links = linked, LinksDropped = dropped };
    }

    // a re-embed's write step over the imported entries alone, best-effort as a write's own index step is
    private async Task IndexImportedAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        foreach (var batch in ids.Chunk(_options.ReindexBatchSize))
        {
            try
            {
                var nodes = new List<GraphNode>(batch.Length);
                foreach (var id in batch)
                    if (await store.GetAsync(Name, id, ct).ConfigureAwait(false) is { } node) nodes.Add(node);
                var vectors = await _vectors.EmbedBatchAsync([.. nodes.Select(n => n.Content)], ct).ConfigureAwait(false);
                using (await RemovalsAsync(ct).ConfigureAwait(false))
                    for (var i = 0; i < nodes.Count; i++)
                    {
                        if (await store.GetAsync(Name, nodes[i].Id, ct).ConfigureAwait(false) is null) continue;
                        await _vectors.UpsertAsync(nodes[i], vectors[i], ct).ConfigureAwait(false);
                        await RetractIfRemovedAsync(nodes[i].Id, nodes[i].TaskKey, nodes[i].Scope, ct).ConfigureAwait(false);
                    }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "indexing {Count} imported entries for {Engine} failed; they are stored without "
                    + "their vectors until a re-embed", batch.Length, Name);
            }
        }
    }

    private async Task<Held> RemovalsAsync(CancellationToken ct)
    {
        await _removals.WaitAsync(ct).ConfigureAwait(false);
        return new Held(_removals);
    }

    private readonly struct Held(SemaphoreSlim held) : IDisposable
    {
        public void Dispose() => held.Release();
    }

    /// <summary>Clamp one component of a composed <see cref="MemoryTick"/> to something a store may keep.
    /// <para>Both components are PERSISTED, and a bare <see cref="Math.Max(double,double)"/> propagates a BYO
    /// <see cref="IMemoryAgePolicy.Advance"/>'s <c>NaN</c> into every later entry's age
    /// (<c>.agents/knowledge/pitfalls.md</c>, "a clamp is not a finiteness guard").</para>
    /// <para>A non-finite component becomes <c>1</c> rather than <c>0</c> because <see cref="MemoryTick.One"/>
    /// already defines that as an ordinary write ("crowds by one and is fully encoded"). <c>0</c> would be a
    /// second, invented meaning — and on the encoding side it multiplies
    /// <see cref="IMemoryRetrievabilityPolicy.InitialStability"/> to zero, storing an entry that is
    /// unretrievable the moment it is written.</para>
    /// <para>This defends the WRITE only. <see cref="IMemoryAgePolicy.Age"/> is deliberately left uncoerced
    /// by its own contract, which is consistent rather than in tension: nothing persists an age.</para>
    /// </summary>
    private static double Ordinary(double component) =>
        double.IsFinite(component) ? Math.Max(0, component) : 1;

    /// <summary>The stability a write stores: the policy's initial one scaled by the tick's encoding, never
    /// below <see cref="MemoryGraphSql.MinimumStabilityValue"/>. A BYO age policy returning
    /// <c>Encoding = 0</c> would otherwise store 0, which the retrievability curve reads as
    /// <see cref="IMemoryRetrievabilityPolicy.InitialStability"/> and the store's prune reads as the floor, so
    /// the two disagreed on whether the entry could be recalled.</summary>
    private double StoredStability(double encoding) =>
        Math.Max(_policy.InitialStability * Ordinary(encoding), MemoryGraphSql.MinimumStabilityValue);

    /// <summary>One call's read: a lens resolved against the engine's own parts, each member the lens left null taking the
    /// engine's.</summary>
    private sealed record LensedRead(IReadOnlyList<IMemorySeedSource> Seeds, IMemoryRankingPolicy Ranking,
        IMemoryTraversalPolicy Traversal, int RecallHops, int ExpandHops, MemoryLearning Learning);

    /// <summary>Resolves a call's lens and ranking name; a ranking named on the call wins over the lens's.</summary>
    /// <exception cref="ArgumentException"><paramref name="lens"/> is empty or blank.</exception>
    /// <exception cref="KeyNotFoundException">The lens, or a ranking it names, is not registered on this engine.</exception>
    private LensedRead Lensed(string? lens, string? rankingName)
    {
        var chosen = ResolveLens(lens);
        return new LensedRead(
            chosen?.Seeds is { } seeds ? [.. _seedSources.Where(seeds)] : _seedSources,
            rankingName is not null ? ResolveRanking(rankingName) : ResolveLensRanking(chosen?.Ranking),
            chosen?.Traversal ?? _traversal,
            chosen?.RecallHops ?? _options.Hops,
            chosen?.ExpandHops ?? _options.Hops,
            LearningOf(chosen));
    }

    /// <summary>A lens's ranking by name: the engine's catalog first, then the library's own <c>lookup</c> ranking, which a
    /// lens may name though a call's <see cref="MemoryQuery.RankingPolicyName"/> cannot.</summary>
    private IMemoryRankingPolicy ResolveLensRanking(string? name) =>
        name is not null && !_namedRanking.ContainsKey(name) && string.Equals(name, MemoryLenses.Lookup, StringComparison.Ordinal)
            ? LookupRanking
            : ResolveRanking(name);

    private MemoryLens? ResolveLens(string? name)
    {
        if (name is null) return null;
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException(
                $"A lens name on memory engine '{Name}' may not be empty or blank; leave it null for the engine's own read.",
                nameof(name));
        if (_lenses.TryGetValue(name, out var lens)) return lens;
        throw new KeyNotFoundException(
            $"No lens named '{name}' is registered on memory engine '{Name}'. Registered: " +
            string.Join(", ", _lenses.Keys) + ".");
    }

    /// <summary>A caller's lens is taken at its word; a built-in one never learns more than the engine's own options allow,
    /// so an engine configured not to learn stays that way under it.</summary>
    private MemoryLearning LearningOf(MemoryLens? lens)
    {
        var own = new MemoryLearning(_options.ReinforceOn, _options.CoRecallCap);
        if (lens?.Learning is not { } stated) return own;
        return ReferenceEquals(lens, BuiltInLookup) || ReferenceEquals(lens, BuiltInWander)
            ? stated with { Acts = stated.Acts & own.Acts, CoRecallCap = Math.Min(stated.CoRecallCap, own.CoRecallCap) }
            : stated;
    }

    /// <summary>Resolves <see cref="MemoryQuery.RankingPolicyName"/> against this engine's own
    /// <see cref="_namedRanking"/> catalog — null takes <see cref="_ranking"/>, the engine's configured
    /// default; any other name must be IN the catalog or this throws. <b>Never a silent fallback</b>: a name
    /// this engine does not recognize is a caller mistake, and reverting quietly to the default is exactly
    /// the kind of bug that surfaces months later as "ranking seems off" — see
    /// <see cref="MemoryQuery.RankingPolicyName"/>'s own remarks.</summary>
    /// <exception cref="KeyNotFoundException"><paramref name="name"/> is not null and is not registered on
    /// this engine.</exception>
    private IMemoryRankingPolicy ResolveRanking(string? name)
    {
        if (name is null) return _ranking;
        if (_namedRanking.TryGetValue(name, out var found)) return found;
        throw new KeyNotFoundException(
            $"No ranking policy named '{name}' is registered on memory engine '{Name}'. Registered: " +
            (_namedRanking.Count == 0 ? "(none)" : string.Join(", ", _namedRanking.Keys)) + ".");
    }

    private bool Owns(MemoryRef reference) => string.Equals(reference.Engine, Name, StringComparison.Ordinal);

    /// <summary>A product of two non-negative counts, capped at <see cref="int.MaxValue"/> rather than wrapped
    /// negative: a caller's limit is unbounded, and a negative count means "no limit" to SQLite, throws on
    /// Postgres and returns nothing in-process.</summary>
    private static int Saturating(int a, int b) => (int)Math.Min(int.MaxValue, (long)a * b);

    private double Retrievability(GraphNode node) =>
        node.Grade == MemoryGrade.Authoritative ? 1 : _policy.Retrievability(ResolvedState(node));

    /// <summary>This node's decay bookkeeping with BOTH age axes replaced by what every registered
    /// <see cref="IMemoryAgePolicy"/> resolves them to — <see cref="MemoryDecayState.Age"/> from
    /// <see cref="GraphNode.AgeSample"/> and <see cref="MemoryDecayState.StrengthAge"/> from
    /// <see cref="GraphNode.StrengthAgeSample"/>. Everything else
    /// (<c>Stability</c>/<c>Strength</c>/<c>Signals</c>/<c>Difficulty</c>) is untouched.
    /// <para><b>Both axes must be resolved, not just the first.</b> They are consumed together —
    /// <see cref="Lyntai.Memory.Forgetting.DsrRetrievability"/> divides <c>Age</c> by an effective stability
    /// that <c>StrengthAge</c> itself lengthens — so resolving one and leaving the other as the store's raw
    /// accumulator mixes two units inside a single expression.</para></summary>
    private MemoryDecayState ResolvedState(GraphNode node) => node.DecayState with
    {
        Age = _age.Compose(node.AgeSample, node.Age),
        StrengthAge = _age.Compose(node.StrengthAgeSample, node.StrengthAge),
    };

    /// <summary>An edge's weight after decay. The store orders by the RAW value as a cheap pre-sort and the
    /// curve is applied here, so a heavy but stale link falls below a lighter fresh one — which is what
    /// stops a graph that only ever gained edges from saturating until everything reaches everything.
    /// <para><b>The age is projected through the installed policies, like the other two axes</b> — no axis
    /// in this subsystem keeps its own clock, which is what the <see cref="IMemoryAgePolicy"/> seam exists to
    /// prevent. <see cref="GraphMemoryOptions.EdgeHalfLife"/> is therefore denominated in whatever the
    /// installed policies count — with the shipped <see cref="MemoryAgeKind.Accumulating"/> default, the
    /// position accumulator.</para></summary>
    // Re-ranked by the traversal policy over the DECAYED edge weight: the store's raw-weight order is a pre-sort, and a
    // link that stopped recurring must stop pulling its neighbour in. An edge weighed at zero or less is not walked.
    private IEnumerable<GraphNeighbour> Walked(IReadOnlyList<GraphNeighbour> reached, IMemoryTraversalPolicy traversal) =>
        reached
            .Select(n => (Neighbour: n,
                Weight: traversal.Weigh(new MemoryTraversalEdge(n.From, n.Node.Id, n.Kind, n.EdgeWeight, EffectiveEdgeWeight(n))
                    { ToKindDegree = n.KindDegree })))
            .Where(x => x.Weight > 0)
            .OrderByDescending(x => x.Weight)
            .ThenByDescending(x => x.Neighbour.Node.Id)
            .Select(x => x.Neighbour);

    private double EffectiveEdgeWeight(GraphNeighbour neighbour)
    {
        var halfLife = _options.EdgeHalfLife;
        var age = _age.Compose(neighbour.EdgeAgeSample, neighbour.EdgeAge);
        return age <= 0 || halfLife <= 0
            ? neighbour.EdgeWeight
            : neighbour.EdgeWeight * Math.Pow(2, -age / halfLife);
    }

    /// <summary>One gathered candidate: the entry, how far out it was reached, and which sources matched it
    /// at what rank. A hop neighbour carries <see cref="MemorySeedRanks.Empty"/>.</summary>
    /// <param name="Node">The entry.</param>
    /// <param name="Hop">How far out it was reached.</param>
    /// <param name="Ranks">Which sources matched it, at what rank.</param>
    /// <param name="Pin">The best <see cref="GraphNode.Relevance"/> a source that <see cref="IMemorySeedSource.Pins"/> gave
    /// it, or null when none did.</param>
    private readonly record struct GatheredCandidate(GraphNode Node, int Hop, MemorySeedRanks Ranks, double? Pin = null)
    {
        /// <summary>How a hop reached it; null for a seed.</summary>
        public MemoryReach? Reach { get; init; }
    }

    /// <summary>The reach of a node arrived at along <paramref name="edge"/>, <paramref name="steps"/> edges from the hit
    /// <paramref name="origin"/>.</summary>
    private MemoryReach ReachOf(GraphNeighbour edge, int steps, long origin) =>
        new(steps, RefOf(origin), RefOf(edge.From), edge.Kind, edge.EdgeWeight);

    private MemoryRef RefOf(long id) => new(Name, id.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// One source's ELIGIBLE nodes, ranked by that source's OWN <see cref="GraphNode.Relevance"/> gradient —
    /// <c>0</c> in a slot means "no rank", which a ranking policy reads as no relevance evidence.
    ///
    /// <para><b>The gradient, not the list POSITION.</b> Position assumes every source returns a
    /// relevance-ordered list, and <see cref="IMemoryGraphStore.SeedAsync"/>'s own contract says the
    /// in-process store has no rank order at all. Treating its <c>grade → salience → recency</c> order as a
    /// relevance ramp is D97 in a new costume: there, a candidate nobody SCORED reported maximum relevance;
    /// here, a candidate nobody ORDERED BY RELEVANCE would report a relevance RANK.</para>
    ///
    /// <para><b>All eligible nodes on ONE value means the source is UNORDERED, and it earns NO ranks.</b> Not
    /// a shared rank 1 — that would hand every one of them this source's BEST term (<c>w/(K+1)</c>),
    /// promoting an uninformative channel instead of silencing it. Silence is also what a uniformly-tied
    /// signal already contributed under the pooled path (<b>D82</b>). A SINGLE eligible node is the
    /// exception: there is no gradient to place it on and it is that source's top hit, so it takes rank
    /// 1.</para>
    ///
    /// <para>Otherwise COMPETITION ranking (<see cref="MemoryRankingContract.CompetitionRanks"/>), the rule
    /// <see cref="Lyntai.Memory.Ranking.ReciprocalRankFusionPolicy"/> applies to its other signals.</para>
    ///
    /// <para>Comparing <see cref="GraphNode.Relevance"/> here does NOT put a score across the seam: the
    /// comparison is strictly WITHIN one source, which is the only scope that member's contract claims
    /// ("higher is better, within one seed, from one backend"). Two sources' values are never compared.</para>
    /// </summary>
    private static int[] SourceRanks(IReadOnlyList<GraphNode> eligible)
    {
        var n = eligible.Count;
        if (n == 0) return [];
        if (n == 1) return [1];

        var values = new double[n];
        for (var i = 0; i < n; i++) values[i] = eligible[i].Relevance;

        return new HashSet<double>(values).Count == 1
            ? new int[n]   // unordered — every slot stays 0
            : MemoryRankingContract.CompetitionRanks(values, ascending: false);
    }

    /// <summary>Gather the candidate set: every registered <see cref="IMemorySeedSource"/> in turn, then the
    /// hop expansion out from everything they found.
    ///
    /// <para><b>ONLY a <see cref="GraphNode.Matched"/>-<c>true</c> node is eligible for a rank</b>, and the
    /// other two states are refused for the same reason in two costumes. <c>false</c> is the grade carve-out:
    /// store seeds arrive GRADE-FIRST, so an authoritative entry the query never matched sorts to the top and
    /// crediting it would undo <b>D97</b>. <c>null</c> is "the read never asked a relevance question" — a
    /// fetch by id, a handle lookup, a walk — and a RANK is exactly the number nobody measured that D97 says
    /// not to invent. Both still enter the candidate set and compete on their other signals.</para>
    ///
    /// <para><b>That gate is what keeps an UNORDERED channel silent at every cardinality.</b> Inferring
    /// unorderedness from tie-ness alone cannot: one sample carries no tie information, so a
    /// <see cref="SubjectSeedSource"/> resolving exactly one handle would have taken rank 1 — the BEST term —
    /// while its own contract says it contributes none.</para>
    ///
    /// <para>What ranks the eligible is <see cref="SourceRanks"/>, which reads each source's own
    /// <see cref="GraphNode.Relevance"/> gradient rather than its list POSITION.</para>
    ///
    /// <para>Sources are read in their registered order and each candidate's ranks are appended in it, so two
    /// candidates matched by the same sources build IDENTICAL rank lists —
    /// <see cref="MemorySeedRanks"/> compares by sequence.</para></summary>
    private async Task<List<GatheredCandidate>> GatherAsync(MemoryQuery query, LensedRead read, int limit,
        DateTimeOffset now, CancellationToken ct)
    {
        // no faintness bound: the store returns candidates grade-first, then most-recently-used, and the
        // count is the only limit, so nothing is excluded for having decayed — burial happens by rank, above
        var candidates = Saturating(limit, _options.CandidateMultiplier);
        var window = candidates;
        while (true)
        {
            var (gathered, cutShort) = await GatherWindowAsync(query, read, window, candidates, now, ct).ConfigureAwait(false);
            var next = (int)Math.Min(_options.WidenedCandidateLimit, (long)window * WindowGrowth);
            if (!cutShort || next <= window) return gathered;
            window = next;
        }
    }

    /// <summary>How much larger each re-seed's window is than the last, when the validity reading left one short.</summary>
    private const int WindowGrowth = 4;

    /// <summary>One pass over the seed sources at <paramref name="window"/>, then the hop expansion. <c>cutShort</c>
    /// is true when a source filled its window, the reading dropped some of what it returned, and fewer than
    /// <paramref name="wanted"/> were admitted: the ended entries may have crowded current ones out of the window.
    /// <para>Ranks are placed among the entries the reading admits, so an ended entry that matched better does not
    /// push a current one down a rank it would not have held without it.</para></summary>
    private async Task<(List<GatheredCandidate> Gathered, bool CutShort)> GatherWindowAsync(MemoryQuery query,
        LensedRead read, int window, int wanted, DateTimeOffset now, CancellationToken ct)
    {
        var request = new MemorySeedRequest(Name, store, query, window)
        {
            VectorProviderId = _options.VectorProviderId,
        };

        var found = new List<(GraphNode Node, int Hop, MemoryReach? Reach)>();
        var seen = new HashSet<long>();
        var ranks = new Dictionary<long, List<MemorySeedRank>>();
        var pins = new Dictionary<long, double>();
        var cutShort = false;

        foreach (var source in read.Seeds)
        {
            ct.ThrowIfCancellationRequested();
            var produced = await source.SeedAsync(request, ct).ConfigureAwait(false);

            var eligible = new List<GraphNode>(produced.Count);
            var fromThisSource = new HashSet<long>();
            var admittedHere = 0;
            foreach (var node in produced)
            {
                // one rank per source per candidate: a source repeating a node would otherwise buy a second
                // fusion term for the same evidence, and MemorySeedRanks reports only the first
                if (!fromThisSource.Add(node.Id)) continue;
                if (seen.Add(node.Id)) found.Add((node, 0, null));
                if (!query.Validity.Admits(node.Validity, now)) continue;
                admittedHere++;
                // true ONLY — see GatherAsync's remarks for why null is refused alongside false
                if (node.Matched != true) continue;
                eligible.Add(node);
            }

            if (produced.Count >= window && admittedHere < fromThisSource.Count && admittedHere < wanted)
                cutShort = true;

            if (source.Pins)
                foreach (var node in eligible)
                    pins[node.Id] = pins.TryGetValue(node.Id, out var held) ? Math.Max(held, node.Relevance) : node.Relevance;

            var assigned = SourceRanks(eligible);
            for (var i = 0; i < assigned.Length; i++)
            {
                if (assigned[i] == 0) continue;
                var id = eligible[i].Id;
                if (!ranks.TryGetValue(id, out var list)) ranks[id] = list = [];
                list.Add(new MemorySeedRank(source.Name, assigned[i]) { Relevance = eligible[i].Relevance });
            }
        }

        var frontier = seen.ToList();
        // the hit each reached node descends from; a seed is its own
        var origin = frontier.ToDictionary(id => id, id => id);

        for (var hop = 1; hop <= read.RecallHops && frontier.Count > 0; hop++)
        {
            ct.ThrowIfCancellationRequested();
            var neighbours = await store
                .NeighboursAsync(Name, query.TaskKey, read.Traversal.Request(frontier, wanted), ct).ConfigureAwait(false);

            frontier = [];
            foreach (var neighbour in Walked(neighbours, read.Traversal))
                if (seen.Add(neighbour.Node.Id))
                {
                    origin[neighbour.Node.Id] = origin[neighbour.From];
                    found.Add((neighbour.Node, hop, ReachOf(neighbour, hop, origin[neighbour.From])));
                    frontier.Add(neighbour.Node.Id);
                }
        }

        return ([.. found.Select(f => new GatheredCandidate(f.Node, f.Hop,
            ranks.TryGetValue(f.Node.Id, out var r) ? new MemorySeedRanks(r) : MemorySeedRanks.Empty,
            pins.TryGetValue(f.Node.Id, out var pin) ? pin : null) { Reach = f.Reach })], cutShort);
    }

    /// <summary>Asks the verifier which of these actually answered the query, fail-open in every direction
    /// (<see cref="MemoryVerdicts.AskAsync"/>).</summary>
    private Task<MemoryVerification> VerifyAsync(string queryText, IReadOnlyList<RankedMemory> scored,
        CancellationToken ct) =>
        MemoryVerdicts.AskAsync(_verification, queryText, scored, _logger, Name, ct);

    /// <summary>Record reinforcement and co-activation for what a recall actually returned.
    /// <para>BEST-EFFORT by design: a failure logs and the caller keeps its hits, so a read-only database
    /// degrades to "no learning" rather than to "no memory". Co-activation is capped, or a ten-item recall
    /// would write forty-five edges every turn.</para>
    /// <para>None of this advances the engine's position — a recall is not new material, so it must not age
    /// anything.</para>
    /// <para>Both <see cref="MemoryDecayState.Stability"/> and <see cref="MemoryDecayState.Difficulty"/> reach
    /// <see cref="GraphTouch"/>. <see cref="IMemoryRetrievabilityPolicy.Reinforce"/> returns the FULL state and
    /// requires every field a policy does not own to come back unchanged, so extracting these two is as
    /// complete as persisting the whole thing for every shipped policy — a future policy owning a THIRD field
    /// needs <see cref="GraphTouch"/> widened before this line can reach it.</para>
    /// <para><b>The review log is DATA, never a decision.</b> No line in this class reads
    /// <see cref="IMemoryGraphStore.ReviewsAsync"/>, so nothing logged can feed back into retrievability,
    /// ranking or pruning. <see cref="MemoryReviewWrite.ReviewGrade"/> is
    /// <see cref="IMemoryRetrievabilityPolicy.DerivedGrade"/>'s return on the SAME <c>pre</c> state handed to
    /// <see cref="IMemoryRetrievabilityPolicy.Reinforce"/>, never re-derived afterward.</para>
    /// <para>One <see cref="Guid"/> per call, shared across every node it touches, so a fitter can tell a
    /// group of rows came from the SAME recall.</para>
    /// <para><b>A failed log write cannot cost the touches or the edges</b> — not because of a nested catch,
    /// but because <see cref="IMemoryGraphStore.WriteBackAsync"/> writes the review log LAST (D101).</para></summary>
    /// <param name="nodes">What gets REINFORCED — touched and co-activated.</param>
    /// <param name="act">Which call this is, gated by <paramref name="learning"/>'s acts.</param>
    /// <param name="learning">What this read may teach: the engine's own options, or its lens's.</param>
    /// <param name="ct">Cancellation.</param>
    /// <param name="logged">What gets LOGGED, which may be a SUPERSET of <paramref name="nodes"/> — every
    /// entry the recall returned, including ones a verifier rejected. Null logs exactly what is reinforced,
    /// which is what an expansion wants. <b>This split is what lets the review log contain failures</b>: a
    /// rejected entry is never touched, so before it existed no row was ever written for one.</param>
    /// <param name="verdict">What the verifier said about a given node — <c>null</c> for "no judgement",
    /// which must not be recorded as a failure.</param>
    private async Task ReinforceAsync(IReadOnlyList<GraphNode> nodes, MemoryReinforcementActs act,
        MemoryLearning learning, CancellationToken ct, IReadOnlyList<GraphNode>? logged = null,
        Func<GraphNode, bool?>? verdict = null)
    {
        // The ACT gate, distinct from the EFFECT gate below: this asks whether THIS CALL reinforces at all,
        // that asks which of the two effects it applies. Co-activation is inside the gate on purpose — an
        // act that does not reinforce should not be writing permanent edges from its own returned set
        // either, which is the same "no permanent change from a retrieval decision" constraint (design
        // §5.7.0) the effect split exists to serve.
        if (!learning.Acts.HasFlag(act)) return;

        try
        {
            // r = 1, nothing to reinforce; and an entry that states an end is history, which a read does not keep alive
            var reinforceable = nodes.Where(n => n.Grade != MemoryGrade.Authoritative && !StatesEnd(n)).ToList();

            // THE BREADTH GATE, and it is the graded form of the act gate above. A recall hands back a
            // RANKED list of guesses; reinforcing all of them treats the tenth hit as equal evidence to the
            // first, which is where "the loop upvotes its own prior" does its damage. `nodes` arrives in
            // rank order, so taking the head reinforces only what the ranker was most confident about.
            // Applies to RECALL only: an expansion is a single entry a caller explicitly paid for, and
            // there is no ranked tail to trim.
            if (act == MemoryReinforcementActs.Recall && _options.RecallReinforceCap is { } cap)
                reinforceable = [.. reinforceable.Take(cap)];

            var batchId = Guid.NewGuid();
            var touches = new List<GraphTouch>(reinforceable.Count);

            // What gets LOGGED is a superset of what gets touched: every entry the recall returned, so a
            // judge's REJECTION is recorded too. `logged` is null for an expansion (nothing was rejected)
            // and for any call with no verifier, where the two sets are identical anyway. Authoritative
            // entries are excluded on the same grounds they are excluded from reinforcement — r = 1, so
            // there is no prediction to score and a fitted row would be meaningless.
            var loggable = (logged ?? reinforceable)
                .Where(n => n.Grade != MemoryGrade.Authoritative)
                .ToList();
            var reviews = new List<MemoryReviewWrite>(loggable.Count);
            var touched = reinforceable.Select(n => n.Id).ToHashSet();

            // THE TWO EFFECTS, SEPARATED HERE: a touch resets age AND writes back the grown stability, and
            // the two pull in opposite directions — the reset keeps a rarely-queried fact alive, the growth
            // entrenches whatever the ranker returned (docs/DECISIONS.md D57). Which applies is the ENGINE's
            // call, never one curve's private constant a consumer's own policy would not have.
            var grow = _options.Reinforcement.HasFlag(MemoryReinforcementEffects.StabilityGrowth);
            var resetAge = _options.Reinforcement.HasFlag(MemoryReinforcementEffects.AgeReset);

            foreach (var n in loggable)
            {
                // ONE pre-state per node, read exactly once: `pre` is what Reinforce derives its grade from,
                // what DerivedGrade below must read too, and what the review row's own "pre" columns record
                // — three uses of the identical value, never three separate reads that could drift apart.
                var pre = ResolvedState(n);
                var reinforced = _policy.Reinforce(pre);
                var grade = _policy.DerivedGrade(pre);

                // Growth suppressed => write back exactly what was STORED, including its provenance: nothing
                // recomputed this entry's state, so stamping the current policy's bit would claim a
                // computation that did not happen and make "which policy produced this" a lie (design §5.7).
                if (touched.Contains(n.Id))
                    touches.Add(grow
                        ? new GraphTouch(n.Id, reinforced.Stability, (long)_policy.Provenance, reinforced.Difficulty)
                        : new GraphTouch(n.Id, n.Stability, n.ProvenanceRetrievability, n.Difficulty));

                // The review log records what the POLICY computed, not what was persisted — it is an
                // observation of the curve's opinion, and suppressing the write does not unmake the opinion.
                // A fitter reading this log needs the model's prediction whether or not the engine banked it,
                // AND — for a rejected entry — whether the prediction was any good, which is `Verified`.
                reviews.Add(new MemoryReviewWrite(n.Id, batchId, pre.Age, pre.Stability, pre.Difficulty,
                    pre.Strength, pre.StrengthAge, grade, reinforced.Stability, reinforced.Difficulty,
                    (long)_policy.Provenance, verdict?.Invoke(n)));
            }

            // The co-activation set: every pair among the top CoRecallCap hits, C(5,2) = ten edges at
            // the shipped cap.
            // an entry that states an end is history: it is read, not linked to what else was read
            var top = nodes.Where(n => !StatesEnd(n)).Take(learning.CoRecallCap).Select(n => n.Id).ToList();
            var edges = new List<GraphEdgeWrite>(top.Count * (top.Count - 1) / 2);
            for (var i = 0; i < top.Count; i++)
                for (var j = i + 1; j < top.Count; j++)
                    edges.Add(new GraphEdgeWrite(top[i], top[j], MemoryEdgeKinds.RecalledWith, learning.CoRecallWeight, Symmetric: true));

            // ONE unit of work for the whole write-back, where the three parts used to be three calls each
            // opening its own connection (`docs/DECISIONS.md` D101). Each switch is applied by handing an
            // EMPTY part, never by reordering: `None` must not write a no-op touch, because the store cannot
            // be asked to hold the age still and a touch with everything else suppressed would STILL reset
            // it. The review log goes last, which is the store contract's own guarantee and is what keeps a
            // broken log from costing the touch or the edges.
            var writeBack = new GraphWriteBack(resetAge ? touches : [], edges,
                _options.LogReviews ? reviews : [], _options.ReviewLogCap);
            if (writeBack.Touches.Count > 0 || writeBack.Edges.Count > 0 || writeBack.Reviews.Count > 0)
                await store.WriteBackAsync(Name, writeBack, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // "partly or wholly" is the honest wording: the write-back's parts commit in order, so a failure
            // in a later one leaves the earlier ones landed.
            _logger.LogWarning(ex,
                "graph write-back failed for {Engine}; returning hits, learning partly or wholly unrecorded",
                Name);
        }
    }
}
