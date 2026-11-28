namespace Lyntai.Memory;

/// <summary>How an item reached by traversal got there: <see cref="MemoryItem.Reach"/>, null on a direct hit. It reads with
/// the edge grammar — <see cref="From"/>, <see cref="Kind"/>, the item: "A precedes it".</summary>
/// <param name="Steps">How many edges the item is from <see cref="Origin"/>; at least 1. Where two paths reach it, the first
/// to arrive sets it, and a read walks level by level, so within one read that is the shorter.</param>
/// <param name="Origin">The direct hit the walk started from. In an expansion it is the expanded entry; a walk carries the
/// hit its seed came from across steps.</param>
/// <param name="From">The entry the last edge leaves, which is <see cref="Origin"/> when <see cref="Steps"/> is 1.</param>
/// <param name="Kind">The last edge's kind (<see cref="MemoryEdgeKinds"/>, or an app's own); <see cref="MemoryEdgeKinds.Untyped"/>
/// for a link written with none.</param>
/// <param name="EdgeWeight">The last edge's stored weight, before age decays it or a traversal policy weighs it.</param>
public sealed record MemoryReach(int Steps, MemoryRef Origin, MemoryRef From, string Kind, double EdgeWeight);
