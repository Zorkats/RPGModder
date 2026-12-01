using Newtonsoft.Json.Linq;

namespace RPGModder.Core.Merge;

/// <summary>
/// The three-way merge of one list (guide 3.6): a command list as a tree (GR-T3 to GR-T7) and a Sequence list by
/// its elements (GR-T9). Each side is compared with vanilla on its own by a longest common subsequence, and every
/// side's changes are then laid on vanilla's items in one pass (GR-T4), never folded pair by pair.
/// </summary>
/// <remarks>
/// A change is a hunk: a run of vanilla's items one side replaces, possibly with nothing, or a gap it inserts into.
/// Hunks of two sides overlap when they share a vanilla item, when an insert falls strictly inside the other's run,
/// or when both insert at one gap. An insert at the edge of another side's run does not overlap it and goes on its
/// own side of the run. Overlapping hunks form one unit, in vanilla order.
/// </remarks>
internal static class ListMerge
{
    /// <summary>
    /// The cells of the comparison table one alignment may use. Past it the items between the common start and end
    /// are one change: the alignment only gets coarser, which can add a clash, never a wrong merge.
    /// </summary>
    internal const long MaxCells = 4_000_000;

    internal static ListMergeResult MergeCommands(
        IReadOnlyList<CommandNode> vanilla,
        IReadOnlyList<ListSide<CommandNode>> sides,
        ListPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(vanilla);
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(policy);

        var context = new Context(policy);
        List<CommandNode> merged = new Merger<CommandNode>(new CommandRules(context), context).Merge(vanilla, sides);
        return context.Result(CommandTree.Flatten(merged));
    }

    internal static ListMergeResult MergeSequence(
        IReadOnlyList<JToken> vanilla,
        IReadOnlyList<ListSide<JToken>> sides,
        ListPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(vanilla);
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(policy);

        var context = new Context(policy);
        List<JToken> merged = new Merger<JToken>(new ElementRules(context), context).Merge(vanilla, sides);
        return context.Result(new JArray(merged.Select(item => item.DeepClone())));
    }

    /// <summary>
    /// The pairs of one longest common subsequence of <paramref name="left"/> and <paramref name="right"/> within the
    /// given ranges, as absolute indexes in order. On a tie the left item is the one left out.
    /// </summary>
    internal static List<(int Left, int Right)> CommonPairs(int[] left, int leftStart, int leftEnd, int[] right, int rightStart, int rightEnd)
    {
        var pairs = new List<(int Left, int Right)>();
        while (leftStart < leftEnd && rightStart < rightEnd && left[leftStart] == right[rightStart])
        {
            pairs.Add((leftStart, rightStart));
            leftStart++;
            rightStart++;
        }

        var tail = new List<(int Left, int Right)>();
        while (leftEnd > leftStart && rightEnd > rightStart && left[leftEnd - 1] == right[rightEnd - 1])
        {
            leftEnd--;
            rightEnd--;
            tail.Add((leftEnd, rightEnd));
        }

        int rows = leftEnd - leftStart;
        int columns = rightEnd - rightStart;
        if (rows > 0 && columns > 0 && (long)(rows + 1) * (columns + 1) <= MaxCells)
        {
            // suffix[i, j] is the length for left[leftStart + i ..] and right[rightStart + j ..].
            var suffix = new int[rows + 1, columns + 1];
            for (int i = rows - 1; i >= 0; i--)
            {
                for (int j = columns - 1; j >= 0; j--)
                {
                    suffix[i, j] = left[leftStart + i] == right[rightStart + j]
                        ? suffix[i + 1, j + 1] + 1
                        : Math.Max(suffix[i + 1, j], suffix[i, j + 1]);
                }
            }

            int row = 0;
            int column = 0;
            while (row < rows && column < columns)
            {
                if (left[leftStart + row] == right[rightStart + column])
                {
                    pairs.Add((leftStart + row, rightStart + column));
                    row++;
                    column++;
                }
                else if (suffix[row + 1, column] >= suffix[row, column + 1])
                {
                    row++;
                }
                else
                {
                    column++;
                }
            }
        }

        tail.Reverse();
        pairs.AddRange(tail);
        return pairs;
    }

