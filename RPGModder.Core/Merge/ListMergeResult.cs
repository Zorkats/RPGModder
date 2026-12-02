using Newtonsoft.Json.Linq;

namespace RPGModder.Core.Merge;

/// <summary>
/// The outcome of one list merge. <c>List</c> is the merged value; while the clash is unresolved its clashing runs
/// hold vanilla's version, and the caller does not apply it. <c>ClashMods</c> and <c>OrderMods</c> are the mods of
/// the clashing runs and of the ambiguous gaps, <c>Contributors</c> the mods whose changes are in <c>List</c>, all
/// sorted. The two fingerprints hash the versions of the runs and of the gaps (GR-X2).
/// </summary>
internal sealed record ListMergeResult(
    JArray List,
    IReadOnlyList<string> ClashMods,
    IReadOnlyList<string> OrderMods,
    IReadOnlyList<string> Contributors,
    string ClashFingerprint,
    string OrderFingerprint);
