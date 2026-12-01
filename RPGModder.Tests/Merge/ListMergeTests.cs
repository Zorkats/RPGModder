using Newtonsoft.Json.Linq;
using RPGModder.Core.Merge;
using static RPGModder.Tests.Merge.CommandListKit;

namespace RPGModder.Tests.Merge;

public sealed class ListMergeTests
{
    /// <summary>Merges command lists, side <c>i</c> held by mod <c>m{i}</c>, given in profile order.</summary>
    private static ListMergeResult Commands(JArray vanilla, ListPolicy policy, params JArray[] sides)
    {
        return ListMerge.MergeCommands(
            CommandTree.Parse(vanilla)!,
            sides.Select((side, index) => new ListSide<CommandNode>(CommandTree.Parse(side)!, ["m" + index])).ToList(),
            policy);
    }

    private static ListMergeResult Sequence(JArray vanilla, ListPolicy policy, params JArray[] sides)
    {
        return ListMerge.MergeSequence(
            vanilla.ToList(),
            sides.Select((side, index) => new ListSide<JToken>(side.ToList(), ["m" + index])).ToList(),
            policy);
    }

    private static readonly JArray Vanilla = List(Wait(0, 10), Wait(0, 20), Wait(0, 30), End(0));

    /// <summary>A Conditional Branch with no else, its body one wait.</summary>
    private static JObject[] If(int frames)
    {
        return [Cmd(111, 0, 0, 5, 0), Wait(1, frames), End(1), Cmd(412, 0)];
    }

    [Fact]
    public void Commands_InsertsAtDifferentGaps_AreBothKept()
    {
        ListMergeResult result = Commands(
            Vanilla,
            ListPolicy.Unresolved,
            List(Wait(0, 1), Wait(0, 10), Wait(0, 20), Wait(0, 30), End(0)),
            List(Wait(0, 10), Wait(0, 20), Wait(0, 30), Wait(0, 2), End(0)));

        Assert.Equal(Text(List(Wait(0, 1), Wait(0, 10), Wait(0, 20), Wait(0, 30), Wait(0, 2), End(0))), Text(result.List));
        Assert.Empty(result.ClashMods);
        Assert.Empty(result.OrderMods);
        Assert.Equal(["m0", "m1"], result.Contributors);
    }