    /// <summary>A copy whose object properties are in ordinal order at every depth, so equal values print alike.</summary>
    private static JToken Sorted(JToken token)
    {
        return token switch
        {
            JObject item => new JObject(item.Properties()
                .OrderBy(property => property.Name, StringComparer.Ordinal)
                .Select(property => new JProperty(property.Name, Sorted(property.Value)))),
            JArray list => new JArray(list.Select(Sorted)),
            _ => token.DeepClone()
        };
    }

    /// <summary>What one list merge gathers on its way, through every nested body.</summary>
    private sealed class Context
    {
        private readonly Dictionary<string, int> _keys = new(StringComparer.Ordinal);

        public Context(ListPolicy policy)
        {
            Policy = policy;
        }

        public ListPolicy Policy { get; }

        public SortedSet<string> ClashMods { get; } = new(StringComparer.Ordinal);

        public SortedSet<string> OrderMods { get; } = new(StringComparer.Ordinal);

        public SortedSet<string> Contributors { get; } = new(StringComparer.Ordinal);

        public JArray ClashPrint { get; } = new();

        public JArray OrderPrint { get; } = new();

        /// <summary>
        /// Deep equality as a small number (GR-T3), so items compare as numbers. Property order does not count, as
        /// for <see cref="JToken.DeepEquals(JToken, JToken)"/>, which groups the variants of one place.
        /// </summary>
        public int KeyOf(JToken token)
        {
            string text = MergeJson.Write(Sorted(token));
            if (!_keys.TryGetValue(text, out int key))
            {
                key = _keys.Count;
                _keys.Add(text, key);
            }

            return key;
        }

        public ListMergeResult Result(JArray list)
        {
            return new ListMergeResult(
                list,
                ClashMods.ToList(),
                OrderMods.ToList(),
                Contributors.ToList(),
                MergeJson.Sha256Hex(MergeJson.Write(ClashPrint)),
                MergeJson.Sha256Hex(MergeJson.Write(OrderPrint)));
        }
    }

    /// <summary>How the items of one kind of list compare, print and, for commands, merge inside.</summary>
    private abstract class Rules<T>
    {
        protected Rules(Context context)
        {
            Context = context;
        }

        protected Context Context { get; }

        /// <summary>Deep equality as a number (GR-T3).</summary>
        public abstract int Key(T item);

        /// <summary>Whether two items with one head can be merged inside, so a changed item is paired by its head.</summary>
        public virtual bool HasHeads => false;

        /// <summary>The head as a number; only asked when <see cref="HasHeads"/> is true.</summary>
        public virtual int Head(T item)
        {
            throw new NotSupportedException();
        }

        public abstract JArray Print(IEnumerable<T> items);

        /// <summary>
        /// The key of the item and, for a command, of every node in its bodies but the ends, each with its depth below
        /// <paramref name="depth"/>.
        /// </summary>
        public virtual IEnumerable<(int Key, int Depth)> Nested(T item, int depth)
        {
            yield return (Key(item), depth);
        }

        /// <summary>
        /// The keys of the items, nested ones too, that <paramref name="side"/> holds fewer times at some depth than
        /// <paramref name="vanilla"/>, and those it holds more times. A node moved to another depth is in both, so a
        /// copy put deeper never hides one taken away.
        /// </summary>
        public (HashSet<int> Removed, HashSet<int> Added) Change(IEnumerable<T> vanilla, IEnumerable<T> side)
        {
            var change = new Dictionary<(int Key, int Depth), int>();
            foreach ((int Key, int Depth) item in vanilla.SelectMany(item => Nested(item, 0)))
            {
                change[item] = change.GetValueOrDefault(item) - 1;
            }

            foreach ((int Key, int Depth) item in side.SelectMany(item => Nested(item, 0)))
            {
                change[item] = change.GetValueOrDefault(item) + 1;
            }

            return (
                change.Where(entry => entry.Value < 0).Select(entry => entry.Key.Key).ToHashSet(),
                change.Where(entry => entry.Value > 0).Select(entry => entry.Key.Key).ToHashSet());
        }

