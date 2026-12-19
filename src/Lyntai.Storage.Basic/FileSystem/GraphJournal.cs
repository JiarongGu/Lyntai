using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Lyntai.Storage.FileSystem;

/// <summary>
/// One append-only JSONL file: a header line (<see cref="GraphLines.Header"/>), then records.
/// <para><b>What it will not read, it will not rewrite.</b> Bytes after the last newline are kept when they
/// parse and otherwise set aside in <c>&lt;file&gt;.torn</c> before they are cut; an unreadable line anywhere else
/// is skipped, logged, and blocks <see cref="Rewrite"/> until someone repairs or removes it
/// (<c>docs/DECISIONS.md</c> D171, D174).</para>
/// </summary>
internal sealed class GraphJournal(FileSystemRoot root, string path, int compactionFloor)
{
    /// <summary>The engine the header names, when it could be read.</summary>
    public string? Engine { get; private set; }

    /// <summary>The id high-water the header carries — ids are never reused.</summary>
    public long HighWater { get; private set; }

    /// <summary>Records in the file, header excluded — unreadable lines included, and a batch counted as the records it holds,
    /// as <see cref="Baseline"/> counts them.</summary>
    public int Lines { get; private set; }

    public int Unreadable { get; private set; }

    /// <summary>Live records at the last load or rewrite — what <see cref="NeedsCompaction"/> measures growth against.</summary>
    public int Baseline { get; set; }

    public bool NeedsCompaction => Lines > 2 * Baseline + compactionFloor;

    /// <summary>The schema the header names; 0 before a header is read or written.</summary>
    public long Schema { get; private set; }

    /// <summary>The last append failed and may have left its bytes in the file, whole or in part: its flush threw after they landed,
    /// and cutting them failed too. Only a <see cref="Rewrite"/> removes them.</summary>
    public bool Stray { get; private set; }

    // -1 when the length cannot be read, so a failure to look never passes for an unchanged file
    private long Size
    {
        get
        {
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
        }
    }

