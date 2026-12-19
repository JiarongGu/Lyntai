using System.Text;

namespace Lyntai.Memory;

/// <summary>How an engine's recall is rendered into a prompt.</summary>
public sealed record MemoryCompositionOptions
{
    /// <summary>Total characters the appended sections may use.</summary>
    public int Budget { get; init; } = 4000;

    /// <summary>Characters reserved for authoritative material and allocated BEFORE any associative
    /// content is admitted. Associative content then spends what remains of <see cref="Budget"/>.
    /// <para>A flat first-come budget lets a burst of loosely-relevant recall push a hard constraint out of
    /// the prompt entirely, with nothing reporting it — the prompt still looks full. That is the failure
    /// this reservation exists to prevent.</para>
    /// <para><b>It protects exact material from the BUDGET, never from your RETRIEVAL.</b> Only what the
    /// recall returned can be reserved, so a fact your selection already dropped is not rescued here — and
    /// the section still looks full. If your own retrieval ranks authoritative material against ordinary
    /// hits, offer the exact material to this renderer IN FULL and let the reserve do the bounding.</para>
    /// <para><b>CHARACTERS, and named for it</b>: <see cref="GraphMemoryOptions.AuthoritativeReserve"/>, reachable
    /// from the same <see cref="MemoryEngineBuilder"/> chain, reserves recall SLOTS, and "reserve 2" read as
    /// characters truncates every authoritative fact to nothing (<c>docs/DECISIONS.md</c> D66).</para></summary>
    public int AuthoritativeCharacters { get; init; } = 1000;

    /// <summary>Heading for exact material.</summary>
    public string AuthoritativeHeading { get; init; } = "## Known facts (authoritative)";

    /// <summary>Heading for recalled material.</summary>
    public string AssociativeHeading { get; init; } =
        "## Recalled context (associative — may be stale or partial)";
}