        /// <summary>
        /// GR-T6: merges the changes every side made inside one vanilla item whose head it kept. False when the
        /// changes clash at the item itself, before anything below it was merged.
        /// </summary>
        public virtual bool TryMergeInside(T vanilla, IReadOnlyList<(ListSide<T> Side, T Item)> sides, out T merged)
        {
            merged = vanilla;
            return false;
        }
    }

    private sealed class ElementRules : Rules<JToken>
    {
        public ElementRules(Context context)
            : base(context)
        {
        }

        public override int Key(JToken item)
        {
            return Context.KeyOf(item);
        }

        public override JArray Print(IEnumerable<JToken> items)
        {
            return new JArray(items.Select(Sorted));
        }
    }

    private sealed class CommandRules : Rules<CommandNode>
    {
        private const int Missing = -1;

        private readonly Dictionary<CommandNode, int> _nodeKeys = new(ReferenceEqualityComparer.Instance);

        public CommandRules(Context context)
            : base(context)
        {
        }

        public override int Key(CommandNode item)
        {
            if (!_nodeKeys.TryGetValue(item, out int key))
            {
                key = Context.KeyOf(CommandTree.Flatten(item, 0));
                _nodeKeys.Add(item, key);
            }

            return key;
        }

        public override bool HasHeads => true;

        public override int Head(CommandNode item)
        {
            return Context.KeyOf(item.Head);
        }

        /// <summary>A key is the node at depth 0, so a node keeps its key at any depth and a move between bodies shows.</summary>
        public override IEnumerable<(int Key, int Depth)> Nested(CommandNode item, int depth)
        {
            yield return (Key(item), depth);
            foreach (CommandNode node in item.Branches.SelectMany(branch => branch.Body).Where(node => !CommandTree.IsEnd(node)))
            {
                foreach ((int Key, int Depth) inner in Nested(node, depth + 1))
                {
                    yield return inner;
                }
            }
        }

        public override JArray Print(IEnumerable<CommandNode> items)
        {
            return new JArray(CommandTree.Flatten(items.ToList()).Select(Sorted));
        }

        public override bool TryMergeInside(
            CommandNode vanilla,
            IReadOnlyList<(ListSide<CommandNode> Side, CommandNode Item)> sides,
            out CommandNode merged)
        {
            merged = vanilla;

            // A side that reshaped the branches, or moved a node from one of them into another, changed the whole node,
            // and the continuations are one value (GR-T6).
            if (!sides.All(side => SameShape(vanilla, side.Item)) ||
                sides.Any(side => MovedAcross(vanilla, side.Item)) ||
                !TryPick(Lines(vanilla), sides.Select(side => Lines(side.Item)).ToList(), out int lines))
            {
                return false;
            }

            var markers = new List<int>();
            for (int index = 0; index < vanilla.Branches.Count; index++)
            {
                int branch = index;
                if (!TryPick(Single(vanilla.Branches[branch].Marker), sides.Select(side => Single(side.Item.Branches[branch].Marker)).ToList(), out int marker))
                {
                    return false;
                }

                markers.Add(marker);
            }

            if (!TryPick(Single(vanilla.End), sides.Select(side => Single(side.Item.End)).ToList(), out int end))
            {
                return false;
            }

            // Nothing clashes at the node itself, so its parts are taken and its bodies merged.
            IReadOnlyList<JObject> continuations = Taken(lines, sides, vanilla, item => item.Continuations, Lines);
            var branches = new List<CommandBranch>();
            for (int index = 0; index < vanilla.Branches.Count; index++)
            {
                int branch = index;
                JObject? marker = Taken(markers[branch], sides, vanilla, item => item.Branches[branch].Marker, item => Single(item.Branches[branch].Marker));
                List<ListSide<CommandNode>> bodies = sides
                    .Select(side => new ListSide<CommandNode>(side.Item.Branches[branch].Body, side.Side.ModIds))
                    .ToList();
                List<CommandNode> body = new Merger<CommandNode>(this, Context).Merge(vanilla.Branches[branch].Body, bodies);
                branches.Add(new CommandBranch(marker, body));
            }

            JObject? endMarker = Taken(end, sides, vanilla, item => item.End, item => Single(item.End));
            merged = new CommandNode(vanilla.Head, continuations, branches, endMarker);
            return true;
        }

