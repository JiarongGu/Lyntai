using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>An expansion is one request record. The positional overloads build one, a task key bounds it, and a blend
/// forwards the whole record to the owner, so a field added to it reaches every door.</summary>
public class MemoryExpansionRequestTests
{
    private static GraphMemoryEngine Engine() =>
        new("graph", new InMemoryMemoryGraphStore(), new GraphMemoryOptions { Hops = 2 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
        });

    [Fact]
    public async Task The_old_overloads_expand_as_the_request_does()
    {
        var engine = Engine();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;
        await engine.LinkAsync(a, b, "reminds-of");

        var positional = await engine.ExpandAsync(a, 2, null, MemoryDetail.Full, MemoryValidityReading.History);
        var request = await engine.ExpandAsync(new MemoryExpansion(a)
        {
            Hops = 2, Detail = MemoryDetail.Full, Validity = MemoryValidityReading.History,
        });

        Assert.Equal(request.Items.Select(i => (i.Reference, i.Content)), positional.Items.Select(i => (i.Reference, i.Content)));
    }

    [Fact]
    public async Task An_engine_implementing_only_the_record_receives_the_positional_call_as_one()
    {
        var recording = new RecordingExpander("rec");
        var reference = new MemoryRef("rec", "1");

        await ((IExpandableMemory)recording).ExpandAsync(reference, 3, 40, MemoryDetail.Full, MemoryValidityReading.History);
        await ((IExpandableMemory)recording).ExpandAsync(reference);

        Assert.Equal(new MemoryExpansion(reference)
        {
            Hops = 3, CharBudget = 40, Detail = MemoryDetail.Full, Validity = MemoryValidityReading.History,
        }, recording.Seen[0]);
        Assert.Equal(new MemoryExpansion(reference), recording.Seen[1]);
    }

    [Fact]
    public async Task A_task_key_refuses_another_tasks_entry()
    {
        var engine = Engine();
        var theirs = (await engine.RememberAsync(new MemoryWrite("theirs", "s", "belongs to another task"))).Reference;

        var refused = await engine.ExpandAsync(new MemoryExpansion(theirs) { TaskKey = "mine" });
        var allowed = await engine.ExpandAsync(new MemoryExpansion(theirs) { TaskKey = "theirs" });
        var unbounded = await engine.ExpandAsync(new MemoryExpansion(theirs));

        Assert.Same(MemoryRecall.Empty, refused);
        Assert.Equal(theirs, Assert.Single(allowed.Items).Reference);
        Assert.Equal(theirs, Assert.Single(unbounded.Items).Reference);
    }

    [Fact]
    public async Task A_blend_forwards_the_whole_request_to_the_owner()
    {
        var recording = new RecordingExpander("rec");
        var blend = new CompositeMemoryEngine("blend", [recording]);
        var expansion = new MemoryExpansion(new MemoryRef("rec", "7"))
        {
            Hops = 2, CharBudget = 99, Detail = MemoryDetail.Matching, Validity = MemoryValidityReading.History,
            TaskKey = "t", Lens = "wander", Chosen = false,
        };

        await blend.ExpandAsync(expansion);

        Assert.Equal(expansion, Assert.Single(recording.Seen));
    }

    /// <summary>An expandable engine that implements only the record form and keeps what it was asked.</summary>
    private sealed class RecordingExpander(string name) : IMemoryEngine, IExpandableMemory
    {
        public List<MemoryExpansion> Seen { get; } = [];
        public string Name { get; } = name;
        public MemoryGrades Supported => MemoryGrades.Associative;
        public Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct = default) =>
            Task.FromResult(MemoryRecall.Empty);

        public Task<MemoryRecall> ExpandAsync(MemoryExpansion expansion, CancellationToken ct = default)
        {
            Seen.Add(expansion);
            return Task.FromResult(MemoryRecall.Empty);
        }
    }
}
