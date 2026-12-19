using System.Collections.Immutable;

namespace Lyntai.Dreaming;

public enum DreamFeedback { Confirmed, Corrected, WrongAnswer }
public sealed record DreamIntuition(DreamChange Claim, DateTimeOffset? ConfirmedAt, DateTimeOffset? CorrectedAt);
public sealed record IntuitionScore(int Confirmed, int Corrected, int Open);
public sealed record DreamRebuild(string Key, ImmutableArray<string> Sources);

public sealed partial class DreamSnapshot
{
    /// <summary>One row per approved intuition in visible history. A later correction takes precedence
    /// over confirmation. Retaining the claim in another generation does not count it twice.</summary>
    public ImmutableArray<DreamIntuition> Intuitions
    {
        get
        {
            var rows = new List<DreamIntuition>();
            var index = new Dictionary<string, int>();
            foreach (var generation in History)
            foreach (var change in generation.Changes)
            {
                if (change.Revises is { } target && index.Remove(target, out var revised))
                    rows[revised] = rows[revised] with { CorrectedAt = generation.ProposedAt };
                if (change.Feedback == DreamFeedback.Confirmed && index.TryGetValue(change.Parents.Single(), out var held))
                    rows[held] = rows[held] with { ConfirmedAt = rows[held].ConfirmedAt ?? generation.ProposedAt };
                if (change.IntuitionAt.HasValue)
                {
                    index[change.Key] = rows.Count;
                    rows.Add(new(change, null, null));
                }
            }
            return [.. rows];
        }
    }

    /// <summary>Count outcomes through an inclusive instant, using only the history still available.</summary>
    public IntuitionScore Score(DateTimeOffset? through = null)
    {
        var at = through ?? DateTimeOffset.MaxValue;
        int confirmed = 0, corrected = 0, open = 0;
        foreach (var row in Intuitions)
        {
            if (row.Claim.IntuitionAt > at) continue;
            if (row.CorrectedAt <= at) corrected++;
            else if (row.ConfirmedAt <= at) confirmed++;
            else open++;
        }
        return new(confirmed, corrected, open);
    }

    /// <summary>Prepare a dated verdict on one active intuition. For a wrong answer name only the
    /// claim the answer relied on. Publish with DreamJournal.ApplyAsync after review.</summary>
    public DreamPlan Review(string key, DreamFeedback feedback, string note)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        if (!Enum.IsDefined(feedback)) throw new ArgumentOutOfRangeException(nameof(feedback));
        var claim = Active?.Outputs.SingleOrDefault(c => c.Key == key && c.IntuitionAt.HasValue)
            ?? throw new ArgumentException("Name an active intuition in this reading.", nameof(key));
        // Feedback publishes against today's fingerprints without consuming the next dream's evidence: every source
        // the head has not read as it is now, a new one or an edited one, stays unread.
        var deferred = Unread.ToImmutableArray();
        return new(this, new(Guid.NewGuid(), DateTimeOffset.UtcNow, Fingerprints, [Verdict(claim, feedback, note)], [])
        {
            Deferred = deferred, SkippedSources = deferred.Length,
        });
    }

    internal static DreamChange Verdict(DreamChange claim, DreamFeedback feedback, string note) =>
        new(feedback == DreamFeedback.Confirmed ? "confirmation" : "correction", note, feedback.ToString(), claim.Evidence)
        {
            Parents = [claim.Key],
            ParentDates = ImmutableDictionary<string, DateTimeOffset>.Empty.Add(claim.Key, claim.IntuitionAt!.Value),
            Revises = feedback == DreamFeedback.Confirmed ? null : claim.Key,
            Feedback = feedback,
        };
}