    [Fact]
    public void Commands_DeleteNextToAnotherSidesInsert_AreBothKept()
    {
        ListMergeResult result = Commands(
            Vanilla,
            ListPolicy.Unresolved,
            List(Wait(0, 10), Wait(0, 30), End(0)),
            List(Wait(0, 10), Wait(0, 20), Wait(0, 5), Wait(0, 30), End(0)));

        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 5), Wait(0, 30), End(0))), Text(result.List));
        Assert.Empty(result.ClashMods);
    }

    [Fact]
    public void Commands_SameChangeOnTwoSides_IsTakenOnce()
    {
        JArray changed = List(Wait(0, 10), Wait(0, 21), Wait(0, 30), End(0));

        ListMergeResult result = Commands(Vanilla, ListPolicy.Unresolved, changed, changed);

        Assert.Equal(Text(changed), Text(result.List));
        Assert.Empty(result.ClashMods);
        Assert.Equal(["m0", "m1"], result.Contributors);
    }

    [Fact]
    public void Commands_InsertsAtOneGap_GoInProfileOrder_AndNameTheirMods()
    {
        ListMergeResult result = Commands(
            Vanilla,
            ListPolicy.Unresolved,
            List(Wait(0, 10), Wait(0, 1), Wait(0, 20), Wait(0, 30), End(0)),
            List(Wait(0, 10), Wait(0, 2), Wait(0, 20), Wait(0, 30), End(0)));

        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 1), Wait(0, 2), Wait(0, 20), Wait(0, 30), End(0))), Text(result.List));
        Assert.Equal(["m0", "m1"], result.OrderMods);
        Assert.Empty(result.ClashMods);
    }

    [Fact]
    public void Commands_FirstMod_PutsItsInsertsFirst_WithTheSameFingerprint()
    {
        JArray first = List(Wait(0, 10), Wait(0, 1), Wait(0, 20), Wait(0, 30), End(0));
        JArray second = List(Wait(0, 10), Wait(0, 2), Wait(0, 20), Wait(0, 30), End(0));

        ListMergeResult profile = Commands(Vanilla, ListPolicy.Unresolved, first, second);
        ListMergeResult chosen = Commands(Vanilla, new ListPolicy(null, null, "m1"), first, second);

        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 2), Wait(0, 1), Wait(0, 20), Wait(0, 30), End(0))), Text(chosen.List));
        Assert.Equal(profile.OrderFingerprint, chosen.OrderFingerprint);
    }

    [Fact]
    public void Commands_RunChangedTwoWays_IsAClash_ThePolicyPicksPerRun()
    {
        // m0 and m1 change the middle wait; m2 adds one at the end, clear of the clash.
        JArray zero = List(Wait(0, 10), Wait(0, 21), Wait(0, 30), End(0));
        JArray one = List(Wait(0, 10), Wait(0, 22), Wait(0, 30), End(0));
        JArray two = List(Wait(0, 10), Wait(0, 20), Wait(0, 30), Wait(0, 40), End(0));

        ListMergeResult open = Commands(Vanilla, ListPolicy.Unresolved, zero, one, two);
        ListMergeResult picked = Commands(Vanilla, new ListPolicy(ResolutionKind.PickMod, "m1", null), zero, one, two);
        ListMergeResult vanilla = Commands(Vanilla, new ListPolicy(ResolutionKind.PickVanilla, null, null), zero, one, two);
        ListMergeResult elsewhere = Commands(Vanilla, new ListPolicy(ResolutionKind.PickMod, "m2", null), zero, one, two);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(["m2"], open.Contributors);
        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 22), Wait(0, 30), Wait(0, 40), End(0))), Text(picked.List));
        Assert.Equal(["m1", "m2"], picked.Contributors);
        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 20), Wait(0, 30), Wait(0, 40), End(0))), Text(vanilla.List));
        Assert.Equal(Text(vanilla.List), Text(elsewhere.List));
        Assert.Equal(open.ClashFingerprint, picked.ClashFingerprint);
        Assert.NotEqual(open.ClashFingerprint, Commands(Vanilla, ListPolicy.Unresolved, zero, List(Wait(0, 10), Wait(0, 23), Wait(0, 30), End(0))).ClashFingerprint);
    }

    [Fact]
    public void Commands_EditsInDifferentBodiesOfOneBlock_MergeInsideIt()
    {
        JArray vanilla = List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));
        JArray then = List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), Wait(1, 3), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));
        JArray otherwise = List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(411, 0), End(1), Cmd(412, 0), End(0));

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, then, otherwise);

        Assert.Equal(Text(List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), Wait(1, 3), End(1), Cmd(411, 0), End(1), Cmd(412, 0), End(0))), Text(result.List));
        Assert.Empty(result.ClashMods);
        Assert.Equal(["m0", "m1"], result.Contributors);
    }

    [Fact]
    public void Commands_MarkerOfOneSideAndABodyOfAnother_MergeInsideTheNode()
    {
        JArray vanilla = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "A"), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));
        JArray marker = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "Left"), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));
        JArray body = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "A"), End(1), Cmd(402, 0, 1, "B"), Wait(1, 9), End(1), Cmd(404, 0), End(0));

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, marker, body);

        Assert.Equal(
            Text(List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "Left"), End(1), Cmd(402, 0, 1, "B"), Wait(1, 9), End(1), Cmd(404, 0), End(0))),
            Text(result.List));
        Assert.Empty(result.ClashMods);
    }

    [Fact]
    public void Commands_SameMarkerChangedTwoWays_IsAClashOfTheNode()
    {
        JArray vanilla = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "A"), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));
        JArray zero = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "Left"), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));
        JArray one = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "Right"), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, zero, one);

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal(Text(vanilla), Text(result.List));
    }

    [Fact]
    public void Commands_SideWhoseOnlyChangeLosesAClashInsideANode_DoesNotContribute()
    {
        // m0 renames a choice and changes the wait in its body; m1 changes that wait another way.
        JArray vanilla = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "A"), Wait(1, 5), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));
        JArray zero = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "Left"), Wait(1, 6), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));
        JArray one = List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "A"), Wait(1, 7), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0));

        ListMergeResult kept = Commands(vanilla, new ListPolicy(ResolutionKind.PickVanilla, null, null), zero, one);
        ListMergeResult picked = Commands(vanilla, new ListPolicy(ResolutionKind.PickMod, "m1", null), zero, one);

        Assert.Equal(["m0", "m1"], kept.ClashMods);
        Assert.Equal(
            Text(List(Cmd(102, 0, new JArray("A", "B"), 1, 0, 2, 0), Cmd(402, 0, 0, "Left"), Wait(1, 5), End(1), Cmd(402, 0, 1, "B"), End(1), Cmd(404, 0), End(0))),
            Text(kept.List));
        Assert.Equal(["m0"], kept.Contributors);
        Assert.Equal(["m0", "m1"], picked.Contributors);
    }

    [Fact]
    public void Commands_InsertAtAnAmbiguousGapChanged_ChangesTheOrderFingerprint()
    {
        JArray first = List(Wait(0, 10), Wait(0, 1), Wait(0, 20), Wait(0, 30), End(0));
        JArray second = List(Wait(0, 10), Wait(0, 2), Wait(0, 20), Wait(0, 30), End(0));
        JArray updated = List(Wait(0, 10), Wait(0, 3), Wait(0, 20), Wait(0, 30), End(0));

        ListMergeResult before = Commands(Vanilla, ListPolicy.Unresolved, first, second);
        ListMergeResult after = Commands(Vanilla, ListPolicy.Unresolved, first, updated);

        // A stored order choice was made for the inserts the player saw, so new ones ask again (GR-X2).
        Assert.Equal(before.OrderMods, after.OrderMods);
        Assert.NotEqual(before.OrderFingerprint, after.OrderFingerprint);
    }

    [Fact]
    public void Commands_NewBranchAgainstAnEditInsideTheBlock_IsAClashOfTheBlock()
    {
        JArray vanilla = List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(412, 0), End(0));
        JArray withElse = List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(411, 0), End(1), Cmd(412, 0), End(0));
        JArray edited = List(Cmd(111, 0, 0, 1, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, withElse, edited);

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal(Text(vanilla), Text(result.List));
    }

    [Fact]
    public void Commands_ClashDeepInsideABlock_TakesThePickedVersionOfThatRunOnly()
    {
        JArray vanilla = List(Cmd(112, 0), Wait(1, 1), Wait(1, 2), End(1), Cmd(413, 0), End(0));
        JArray zero = List(Cmd(112, 0), Wait(1, 5), Wait(1, 2), End(1), Cmd(413, 0), End(0));
        JArray one = List(Cmd(112, 0), Wait(1, 6), Wait(1, 2), Wait(1, 7), End(1), Cmd(413, 0), End(0));

        ListMergeResult result = Commands(vanilla, new ListPolicy(ResolutionKind.PickVanilla, null, null), zero, one);

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal(Text(List(Cmd(112, 0), Wait(1, 1), Wait(1, 2), Wait(1, 7), End(1), Cmd(413, 0), End(0))), Text(result.List));
    }

    [Fact]
    public void Commands_TwoNodesOfOneHeadAndAnInsertBetweenThem_AreAClash()
    {
        // m0 drops one of two If nodes of one head and edits the other: which one it kept is a guess.
        JArray vanilla = List([.. If(1), .. If(2), End(0)]);
        JArray zero = List([.. If(222), End(0)]);
        JArray one = List([.. If(1), Wait(0, 5), .. If(2), End(0)]);

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, zero, one);

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal(Text(vanilla), Text(result.List));
    }

    [Fact]
    public void Commands_SameNodeMovedTwoWays_IsAClashAndNeverACopy()
    {
        JArray zero = List(Wait(0, 20), Wait(0, 30), Wait(0, 10), End(0));
        JArray one = List(Wait(0, 20), Wait(0, 10), Wait(0, 30), End(0));

        ListMergeResult open = Commands(Vanilla, ListPolicy.Unresolved, zero, one);
        ListMergeResult picked = Commands(Vanilla, new ListPolicy(ResolutionKind.PickMod, "m1", null), zero, one);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(Vanilla), Text(open.List));
        Assert.Equal(Text(one), Text(picked.List));
    }

    [Fact]
    public void Commands_NodeChangedIntoACopyOfOneItsSideRemoved_IsAMove()
    {
        // m0 moves "y" to the end over "x"; the Show Text heads pair "x" with "y", but it is still a move.
        JArray vanilla = List(Cmd(101, 0, "", 0), Cmd(401, 0, "y"), Wait(0, 1), Cmd(101, 0, "", 0), Cmd(401, 0, "x"), End(0));
        JArray moved = List(Wait(0, 1), Cmd(101, 0, "", 0), Cmd(401, 0, "y"), End(0));
        JArray edited = List(Cmd(101, 0, "", 0), Cmd(401, 0, "z"), Wait(0, 1), Cmd(101, 0, "", 0), Cmd(401, 0, "x"), End(0));

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, moved, edited);

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal(Text(vanilla), Text(result.List));
    }

    [Fact]
    public void Commands_NodeMovedIntoAnotherNodesBody_IsAMove()
    {
        JArray vanilla = List([Wait(0, 1), .. If(5), End(0)]);
        JArray moved = List(Cmd(111, 0, 0, 5, 0), Wait(1, 1), Wait(1, 5), End(1), Cmd(412, 0), End(0));
        JArray edited = List([Wait(0, 2), .. If(5), End(0)]);

        ListMergeResult open = Commands(vanilla, ListPolicy.Unresolved, moved, edited);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(vanilla), Text(open.List));
        Assert.Equal(Text(moved), Text(Commands(vanilla, new ListPolicy(ResolutionKind.PickMod, "m0", null), moved, edited).List));
    }

    [Fact]
    public void Commands_NodeMovedOutOfABody_IsAMove()
    {
        JArray vanilla = List([.. If(5), Wait(0, 30), End(0)]);
        JArray moved = List(Cmd(111, 0, 0, 5, 0), End(1), Cmd(412, 0), Wait(0, 30), Wait(0, 5), End(0));
        JArray edited = List([.. If(6), Wait(0, 30), End(0)]);

        ListMergeResult open = Commands(vanilla, ListPolicy.Unresolved, moved, edited);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(vanilla), Text(open.List));
    }

    [Fact]
    public void Commands_NodeTakenAwayWhileCopiesGoDeeper_IsStillAMove()
    {
        // m0 takes the first wait away, puts two copies in a new If and one after the last wait.
        JArray vanilla = List(Wait(0, 3), Wait(0, 1), Wait(0, 2), End(0));
        JArray moved = List(Cmd(111, 0, 0, 1, 0), Wait(1, 3), Wait(1, 3), End(1), Cmd(412, 0), Wait(0, 2), Wait(0, 3), End(0));
        JArray cut = List(Wait(0, 2), End(0));

        ListMergeResult open = Commands(vanilla, ListPolicy.Unresolved, moved, cut);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(vanilla), Text(open.List));
    }

    [Fact]
    public void Commands_NodeMovedBetweenBranches_ChangedTheWholeNode()
    {
        JArray vanilla = List(Cmd(111, 0, 0, 5, 0), Wait(1, 1), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));
        JArray moved = List(Cmd(111, 0, 0, 5, 0), End(1), Cmd(411, 0), Wait(1, 2), Wait(1, 1), End(1), Cmd(412, 0), End(0));
        JArray edited = List(Cmd(111, 0, 0, 5, 0), Wait(1, 3), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));

        ListMergeResult open = Commands(vanilla, ListPolicy.Unresolved, moved, edited);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(vanilla), Text(open.List));
    }

    [Fact]
    public void Commands_NodeMovedDeeperInOneBranch_MergesWithAnEditOfAnother()
    {
        JArray vanilla = List(
            Cmd(111, 0, 0, 5, 0), Wait(1, 1), Cmd(111, 1, 0, 6, 0), End(2), Cmd(412, 1), End(1),
            Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));
        JArray deeper = List(
            Cmd(111, 0, 0, 5, 0), Cmd(111, 1, 0, 6, 0), Wait(2, 1), End(2), Cmd(412, 1), End(1),
            Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));
        JArray edited = List(
            Cmd(111, 0, 0, 5, 0), Wait(1, 1), Cmd(111, 1, 0, 6, 0), End(2), Cmd(412, 1), End(1),
            Cmd(411, 0), Wait(1, 3), End(1), Cmd(412, 0), End(0));

        ListMergeResult result = Commands(vanilla, ListPolicy.Unresolved, deeper, edited);

        Assert.Empty(result.ClashMods);
        Assert.Equal(
            Text(List(
                Cmd(111, 0, 0, 5, 0), Cmd(111, 1, 0, 6, 0), Wait(2, 1), End(2), Cmd(412, 1), End(1),
                Cmd(411, 0), Wait(1, 3), End(1), Cmd(412, 0), End(0))),
            Text(result.List));
    }

    [Fact]
    public void Commands_InsertsOneSideHoldsInOrder_AreTakenOnceFromTheLongerRun()
    {
        JArray shorter = List(Wait(0, 10), Wait(0, 1), Wait(0, 3), Wait(0, 20), Wait(0, 30), End(0));
        JArray longer = List(Wait(0, 10), Wait(0, 1), Wait(0, 2), Wait(0, 3), Wait(0, 20), Wait(0, 30), End(0));

        ListMergeResult result = Commands(Vanilla, ListPolicy.Unresolved, shorter, longer);

        Assert.Equal(Text(longer), Text(result.List));
        Assert.Empty(result.OrderMods);
        Assert.Empty(result.ClashMods);
        Assert.Equal(["m0", "m1"], result.Contributors);
    }

    [Fact]
    public void Sequence_FoldedInsertsBesideAnotherInsert_StayOrderAmbiguousWithEveryMod()
    {
        ListMergeResult result = Sequence(
            JArray.Parse("[1]"),
            ListPolicy.Unresolved,
            JArray.Parse("[1,2]"),
            JArray.Parse("[1,2,3]"),
            JArray.Parse("[1,4]"));

        Assert.Equal("[1,2,3,4]", Text(result.List));
        Assert.Equal(["m0", "m1", "m2"], result.OrderMods);
    }

    [Fact]
    public void Commands_SwapAgainstAnEdit_IsAClash_EachPickKeepsOneVersionWhole()
    {
        JArray vanilla = List(Wait(0, 1), Wait(0, 2), End(0));
        JArray swap = List(Wait(0, 2), Wait(0, 1), End(0));
        JArray edit = List(Wait(0, 5), Wait(0, 2), End(0));

        ListMergeResult open = Commands(vanilla, ListPolicy.Unresolved, swap, edit);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(vanilla), Text(Commands(vanilla, new ListPolicy(ResolutionKind.PickVanilla, null, null), swap, edit).List));
        Assert.Equal(Text(swap), Text(Commands(vanilla, new ListPolicy(ResolutionKind.PickMod, "m0", null), swap, edit).List));
        Assert.Equal(Text(edit), Text(Commands(vanilla, new ListPolicy(ResolutionKind.PickMod, "m1", null), swap, edit).List));
    }

    [Fact]
    public void Commands_EqualInsertsWrittenInAnotherPropertyOrder_AreOneInsert()
    {
        var reordered = new JObject { ["parameters"] = new JArray(5), ["indent"] = 0, ["code"] = 230 };
        JArray zero = List(Wait(0, 10), Wait(0, 5), Wait(0, 20), Wait(0, 30), End(0));
        JArray one = List(Wait(0, 10), reordered, Wait(0, 20), Wait(0, 30), End(0));

        ListMergeResult result = Commands(Vanilla, ListPolicy.Unresolved, zero, one);

        Assert.Equal(5, result.List.Count);
        Assert.Empty(result.OrderMods);
        Assert.Empty(result.ClashMods);
        Assert.Equal(["m0", "m1"], result.Contributors);
    }

    [Fact]
    public void Commands_SameModsInAnotherProfileOrder_KeepBothFingerprints()
    {
        JArray clashing = List(Wait(0, 10), Wait(0, 21), Wait(0, 30), End(0));
        JArray other = List(Wait(0, 10), Wait(0, 22), Wait(0, 30), End(0));
        JArray first = List(Wait(0, 10), Wait(0, 1), Wait(0, 20), Wait(0, 30), End(0));
        JArray second = List(Wait(0, 10), Wait(0, 2), Wait(0, 20), Wait(0, 30), End(0));

        static ListMergeResult Run(params (JArray List, string Mod)[] sides)
        {
            return ListMerge.MergeCommands(
                CommandTree.Parse(Vanilla)!,
                sides.Select(side => new ListSide<CommandNode>(CommandTree.Parse(side.List)!, [side.Mod])).ToList(),
                ListPolicy.Unresolved);
        }

        Assert.Equal(Run((clashing, "a"), (other, "b")).ClashFingerprint, Run((other, "b"), (clashing, "a")).ClashFingerprint);
        Assert.Equal(Run((first, "a"), (second, "b")).OrderFingerprint, Run((second, "b"), (first, "a")).OrderFingerprint);
    }

    [Fact]
    public void Commands_VersionWrittenInAnotherPropertyOrder_KeepsTheClashFingerprint()
    {
        JArray zero = List(Wait(0, 10), Wait(0, 21), Wait(0, 30), End(0));
        JArray reordered = List(Wait(0, 10), new JObject { ["parameters"] = new JArray(21), ["indent"] = 0, ["code"] = 230 }, Wait(0, 30), End(0));
        JArray one = List(Wait(0, 10), Wait(0, 22), Wait(0, 30), End(0));

        Assert.Equal(
            Commands(Vanilla, ListPolicy.Unresolved, zero, one).ClashFingerprint,
            Commands(Vanilla, ListPolicy.Unresolved, reordered, one).ClashFingerprint);
    }

    [Fact]
    public void Commands_BodyAddedToANodeAgainstAnEditOfItsLines_IsAClash()
    {
        // A code the parser does not know holds one body when deeper commands follow it (GR-T2).
        JArray vanilla = List(Cmd(355, 0, "a"), Cmd(655, 0, "b"), End(0));
        JArray body = List(Cmd(355, 0, "a"), Cmd(655, 0, "b"), Wait(1, 1), End(1), End(0));
        JArray lines = List(Cmd(355, 0, "a"), Cmd(655, 0, "c"), End(0));

        ListMergeResult open = Commands(vanilla, ListPolicy.Unresolved, body, lines);

        Assert.Equal(["m0", "m1"], open.ClashMods);
        Assert.Equal(Text(body), Text(Commands(vanilla, new ListPolicy(ResolutionKind.PickMod, "m0", null), body, lines).List));
    }

    [Fact]
    public void Sequence_ElementMovedTwoWays_IsAClash()
    {
        ListMergeResult result = Sequence(JArray.Parse("[1,2,3]"), ListPolicy.Unresolved, JArray.Parse("[2,3,1]"), JArray.Parse("[2,1,3]"));

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal("[1,2,3]", Text(result.List));
    }

    [Fact]
    public void Sequence_ReplaceAndAppend_AreBothKept()
    {
        var vanilla = JArray.Parse("[{\"code\":11,\"value\":1},{\"code\":12,\"value\":2}]");

        ListMergeResult result = Sequence(
            vanilla,
            ListPolicy.Unresolved,
            JArray.Parse("[{\"code\":11,\"value\":9},{\"code\":12,\"value\":2}]"),
            JArray.Parse("[{\"code\":11,\"value\":1},{\"code\":12,\"value\":2},{\"code\":13,\"value\":3}]"));

        Assert.Equal("[{\"code\":11,\"value\":9},{\"code\":12,\"value\":2},{\"code\":13,\"value\":3}]", Text(result.List));
        Assert.Empty(result.ClashMods);
        Assert.Empty(result.OrderMods);
    }

    [Fact]
    public void Sequence_TwoAppends_AreOrderAmbiguous()
    {
        var vanilla = JArray.Parse("[1]");

        ListMergeResult result = Sequence(vanilla, ListPolicy.Unresolved, JArray.Parse("[1,2]"), JArray.Parse("[1,3]"));

        Assert.Equal("[1,2,3]", Text(result.List));
        Assert.Equal(["m0", "m1"], result.OrderMods);
    }

    [Fact]
    public void Sequence_ElementChangedTwoWays_IsAClash()
    {
        ListMergeResult result = Sequence(JArray.Parse("[1,2]"), ListPolicy.Unresolved, JArray.Parse("[1,5]"), JArray.Parse("[1,6]"));

        Assert.Equal(["m0", "m1"], result.ClashMods);
        Assert.Equal("[1,2]", Text(result.List));
    }

    [Fact]
    public void CommonPairs_FindsALongestCommonSubsequence()
    {
        List<(int Left, int Right)> pairs = ListMerge.CommonPairs([1, 2, 3, 4, 5], 0, 5, [1, 3, 9, 4, 5], 0, 5);

        Assert.Equal([(0, 0), (2, 1), (3, 3), (4, 4)], pairs);
    }

    [Fact]
    public void CommonPairs_PastTheCellBound_KeepsOnlyTheCommonEnds()
    {
        int size = (int)Math.Sqrt(ListMerge.MaxCells) + 1;
        int[] left = [-1, .. Enumerable.Range(0, size), -2];
        int[] right = [-1, .. Enumerable.Range(0, size).Reverse(), -2];

        List<(int Left, int Right)> pairs = ListMerge.CommonPairs(left, 0, left.Length, right, 0, right.Length);

        Assert.Equal([(0, 0), (left.Length - 1, right.Length - 1)], pairs);
    }
}
