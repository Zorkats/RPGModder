using Newtonsoft.Json.Linq;
using RPGModder.Core.Models;

namespace RPGModder.Core.Merge;

public static partial class Composer
{
    /// <summary>
    /// Guide 3.6: a command list or a Sequence list that two or more mods edit in different ways is merged with
    /// vanilla's (GR-T4, GR-T9), and stays one op whose value is the whole merged list (seam 11.5). Runs the mods
    /// changed in different ways are one <c>LogicClash</c> or <c>SequenceClash</c> for the list, and inserts of more
    /// than one mod at one gap one <c>OrderAmbiguous</c>. False leaves the cluster to the 2a path, where the list is
    /// one value: no vanilla list, a list that is not well formed (GR-T2), or a merge some choice would leave invalid
    /// (GR-T8).
    /// </summary>
    private static bool TryComposeList(
        List<OpGroup> cluster,
        BaseRoots bases,
        ILookup<string, Resolution> choices,
        Dictionary<string, int> priorities,
        List<MergedOp> ops,
        List<(Collision, CollisionOutcome)> collisions,
        List<OperationDiagnostic> diagnostics)
    {
        if (cluster.Count != 1 || cluster[0].Variants.Count < 2)
        {
            return false;
        }

        OpGroup group = cluster[0];
        ChangeKind kind = group.Variants[0].Op.Kind;
        if (kind is not (ChangeKind.EditCommands or ChangeKind.EditSequence) ||
            group.Variants.Any(variant => variant.Op.Kind != kind || variant.Op.Value is not JArray) ||
            group.Variants.SelectMany(variant => variant.ModIds).GroupBy(id => id, StringComparer.Ordinal).Any(ids => ids.Count() > 1) ||
            bases.ValueAt(group.Key, group.Path) is not JArray vanilla)
        {
            return false;
        }

        // Profile order: the side of the mod earliest in it first, as GR-T7 orders the inserts of one gap.
        List<Variant> variants = group.Variants
            .OrderBy(variant => variant.ModIds.Min(id => priorities[id]))
            .ThenBy(variant => variant.ModIds.Min(StringComparer.Ordinal), StringComparer.Ordinal)
            .ToList();
        Func<ListPolicy, ListMergeResult>? run = kind == ChangeKind.EditCommands
            ? CommandMerge(vanilla, variants)
            : SequenceMerge(vanilla, variants);
        if (run is null)
        {
            return false;
        }

        // Each choice is merged once: the check of every choice below holds the first pass and the final one.
        var results = new Dictionary<ListPolicy, ListMergeResult>();
        ListMergeResult Merge(ListPolicy policy)
        {
            if (!results.TryGetValue(policy, out ListMergeResult? result))
            {
                result = run(policy);
                results.Add(policy, result);
            }

            return result;
        }

        ListMergeResult found = Merge(ListPolicy.Unresolved);
        var decisions = new List<OperationDiagnostic>();
        (Collision Collision, CollisionOutcome Outcome)? clash = null;
        if (found.ClashMods.Count > 0)
        {
            CollisionKind clashKind = kind == ChangeKind.EditCommands ? CollisionKind.LogicClash : CollisionKind.SequenceClash;
            Collision collision = ListCollision(clashKind, group, found.ClashMods, found.ClashFingerprint);
            clash = (collision, Decide(collision, choices, decisions));
        }

        (Collision Collision, CollisionOutcome Outcome)? order = null;
        if (found.OrderMods.Count > 0)
        {
            Collision collision = ListCollision(CollisionKind.OrderAmbiguous, group, found.OrderMods, found.OrderFingerprint);
            order = (collision, Decide(collision, choices, decisions));
        }

        if (kind == ChangeKind.EditCommands && !Policies(found).All(policy => CommandTree.Validate(Merge(policy).List)))
        {
            return false;
        }

        diagnostics.AddRange(decisions);
        if (clash is not null)
        {
            collisions.Add(clash.Value);
        }

        if (order is not null)
        {
            collisions.Add(order.Value);
        }

        if (clash is { Outcome.Source: ResolutionSource.Unresolved })
        {
            // The clash is described by its collision and blocks the plan, so no op stands for the list.
            return true;
        }

        CollisionOutcome? clashOutcome = clash?.Outcome;
        CollisionOutcome? orderOutcome = order?.Outcome;
        var policy = new ListPolicy(
            clashOutcome?.Kind,
            clashOutcome?.Kind == ResolutionKind.PickMod ? clashOutcome.ModId : null,
            orderOutcome?.Kind == ResolutionKind.PickMod ? orderOutcome.ModId : null);
        ListMergeResult result = Merge(policy);
        if (JToken.DeepEquals(result.List, vanilla))
        {
            // Nothing of any mod is in the list: a clash kept as vanilla, or changes that undo each other.
            return true;
        }

        // Each side is every mod holding one list, so the variant of the first contributor sorts that mod first.
        Variant lead = variants.First(variant => variant.ModIds.Contains(result.Contributors[0], StringComparer.Ordinal));
        ops.Add(new MergedOp(lead.Op with { Value = result.List }, result.Contributors));
        return true;
    }

