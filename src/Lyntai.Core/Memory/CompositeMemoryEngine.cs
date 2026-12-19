using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lyntai.Memory;

/// <summary>How a blend routes one write across its members.</summary>
public enum MemoryWriteRouting
{
    /// <summary>The FIRST member that can hold the write's grade takes it, and no other member is asked.
    /// The default, and what a blend did before this enum existed.</summary>
    FirstCapable = 0,

    /// <summary>EVERY member that can hold the write's grade takes it, in member order.
    /// <para>What it is for: a blend whose members index the same material DIFFERENTLY — a graph engine for
    /// decay and links beside a semantic one for meaning. Under <see cref="FirstCapable"/> the graph supports
    /// both grades, so it takes every write and the semantic member's store stays permanently empty; the
    /// member is registered, `Supported` widens, and only a recall-quality measurement can find it.</para>
    /// <para>Opt-in because duplicating a write is a real cost — N stores, N embeddings — and because of the
    /// <see cref="MemoryGrade.Inherit"/> rule: an unresolved grade is stored by each member at its OWN role,
    /// so a blend mixing an authoritative member with an associative one lands the same fact at BOTH grades.
    /// Pass an explicit <see cref="MemoryGrade"/>, or do not fan out, if that is not what you
    /// want.</para></summary>
    EveryCapable = 1,
}

