namespace RPGModder.Core.Merge;

/// <summary>
/// One version of a list in a three-way merge: the items of one op variant and every mod that holds it. The sides of
/// one merge are given in profile order, which orders the inserts of an <c>OrderAmbiguous</c> gap (GR-T7).
/// </summary>
internal sealed record ListSide<T>(
    IReadOnlyList<T> Items,
    IReadOnlyList<string> ModIds);
