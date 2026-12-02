using Newtonsoft.Json.Linq;
using RPGModder.Core.Merge;
using static RPGModder.Tests.Merge.CommandListKit;

namespace RPGModder.Tests.Merge;

/// <summary>
/// TST-6: the list merge laws over generated command trees and Sequence lists. Seeds are fixed, so a failure names
/// the seed that reproduces it. Every node carries an id of its own in its parameters, so an edit is addressed by
/// that id and the expected list is the edits applied to vanilla directly.
/// </summary>
public sealed class ListMergePropertyTests
{
    private const int Seeds = 500;

    [Fact]
    public void Commands_GeneratedTree_ParsesAndFlattensBack()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var tree = new Tree(new Random(seed));
            JArray list = tree.Flatten();

            IReadOnlyList<CommandNode>? nodes = CommandTree.Parse(list);

            Assert.True(nodes is not null, $"seed {seed}: {Text(list)}");
            Assert.True(JToken.DeepEquals(list, CommandTree.Flatten(nodes)), $"seed {seed}");
        }
    }

    [Fact]
    public void Commands_OneSideChanged_GivesThatSide()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var tree = new Tree(random);
            JArray vanilla = tree.Flatten();
            JArray changed = tree.Apply(tree.Edits(random, random.Next(1, 6))).Flatten();

            Assert.True(Text(changed) == Text(MergeCommands(vanilla, changed, vanilla).List), $"seed {seed}: first side");
            Assert.True(Text(changed) == Text(MergeCommands(vanilla, vanilla, changed).List), $"seed {seed}: second side");
            Assert.True(Text(changed) == Text(MergeCommands(vanilla, changed, changed).List), $"seed {seed}: both sides");
        }
    }

    [Fact]
    public void Commands_DisjointEdits_MergeToAllEditsApplied()
    {
        int shared = 0;
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var tree = new Tree(random);
            List<Edit> edits = tree.Edits(random, random.Next(2, 9));
            List<Edit>[] sides = [[], [], []];
            foreach (Edit edit in edits)
            {
                sides[random.Next(sides.Length)].Add(edit);
            }

            ListMergeResult result = MergeCommands(tree.Flatten(), sides.Select(side => tree.Apply(side).Flatten()).ToArray());

            Assert.True(result.ClashMods.Count == 0 && result.OrderMods.Count == 0, $"seed {seed}: clash or order");
            Assert.True(JToken.DeepEquals(tree.Apply(edits).Flatten(), result.List), $"seed {seed}: {Text(result.List)}");
            shared += result.Contributors.Count > 1 ? 1 : 0;
        }

        // The law says nothing when one side holds every edit, so most seeds must merge two or more.
        Assert.True(shared > Seeds / 2, $"only {shared} seeds merged edits of two sides");
    }

    [Fact]
    public void Commands_AnyEdits_GiveAValidListUnderEveryChoice()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var tree = new Tree(random);
            JArray vanilla = tree.Flatten();
            JArray[] sides = Enumerable.Range(0, random.Next(2, 4))
                .Select(_ => tree.Apply(tree.Edits(random, random.Next(1, 5), disjoint: false)).Flatten())
                .ToArray();

            ListMergeResult found = MergeCommands(vanilla, sides);
            List<ListPolicy> policies = [ListPolicy.Unresolved];
            policies.AddRange(found.ClashMods.Select(mod => new ListPolicy(ResolutionKind.PickMod, mod, null)));
            policies.AddRange(found.OrderMods.Select(mod => new ListPolicy(ResolutionKind.PickVanilla, null, mod)));
            foreach (ListPolicy policy in policies)
            {
                ListMergeResult result = MergeCommands(vanilla, policy, sides);

                Assert.True(CommandTree.Validate(result.List), $"seed {seed}, {policy}: {Text(result.List)}");
                Assert.True(found.ClashFingerprint == result.ClashFingerprint, $"seed {seed}, {policy}: clash fingerprint");
                Assert.True(found.OrderFingerprint == result.OrderFingerprint, $"seed {seed}, {policy}: order fingerprint");
            }
        }
    }

    [Fact]
    public void Sequence_OneSideChanged_GivesThatSide()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var list = new Sequence(random);
            JArray vanilla = list.Values();
            JArray changed = list.Apply(list.Edits(random, random.Next(1, 6))).Values();

            Assert.True(Text(changed) == Text(MergeSequence(vanilla, changed, vanilla).List), $"seed {seed}: one side");
            Assert.True(Text(changed) == Text(MergeSequence(vanilla, changed, changed).List), $"seed {seed}: both sides");
        }
    }

    [Fact]
    public void Sequence_DisjointEdits_MergeToAllEditsApplied()
    {
        int shared = 0;
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var list = new Sequence(random);
            List<Edit> edits = list.Edits(random, random.Next(2, 8));
            List<Edit>[] sides = [[], []];
            foreach (Edit edit in edits)
            {
                sides[random.Next(sides.Length)].Add(edit);
            }

            ListMergeResult result = MergeSequence(list.Values(), sides.Select(side => list.Apply(side).Values()).ToArray());

            Assert.True(result.ClashMods.Count == 0 && result.OrderMods.Count == 0, $"seed {seed}: clash or order");
            Assert.True(Text(list.Apply(edits).Values()) == Text(result.List), $"seed {seed}: {Text(result.List)}");
            shared += result.Contributors.Count > 1 ? 1 : 0;
        }

        Assert.True(shared > Seeds / 2, $"only {shared} seeds merged edits of two sides");
    }

    /// <summary>
    /// Safety: a merge never invents a copy. Under every choice, each command (with its indent) appears at most as
    /// often as in vanilla plus its copies in the nodes each side added. Heads repeat and sides move nodes, the cases a
    /// pairing by guess or a half-applied move would get wrong. A moved node is not added, so it must stay one copy;
    /// an edited node is added, as the side may also have put it somewhere else.
    /// </summary>
    [Fact]
    public void Commands_RepeatedHeadsAndMoves_NeverInventACopyUnderAnyChoice()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            List<JObject[]> nodes = Enumerable.Range(0, random.Next(0, 8)).Select(_ => PoolNode(random)).ToList();
            JArray vanilla = Commands(nodes);
            List<List<JObject[]>> changed = Enumerable.Range(0, random.Next(2, 4)).Select(_ => Changed(random, nodes, PoolNode)).ToList();
            JArray[] sides = changed.Select(Commands).ToArray();
            List<Dictionary<string, int>> added = changed
                .Select(side => Counts(new JArray(Added(nodes, side, node => string.Join('\n', node.Select(Text))).SelectMany(node => node))))
                .ToList();

            foreach ((ListPolicy policy, ListMergeResult result) in EveryChoice(MergeCommands(vanilla, sides), policy => MergeCommands(vanilla, policy, sides)))
            {
                Assert.True(CommandTree.Validate(result.List), $"seed {seed}, {policy}: {Text(result.List)}");
                Assert.True(NoInventedCopy(vanilla, added, result.List, out string line), $"seed {seed}, {policy}: {line} in {Text(result.List)}");
            }
        }
    }

    /// <summary>
    /// Safety with moves into, out of and between bodies. Lines are counted without their indent, so a moved node
    /// keeps its lines and a half-applied move shows as a copy too many. A side may add the own lines (head,
    /// continuations, markers, ends) of each node it added at any depth, not the lines the node holds: a node that
    /// holds a moved one changed, but did not add it.
    /// </summary>
    [Fact]
    public void Commands_NestedMoves_NeverInventACopyUnderAnyChoice()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            List<Pooled> nodes = Enumerable.Range(0, random.Next(0, 6)).Select(_ => Pooled.Generate(random, 0)).ToList();
            JArray vanilla = Pooled.Emit(nodes);
            JArray[] sides = Enumerable.Range(0, random.Next(2, 4)).Select(_ => Pooled.Emit(Pooled.Changed(random, nodes))).ToArray();
            List<Dictionary<string, int>> added = sides.Select(side => OwnLinesAdded(vanilla, side)).ToList();

            foreach ((ListPolicy policy, ListMergeResult result) in EveryChoice(MergeCommands(vanilla, sides), policy => MergeCommands(vanilla, policy, sides)))
            {
                Assert.True(CommandTree.Validate(result.List), $"seed {seed}, {policy}: {Text(result.List)}");
                Assert.True(
                    NoInventedCopy(Unindented(vanilla), added, Unindented(result.List), out string line),
                    $"seed {seed}, {policy}: {line} in {Text(result.List)}");
            }
        }
    }

    [Fact]
    public void Sequence_RepeatedValuesAndMoves_NeverInventACopyUnderAnyChoice()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            List<JToken> values = Enumerable.Range(0, random.Next(0, 8)).Select(_ => PoolValue(random)).ToList();
            var vanilla = new JArray(values);
            List<List<JToken>> changed = Enumerable.Range(0, random.Next(2, 4)).Select(_ => Changed(random, values, PoolValue)).ToList();
            JArray[] sides = changed.Select(side => new JArray(side)).ToArray();
            List<Dictionary<string, int>> added = changed.Select(side => Counts(new JArray(Added(values, side, Text)))).ToList();

            foreach ((ListPolicy policy, ListMergeResult result) in EveryChoice(MergeSequence(vanilla, sides), policy => MergeSequence(vanilla, policy, sides)))
            {
                Assert.True(NoInventedCopy(vanilla, added, result.List, out string value), $"seed {seed}, {policy}: {value} in {Text(result.List)}");
            }
        }
    }

    /// <summary>The open merge, then each choice its collisions offer.</summary>
    private static IEnumerable<(ListPolicy Policy, ListMergeResult Result)> EveryChoice(ListMergeResult found, Func<ListPolicy, ListMergeResult> merge)
    {
        yield return (ListPolicy.Unresolved, found);
        List<ListPolicy> policies = [new ListPolicy(ResolutionKind.PickVanilla, null, null)];
        policies.AddRange(found.ClashMods.Select(mod => new ListPolicy(ResolutionKind.PickMod, mod, null)));
        policies.AddRange(found.OrderMods.Select(mod => new ListPolicy(null, null, mod)));
        foreach (ListPolicy policy in policies)
        {
            yield return (policy, merge(policy));
        }
    }

    private static bool NoInventedCopy(JArray vanilla, List<Dictionary<string, int>> added, JArray merged, out string item)
    {
        Dictionary<string, int> before = Counts(vanilla);
        foreach ((string text, int count) in Counts(merged))
        {
            int allowed = before.GetValueOrDefault(text) + added.Sum(side => side.GetValueOrDefault(text));
            if (count > allowed)
            {
                item = text;
                return false;
            }
        }

        item = "";
        return true;
    }

    /// <summary>The items of <paramref name="side"/> left after taking out one equal item per vanilla item.</summary>
    private static List<T> Added<T>(List<T> vanilla, List<T> side, Func<T, string> key)
    {
        Dictionary<string, int> left = vanilla.GroupBy(key).ToDictionary(group => group.Key, group => group.Count());
        var added = new List<T>();
        foreach (T item in side)
        {
            if (left.GetValueOrDefault(key(item)) > 0)
            {
                left[key(item)]--;
            }
            else
            {
                added.Add(item);
            }
        }

        return added;
    }

    /// <summary>The own lines, without indents, of the nodes at any depth <paramref name="side"/> has more of than vanilla.</summary>
    private static Dictionary<string, int> OwnLinesAdded(JArray vanilla, JArray side)
    {
        // A body's end belongs to its block, as a marker does.
        static List<CommandNode> All(IReadOnlyList<CommandNode> body)
        {
            return body
                .Where(node => !CommandTree.IsEnd(node))
                .SelectMany(node => All(node.Branches.SelectMany(branch => branch.Body).ToList()).Prepend(node))
                .ToList();
        }

        static string Key(CommandNode node)
        {
            return Text(CommandTree.Flatten(node, 0));
        }

        List<CommandNode> added = Added(All(CommandTree.Parse(vanilla)!), All(CommandTree.Parse(side)!), Key);
        IEnumerable<JObject> own = added.SelectMany(node => new[] { node.Head }
            .Concat(node.Continuations)
            .Concat(node.Branches.Select(branch => branch.Marker).OfType<JObject>())
            .Concat(node.Branches.SelectMany(branch => branch.Body).Where(CommandTree.IsEnd).Select(end => end.Head))
            .Concat(node.End is null ? [] : [node.End]));
        return Counts(Unindented(new JArray(own)));
    }

    private static JArray Unindented(JArray list)
    {
        return new JArray(list.Select(command =>
        {
            var copy = (JObject)command.DeepClone();
            copy.Remove("indent");
            return copy;
        }));
    }

    private static Dictionary<string, int> Counts(JArray list)
    {
        return list.GroupBy(Text).ToDictionary(group => group.Key, group => group.Count());
    }

    /// <summary>A copy of <paramref name="items"/> with one to four deletes, inserts, replaces or moves.</summary>
    private static List<T> Changed<T>(Random random, List<T> items, Func<Random, T> pool)
    {
        var changed = new List<T>(items);
        for (int count = random.Next(1, 5); count > 0; count--)
        {
            int kind = random.Next(4);
            if (kind == 0 || changed.Count == 0)
            {
                changed.Insert(random.Next(changed.Count + 1), pool(random));
                continue;
            }

            int at = random.Next(changed.Count);
            T item = changed[at];
            changed.RemoveAt(at);
            if (kind == 2)
            {
                changed.Insert(at, pool(random));
            }
            else if (kind == 3)
            {
                changed.Insert(random.Next(changed.Count + 1), item);
            }
        }

        return changed;
    }

    /// <summary>A node from a pool small enough that heads and whole nodes repeat: waits, Show Text, and If.</summary>
    private static JObject[] PoolNode(Random random)
    {
        return random.Next(3) switch
        {
            0 => [Wait(0, random.Next(1, 4))],
            1 => [Cmd(101, 0, "", 0), Cmd(401, 0, random.Next(2) == 0 ? "x" : "y")],
            _ => [Cmd(111, 0, 0, 1, 0), .. Enumerable.Range(0, random.Next(0, 3)).Select(_ => Wait(1, random.Next(1, 4))), End(1), Cmd(412, 0)]
        };
    }

    private static JToken PoolValue(Random random)
    {
        return new JValue(random.Next(1, 4));
    }

    private static JArray Commands(List<JObject[]> nodes)
    {
        return List([.. nodes.SelectMany(node => node), End(0)]);
    }

    private static ListMergeResult MergeCommands(JArray vanilla, params JArray[] sides)
    {
        return MergeCommands(vanilla, ListPolicy.Unresolved, sides);
    }

    private static ListMergeResult MergeCommands(JArray vanilla, ListPolicy policy, params JArray[] sides)
    {
        return ListMerge.MergeCommands(
            CommandTree.Parse(vanilla)!,
            sides.Select((side, index) => new ListSide<CommandNode>(CommandTree.Parse(side)!, ["m" + index])).ToList(),
            policy);
    }

    private static ListMergeResult MergeSequence(JArray vanilla, params JArray[] sides)
    {
        return MergeSequence(vanilla, ListPolicy.Unresolved, sides);
    }

    private static ListMergeResult MergeSequence(JArray vanilla, ListPolicy policy, params JArray[] sides)
    {
        return ListMerge.MergeSequence(
            vanilla.ToList(),
            sides.Select((side, index) => new ListSide<JToken>(side.ToList(), ["m" + index])).ToList(),
            policy);
    }

    private enum EditKind
    {
        Insert,
        Delete,
        Replace,
        Lines,
        Marker
    }

    /// <summary>One change addressed by the id of its node: an insert goes right before that node.</summary>
    private sealed record Edit(EditKind Kind, int Target, int Fresh, Node? Inserted = null, int Part = 0);

    /// <summary>A command or Sequence item with the id it is addressed by; ids also tell the generated values apart.</summary>
    private sealed class Node
    {
        public required int Id { get; init; }

        public required int Code { get; init; }

        public bool IsEnd => Code == 0;

        public JArray Parameters { get; set; } = new();

        public List<JObject> Lines { get; init; } = new();

        public List<(JObject? Marker, List<Node> Body)> Branches { get; init; } = new();

        public JObject? EndMarker { get; init; }

        public Node Clone()
        {
            return new Node
            {
                Id = Id,
                Code = Code,
                Parameters = (JArray)Parameters.DeepClone(),
                Lines = Lines.Select(line => (JObject)line.DeepClone()).ToList(),
                Branches = Branches.Select(branch => ((JObject?)branch.Marker?.DeepClone(), branch.Body.Select(node => node.Clone()).ToList())).ToList(),
                EndMarker = (JObject?)EndMarker?.DeepClone()
            };
        }

        public void Emit(int depth, JArray list)
        {
            list.Add(new JObject { ["code"] = Code, ["indent"] = depth, ["parameters"] = Parameters.DeepClone() });
            foreach (JObject line in Lines)
            {
                list.Add(At(line, depth));
            }

            foreach ((JObject? marker, List<Node> body) in Branches)
            {
                if (marker is not null)
                {
                    list.Add(At(marker, depth));
                }

                foreach (Node node in body)
                {
                    node.Emit(depth + 1, list);
                }
            }

            if (EndMarker is not null)
            {
                list.Add(At(EndMarker, depth));
            }
        }

        private static JObject At(JObject command, int depth)
        {
            var copy = (JObject)command.DeepClone();
            copy["indent"] = depth;
            return copy;
        }
    }

    /// <summary>A generated command list: every head and every line carries an id no other command has.</summary>
    private sealed class Tree
    {
        private const int MaxDepth = 3;

        private readonly List<Node> _root;
        private int _next = 1;

        public Tree(Random random)
        {
            _root = Body(random, 0);
        }

        private Tree(List<Node> root, int next)
        {
            _root = root;
            _next = next;
        }

        public JArray Flatten()
        {
            var list = new JArray();
            foreach (Node node in _root)
            {
                node.Emit(0, list);
            }

            return list;
        }

        /// <summary>
        /// Random edits. Disjoint ones never meet: at most one insert before a node, one delete or replace of a
        /// node with nothing else at or under it, and one change to a node's lines or to each of its markers.
        /// </summary>
        public List<Edit> Edits(Random random, int count, bool disjoint = true)
        {
            List<(Node Node, List<int> Ancestors)> all = Walk(_root, []).ToList();
            var edits = new List<Edit>();
            var gaps = new Gaps(Bodies(_root));
            var removed = new HashSet<int>();
            var touched = new HashSet<int>();
            var parts = new HashSet<(int, int)>();
            for (int attempt = 0; attempt < count * 10 && edits.Count < count; attempt++)
            {
                (Node node, List<int> ancestors) = all[random.Next(all.Count)];
                EditKind kind = (EditKind)random.Next(5);
                if (disjoint && ancestors.Any(removed.Contains))
                {
                    continue;
                }

                Edit? edit = kind switch
                {
                    EditKind.Insert when !disjoint || gaps.TryInsert(node.Id) => new Edit(kind, node.Id, 0, Generate(random, 2)),
                    EditKind.Delete or EditKind.Replace when !node.IsEnd && (!disjoint || (!touched.Contains(node.Id) && gaps.TryCut(node.Id))) =>
                        new Edit(kind, node.Id, _next++),
                    EditKind.Lines when node.Lines.Count > 0 && (!disjoint || (!removed.Contains(node.Id) && parts.Add((node.Id, -1)))) =>
                        new Edit(kind, node.Id, _next++, Part: random.Next(node.Lines.Count)),
                    EditKind.Marker when node.Branches.Any(branch => branch.Marker is not null) =>
                        MarkerEdit(random, node, disjoint, removed, parts),
                    _ => null
                };
                if (edit is null)
                {
                    continue;
                }

                // A removed node takes what is under it, so nothing may be edited there after it either.
                touched.Add(node.Id);
                touched.UnionWith(ancestors);
                if (edit.Kind is EditKind.Delete or EditKind.Replace)
                {
                    removed.Add(node.Id);
                    foreach ((Node under, _) in all.Where(item => item.Ancestors.Contains(node.Id)))
                    {
                        removed.Add(under.Id);
                    }
                }

                edits.Add(edit);
            }

            return edits;
        }

        private Edit? MarkerEdit(Random random, Node node, bool disjoint, HashSet<int> removed, HashSet<(int, int)> parts)
        {
            List<int> marked = Enumerable.Range(0, node.Branches.Count).Where(index => node.Branches[index].Marker is not null).ToList();
            int branch = marked[random.Next(marked.Count)];
            return !disjoint || (!removed.Contains(node.Id) && parts.Add((node.Id, branch))) ? new Edit(EditKind.Marker, node.Id, _next++, Part: branch) : null;
        }

        /// <summary>A copy with the edits applied: inserts first, each before its node, then the rest.</summary>
        public Tree Apply(IEnumerable<Edit> edits)
        {
            var copy = new Tree(_root.Select(node => node.Clone()).ToList(), _next);
            List<Edit> list = edits.ToList();
            foreach (Edit edit in list.Where(item => item.Kind == EditKind.Insert))
            {
                (List<Node> body, int index) = copy.Find(edit.Target);
                body.Insert(index, edit.Inserted!.Clone());
            }

            foreach (Edit edit in list.Where(item => item.Kind != EditKind.Insert))
            {
                if (!copy.TryFind(edit.Target, out List<Node>? body, out int index))
                {
                    // Only when edits may meet: the node went with a removed one.
                    continue;
                }

                Node node = body[index];
                switch (edit.Kind)
                {
                    case EditKind.Delete:
                        body.RemoveAt(index);
                        break;
                    case EditKind.Replace:
                        node.Parameters = new JArray(edit.Fresh);
                        break;
                    case EditKind.Lines:
                        node.Lines[Math.Min(edit.Part, node.Lines.Count - 1)]["parameters"] = new JArray(edit.Fresh);
                        break;
                    case EditKind.Marker:
                        node.Branches[edit.Part].Marker!["parameters"] = new JArray(edit.Fresh);
                        break;
                }
            }

            return copy;
        }

        private (List<Node> Body, int Index) Find(int id)
        {
            return TryFind(id, out List<Node>? body, out int index) ? (body, index) : throw new InvalidOperationException($"No node {id}.");
        }

        private bool TryFind(int id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<Node>? body, out int index)
        {
            var pending = new Stack<List<Node>>();
            pending.Push(_root);
            while (pending.Count > 0)
            {
                List<Node> current = pending.Pop();
                index = current.FindIndex(node => node.Id == id);
                if (index >= 0)
                {
                    body = current;
                    return true;
                }

                foreach (Node node in current)
                {
                    foreach ((_, List<Node> inner) in node.Branches)
                    {
                        pending.Push(inner);
                    }
                }
            }

            body = null;
            index = -1;
            return false;
        }

        private static IEnumerable<List<Node>> Bodies(List<Node> body)
        {
            yield return body;
            foreach (Node node in body)
            {
                foreach ((_, List<Node> branch) in node.Branches)
                {
                    foreach (List<Node> inner in Bodies(branch))
                    {
                        yield return inner;
                    }
                }
            }
        }

        private static IEnumerable<(Node Node, List<int> Ancestors)> Walk(List<Node> body, List<int> ancestors)
        {
            foreach (Node node in body)
            {
                yield return (node, ancestors);
                List<int> inner = [.. ancestors, node.Id];
                foreach ((_, List<Node> branch) in node.Branches)
                {
                    foreach ((Node Node, List<int> Ancestors) item in Walk(branch, inner))
                    {
                        yield return item;
                    }
                }
            }
        }

        private List<Node> Body(Random random, int depth)
        {
            var body = new List<Node>();
            int count = random.Next(0, depth == 0 ? 7 : 4);
            for (int index = 0; index < count; index++)
            {
                body.Add(Generate(random, depth));
            }

            body.Add(new Node { Id = _next++, Code = 0 });
            return body;
        }

        /// <summary>One command with its lines and bodies, of a shape guide 3.6 lists or an unknown code with a body.</summary>
        private Node Generate(Random random, int depth)
        {
            int id = _next++;
            int shape = random.Next(depth >= MaxDepth ? 2 : 7);
            return shape switch
            {
                0 => new Node { Id = id, Code = 230, Parameters = new JArray(id) },
                1 => new Node
                {
                    Id = id,
                    Code = 101,
                    Parameters = new JArray("", id),
                    Lines = Enumerable.Range(0, random.Next(0, 3)).Select(_ => Cmd(401, 0, "line " + _next++)).ToList()
                },
                2 => new Node
                {
                    Id = id,
                    Code = 111,
                    Parameters = new JArray(id),
                    Branches = random.Next(2) == 0
                        ? [(null, Body(random, depth + 1))]
                        : [(null, Body(random, depth + 1)), (Cmd(411, 0), Body(random, depth + 1))],
                    EndMarker = Cmd(412, 0)
                },
                3 => new Node { Id = id, Code = 112, Parameters = new JArray(id), Branches = [(null, Body(random, depth + 1))], EndMarker = Cmd(413, 0) },
                4 => new Node
                {
                    Id = id,
                    Code = 102,
                    Parameters = new JArray(id),
                    Branches = Enumerable.Range(0, random.Next(1, 4)).Select(choice => ((JObject?)Cmd(402, 0, choice, "choice " + _next++), Body(random, depth + 1))).ToList(),
                    EndMarker = Cmd(404, 0)
                },
                5 when random.Next(2) == 0 => new Node { Id = id, Code = 301, Parameters = new JArray(id) },
                5 => new Node
                {
                    Id = id,
                    Code = 301,
                    Parameters = new JArray(id),
                    Branches = [(Cmd(601, 0), Body(random, depth + 1)), (Cmd(602, 0), Body(random, depth + 1))],
                    EndMarker = Cmd(604, 0)
                },
                _ => new Node { Id = id, Code = 999, Parameters = new JArray(id), Branches = [(null, Body(random, depth + 1))] }
            };
        }
    }

    /// <summary>
    /// The inserts and cuts disjoint edits may hold: one insert before a node, one delete or replace of it, and never
    /// an insert between two cut neighbors. A side that cuts both makes one run of them and the insert falls inside it,
    /// which is a clash by design (GR-T6), whatever sides the edits go to.
    /// </summary>
    private sealed class Gaps
    {
        private readonly Dictionary<int, int> _before = new();
        private readonly Dictionary<int, int> _after = new();
        private readonly HashSet<int> _inserted = new();
        private readonly HashSet<int> _cut = new();

        public Gaps(IEnumerable<List<Node>> bodies)
        {
            foreach (List<Node> body in bodies)
            {
                for (int index = 1; index < body.Count; index++)
                {
                    _before[body[index].Id] = body[index - 1].Id;
                    _after[body[index - 1].Id] = body[index].Id;
                }
            }
        }

        public bool TryInsert(int id)
        {
            return !Between(id) && _inserted.Add(id);
        }

        public bool TryCut(int id)
        {
            if (_cut.Contains(id))
            {
                return false;
            }

            _cut.Add(id);
            if ((_inserted.Contains(id) && Between(id)) || (_after.TryGetValue(id, out int next) && _inserted.Contains(next) && Between(next)))
            {
                _cut.Remove(id);
                return false;
            }

            return true;
        }

        /// <summary>The gap before <paramref name="id"/> lies between two cut nodes.</summary>
        private bool Between(int id)
        {
            return _cut.Contains(id) && _before.TryGetValue(id, out int previous) && _cut.Contains(previous);
        }
    }

    /// <summary>A command from a pool small enough that nodes repeat: a wait, a Show Text, or an If with one or two bodies.</summary>
    private sealed class Pooled
    {
        private const int MaxDepth = 2;

        public required JObject[] Lines { get; init; }

        public List<List<Pooled>> Bodies { get; init; } = [];

        public static Pooled Generate(Random random, int depth)
        {
            int kind = random.Next(depth >= MaxDepth ? 2 : 4);
            return kind switch
            {
                0 => new Pooled { Lines = [Wait(0, random.Next(1, 4))] },
                1 => new Pooled { Lines = [Cmd(101, 0, "", 0), Cmd(401, 0, random.Next(2) == 0 ? "x" : "y")] },
                _ => new Pooled
                {
                    Lines = [Cmd(111, 0, 0, 1, 0)],
                    Bodies = Enumerable.Range(0, kind - 1)
                        .Select(_ => Enumerable.Range(0, random.Next(0, 3)).Select(_ => Generate(random, depth + 1)).ToList())
                        .ToList()
                }
            };
        }

        public static JArray Emit(List<Pooled> nodes)
        {
            var list = new JArray();
            foreach (Pooled node in nodes)
            {
                node.Emit(0, list);
            }

            list.Add(End(0));
            return list;
        }

        /// <summary>A copy with one to four inserts, deletes, replaces or moves, each in a body at any depth.</summary>
        public static List<Pooled> Changed(Random random, List<Pooled> nodes)
        {
            List<Pooled> root = nodes.Select(node => node.Clone()).ToList();
            for (int count = random.Next(1, 5); count > 0; count--)
            {
                List<List<Pooled>> bodies = AllBodies(root).ToList();
                List<Pooled> from = bodies[random.Next(bodies.Count)];
                int kind = random.Next(4);
                if (kind == 0 || from.Count == 0)
                {
                    from.Insert(random.Next(from.Count + 1), Generate(random, 1));
                    continue;
                }

                int at = random.Next(from.Count);
                Pooled item = from[at];
                from.RemoveAt(at);
                if (kind == 2)
                {
                    from.Insert(at, Generate(random, 1));
                }
                else if (kind == 3)
                {
                    // The node is out of the tree, so it never lands in its own body.
                    List<List<Pooled>> left = AllBodies(root).ToList();
                    List<Pooled> to = left[random.Next(left.Count)];
                    to.Insert(random.Next(to.Count + 1), item);
                }
            }

            return root;
        }

        private static IEnumerable<List<Pooled>> AllBodies(List<Pooled> body)
        {
            yield return body;
            foreach (List<Pooled> inner in body.SelectMany(node => node.Bodies).SelectMany(AllBodies))
            {
                yield return inner;
            }
        }

        private Pooled Clone()
        {
            return new Pooled { Lines = Lines, Bodies = Bodies.Select(body => body.Select(node => node.Clone()).ToList()).ToList() };
        }

        private void Emit(int depth, JArray list)
        {
            foreach (JObject line in Lines)
            {
                var copy = (JObject)line.DeepClone();
                copy["indent"] = depth;
                list.Add(copy);
            }

            for (int index = 0; index < Bodies.Count; index++)
            {
                if (index == 1)
                {
                    list.Add(Cmd(411, depth));
                }

                foreach (Pooled node in Bodies[index])
                {
                    node.Emit(depth + 1, list);
                }

                list.Add(End(depth + 1));
            }

            if (Bodies.Count > 0)
            {
                list.Add(Cmd(412, depth));
            }
        }
    }

    /// <summary>A generated Sequence list of distinct values, with a last node every append is addressed by.</summary>
    private sealed class Sequence
    {
        private readonly List<Node> _items;
        private int _next;

        public Sequence(Random random)
        {
            int count = random.Next(0, 8);
            _items = Enumerable.Range(0, count).Select(index => Item(index)).Append(new Node { Id = -1, Code = 0 }).ToList();
            _next = count;
        }

        private Sequence(List<Node> items, int next)
        {
            _items = items;
            _next = next;
        }

        public JArray Values()
        {
            return new JArray(_items.Where(item => !item.IsEnd).Select(item => item.Parameters[0]));
        }

        public List<Edit> Edits(Random random, int count)
        {
            var edits = new List<Edit>();
            var gaps = new Gaps([_items]);
            for (int attempt = 0; attempt < count * 10 && edits.Count < count; attempt++)
            {
                Node item = _items[random.Next(_items.Count)];
                if (random.Next(3) == 0 && gaps.TryInsert(item.Id))
                {
                    edits.Add(new Edit(EditKind.Insert, item.Id, 0, Item(_next++)));
                }
                else if (!item.IsEnd && gaps.TryCut(item.Id))
                {
                    edits.Add(new Edit(random.Next(2) == 0 ? EditKind.Delete : EditKind.Replace, item.Id, _next++));
                }
            }

            return edits;
        }

        public Sequence Apply(IEnumerable<Edit> edits)
        {
            var copy = new Sequence(_items.Select(item => item.Clone()).ToList(), _next);
            List<Edit> list = edits.ToList();
            foreach (Edit edit in list.Where(item => item.Kind == EditKind.Insert))
            {
                copy._items.Insert(copy._items.FindIndex(item => item.Id == edit.Target), edit.Inserted!.Clone());
            }

            foreach (Edit edit in list.Where(item => item.Kind != EditKind.Insert))
            {
                int index = copy._items.FindIndex(item => item.Id == edit.Target);
                if (edit.Kind == EditKind.Delete)
                {
                    copy._items.RemoveAt(index);
                }
                else
                {
                    copy._items[index].Parameters = new JArray(new JObject { ["code"] = 21, ["value"] = edit.Fresh });
                }
            }

            return copy;
        }

        private static Node Item(int id)
        {
            return new Node { Id = id, Code = 1, Parameters = new JArray(new JObject { ["code"] = 11, ["dataId"] = id }) };
        }
    }
}