        /// <summary>
        /// The side whose value of one part is taken, or <see cref="Missing"/> when no side changed it. False when
        /// two sides changed it in different ways.
        /// </summary>
        private static bool TryPick(int vanilla, List<int> values, out int winner)
        {
            winner = Missing;
            for (int index = 0; index < values.Count; index++)
            {
                if (values[index] == vanilla)
                {
                    continue;
                }

                if (winner != Missing && values[winner] != values[index])
                {
                    return false;
                }

                if (winner == Missing)
                {
                    winner = index;
                }
            }

            return true;
        }

        private TPart Taken<TPart>(
            int winner,
            IReadOnlyList<(ListSide<CommandNode> Side, CommandNode Item)> sides,
            CommandNode vanilla,
            Func<CommandNode, TPart> part,
            Func<CommandNode, int> key)
        {
            if (winner == Missing)
            {
                return part(vanilla);
            }

            Contribute(winner, sides, key);
            return part(sides[winner].Item);
        }

        /// <summary>Every side that holds the winning value contributed it.</summary>
        private void Contribute(int winner, IReadOnlyList<(ListSide<CommandNode> Side, CommandNode Item)> sides, Func<CommandNode, int> key)
        {
            if (winner == Missing)
            {
                return;
            }

            int value = key(sides[winner].Item);
            foreach ((ListSide<CommandNode> side, CommandNode item) in sides)
            {
                if (key(item) == value)
                {
                    Context.Contributors.UnionWith(side.ModIds);
                }
            }
        }