/// <summary>Renders an engine's recall into a prompt. Composing is something an engine DOES, so there is no
/// separate composer type — "several composers" is already "several engines".
/// <para>Two doors: <see cref="ComposeAsync"/> recalls and renders, <see cref="Render"/> renders material a
/// caller already has; <see cref="RenderWithManifest"/> is <see cref="Render"/> reporting what it left
/// out.</para></summary>
public static class MemoryComposition
{
    /// <summary>Append this engine's relevant material to <paramref name="basePrompt"/> as two labelled
    /// sections, authoritative first — so the model is told which material is exact rather than left to
    /// infer it.
    /// <para>Never throws except on the CALLER's cancellation or mistake (an unknown lens or ranking, an
    /// incoherent reading): a faulting engine yields the base prompt
    /// unchanged, and an engine whose own deadline fires is one of those.</para>
    /// <para>Recall your own way instead? <see cref="Render"/> is this method's second half with the engine
    /// taken out.</para></summary>
    /// <param name="engine">The engine to recall from.</param>
    /// <param name="basePrompt">The prompt to append to.</param>
    /// <param name="query">What to recall.</param>
    /// <param name="options">Budget and headings; null takes the defaults.</param>
    /// <param name="ct">Cancellation. The caller's is never swallowed; tested as
    /// <c>IsCancellationRequested</c>, so a component's own timeout is a fault rather than a cancel.</param>
    public static async Task<string> ComposeAsync(this IMemoryEngine engine, string basePrompt,
        MemoryQuery query, MemoryCompositionOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        var opts = options ?? new MemoryCompositionOptions();

        MemoryRecall recall;
        try
        {
            recall = await engine.RecallAsync(query, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        // a caller's mistake (an unknown lens or ranking, an incoherent reading) fails where it was made, as through a blend (D255)
        catch (Exception ex) when (!MemoryCallerMistake.Is(ex))
        {
            // recall is contractually fail-open, but a BYO engine that ignores that must not sink the prompt
            return basePrompt;
        }

        return Render(basePrompt, recall.Items, opts);
    }

    /// <summary>Append <paramref name="items"/> to <paramref name="basePrompt"/> as two labelled sections,
    /// authoritative first — the half of <see cref="ComposeAsync"/> that does not touch an engine.
    /// <para>Exposed because a consumer with its OWN retrieval (a fused semantic + keyword selection, say)
    /// wants this rendering and not a recall: reaching it through <see cref="ComposeAsync"/> forced an
    /// <see cref="IMemoryEngine"/> whose <c>RecallAsync</c> returned material the caller had already chosen —
    /// an engine written only to reach a formatter. The seam was always here; this is where it is cut.</para>
    /// <para>Grades are read off the items, so a caller supplying its own must set
    /// <see cref="MemoryItem.Grade"/>: everything not <see cref="MemoryGrade.Authoritative"/> renders as
    /// associative and MAY be truncated to its headline. Authoritative content is never truncated.</para>
    /// <para>Every item renders as exactly ONE line: content carrying newlines is flattened first, so
    /// recalled text cannot forge a heading and claim a grade. Line breaks become spaces; nothing else is
    /// dropped.</para>
    /// <para>An identical line renders once, authoritative first: a blend that fans one write out to several
    /// members returns it from each.</para>
    /// <para>Pure and total: it performs no I/O, throws only on a null argument, and returns
    /// <paramref name="basePrompt"/> unchanged when nothing fits.</para>
    /// <para><b>Both uses are first-class</b>, which is why an empty <paramref name="basePrompt"/> is not a
    /// degenerate case: pass a prompt to APPEND to it, or pass <c>""</c> to get the sections as a standalone
    /// BLOCK you place yourself. The blank line between prompt and sections is a separator, so with nothing
    /// to separate from it is not emitted — a block never arrives with leading newlines to strip.</para></summary>
    /// <param name="basePrompt">The prompt to append to, or <c>""</c> for a standalone block. Passed through
    /// verbatim, whitespace included, exactly as the no-content return does.</param>
    /// <param name="items">What to render, in the order they should appear within their section.</param>
    /// <param name="options">Budget and headings; null takes the defaults.</param>
    public static string Render(string basePrompt, IReadOnlyList<MemoryItem> items,
        MemoryCompositionOptions? options = null) =>
        RenderWithManifest(basePrompt, items, options).Text;

    /// <summary><see cref="Render"/>, plus a manifest of what became of each item — so material the budget
    /// or the de-duplication left out is data the caller can read rather than a silent absence.
    /// <para><see cref="MemoryCompositionResult.Text"/> is byte-identical to what <see cref="Render"/>
    /// returns for the same arguments, the in-band authoritative omission line included.</para></summary>
    /// <param name="basePrompt">As for <see cref="Render"/>.</param>
    /// <param name="items">As for <see cref="Render"/>; the manifest has one entry per item, in this order.</param>
    /// <param name="options">Budget and headings; null takes the defaults.</param>
    public static MemoryCompositionResult RenderWithManifest(string basePrompt, IReadOnlyList<MemoryItem> items,
        MemoryCompositionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var opts = options ?? new MemoryCompositionOptions();
        var entries = new MemoryCompositionEntry[items.Count];
        if (items.Count == 0) return new MemoryCompositionResult(basePrompt, entries);

        // indices rather than items, so each section's verdict lands on the caller's own position
        var exact = Enumerable.Range(0, items.Count)
            .Where(i => items[i].Grade == MemoryGrade.Authoritative).ToList();
        var recalled = Enumerable.Range(0, items.Count)
            .Where(i => items[i].Grade != MemoryGrade.Authoritative).ToList();

        // authoritative out of its own reserve FIRST, then associative from whatever of the total is left
        var rendered = new HashSet<string>(StringComparer.Ordinal);
        var (exactText, omitted) = Fill(exact, Math.Min(opts.AuthoritativeCharacters, opts.Budget), verbatim: true);
        var (recalledText, _) = Fill(recalled, Math.Max(0, opts.Budget - exactText.Length), verbatim: false);

        if (exactText.Length == 0 && recalledText.Length == 0) return new MemoryCompositionResult(basePrompt, entries);

        var sb = new StringBuilder(basePrompt);

        // The blank line SEPARATES the sections from the prompt above them, so with no prompt there is
        // nothing to separate from and a standalone block would arrive with two newlines the caller has to
        // strip. Both heading sites go through this: fixing one leaves the associative-only recall — the
        // common case — still leading with the separator.
        void Separate()
        {
            if (sb.Length > 0) sb.Append("\n\n");
        }

        if (exactText.Length > 0)
        {
            Separate();
            sb.Append(opts.AuthoritativeHeading).Append('\n').Append(exactText);
            if (omitted > 0)
                sb.Append("… ").Append(omitted).Append(" further authoritative facts omitted (budget)\n");
        }
        if (recalledText.Length > 0)
        {
            Separate();
            sb.Append(opts.AssociativeHeading).Append('\n').Append(recalledText);
        }

        return new MemoryCompositionResult(sb.ToString().TrimEnd(), entries);

        (string Text, int Omitted) Fill(List<int> indices, int budget, bool verbatim)
        {
            var sb = new StringBuilder();
            var omitted = 0;
            var section = verbatim ? MemoryGrade.Authoritative : MemoryGrade.Associative;
            foreach (var index in indices)
            {
                var item = items[index];
                // authoritative material is NEVER truncated: a headline reading "the build gate is
                // dev.mjs" when the content says "dev.mjs verify" is worse than having no memory at all.
                // Flattened either way — one memory is one bullet, so no recalled text can forge a heading
                // and claim a grade this renderer alone is entitled to state. Not a truncation: no
                // character is dropped, so the verbatim promise above survives it.
                // an item that says when it held says so on its line, whichever section it is in, so an ended fact is
                // never read as a current one; an untimed item gets nothing and renders exactly as before
                var text = MemoryLine.Flatten(verbatim ? item.Content ?? item.Headline : item.Headline)
                    + MemoryLine.ValidityNote(item.Validity) + MemoryLine.RelationNote(item.Relations);
                var line = $"- {text}\n";
                var outcome = MemoryCompositionOutcome.Rendered;
                // a duplicate is neither rendered nor counted as omitted — the model already has it
                if (rendered.Contains(line)) outcome = MemoryCompositionOutcome.Duplicate;
                // a cut, never a `break` — one oversized item must not hide every shorter one behind it,
                // and every skipped authoritative item has to be counted so the omission line is truthful
                else if (line.Length > budget) { omitted++; outcome = MemoryCompositionOutcome.CutByBudget; }
                else
                {
                    rendered.Add(line);
                    sb.Append(line);
                    budget -= line.Length;
                }
                entries[index] = new MemoryCompositionEntry(item, section, outcome, line.Length);
            }
            return (sb.ToString(), omitted);
        }
    }
}