    private static Func<ListPolicy, ListMergeResult>? CommandMerge(JArray vanilla, List<Variant> variants)
    {
        IReadOnlyList<CommandNode>? vanillaNodes = CommandTree.Parse(vanilla);
        var sides = new List<ListSide<CommandNode>>();
        foreach (Variant variant in variants)
        {
            IReadOnlyList<CommandNode>? nodes = CommandTree.Parse((JArray)variant.Op.Value!);
            if (nodes is null)
            {
                return null;
            }

            sides.Add(new ListSide<CommandNode>(nodes, variant.ModIds.Order(StringComparer.Ordinal).ToList()));
        }

        return vanillaNodes is null ? null : policy => ListMerge.MergeCommands(vanillaNodes, sides, policy);
    }

    private static Func<ListPolicy, ListMergeResult> SequenceMerge(JArray vanilla, List<Variant> variants)
    {
        List<JToken> vanillaItems = vanilla.ToList();
        List<ListSide<JToken>> sides = variants
            .Select(variant => new ListSide<JToken>(((JArray)variant.Op.Value!).ToList(), variant.ModIds.Order(StringComparer.Ordinal).ToList()))
            .ToList();
        return policy => ListMerge.MergeSequence(vanillaItems, sides, policy);
    }

    /// <summary>GR-T8: every choice the player could make for the list's collisions, so each one gives a valid list.</summary>
    private static IEnumerable<ListPolicy> Policies(ListMergeResult found)
    {
        List<(ResolutionKind? Kind, string? Mod)> clashChoices = found.ClashMods.Count == 0
            ? [(null, null)]
            : [(ResolutionKind.PickVanilla, null), .. found.ClashMods.Select(mod => ((ResolutionKind?)ResolutionKind.PickMod, (string?)mod))];
        List<string?> firstChoices = [null, .. found.OrderMods];
        foreach ((ResolutionKind? kind, string? mod) in clashChoices)
        {
            foreach (string? first in firstChoices)
            {
                yield return new ListPolicy(kind, mod, first);
            }
        }
    }

    /// <summary>One collision for the list, its mods those of the runs or gaps it covers (seam 11.5).</summary>
    private static Collision ListCollision(CollisionKind kind, OpGroup group, IReadOnlyList<string> mods, string fingerprint)
    {
        return new Collision(
            CollisionId(kind, group.Key, group.Path, mods),
            kind,
            group.Key,
            group.Path,
            mods,
            IsBlocking(kind),
            AllowedFor(kind),
            fingerprint);
    }

    /// <summary>The vanilla roots of one plan, each file read once.</summary>
    private sealed class BaseRoots
    {
        private readonly BaseFileSet _files;
        private readonly Dictionary<string, JToken?> _roots = new(StringComparer.Ordinal);

        public BaseRoots(BaseFileSet files)
        {
            _files = files;
        }

        /// <summary>Vanilla's value at one place, or <c>null</c> when the file, the record or the path is not there.</summary>
        public JToken? ValueAt(RecordKey key, string path)
        {
            if (!_roots.TryGetValue(key.File, out JToken? root))
            {
                BaseFile? file = _files.Find(key.File);
                root = file is not null && ChangeSetBuilder.TryReadBase(file, out JToken? read, out _) ? read : null;
                _roots.Add(key.File, root);
            }

            JToken? current = root is null ? null : RecordOf(root, key);
            foreach (PathSegment segment in MergePath.Parse(path))
            {
                if (current is null)
                {
                    break;
                }

                current = segment.Name is not null
                    ? (current as JObject)?.Property(segment.Name, StringComparison.Ordinal)?.Value
                    : current is JArray array && segment.Index < array.Count ? array[segment.Index] : null;
            }

            return current;
        }

        private static JToken? RecordOf(JToken root, RecordKey key)
        {
            if (key.IsWholeFile)
            {
                return root;
            }

            JArray? records = null;
            if (RecordKey.TryGetIndex(key.Record, out int index))
            {
                records = root as JArray;
            }
            else if (RecordKey.TryGetEvent(key.Record, out index))
            {
                records = (root as JObject)?.Property(RpgDataSchema.EventsProperty, StringComparison.Ordinal)?.Value as JArray;
            }

            return records is not null && index < records.Count ? records[index] : null;
        }
    }
}