/// <summary>
/// A blend of member engines, which is itself an engine — so naming, blending, remembering and expanding
/// stay ONE concept rather than four. Members carry hierarchical names ("project/graph"), and every
/// <see cref="MemoryRef"/> records its owning member, which is what makes routing unambiguous.
/// <para><b>It never guesses about capabilities.</b> It always implements <see cref="IExpandableMemory"/>,
/// <see cref="ILinkableMemory"/>, <see cref="IForgettableMemory"/> and <see cref="IPrunableMemory"/>, and
/// routes strictly by <see cref="MemoryRef.Engine"/>. A wrapper implementing only the base interface would
/// make a capable member invisible — and this class is what <c>MemoryEngineBuilder.Build</c> returns for
/// EVERY registration, so a capability it omits is one no consumer can reach.</para>
///
/// <para><b>Removal fans OUT; expansion and linking ROUTE.</b> The difference is the argument:
/// <see cref="ExpandAsync(MemoryRef, int, int?, MemoryDetail, CancellationToken)"/> and <see cref="LinkAsync"/> take a <see cref="MemoryRef"/>, which names exactly
/// one owning member, while removing takes a (task, scope) that every member may hold material under. Removal
/// one member and reporting success would leave the rest of the blend holding the very data the caller asked
/// to remove.</para>
/// <para><b>A WRITE does either, and the caller chooses</b> — <see cref="MemoryWriteRouting"/>. It routes by
/// default; fanning out is what fills a blend whose members index the same material differently.</para>
/// </summary>
public sealed class CompositeMemoryEngine
    : IMemoryEngine, IExpandableMemory, ILinkableMemory, IForgettableMemory, IPrunableMemory,
        IReindexableMemory, IRelinkableMemory, IPortableMemory, ITemporalMemory, IEndableMemory, IMemoryCandidates, IRelatableMemory, IConfirmableMemory,
        IKeyedMemory, ISupersedingMemory, IViewableMemory
{
    private readonly IReadOnlyList<IMemoryEngine> _members;
    private readonly ILogger _logger;
    private readonly IMemoryRemovalPolicy _removalPolicy;

    /// <summary>Compose <paramref name="members"/> under <paramref name="name"/>. Member order is the
    /// render order; authoritative material renders first regardless of position.</summary>
    /// <param name="name">The blend's name.</param>
    /// <param name="members">Its members, each already carrying its own hierarchical name.</param>
    /// <param name="logger">Optional; a member's recall failure is logged rather than thrown.</param>
    /// <param name="removalPolicy">Which members a removal visits. Defaults to <see cref="DefaultMemoryRemovalPolicy"/>,
    /// which puts an authoritative-ONLY member out of scope — see that type for why eligibility is a
    /// deployment question rather than a property of an engine.</param>
    /// <exception cref="InvalidOperationException">Two members share a name, which would make an entry's
    /// reference ambiguous about its owner.</exception>
    public CompositeMemoryEngine(string name, IReadOnlyList<IMemoryEngine> members,
        ILogger<CompositeMemoryEngine>? logger = null,
        IMemoryRemovalPolicy? removalPolicy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(members);
        Name = name;
        _members = members;
        _logger = logger ?? NullLogger<CompositeMemoryEngine>.Instance;
        _removalPolicy = removalPolicy ?? new DefaultMemoryRemovalPolicy();

        var duplicate = members
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException(
                $"Memory engine '{name}' has two members named '{duplicate.Key}'. Give one an explicit " +
                "label so every entry's reference names exactly one owner.");
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>The members, in render order. Exposed so <see cref="MemoryEngineFactory"/> can index them
    /// alongside the blend — a member is individually addressable, and building it twice to achieve that
    /// would mint a second instance over the same store.</summary>
    public IReadOnlyList<IMemoryEngine> Members => _members;

    /// <summary>Whether a write goes to the first capable member or to every one of them. Also read by the
    /// wiring check, which cannot tell an inert member from a deliberately duplicated write without it.
    /// <para>An <c>init</c> property rather than a constructor parameter: appending an optional parameter is
    /// source-compatible and NOT binary-compatible, so a pre-compiled caller of the old signature breaks.
    /// A new member costs nothing and breaks nobody. Set it in an object initializer.</para></summary>
    public MemoryWriteRouting WriteRouting { get; init; } = MemoryWriteRouting.FirstCapable;

    private IReadOnlyList<IMemoryView> _views = [];

    /// <summary>Read-only views of other tasks this blend recalls from beside its members, and routes an expansion to by
    /// <see cref="MemoryRef.Engine"/>. A view has no write path, so a write, link, relation, end or confirmation naming one of its
    /// references throws <see cref="NotSupportedException"/>; the views are not members, so removal, re-embedding and export never
    /// visit them. Each is recalled in its own task with no scope, and its results join the blend's cut.
    /// An <c>init</c> property for the reason <see cref="WriteRouting"/> is.</summary>
    /// <exception cref="InvalidOperationException">A view returns entries of an engine this blend already has as a member, or of
    /// one another view returns, which would make a reference ambiguous about its owner.</exception>
    public IReadOnlyList<IMemoryView> Views
    {
        get => _views;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var names = new HashSet<string>(_members.Select(m => m.Name), StringComparer.Ordinal);
            foreach (var engine in value.SelectMany(v => v.Engines))
                if (!names.Add(engine))
                    throw new InvalidOperationException(
                        $"Memory engine '{Name}' has a view of entries owned by '{engine}', which is already a member or another " +
                        "view's engine, so a reference to it would not name one owner.");
            _views = value;
        }
    }

    private IMemoryView? ViewFor(MemoryRef reference) =>
        _views.FirstOrDefault(v => v.Engines.Contains(reference.Engine, StringComparer.Ordinal));

    private static MemoryRecall ToRecall(MemoryViewRecall recall) =>
        recall.Items.Count == 0 ? MemoryRecall.Empty : new MemoryRecall([.. recall.Items.Select(i => i.Item)], recall.Ran);

    /// <inheritdoc />
    /// <remarks>True when ANY member holds a view.</remarks>
    public bool HoldsView => _members.Any(m => m is IViewableMemory { HoldsView: true });

    /// <inheritdoc />
    /// <remarks>A view of EVERY member that holds one, side by side. Fails LOUD where none does.</remarks>
    public IMemoryView ViewOf(string taskKey, IMemoryViewCheck? check = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskKey);
        List<IMemoryView> views = [.. _members.OfType<IViewableMemory>().Where(m => m.HoldsView).Select(m => m.ViewOf(taskKey, check))];
        return views.Count == 0 ? throw MemoryViewRefusal.For(Name) : new CompositeMemoryView(taskKey, views);
    }

    /// <inheritdoc />
    public MemoryGrades Supported => _members.Aggregate(MemoryGrades.None, (acc, m) => acc | m.Supported);

    /// <inheritdoc />
    /// <remarks>True when ANY member holds valid time; a write stating it is routed to such a member.</remarks>
    public bool HoldsValidity => _members.Any(Holds);

    private static bool Holds(IMemoryEngine member) => member is ITemporalMemory { HoldsValidity: true };

    /// <inheritdoc />
    /// <remarks>True when ANY member keeps receipts; a keyed write is routed to such a member.</remarks>
    public bool HoldsReceipts => _members.Any(Keeps);

    private static bool Keeps(IMemoryEngine member) => member is IKeyedMemory { HoldsReceipts: true };

    /// <inheritdoc />
    /// <remarks>Every member that keeps receipts is asked, in order, and the first answer wins: a key is scoped to (engine, task), and a
    /// blend that writes one key through several members holds one receipt in each.</remarks>
    public async Task<MemoryReceipt?> ReceiptAsync(string taskKey, string key, CancellationToken ct = default)
    {
        var keepers = _members.Where(Keeps).Cast<IKeyedMemory>().ToList();
        if (keepers.Count == 0)
            throw new NotSupportedException($"Memory engine '{Name}' has no member that keeps receipts.");
        foreach (var member in keepers)
            if (await member.ReceiptAsync(taskKey, key, ct).ConfigureAwait(false) is { } held) return held;
        return null;
    }

    /// <inheritdoc />
    /// <remarks>True when ANY member applies a supersession as one change.</remarks>
    public bool HoldsSupersession => _members.Any(m => m is ISupersedingMemory { HoldsSupersession: true });

    /// <inheritdoc />
    /// <remarks>Sent to the one member that owns the predecessors, as a write that supersedes is: only it holds the entries being ended, and
    /// a copy anywhere else would store the successor and end nothing. Fails LOUD where that member cannot apply the pair atomically.</remarks>
    public async Task<MemorySupersessionResult> SupersedeAsync(MemorySupersession supersession, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(supersession);
        ArgumentNullException.ThrowIfNull(supersession.Predecessors);
        var owners = supersession.Predecessors.Select(p => p.Entry.Engine).Distinct(StringComparer.Ordinal).ToList();
        if (owners.Count != 1)
            throw new ArgumentException(
                $"Memory engine '{Name}' sends a supersession to the one member that holds the entries it ends; its predecessors name " +
                $"{(owners.Count == 0 ? "none" : string.Join(", ", owners.Select(o => $"'{o}'")))}. Nothing was written.", nameof(supersession));
        var owner = _members.FirstOrDefault(m => m.Name == owners[0]);
        return owner is ISupersedingMemory { HoldsSupersession: true } atomic
            ? await atomic.SupersedeAsync(supersession, ct).ConfigureAwait(false)
            : throw new NotSupportedException(
                $"Memory engine '{owners[0]}' cannot apply a supersession as one change, so nothing was written.");
    }

    /// <inheritdoc />
    /// <remarks>Both ends must name one member; it fails LOUD where that member cannot keep a receipt.</remarks>
    public async Task<MemoryReceipt> RelateKeyedAsync(string taskKey, MemoryRef from, MemoryRef to, MemoryRelation relation,
        string operationKey, CancellationToken ct = default)
    {
        if (!string.Equals(from.Engine, to.Engine, StringComparison.Ordinal))
            throw new ArgumentException(
                $"A relation holds between two entries of one engine; got '{from.Engine}' and '{to.Engine}'.", nameof(to));
        if (Owner(from) is not IKeyedMemory { HoldsReceipts: true } keyed)
            throw new NotSupportedException(
                $"Memory engine '{from.Engine}' cannot keep a receipt, so the relation was not recorded.");
        return await keyed.RelateKeyedAsync(taskKey, from, to, relation, operationKey, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>Routed by the reference; fails LOUD where the owning member cannot keep a receipt.</remarks>
    public async Task<MemoryConfirmResult> ConfirmKeyedAsync(string taskKey, MemoryRef entry, MemoryCheckOutcome outcome,
        string operationKey, DateTimeOffset? at = null, string? note = null, string? expectedRevision = null,
        CancellationToken ct = default) =>
        Owner(entry) is IKeyedMemory { HoldsReceipts: true } keyed
            ? await keyed.ConfirmKeyedAsync(taskKey, entry, outcome, operationKey, at, note, expectedRevision, ct).ConfigureAwait(false)
            : throw new NotSupportedException(
                $"Memory engine '{entry.Engine}' cannot keep a receipt, so the confirmation of '{entry.Id}' was not recorded.");

    /// <summary>The members that can store <paramref name="write"/>'s grade, in order. Inherit is every WRITABLE member's
    /// business — the grade is unresolved, so each one stores it at its own role; a read-only member (Supported None) is
    /// never a target. An explicit grade is ROUTED to the members that can hold it, and never downgraded: accepting an
    /// authoritative write and storing it as associative is precisely the failure the grade split exists to prevent.</summary>
    private List<IMemoryEngine> Capable(MemoryWrite write)
    {
        var wanted = write.Grade switch
        {
            MemoryGrade.Authoritative => MemoryGrades.Authoritative,
            MemoryGrade.Associative => MemoryGrades.Associative,
            _ => MemoryGrades.None,
        };
        return wanted == MemoryGrades.None
            ? [.. _members.Where(m => m.Supported != MemoryGrades.None)]
            : [.. _members.Where(m => m.Supported.HasFlag(wanted))];
    }

    /// <inheritdoc />
    /// <remarks>Returns the FIRST written member's reference. Under
    /// <see cref="MemoryWriteRouting.EveryCapable"/> the others hold their own copies under their own ids;
    /// address one of those through its member engine, which <c>IMemoryEngineFactory</c> indexes by
    /// hierarchical name.
    /// <para>Members are written in order and a failure PROPAGATES, leaving the earlier members written: a
    /// write that faults is the one thing this seam refuses to lose silently
    /// (<see cref="ISemanticMemory.RememberAsync"/> takes the same position).</para>
    /// <para><see cref="MemoryWriteResult.Ran"/> is the union across the members written, so one member's
    /// miss can hide behind another's success of the same kind — write through the member to see its own
    /// result.</para></remarks>
    public async Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);

        var capable = Capable(write);

        // VALID TIME goes only where it is HELD. A member that cannot would store the write without it, and an
        // ended fact held open-ended is returned as current — so under FirstCapable the write goes to the first
        // member that can, and a fan-out that includes one that cannot refuses before anything is written.
        // A write that SUPERSEDES goes to the member that owns what it supersedes, and to no other: a reference
        // names exactly one member, only that member holds the entries being ended, and a copy anywhere else would
        // store the successor without ending anything. So it ignores the routing mode.
        var named = (write.Supersedes ?? []).Concat(write.Disputes ?? []).Concat(write.Amends ?? [])
            .Concat(write.Links?.Select(l => l.To) ?? []).ToList();
        if (named.Count > 0)
        {
            var owners = named.Select(r => r.Engine).Distinct(StringComparer.Ordinal).ToList();
            var owner = owners.Count == 1 ? capable.FirstOrDefault(m => m.Name == owners[0]) : null;
            if (owner is null || !Holds(owner))
                throw new ArgumentException(
                    $"Memory engine '{Name}' sends a write that supersedes to the one member that holds the entries it " +
                    $"supersedes, which must hold valid time and store this grade; its references name " +
                    $"{string.Join(", ", owners.Select(o => $"'{o}'"))}. Members: {string.Join(", ", _members.Select(m => m.Name))}. " +
                    "Nothing was written.", nameof(write));
            capable = [owner];
        }
        else if (write.OperationKey is not null)
        {
            // a KEY goes only where a receipt is HELD, for the reason valid time does: a member that cannot would drop it, and a
            // write nobody can settle after a lost answer is the failure the key exists to prevent
            var cannot = capable.Where(m => !Keeps(m)).Select(m => m.Name).ToList();
            if (capable.Count == cannot.Count || (WriteRouting == MemoryWriteRouting.EveryCapable && cannot.Count > 0))
                throw new NotSupportedException(
                    $"Memory engine '{Name}' cannot keep this write's operation key: " +
                    (capable.Count == cannot.Count
                        ? "no member that can store it holds receipts"
                        : $"member(s) {string.Join(", ", cannot)} would drop it") +
                    ". Nothing was written. Route it to a graph engine over a store that keeps receipts, or send it without a key.");
            capable = [.. capable.Where(Keeps)];
        }
        if (named.Count == 0 && write.StatesValidity)
        {
            var cannot = capable.Where(m => !Holds(m)).Select(m => m.Name).ToList();
            if (capable.Count == cannot.Count || (WriteRouting == MemoryWriteRouting.EveryCapable && cannot.Count > 0))
                throw new NotSupportedException(
                    $"Memory engine '{Name}' cannot keep this write's valid time: " +
                    (capable.Count == cannot.Count
                        ? "no member that can store it holds valid time"
                        : $"member(s) {string.Join(", ", cannot)} would store it without") +
                    ". Nothing was written. Route it to a graph engine, or leave valid time unstated.");
            capable = [.. capable.Where(Holds)];
        }

        IReadOnlyList<IMemoryEngine> targets = WriteRouting == MemoryWriteRouting.EveryCapable
            ? capable
            : [.. capable.Take(1)];

        if (targets.Count == 0)
            throw new NotSupportedException(
                $"Memory engine '{Name}' has no member that can store {write.Grade} material. " +
                $"Members considered: {string.Join(", ", _members.Select(m => m.Name))}.");

        var primary = await targets[0].RememberAsync(write, ct).ConfigureAwait(false);
        var ran = primary.Ran;
        for (var i = 1; i < targets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            ran |= (await targets[i].RememberAsync(write, ct).ConfigureAwait(false)).Ran;
        }
        return new MemoryWriteResult(primary.Reference, ran) { Receipt = primary.Receipt };
    }

    /// <inheritdoc />
    /// <remarks>An explicit <see cref="MemoryQuery.Limit"/> is a hard bound: the cut keeps authoritative items
    /// before associative ones, but with more authoritative items than the limit the weakest of them are cut too.</remarks>
    public async Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var items = new List<MemoryItem>();
        var ran = MemorySources.None;

        // THE ABSTENTION SIGNAL, folded rather than dropped — every DI-registered engine is a composite, so
        // a dropped fold would make a judge that abstained indistinguishable from no judge. Three values, not
        // a boolean: TRUE if any member's judge found an answer, FALSE if at least one judged and none did,
        // NULL only when nothing judged — which keeps the no-verifier default from ever reporting `false`.
        bool? answered = null;
        List<MemoryRecallCandidate>? candidates = null;

        foreach (var member in _members)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var recall = await member.RecallAsync(query, ct).ConfigureAwait(false);
                items.AddRange(recall.Items);
                ran |= recall.Ran;
                if (recall.Answered is { } judged) answered = (answered ?? false) || judged;
                if (query.Explain && recall.Candidates is { } explained) (candidates ??= []).AddRange(explained);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (!MemoryCallerMistake.Is(ex))
            {
                // one broken member must not sink the blend — the others' material is still good
                _logger.LogWarning(ex, "member {Member} of {Engine} failed during recall; continuing",
                    member.Name, Name);
            }
        }

        foreach (var view in _views)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var recall = ToRecall(await view.RecallAsync(new MemoryViewQuery(query.Query, null, query.Limit, query.CharBudget, null, query.Detail)
                    { Validity = query.Validity, Lens = query.Lens }, ct).ConfigureAwait(false));
                items.AddRange(recall.Items);
                ran |= recall.Ran;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (!MemoryCallerMistake.Is(ex))
            {
                _logger.LogWarning(ex, "view of task {Task} in {Engine} failed during recall; continuing", view.TaskKey, Name);
            }
        }

        if (items.Count == 0)
        {
            // a judge that looked and left nothing still reports it; with none, this stays the no-tier empty
            var none = answered is null ? MemoryRecall.Empty : new MemoryRecall([], ran, answered);
            return candidates is null ? none : none with { Candidates = candidates };
        }
        var offered = items;

        // THE CUT. Every member was asked for up to `Limit` items, so a blend of N members could return N x
        // Limit — and `MemoryEngineBuilder` always wraps members in a composite, so that was the shape every
        // multi-member consumer had. Same class as the AuthoritativeReserve incident: a bound configured on
        // one scope (the query) and enforced on another (nothing).
        //
        // ORDERED BY GRADE FIRST, and that is not a taste. Design §5.7.0 states a LEXICOGRAPHIC objective
        // whose objective (1) — never lose an authoritative fact — is the only one with no acceptable failure
        // rate, so an exact fact must survive a cut that a higher-scoring associative hit would otherwise win.
        // The graph engine already reconciles its own AuthoritativeReserve against a limit the same way.
        //
        // Relevance breaks ties BELOW that tier, and its honest limit is worth stating: two members score on
        // scales that are not comparable (a curated store's relevance and a graph engine's fused rank mean
        // different things), so this ordering is principled about the grade tier and merely reasonable within
        // it. Making the sub-authoritative order better needs a cross-engine measurement this repository has
        // no instrument for — and building a bad one would produce numbers nobody can act on, which is the
        // failure §5.7.0 was written after.
        // Only an EXPLICIT limit cuts, and a non-positive one cuts to nothing, as on every member. `Limit: null` documents "the engine's default", and a composite has no
        // default of its own — each member already applied its own — so the honest answer is what the members
        // returned. Inventing a constant here would silently truncate a blend somebody deliberately
        // configured, which is a behaviour change wearing a bug fix's clothes; what a composite's own default
        // should be is a real design question and does not get settled by a magic number in this method.
        if (query.Limit is { } limit && items.Count > Math.Max(limit, 0))
            items = [.. items
                .OrderByDescending(i => i.Grade == MemoryGrade.Authoritative)
                .ThenByDescending(i => i.Relevance)
                .Take(Math.Max(limit, 0))];
        var limited = items;

        // THE SECOND CUT: each member spent up to the whole `CharBudget`, so a blend reconciles it too — AFTER
        // the limit, so the budget cuts the weakest tail rather than changing what wins, by the rule a bare
        // engine applies (MemoryBudget.Cut).
        if (query.CharBudget is { } budget)
            items =MemoryBudget.Cut(items, budget);

        var result = new MemoryRecall(items, ran, answered);
        return candidates is null ? result : result with { Candidates = Recut(candidates, offered, limited, items) };
    }

    /// <summary>The members' explanations, re-reported for what the BLEND's own two cuts removed after a
    /// member returned it — the blend's returned material first, in its order, then the rest in member
    /// order.</summary>
    private static List<MemoryRecallCandidate> Recut(IReadOnlyList<MemoryRecallCandidate> candidates,
        IReadOnlyList<MemoryItem> offered, IReadOnlyList<MemoryItem> limited, IReadOnlyList<MemoryItem> items)
    {
        var limitedRefs = limited.Select(i => i.Reference).ToHashSet();
        var order = new Dictionary<MemoryRef, int>();
        foreach (var item in items) order.TryAdd(item.Reference, order.Count);
        var offeredRefs = offered.Select(i => i.Reference).ToHashSet();

        return [.. candidates
            .Select(c => c.Outcome != MemoryCandidateOutcome.Returned || !offeredRefs.Contains(c.Reference)
                    || order.ContainsKey(c.Reference) ? c
                : c with
                {
                    Outcome = limitedRefs.Contains(c.Reference)
                        ? MemoryCandidateOutcome.CutByBudget
                        : MemoryCandidateOutcome.CutByLimit,
                })
            .OrderBy(c => order.TryGetValue(c.Reference, out var i) ? i : int.MaxValue)];
    }

    /// <inheritdoc />
    /// <remarks>The whole request goes to the owning member. Where that member cannot expand, it fails OPEN, with no
    /// neighbours rather than an error, as every recall-shaped read here degrades. A reference into a view expands
    /// through the view, and only for the view's own task when <see cref="MemoryExpansion.TaskKey"/> names one.</remarks>
    public async Task<MemoryRecall> ExpandAsync(MemoryExpansion expansion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expansion);
        var reference = expansion.Reference;
        if (ViewFor(reference) is { } view)
            return expansion.TaskKey is null || string.Equals(view.TaskKey, expansion.TaskKey, StringComparison.Ordinal)
                ? ToRecall(await view.ExpandAsync(reference, expansion.Hops, expansion.CharBudget, expansion.Detail,
                    expansion.Validity, expansion.Lens, ct).ConfigureAwait(false))
                : MemoryRecall.Empty;
        return Owner(reference) is IExpandableMemory expandable
            ? await expandable.ExpandAsync(expansion, ct).ConfigureAwait(false)
            : MemoryRecall.Empty;
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
    /// <remarks>Asked of every member a write superseding a candidate could reach — each that stores the write's grade, holds valid
    /// time and offers candidates, since such a write goes to the member owning what it names — and interleaved rank by rank in
    /// member order, at most <paramref name="limit"/>.</remarks>
    public async Task<IReadOnlyList<MemoryUpdateCandidate>> FindUpdatesAsync(MemoryWrite write, int limit = 10,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        var lists = new List<IReadOnlyList<MemoryUpdateCandidate>>();
        foreach (var member in Capable(write).Where(Holds).OfType<IMemoryCandidates>())
            lists.Add(await member.FindUpdatesAsync(write, limit, ct).ConfigureAwait(false));
        var found = new List<MemoryUpdateCandidate>();
        for (var rank = 0; found.Count < limit && lists.Any(l => rank < l.Count); rank++)
            found.AddRange(lists.Where(l => rank < l.Count).Select(l => l[rank]));
        return found.Count > limit ? found[..limit] : found;
    }

    /// <inheritdoc />
    /// <remarks>Routed by the reference; fails LOUD where the owning member cannot record a confirmation.</remarks>
    public async Task<MemoryConfirmResult> ConfirmAsync(string taskKey, MemoryRef entry, MemoryCheckOutcome outcome,
        DateTimeOffset? at = null, string? note = null, string? expectedRevision = null, CancellationToken ct = default) =>
        Owner(entry) is IConfirmableMemory confirmable
            ? await confirmable.ConfirmAsync(taskKey, entry, outcome, at, note, expectedRevision, ct).ConfigureAwait(false)
            : throw new NotSupportedException(
                $"Memory engine '{entry.Engine}' cannot record a confirmation, so it was not recorded for '{entry.Id}'.");

    /// <inheritdoc />
    /// <remarks>Every member that can answer is asked, never-confirmed entries first across them; a member that cannot adds none.</remarks>
    public async Task<IReadOnlyList<MemoryItem>> DueAsync(string taskKey, string? scope, DateTimeOffset notConfirmedSince,
        int limit = 50, CancellationToken ct = default)
    {
        var due = new List<MemoryItem>();
        // a graph member over a store that cannot confirm throws where the remark promises it adds none
        foreach (var member in _members.OfType<IConfirmableMemory>().Where(m => m is not Engines.GraphMemoryEngine { HoldsConfirmation: false }))
            due.AddRange(await member.DueAsync(taskKey, scope, notConfirmedSince, limit, ct).ConfigureAwait(false));
        return [.. due.OrderBy(i => i.ConfirmedAt is not null).ThenBy(i => i.ConfirmedAt).Take(Math.Max(limit, 0))];
    }

    /// <inheritdoc />
    /// <remarks>Both ends must name one member; it fails LOUD where that member cannot hold a relation.</remarks>
    public async Task RelateAsync(string taskKey, MemoryRef from, MemoryRef to, MemoryRelation relation,
        CancellationToken ct = default)
    {
        if (!string.Equals(from.Engine, to.Engine, StringComparison.Ordinal))
            throw new ArgumentException(
                $"A relation holds between two entries of one engine; got '{from.Engine}' and '{to.Engine}'.", nameof(to));
        if (Owner(from) is not IRelatableMemory relatable)
            throw new NotSupportedException(
                $"Memory engine '{from.Engine}' cannot hold a relation, so it was not recorded.");
        await relatable.RelateAsync(taskKey, from, to, relation, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>Fails LOUD where the owning member cannot end: a dropped end leaves a stale fact current.</remarks>
    public async Task<MemoryEndResult> EndAsync(string taskKey, MemoryRef entry, MemoryEnding ending,
        CancellationToken ct = default) =>
        Owner(entry) is IEndableMemory endable
            ? await endable.EndAsync(taskKey, entry, ending, ct).ConfigureAwait(false)
            : throw new NotSupportedException(
                $"Memory engine '{entry.Engine}' cannot end an entry, so the end of '{entry.Id}' was not recorded.");

    /// <inheritdoc />
    public async Task LinkAsync(MemoryRef from, MemoryRef to, string? kind = null, double weight = 1.0,
        bool symmetric = false, CancellationToken ct = default)
    {
        // fail LOUD: losing a write silently is worse than a throw the caller can see
        if (Owner(from) is not ILinkableMemory linkable)
            throw new NotSupportedException(
                $"Memory engine '{from.Engine}' does not support linking, so the link from '{from.Id}' was " +
                "not recorded.");
        await linkable.LinkAsync(from, to, kind, weight, symmetric, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>Fans out to every IN-SCOPE member and SUMS what they removed. <b>All-or-nothing:</b> if any
    /// in-scope member cannot prune, this throws <see cref="NotSupportedException"/> having removed nothing —
    /// not just when NO member can. A member the <see cref="IMemoryRemovalPolicy"/> excludes is a different
    /// case and is skipped rather than blocking the verb.
    /// <para>It fails LOUD — like <see cref="LinkAsync"/> and unlike <see cref="ExpandAsync(MemoryRef, int, int?, MemoryDetail, CancellationToken)"/> — because this
    /// method returns a COUNT and <c>0</c> already means "nothing matched". Reporting <c>0</c> for "nothing
    /// here can ever remove" would make a deletion that cannot happen indistinguishable from one that found
    /// nothing to do, and a caller removing for a consent withdrawal would read it as done. Pruning only the
    /// capable members and returning their count is the same defect one step quieter.</para></remarks>
    public async Task<int> PruneAsync(string taskKey, string? scope = null, double? minRetrievability = null,
        TimeSpan? olderThan = null, CancellationToken ct = default)
    {
        var members = RemovableMembers<IPrunableMemory>(nameof(PruneAsync), MemoryRemovalKind.Prune);

        var removed = 0;
        foreach (var member in members)
        {
            ct.ThrowIfCancellationRequested();
            removed += await member
                .PruneAsync(taskKey, scope, minRetrievability, olderThan, ct).ConfigureAwait(false);
        }
        return removed;
    }

    /// <inheritdoc />
    /// <remarks>Fans out to every IN-SCOPE member, for the reason given on <see cref="PruneAsync"/>: a
    /// (task, scope) is not owned by one member the way a <see cref="MemoryRef"/> is, so forgetting one
    /// member's copy and returning would leave the blend still holding the data. <b>All-or-nothing on the
    /// same terms</b> — one in-scope member that cannot forget throws
    /// <see cref="NotSupportedException"/> before anything is removed, which matters more here than on the
    /// prune path: this is the call an application makes when a user withdraws consent.</remarks>
    public async Task ForgetAsync(string taskKey, string? scope = null, CancellationToken ct = default)
    {
        var members = RemovableMembers<IForgettableMemory>(nameof(ForgetAsync), MemoryRemovalKind.Forget);

        foreach (var member in members)
        {
            ct.ThrowIfCancellationRequested();
            await member.ForgetAsync(taskKey, scope, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>Asks every member that can re-link and sums what they wrote; a member that holds no linking policies has no
    /// derived edges to rewrite and is passed over. When NO member can, this throws <see cref="NotSupportedException"/>, as
    /// re-embedding does: a count of zero would read as "nothing needed re-linking".</remarks>
    public async Task<int> RelinkAsync(string taskKey, string? scope, IReadOnlyCollection<string>? kinds,
        CancellationToken ct = default)
    {
        var members = _members.OfType<IRelinkableMemory>().ToList();
        if (members.Count == 0)
            throw new NotSupportedException($"No member of memory engine '{Name}' can re-link.");
        var written = 0;
        foreach (var member in members)
        {
            ct.ThrowIfCancellationRequested();
            written += await member.RelinkAsync(taskKey, scope, kinds, ct).ConfigureAwait(false);
        }
        return written;
    }

    /// <inheritdoc />
    /// <remarks>Fans out to every member that can re-embed and SUMS their results. A member that cannot is passed
    /// over, logged and NAMED in <see cref="MemoryReindexResult.Skipped"/> — unlike removal, where such a member blocks
    /// the verb — because a lexical or curated member holds no vectors; <b>a semantic member does, and stays on the
    /// old model</b>: repopulate it from the application's own corpus. A member that can re-embed but has no index or
    /// embedder throws, failing the blend. When NO member can, this throws <see cref="NotSupportedException"/>: a count
    /// of zero would read as "nothing needed re-embedding".</remarks>
    public async Task<MemoryReindexResult> ReindexAsync(string taskKey, string? scope = null, CancellationToken ct = default)
    {
        var members = _members.OfType<IReindexableMemory>().ToList();
        if (members.Count == 0)
            throw new NotSupportedException($"No member of memory engine '{Name}' can re-embed.");
        List<string> skipped = [.. _members.Where(m => m is not IReindexableMemory).Select(m => m.Name)];
        foreach (var name in skipped)
            _logger.LogWarning("memory engine {Blend}: member {Member} cannot re-embed and was skipped; any vectors "
                + "it holds are still on the old model", Name, name);

        var (indexed, failed, resumed) = (0, 0, 0);
        foreach (var member in members)
        {
            ct.ThrowIfCancellationRequested();
            var result = await member.ReindexAsync(taskKey, scope, ct).ConfigureAwait(false);
            (indexed, failed, resumed) = (indexed + result.Indexed, failed + result.Failed, resumed + result.Resumed);
        }
        return new MemoryReindexResult(indexed, failed) { Skipped = skipped, Resumed = resumed };
    }

    /// <inheritdoc />
    /// <remarks>Fans out to every member that can export, in member order, into the one file; each line names its
    /// member. A member that cannot is passed over, logged and NAMED in <see cref="MemoryExportResult.Skipped"/>, as
    /// <see cref="ReindexAsync"/> does — what it holds is not in the file. When NO member can, this throws
    /// <see cref="NotSupportedException"/>: an empty file would read as an empty memory.</remarks>
    public async Task<MemoryExportResult> ExportAsync(string taskKey, string? scope, TextWriter destination,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskKey);
        var members = _members.Where(Carries).Cast<IPortableMemory>().ToList();
        if (members.Count == 0)
            throw new NotSupportedException($"No member of memory engine '{Name}' can export.");
        List<string> skipped = [.. _members.Where(m => !Carries(m)).Select(m => m.Name)];
        foreach (var name in skipped)
            _logger.LogWarning("memory engine {Blend}: member {Member} cannot export and was skipped; nothing it "
                + "holds is in the file", Name, name);

        var (exported, links) = (0, 0);
        foreach (var member in members)
        {
            ct.ThrowIfCancellationRequested();
            var result = await member.ExportAsync(taskKey, scope, destination, ct).ConfigureAwait(false);
            (exported, links) = (exported + result.Exported, links + result.Links);
        }
        return new MemoryExportResult(exported) { Skipped = skipped, Links = links };
    }

    // a graph member over a store that cannot carry decay state declares the capability and would refuse it
    private static bool Carries(IMemoryEngine member) =>
        member is IPortableMemory && member is not Engines.GraphMemoryEngine { Carries: false };

    /// <inheritdoc />
    /// <remarks>ROUTES each line to the member its <c>engine</c> names, as <see cref="LinkAsync"/> routes a
    /// <see cref="MemoryRef"/>. A line naming no member that can import refuses the whole file before anything is
    /// written. Each member then checks its own lines, so a member refusing after an earlier one imported leaves that
    /// earlier member's entries — a re-run of the corrected file adds nothing to them, so the two converge. To land a
    /// file in a blend of other names, import it through the member, which takes any engine's lines.</remarks>
    public async Task<MemoryImportResult> ImportAsync(string taskKey, string? scope, TextReader source,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskKey);
        var lines = await MemoryPortableFormat.ReadAsync(source, ct).ConfigureAwait(false);
        var routed = new List<(IPortableMemory Member, List<MemoryPortableLine> Lines)>();
        foreach (var line in lines)
        {
            var member = _members.FirstOrDefault(m => string.Equals(m.Name, line.Engine, StringComparison.Ordinal)
                    && Carries(m))
                as IPortableMemory ?? throw MemoryPortableFormat.Refuse(line.Number,
                    $"names engine '{line.Engine}', which is not a member of '{Name}' that can import (members: "
                    + $"{string.Join(", ", _members.Select(m => m.Name))})");
            var slot = routed.FindIndex(r => ReferenceEquals(r.Member, member));
            if (slot < 0) routed.Add((member, [line]));
            else routed[slot].Lines.Add(line);
        }

        var (imported, present, links, dropped) = (0, 0, 0, 0);
        foreach (var (member, mine) in routed)
        {
            ct.ThrowIfCancellationRequested();
            // each line sits at its own number, blanks between, so a member's refusal names the line the editor shows
            var text = new System.Text.StringBuilder();
            var at = 0;
            foreach (var l in mine)
            {
                text.Append('\n', l.Number - at - 1).Append(l.Text).Append('\n');
                at = l.Number;
            }
            var result = await member.ImportAsync(taskKey, scope, new StringReader(text.ToString()), ct).ConfigureAwait(false);
            (imported, present) = (imported + result.Imported, present + result.AlreadyPresent);
            (links, dropped) = (links + result.Links, dropped + result.LinksDropped);
        }
        return new MemoryImportResult(imported, present) { Links = links, LinksDropped = dropped };
    }

    /// <summary>The members a removal visits, checked for the SPECIFIC capability that verb needs — refusing
    /// before anything is removed unless every one of them has it.</summary>
    /// <remarks>All-or-nothing, and the check runs FIRST. Removing from some members and returning success
    /// leaves the blend holding the very data the caller asked to remove — and a mid-fan-out refusal would be
    /// worse still, a partial remove AND an exception. A blend holding a member that cannot serve the verb (a
    /// BYO engine; a semantic member asked to prune) refuses loudly and names it, rather than clearing what it
    /// can. For the call an application makes when a user withdraws consent, a partial success that reports
    /// nothing is the worst available answer.</remarks>
    private List<T> RemovableMembers<T>(string verb, MemoryRemovalKind kind) where T : class
    {
        // A member the POLICY excludes is OUT OF SCOPE, not a gap. It is skipped, and the skip is LOGGED
        // rather than silent — the caller of a consent withdrawal is entitled to know a glossary was kept.
        // The distinction from an incapable member is the whole point: one engine cannot do what was asked,
        // the other was never asked. Eligibility is the deployment's call (IMemoryRemovalPolicy); capability is
        // the store's, and no policy may configure a genuine gap away.
        var exempt = _members.Where(m => !_removalPolicy.Includes(m, kind)).Select(m => m.Name).ToList();
        if (exempt.Count > 0)
            _logger.LogInformation(
                "memory {Engine}: {Verb} skipped {Count} member(s) the removal policy excludes — {Members}",
                Name, verb, exempt.Count, string.Join(", ", exempt));

        var mine = _members.Where(m => _removalPolicy.Includes(m, kind)).ToList();
        var incapable = mine.Where(m => m is not T).Select(m => m.Name).ToList();
        if (incapable.Count > 0)
            throw new NotSupportedException(
                $"Memory engine '{Name}' cannot {verb}: {incapable.Count} of its {_members.Count} member(s) " +
                $"hold user content and do not implement {typeof(T).Name} — {string.Join(", ", incapable)}. " +
                "Nothing was removed, deliberately: removing only the capable members would leave the rest of " +
                "the blend holding the data you asked to remove, and report success. Remove those members " +
                "through their own stores, or compose an engine whose members can all serve this verb. " +
                "(A member the removal POLICY excludes is skipped instead of blocking the verb — eligibility is " +
                "IMemoryRemovalPolicy's question, capability is this interface's.)");

        return [.. mine.Cast<T>()];
    }

    private IMemoryEngine Owner(MemoryRef reference)
    {
        foreach (var member in _members)
            if (string.Equals(member.Name, reference.Engine, StringComparison.Ordinal))
                return member;

        if (ViewFor(reference) is not null)
            throw new NotSupportedException(
                $"'{reference.Engine}' is a read-only view of memory engine '{Name}': it can be recalled and expanded, never written, " +
                "linked, related, ended or confirmed through here.");

        throw new KeyNotFoundException(
            $"No member of memory engine '{Name}' is named '{reference.Engine}'. " +
            $"Members: {string.Join(", ", _members.Select(m => m.Name))}.");
    }
}