    /// <summary>Raises the header to <see cref="GraphLines.Schema"/>, keeping every other byte as it was. Called before a line the
    /// previous schema would misread is appended, so that schema's code refuses the file rather than misreading it.</summary>
    public void Raise(string engine, long highWater)
    {
        Stray = false;
        if (Schema >= GraphLines.Schema || !File.Exists(path)) return;
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0) return;   // an append writes a fresh header
        var stop = Array.IndexOf(bytes, (byte)'\n');
        var rest = stop >= 0 && IsHeader(bytes.AsSpan(0, stop)) ? bytes[(stop + 1)..] : bytes;
        (Engine, HighWater) = (Engine ?? engine, Math.Max(HighWater, highWater));
        root.Write(path, [.. Encoding.UTF8.GetBytes(GraphLines.Header(Engine, HighWater) + "\n"), .. rest]);
        Schema = GraphLines.Schema;
    }

    private static bool IsHeader(ReadOnlySpan<byte> line)
    {
        try
        {
            using var doc = JsonDocument.Parse(FileSystemRoot.Decode(line).TrimEnd('\r'));
            return GraphLines.Parse(doc.RootElement) is HeaderLine;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Reads every record line, handing each to <paramref name="read"/> with its raw text.</summary>
    /// <exception cref="InvalidDataException">A newer schema wrote this file.</exception>
    public void Load(Action<GraphLine, string> read)
    {
        FileSystemRoot.DeleteTemporary(path);
        if (!File.Exists(path)) return;
        var bytes = File.ReadAllBytes(path);
        var end = Array.LastIndexOf(bytes, (byte)'\n') + 1;
        if (end < bytes.Length) (bytes, end) = Mend(bytes, end);

        var first = true;
        for (var start = 0; start < end;)
        {
            var stop = Array.IndexOf(bytes, (byte)'\n', start);
            var span = bytes.AsSpan(start, stop - start);
            start = stop + 1;
            if (span.Trim((byte)'\r').IsEmpty) continue;
            try
            {
                var text = FileSystemRoot.Decode(span).TrimEnd('\r');
                using var doc = JsonDocument.Parse(text);
                var line = GraphLines.Parse(doc.RootElement);
                if (first && line is HeaderLine header)
                {
                    if (header.Schema > GraphLines.Schema)
                        throw new InvalidDataException(
                            $"{path} was written by schema {header.Schema}; this Lyntai reads up to {GraphLines.Schema}");
                    (Engine, HighWater, Schema) = (header.Engine, header.Ids, header.Schema);
                }
                else
                {
                    Lines += line is BatchLine batch ? batch.Lines.Count : 1;
                    read(line, text);
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or DecoderFallbackException)
            {
                Lines++;
                Unreadable++;
                root.Logger.LogWarning(ex, "skipping an unreadable line of {File}; the file is not rewritten while it remains", path);
            }
            first = false;
        }
    }

    /// <summary>Settles the bytes after the last newline — a crash's torn write, or a line a person typed without
    /// ending it. A tail that is blank or parses is completed with its newline and kept; any other is appended to
    /// <c>&lt;file&gt;.torn</c> byte for byte and only then cut, so no text is lost either way.</summary>
    private (byte[] Bytes, int End) Mend(byte[] bytes, int end)
    {
        var tail = bytes.AsSpan(end);
        if (Parses(tail))
        {
            root.Append(path, "\n"u8);
            return ([.. bytes, (byte)'\n'], bytes.Length + 1);
        }
        var torn = path + ".torn";
        root.Append(torn, [.. tail, (byte)'\n']);
        root.Logger.LogWarning("set {Bytes} unterminated byte(s) aside in {Torn} and cut them from {File}",
            tail.Length, torn, path);
        FileSystemRoot.Truncate(path, end);
        return (bytes, end);
    }

    private static bool Parses(ReadOnlySpan<byte> tail)
    {
        if (tail.Trim("\r\t "u8).IsEmpty) return true;
        try
        {
            using var doc = JsonDocument.Parse(FileSystemRoot.Decode(tail).TrimEnd('\r'));
            GraphLines.Parse(doc.RootElement);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or DecoderFallbackException)
        {
            return false;
        }
    }

    public void Append(IReadOnlyCollection<string> lines, string engine, long highWater)
    {
        if (lines.Count == 0) return;
        Stray = false;
        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            var size = Size;
            try { root.Append(path, Text(lines)); }
            catch
            {
                var after = Size;
                Stray = size < 0 || after < 0 || after != size;
                throw;
            }
        }
        else
        {
            root.Write(path, GraphLines.Header(engine, highWater) + "\n" + Text(lines));
            (Engine, HighWater, Schema) = (engine, highWater, GraphLines.Schema);
        }
        Lines += lines.Count;
    }

    /// <summary>Appends <paramref name="lines"/> as ONE line, read whole or not at all.</summary>
    public void AppendBatch(IReadOnlyCollection<string> lines, string engine, long highWater)
    {
        if (lines.Count == 0) return;
        Append([GraphLines.Batch(lines)], engine, highWater);
        Lines += lines.Count - 1;
    }

    /// <summary>Replaces the file with <paramref name="lines"/> atomically — false, leaving the file as it was,
    /// while it holds a line that could not be read or when the file system refuses the write. Never throws for
    /// either: a rewrite only shortens what the appends already made durable.</summary>
    public bool Rewrite(IReadOnlyCollection<string> lines, string engine, long highWater)
    {
        if (Unreadable > 0)
        {
            root.Logger.LogWarning("not rewriting {File}: {Count} line(s) in it could not be read — repair or remove them",
                path, Unreadable);
            Baseline = Lines; // try again only after it doubles once more, not on every append
            return false;
        }
        try
        {
            root.Write(path, GraphLines.Header(engine, highWater) + "\n" + Text(lines));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            root.Logger.LogWarning(ex, "could not rewrite {File}; it keeps its appended lines, and the rewrite is tried again later", path);
            Baseline = Lines;
            return false;
        }
        (Engine, HighWater, Schema, Lines, Baseline) = (engine, highWater, GraphLines.Schema, lines.Count, lines.Count);
        return true;
    }

    private static string Text(IEnumerable<string> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines) text.Append(line).Append('\n');
        return text.ToString();
    }
}
