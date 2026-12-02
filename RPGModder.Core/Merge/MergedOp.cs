namespace RPGModder.Core.Merge;

/// <summary>
/// An op that survives composition. <c>Op</c> is the contribution of the mod whose id sorts first, and for a list
/// several mods edit, that mod's op holding the merged list (seam 11.5). <c>ModIds</c> lists every mod that
/// contributed, sorted (GR-C8).
/// </summary>
public sealed record MergedOp(
    ChangeOp Op,
    IReadOnlyList<string> ModIds);
