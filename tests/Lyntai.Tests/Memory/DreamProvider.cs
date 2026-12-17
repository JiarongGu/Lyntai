using System.Text.Json;
using Lyntai.Inference;
using Lyntai.Tests.Fakes;

namespace Lyntai.Tests.Memory;

// Journal tests script proposals. Grounding tests also script the independent verifier.
internal sealed class DreamProvider(string id) : IModelProvider
{
    private readonly FakeTextProvider _planner = new(id);
    public string Id => _planner.Id;
    public ProviderCapabilities Capabilities => _planner.Capabilities;
    internal Queue<TextResponse> Replies => _planner.Replies;
    internal List<TextRequest> Calls => _planner.Calls;
    internal Action? OnComplete { set => _planner.OnComplete = value; }
    internal FakeTextProvider Checker { get; } = new(id);
    internal FakeTextProvider Reviewer { get; } = new(id);

    public Task<TextResponse> CompleteAsync(TextRequest request, CancellationToken ct = default)
    {
        if (request.JsonSchema?.Contains("\"reviews\"") == true) return Reviewer.CompleteAsync(request, ct);
        if (request.JsonSchema?.Contains("\"checks\"") != true) return _planner.CompleteAsync(request, ct);
        if (Checker.Replies.Count == 0)
        {
            using var rows = JsonDocument.Parse(request.Messages.Last().Content!);
            var checks = rows.RootElement.EnumerateArray().Select(r => new
            {
                id = r.GetProperty("id"),
                contradicts = false,
                support = r.GetProperty("statements").EnumerateArray().Select(_ => new[] { 1 }),
                kept = Enumerable.Range(1, r.GetProperty("sources").GetArrayLength()),
            });
            Checker.Replies.Enqueue(new(JsonSerializer.Serialize(new { checks }), ProviderVerdict.Ok));
        }
        return Checker.CompleteAsync(request, ct);
    }
}
