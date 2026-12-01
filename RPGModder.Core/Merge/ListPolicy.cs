namespace RPGModder.Core.Merge;

/// <summary>
/// The choices a list merge carries out (seam 11.5). <c>Clash</c> is <c>null</c> while the list's clash is
/// unresolved, <see cref="ResolutionKind.PickVanilla"/> to keep vanilla's version of every clashing run, or
/// <see cref="ResolutionKind.PickMod"/> to take <c>ClashMod</c>'s version of each. <c>FirstMod</c> puts that mod's
/// inserts first in every ambiguous gap; <c>null</c> keeps profile order.
/// </summary>
internal sealed record ListPolicy(
    ResolutionKind? Clash,
    string? ClashMod,
    string? FirstMod)
{
    public static ListPolicy Unresolved { get; } = new(null, null, null);
}
