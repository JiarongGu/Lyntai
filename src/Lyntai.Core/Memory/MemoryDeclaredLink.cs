namespace Lyntai.Memory;

/// <summary>A link a write declares to an existing entry (<see cref="MemoryWrite.Links"/>).</summary>
/// <param name="To">The entry linked to, in the write's own engine and task.</param>
/// <param name="Kind">The app's own edge kind, a verb from the write to <paramref name="To"/> (<c>reminds-of</c>); never one
/// <see cref="MemoryEdgeKinds.IsReserved"/> names.</param>
/// <param name="Symmetric">Whether the same kind is also written from <paramref name="To"/> back to the write.</param>
public readonly record struct MemoryDeclaredLink(MemoryRef To, string Kind, bool Symmetric = false);