        private static bool SameShape(CommandNode vanilla, CommandNode side)
        {
            if (side.Branches.Count != vanilla.Branches.Count || (side.End is null) != (vanilla.End is null))
            {
                return false;
            }

            for (int index = 0; index < vanilla.Branches.Count; index++)
            {
                if (!JToken.DeepEquals(MarkerCode(vanilla.Branches[index].Marker), MarkerCode(side.Branches[index].Marker)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A node, at any depth, the side removed from one branch and added to another. Asked of one shape only.</summary>
        private bool MovedAcross(CommandNode vanilla, CommandNode side)
        {
            List<(HashSet<int> Removed, HashSet<int> Added)> changes = Enumerable.Range(0, vanilla.Branches.Count)
                .Select(index => Change(vanilla.Branches[index].Body, side.Branches[index].Body))
                .ToList();
            for (int from = 0; from < changes.Count; from++)
            {
                for (int to = 0; to < changes.Count; to++)
                {
                    if (from != to && changes[from].Removed.Overlaps(changes[to].Added))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static JToken? MarkerCode(JObject? marker)
        {
            return marker?.Property("code", StringComparison.Ordinal)?.Value;
        }

        private int Lines(CommandNode node)
        {
            return Context.KeyOf(new JArray(node.Continuations));
        }

        private int Single(JObject? command)
        {
            return command is null ? Missing : Context.KeyOf(command);
        }
    }

    /// <summary>A run of vanilla items one side replaces, or a gap it inserts into when <c>Start</c> equals <c>End</c>.</summary>
    private readonly record struct Hunk(int Side, int Start, int End, int SideStart, int SideEnd, bool Inside);

    private sealed record Unit(List<Hunk> Hunks, int Start, int End);

    private sealed class Merger<T>
    {
        private readonly Rules<T> _rules;
        private readonly Context _context;

        public Merger(Rules<T> rules, Context context)
        {
            _rules = rules;
            _context = context;
        }

        public List<T> Merge(IReadOnlyList<T> vanilla, IReadOnlyList<ListSide<T>> sides)
        {
            int[] vanillaKeys = vanilla.Select(_rules.Key).ToArray();
            int[]? vanillaHeads = Heads(vanilla);
            var hunks = new List<Hunk>();
            for (int side = 0; side < sides.Count; side++)
            {
                hunks.AddRange(Diff(side, vanilla, vanillaKeys, vanillaHeads, sides[side].Items));
            }

            var merged = new List<T>();
            int position = 0;
            foreach (Unit unit in Units(hunks))
            {
                for (; position < unit.Start; position++)
                {
                    merged.Add(vanilla[position]);
                }

                merged.AddRange(Resolve(unit, vanilla, sides));
                position = unit.End;
            }

            for (; position < vanilla.Count; position++)
            {
                merged.Add(vanilla[position]);
            }

            return merged;
        }

        private int[]? Heads(IReadOnlyList<T> items)
        {
            return _rules.HasHeads ? items.Select(_rules.Head).ToArray() : null;
        }

        /// <summary>
        /// One side's hunks. Within each run the common subsequence left unmatched, items with one head are paired
        /// again, so a changed node is a change of its own and not part of a larger run (GR-T3).
        /// </summary>
        private List<Hunk> Diff(int side, IReadOnlyList<T> vanilla, int[] vanillaKeys, int[]? vanillaHeads, IReadOnlyList<T> items)
        {
            int[] keys = items.Select(_rules.Key).ToArray();
            int[]? heads = Heads(items);
            var hunks = new List<Hunk>();
            int vanillaAt = 0;
            int sideAt = 0;
            foreach ((int left, int right) in CommonPairs(vanillaKeys, 0, vanillaKeys.Length, keys, 0, keys.Length).Append((vanillaKeys.Length, keys.Length)))
            {
                if (left > vanillaAt || right > sideAt)
                {
                    Region(side, vanillaAt, left, sideAt, right, vanillaHeads, heads, hunks);
                }

                vanillaAt = left + 1;
                sideAt = right + 1;
            }

            return JoinMoves(hunks, vanilla, items);
        }

        private static void Region(int side, int start, int end, int sideStart, int sideEnd, int[]? vanillaHeads, int[]? heads, List<Hunk> hunks)
        {
            if (vanillaHeads is null || heads is null)
            {
                hunks.Add(new Hunk(side, start, end, sideStart, sideEnd, false));
                return;
            }

            // A head pairs a changed node only when it names one node of the run on each side. Two nodes of one head,
            // as two Show Text with one face, would be paired by a guess, so such a run stays one change.
            var counts = new Dictionary<int, (int Vanilla, int Side)>();
            for (int index = start; index < end; index++)
            {
                (int Vanilla, int Side) count = counts.GetValueOrDefault(vanillaHeads[index]);
                counts[vanillaHeads[index]] = (count.Vanilla + 1, count.Side);
            }

            for (int index = sideStart; index < sideEnd; index++)
            {
                (int Vanilla, int Side) count = counts.GetValueOrDefault(heads[index]);
                counts[heads[index]] = (count.Vanilla, count.Side + 1);
            }

            // A repeated head becomes a negative number of its own, odd for vanilla and even for the side, so it pairs nothing.
            int[] left = Enumerable.Range(start, end - start)
                .Select(index => Pairable(counts[vanillaHeads[index]]) ? vanillaHeads[index] : -1 - (2 * index))
                .ToArray();
            int[] right = Enumerable.Range(sideStart, sideEnd - sideStart)
                .Select(index => Pairable(counts[heads[index]]) ? heads[index] : -2 - (2 * index))
                .ToArray();

            int vanillaAt = start;
            int sideAt = sideStart;
            foreach ((int pairLeft, int pairRight) in CommonPairs(left, 0, left.Length, right, 0, right.Length))
            {
                int at = start + pairLeft;
                int sideOf = sideStart + pairRight;
                if (at > vanillaAt || sideOf > sideAt)
                {
                    hunks.Add(new Hunk(side, vanillaAt, at, sideAt, sideOf, false));
                }

                hunks.Add(new Hunk(side, at, at + 1, sideOf, sideOf + 1, true));
                vanillaAt = at + 1;
                sideAt = sideOf + 1;
            }

            if (end > vanillaAt || sideEnd > sideAt)
            {
                hunks.Add(new Hunk(side, vanillaAt, end, sideAt, sideEnd, false));
            }
        }

        private static bool Pairable((int Vanilla, int Side) count)
        {
            return count.Vanilla <= 1 && count.Side <= 1;
        }

        /// <summary>
        /// A side that removes an item and puts an equal one elsewhere moved it. Every hunk from the one place to the
        /// other becomes one run, so the move clashes with what another side did in between, and never half applies.
        /// A node changed in place into a copy of one the side removed counts too: its head paired it, but it moved. So
        /// does a node moved into or out of another one's body, at any depth: the run reaches the node that holds it.
        /// </summary>
        private List<Hunk> JoinMoves(List<Hunk> hunks, IReadOnlyList<T> vanilla, IReadOnlyList<T> items)
        {
            var removed = new Dictionary<int, (int First, int Last)>();
            var added = new Dictionary<int, (int First, int Last)>();
            for (int index = 0; index < hunks.Count; index++)
            {
                Hunk hunk = hunks[index];
                (HashSet<int> gone, HashSet<int> put) = _rules.Change(Slice(vanilla, hunk.Start, hunk.End), Slice(items, hunk.SideStart, hunk.SideEnd));
                foreach (int key in gone)
                {
                    removed[key] = Widen(removed, key, index);
                }

                foreach (int key in put)
                {
                    added[key] = Widen(added, key, index);
                }
            }

            List<(int First, int Last)> spans = removed
                .Where(entry => added.ContainsKey(entry.Key))
                .Select(entry => (First: Math.Min(entry.Value.First, added[entry.Key].First), Last: Math.Max(entry.Value.Last, added[entry.Key].Last)))
                .Where(span => span.First < span.Last)
                .OrderBy(span => span.First)
                .ToList();
            if (spans.Count == 0)
            {
                return hunks;
            }

            var joined = new List<Hunk>();
            int next = 0;
            int spanAt = 0;
            while (next < hunks.Count)
            {
                if (spanAt < spans.Count && spans[spanAt].First == next)
                {
                    int last = spans[spanAt].Last;
                    for (spanAt++; spanAt < spans.Count && spans[spanAt].First <= last; spanAt++)
                    {
                        last = Math.Max(last, spans[spanAt].Last);
                    }

                    joined.Add(hunks[next] with { End = hunks[last].End, SideEnd = hunks[last].SideEnd, Inside = false });
                    next = last + 1;
                }
                else
                {
                    joined.Add(hunks[next++]);
                }
            }

            return joined;
        }

        private static (int First, int Last) Widen(Dictionary<int, (int First, int Last)> places, int key, int index)
        {
            return places.TryGetValue(key, out (int First, int Last) place) ? (Math.Min(place.First, index), Math.Max(place.Last, index)) : (index, index);
        }

        /// <summary>The hunks joined by overlap, as units in vanilla order; an insert unit comes before a run that starts at its gap.</summary>
        private static List<Unit> Units(List<Hunk> hunks)
        {
            List<int> order = Enumerable.Range(0, hunks.Count)
                .OrderBy(index => hunks[index].Start)
                .ThenBy(index => hunks[index].End)
                .ThenBy(index => hunks[index].Side)
                .ToList();
            int[] parent = Enumerable.Range(0, hunks.Count).ToArray();

            int Find(int index)
            {
                while (parent[index] != index)
                {
                    parent[index] = parent[parent[index]];
                    index = parent[index];
                }

                return index;
            }

            for (int first = 0; first < order.Count; first++)
            {
                Hunk left = hunks[order[first]];
                for (int second = first + 1; second < order.Count && hunks[order[second]].Start <= left.End; second++)
                {
                    Hunk right = hunks[order[second]];
                    if (left.Side != right.Side && Overlap(left, right))
                    {
                        parent[Find(order[second])] = Find(order[first]);
                    }
                }
            }

            return order
                .GroupBy(Find)
                .Select(group => group.Select(index => hunks[index]).ToList())
                .Select(members => new Unit(members, members.Min(hunk => hunk.Start), members.Max(hunk => hunk.End)))
                .OrderBy(unit => unit.Start)
                .ThenBy(unit => unit.End)
                .ToList();
        }

        private static bool Overlap(Hunk left, Hunk right)
        {
            bool leftGap = left.Start == left.End;
            bool rightGap = right.Start == right.End;
            if (leftGap && rightGap)
            {
                return left.Start == right.Start;
            }

            if (leftGap)
            {
                return right.Start < left.Start && left.Start < right.End;
            }

            if (rightGap)
            {
                return left.Start < right.Start && right.Start < left.End;
            }

            return left.Start < right.End && right.Start < left.End;
        }

        private List<T> Resolve(Unit unit, IReadOnlyList<T> vanilla, IReadOnlyList<ListSide<T>> sides)
        {
            List<Version> versions = Versions(unit, vanilla, sides);
            if (unit.Start == unit.End)
            {
                versions = Folded(versions);
            }

            if (versions.Count == 1)
            {
                // GR-T5: one side changed this run, or several changed it the same way.
                Contribute(versions[0], sides);
                return versions[0].Items;
            }

            if (unit.Start == unit.End)
            {
                return Ordered(versions, sides);
            }

            if (unit.Hunks.All(hunk => hunk.Inside && hunk.Start == unit.Start) &&
                _rules.TryMergeInside(vanilla[unit.Start], unit.Hunks.Select(hunk => (sides[hunk.Side], sides[hunk.Side].Items[hunk.SideStart])).ToList(), out T merged))
            {
                return [merged];
            }

            return Clash(unit, vanilla, versions, sides);
        }

        /// <summary>
        /// Inserts at one gap that another side's inserts there hold in order: that side's longer run is taken once,
        /// with the mods of both, so a shared part is never doubled.
        /// </summary>
        private static List<Version> Folded(List<Version> versions)
        {
            List<Version> longest = versions
                .Where(version => !versions.Any(other => other != version && Within(version.Keys, other.Keys)))
                .ToList();
            foreach (Version version in versions.Except(longest))
            {
                foreach (Version holder in longest.Where(item => Within(version.Keys, item.Keys)))
                {
                    holder.Sides.AddRange(version.Sides);
                }
            }

            return longest;
        }

        /// <summary>Whether <paramref name="part"/> is a subsequence of <paramref name="whole"/>.</summary>
        private static bool Within(int[] part, int[] whole)
        {
            int at = 0;
            foreach (int key in whole)
            {
                if (at < part.Length && part[at] == key)
                {
                    at++;
                }
            }

            return at == part.Length;
        }

        /// <summary>GR-T7: inserts at one gap, distinct ones in profile order, or the chosen mod's first.</summary>
        private List<T> Ordered(List<Version> versions, IReadOnlyList<ListSide<T>> sides)
        {
            string? first = _context.Policy.FirstMod;
            var print = new JArray();
            var items = new List<T>();
            foreach (Version version in versions
                         .OrderBy(item => first is not null && item.Sides.Any(side => sides[side].ModIds.Contains(first, StringComparer.Ordinal)) ? 0 : 1)
                         .ThenBy(item => item.Sides.Min()))
            {
                Contribute(version, sides);
                _context.OrderMods.UnionWith(Mods(version, sides));
                items.AddRange(version.Items);
            }

            foreach (Version version in ByMods(versions, sides))
            {
                print.Add(new JArray(new JArray(Mods(version, sides).ToArray<object>()), _rules.Print(version.Items)));
            }

            _context.OrderPrint.Add(print);
            return items;
        }

        /// <summary>GR-T6: a run the sides changed in different ways. The policy picks one version of it.</summary>
        private List<T> Clash(Unit unit, IReadOnlyList<T> vanilla, List<Version> versions, IReadOnlyList<ListSide<T>> sides)
        {
            List<T> original = Slice(vanilla, unit.Start, unit.End);
            var print = new JArray(_rules.Print(original));
            foreach (Version version in ByMods(versions, sides))
            {
                _context.ClashMods.UnionWith(Mods(version, sides));
                print.Add(new JArray(new JArray(Mods(version, sides).ToArray<object>()), _rules.Print(version.Items)));
            }

            _context.ClashPrint.Add(print);

            string? mod = _context.Policy.Clash == ResolutionKind.PickMod ? _context.Policy.ClashMod : null;
            Version? picked = mod is null
                ? null
                : versions.FirstOrDefault(version => version.Sides.Any(side => sides[side].ModIds.Contains(mod, StringComparer.Ordinal)));
            if (picked is null)
            {
                // Vanilla's run: the choice, a mod that left this run alone, or a placeholder while unresolved.
                return original;
            }

            Contribute(picked, sides);
            return picked.Items;
        }

        /// <summary>Each involved side's version of the unit's run, equal ones as one, in side order.</summary>
        private List<Version> Versions(Unit unit, IReadOnlyList<T> vanilla, IReadOnlyList<ListSide<T>> sides)
        {
            var versions = new List<Version>();
            foreach (IGrouping<int, Hunk> side in unit.Hunks.GroupBy(hunk => hunk.Side).OrderBy(group => group.Key))
            {
                var items = new List<T>();
                int position = unit.Start;
                foreach (Hunk hunk in side.OrderBy(item => item.Start).ThenBy(item => item.End))
                {
                    items.AddRange(Slice(vanilla, position, hunk.Start));
                    items.AddRange(Slice(sides[side.Key].Items, hunk.SideStart, hunk.SideEnd));
                    position = hunk.End;
                }

                items.AddRange(Slice(vanilla, position, unit.End));
                int[] keys = items.Select(_rules.Key).ToArray();
                Version? same = versions.FirstOrDefault(version => version.Keys.SequenceEqual(keys));
                if (same is null)
                {
                    versions.Add(new Version(items, keys, [side.Key]));
                }
                else
                {
                    same.Sides.Add(side.Key);
                }
            }

            return versions;
        }

        private void Contribute(Version version, IReadOnlyList<ListSide<T>> sides)
        {
            _context.Contributors.UnionWith(Mods(version, sides));
        }

        private static IEnumerable<string> Mods(Version version, IReadOnlyList<ListSide<T>> sides)
        {
            return version.Sides.SelectMany(side => sides[side].ModIds).Distinct().Order(StringComparer.Ordinal);
        }

        /// <summary>The versions by their mods, for a fingerprint that a change of profile order keeps (GR-X2).</summary>
        private static IEnumerable<Version> ByMods(List<Version> versions, IReadOnlyList<ListSide<T>> sides)
        {
            return versions.OrderBy(version => string.Join('\n', Mods(version, sides)), StringComparer.Ordinal);
        }

        private static List<TItem> Slice<TItem>(IReadOnlyList<TItem> items, int start, int end)
        {
            var slice = new List<TItem>(Math.Max(0, end - start));
            for (int index = start; index < end; index++)
            {
                slice.Add(items[index]);
            }

            return slice;
        }

        private sealed record Version(List<T> Items, int[] Keys, List<int> Sides);
    }
}
