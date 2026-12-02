using Newtonsoft.Json.Linq;
using RPGModder.Core.Merge;
using RPGModder.Core.Models;
using static RPGModder.Tests.Merge.CommandListKit;
using static RPGModder.Tests.Merge.MergeTestKit;

namespace RPGModder.Tests.Merge;

/// <summary>Guide 3.6 in Compose: command and Sequence lists merged per run, with one collision per list and kind.</summary>
public sealed class ListComposeTests
{
    private const string CommonEvents = "data/CommonEvents.json";

    private static readonly RecordKey EventKey = new("data/commonevents.json", "id:1");

    private static readonly BaseFileSet EventBases = Bases(Base(CommonEvents, Events(Wait(0, 10), Wait(0, 20), End(0))));

    private static string Events(params JObject[] commands)
    {
        return new JArray(JValue.CreateNull(), new JObject { ["id"] = 1, ["name"] = "Start", ["trigger"] = 0, ["list"] = List(commands) }).ToString();
    }

    private static ModSource EventMod(string modId, int priority, params JObject[] commands)
    {
        return FileMod(modId, CommonEvents, Events(commands), priority);
    }

    private static JArray WrittenList(MergePlan plan, BaseFileSet bases)
    {
        return (JArray)JArray.Parse(Assert.Single(MergedFileWriter.Write(plan, bases, null)).Text!)[1]!["list"]!;
    }

    private static ModSource[] ClashWithCleanEdit()
    {
        return
        [
            EventMod("a-tin", 0, Wait(0, 11), Wait(0, 20), End(0)),
            EventMod("b-oak", 1, Wait(0, 12), Wait(0, 20), End(0)),
            EventMod("c-elm", 2, Wait(0, 10), Wait(0, 20), Wait(0, 30), End(0))
        ];
    }

    [Fact]
    public void Compose_CommandListsChangedInDifferentPlaces_MergeIntoOneOp()
    {
        ModSource first = EventMod("a-tin", 0, Wait(0, 1), Wait(0, 10), Wait(0, 20), End(0));
        ModSource second = EventMod("b-oak", 1, Wait(0, 10), Wait(0, 20), Wait(0, 2), End(0));

        MergePlan plan = Compose(EventBases, first, second);

        Assert.Empty(plan.Collisions);
        Assert.True(plan.IsDeployable);
        MergedOp merged = Assert.Single(plan.Ops);
        Assert.Equal(ChangeKind.EditCommands, merged.Op.Kind);
        Assert.Equal("a-tin", merged.Op.ModId);
        Assert.Equal(["a-tin", "b-oak"], merged.ModIds);
        Assert.Equal(Text(List(Wait(0, 1), Wait(0, 10), Wait(0, 20), Wait(0, 2), End(0))), Text(WrittenList(plan, EventBases)));
        Assert.Equal(plan.MergeHash, Compose(EventBases, second, first).MergeHash);
    }

    [Fact]
    public void Compose_RunChangedTwoWays_IsOneLogicClashOfThoseModsOnly()
    {
        MergePlan plan = Compose(EventBases, ClashWithCleanEdit());

        Collision clash = Assert.Single(plan.Collisions);
        Assert.Equal(CollisionKind.LogicClash, clash.Kind);
        Assert.Equal(["a-tin", "b-oak"], clash.ModIds);
        Assert.Equal(Composer.CollisionId(CollisionKind.LogicClash, EventKey, "list", ["a-tin", "b-oak"]), clash.Id);
        Assert.True(clash.Blocking);
        Assert.Equal([ResolutionKind.PickMod, ResolutionKind.PickVanilla], clash.Allowed);
        Assert.False(plan.IsDeployable);
        Assert.Empty(plan.Ops);
    }

    [Fact]
    public void Compose_PickMod_TakesThatModsRunAndKeepsTheCleanEdits()
    {
        Collision clash = Assert.Single(Compose(EventBases, ClashWithCleanEdit()).Collisions);

        MergePlan plan = Compose(EventBases, [new Resolution(clash.Id, ResolutionKind.PickMod, "b-oak", clash.Fingerprint)], ClashWithCleanEdit());

        Assert.True(plan.IsDeployable);
        Assert.Equal(ResolutionSource.Profile, Assert.Single(plan.Outcomes).Source);
        MergedOp merged = Assert.Single(plan.Ops);
        Assert.Equal("b-oak", merged.Op.ModId);
        Assert.Equal(["b-oak", "c-elm"], merged.ModIds);
        Assert.Equal(Text(List(Wait(0, 12), Wait(0, 20), Wait(0, 30), End(0))), Text(WrittenList(plan, EventBases)));
    }

    [Fact]
    public void Compose_PickVanilla_KeepsVanillasRunAndTheCleanEdits()
    {
        Collision clash = Assert.Single(Compose(EventBases, ClashWithCleanEdit()).Collisions);

        MergePlan plan = Compose(EventBases, [new Resolution(clash.Id, ResolutionKind.PickVanilla, null)], ClashWithCleanEdit());

        MergedOp merged = Assert.Single(plan.Ops);
        Assert.Equal(["c-elm"], merged.ModIds);
        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 20), Wait(0, 30), End(0))), Text(WrittenList(plan, EventBases)));
    }

    [Fact]
    public void Compose_PickVanillaWithNoCleanEdit_LeavesTheListAlone()
    {
        ModSource[] mods = [EventMod("a-tin", 0, Wait(0, 11), Wait(0, 20), End(0)), EventMod("b-oak", 1, Wait(0, 12), Wait(0, 20), End(0))];
        Collision clash = Assert.Single(Compose(EventBases, mods).Collisions);

        MergePlan plan = Compose(EventBases, [new Resolution(clash.Id, ResolutionKind.PickVanilla, null)], mods);

        Assert.True(plan.IsDeployable);
        Assert.Empty(plan.Ops);
    }

    [Fact]
    public void Compose_CleanEditChanged_KeepsTheClashFingerprint()
    {
        ModSource[] mods = ClashWithCleanEdit();
        mods[2] = EventMod("c-elm", 2, Wait(0, 10), Wait(0, 20), Wait(0, 31), End(0));

        Assert.Equal(Assert.Single(Compose(EventBases, ClashWithCleanEdit()).Collisions).Fingerprint, Assert.Single(Compose(EventBases, mods).Collisions).Fingerprint);
    }

    [Fact]
    public void Compose_InsertsAtOneGap_AreOrderAmbiguousInProfileOrderByDefault()
    {
        ModSource late = EventMod("a-tin", 1, Wait(0, 10), Wait(0, 1), Wait(0, 20), End(0));
        ModSource early = EventMod("b-oak", 0, Wait(0, 10), Wait(0, 2), Wait(0, 20), End(0));

        MergePlan plan = Compose(EventBases, late, early);

        Collision order = Assert.Single(plan.Collisions);
        Assert.Equal(CollisionKind.OrderAmbiguous, order.Kind);
        Assert.False(order.Blocking);
        Assert.Equal(["a-tin", "b-oak"], order.ModIds);
        Assert.Equal([ResolutionKind.PickMod, ResolutionKind.KeepBothInProfileOrder], order.Allowed);
        Assert.Equal(new CollisionOutcome(order.Id, ResolutionSource.Default, ResolutionKind.KeepBothInProfileOrder, null), Assert.Single(plan.Outcomes));
        Assert.True(plan.IsDeployable);
        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 2), Wait(0, 1), Wait(0, 20), End(0))), Text(WrittenList(plan, EventBases)));
    }

    [Fact]
    public void Compose_OrderAmbiguousPickMod_PutsThatModsInsertsFirst()
    {
        ModSource late = EventMod("a-tin", 1, Wait(0, 10), Wait(0, 1), Wait(0, 20), End(0));
        ModSource early = EventMod("b-oak", 0, Wait(0, 10), Wait(0, 2), Wait(0, 20), End(0));
        Collision order = Assert.Single(Compose(EventBases, late, early).Collisions);

        MergePlan plan = Compose(EventBases, [new Resolution(order.Id, ResolutionKind.PickMod, "a-tin")], late, early);

        Assert.Equal(Text(List(Wait(0, 10), Wait(0, 1), Wait(0, 2), Wait(0, 20), End(0))), Text(WrittenList(plan, EventBases)));
    }

    [Fact]
    public void Compose_ClashAndInsertsAtOneGapInOneList_AreTwoCollisions()
    {
        MergePlan plan = Compose(
            EventBases,
            EventMod("a-tin", 0, Wait(0, 11), Wait(0, 20), Wait(0, 3), End(0)),
            EventMod("b-oak", 1, Wait(0, 12), Wait(0, 20), Wait(0, 4), End(0)));

        Assert.Equal(
            [CollisionKind.LogicClash, CollisionKind.OrderAmbiguous],
            plan.Collisions.Select(collision => collision.Kind).Order());
        Assert.All(plan.Collisions, collision => Assert.Equal(["a-tin", "b-oak"], collision.ModIds));
        Assert.Empty(plan.Ops);
    }

    [Fact]
    public void Compose_EditsInDifferentBranchesOfOneBlock_MergeInsideIt()
    {
        BaseFileSet bases = Bases(Base(CommonEvents, Events(Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0))));

        MergePlan plan = Compose(
            bases,
            EventMod("a-tin", 0, Cmd(111, 0, 0, 1, 0), Wait(1, 5), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0)),
            EventMod("b-oak", 1, Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(411, 0), Wait(1, 2), Wait(1, 6), End(1), Cmd(412, 0), End(0)));

        Assert.Empty(plan.Collisions);
        Assert.Equal(
            Text(List(Cmd(111, 0, 0, 1, 0), Wait(1, 5), End(1), Cmd(411, 0), Wait(1, 2), Wait(1, 6), End(1), Cmd(412, 0), End(0))),
            Text(WrittenList(plan, bases)));
    }

    [Fact]
    public void Compose_ModListNotWellFormed_FallsBackToOneLogicClashOfTheWholeList()
    {
        MergePlan plan = Compose(
            EventBases,
            EventMod("a-tin", 0, Wait(0, 1), Wait(0, 10), Wait(0, 20), End(0)),
            EventMod("b-oak", 1, Cmd(401, 0, "stray"), Wait(0, 10), Wait(0, 20), End(0)));

        Collision clash = Assert.Single(plan.Collisions);
        Assert.Equal(CollisionKind.LogicClash, clash.Kind);
        Assert.Equal(["a-tin", "b-oak"], clash.ModIds);
        Assert.Empty(plan.Ops);
    }

    [Fact]
    public void Compose_MapEventPageLists_MergeLikeAnyCommandList()
    {
        BaseFileSet bases = Bases(Base(Map, VanillaMap));
        JArray Page(JObject map) => (JArray)map["events"]![1]!["pages"]![0]!["list"]!;

        MergePlan plan = Compose(
            bases,
            FileMod("a-tin", Map, EditMap(map => Page(map).Insert(0, Wait(0, 1)))),
            FileMod("b-oak", Map, EditMap(map => Page(map).Insert(1, Wait(0, 2)))));

        Assert.Empty(plan.Collisions);
        JObject written = JObject.Parse(Assert.Single(MergedFileWriter.Write(plan, bases, null)).Text!);
        Assert.Equal(Text(List(Wait(0, 1), Cmd(101, 0, "", 0, 0, 2), Wait(0, 2), End(0))), Text(Page(written)));
    }

    [Fact]
    public void Compose_EffectReplacedAndAnotherAppended_MergeIntoOneSequence()
    {
        var changed = new JObject { ["code"] = 11, ["dataId"] = 0, ["value1"] = 0, ["value2"] = 50 };
        var added = new JObject { ["code"] = 21, ["dataId"] = 1, ["value1"] = 1, ["value2"] = 0 };

        MergePlan plan = Compose(
            ItemBases(),
            FileMod("a-tin", Items, EditItems(items => items[1]!["effects"]![0] = changed)),
            FileMod("b-oak", Items, EditItems(items => ((JArray)items[1]!["effects"]!).Add(added)), 1));

        Assert.Empty(plan.Collisions);
        MergedOp merged = Assert.Single(plan.Ops);
        Assert.Equal(ChangeKind.EditSequence, merged.Op.Kind);
        Assert.Equal(["a-tin", "b-oak"], merged.ModIds);
        Assert.Equal(Text(new JArray(changed, added)), Text(merged.Op.Value!));
    }

    [Fact]
    public void Compose_TwoAppendedEffects_AreOrderAmbiguous()
    {
        MergePlan plan = Compose(
            ItemBases(),
            FileMod("a-tin", Items, EditItems(items => ((JArray)items[1]!["effects"]!).Add(new JObject { ["code"] = 21 }))),
            FileMod("b-oak", Items, EditItems(items => ((JArray)items[1]!["effects"]!).Add(new JObject { ["code"] = 22 })), 1));

        Assert.Equal(CollisionKind.OrderAmbiguous, Assert.Single(plan.Collisions).Kind);
        Assert.True(plan.IsDeployable);
        Assert.Equal([11, 21, 22], ((JArray)Assert.Single(plan.Ops).Op.Value!).Select(effect => (int)effect["code"]!));
    }

    [Fact]
    public void Compose_ResizeAndTileEdit_AreOneChoiceThatKeepsTheMapWhole()
    {
        BaseFileSet bases = Bases(Base(Map, VanillaMap));
        ModSource resize = FileMod("a-tin", Map, EditMap(map =>
        {
            map["width"] = 3;
            map["data"] = new JArray(1, 2, 0, 3, 4, 0);
        }));
        ModSource tile = FileMod("b-oak", Map, EditMap(map => map["data"]![1] = 9));

        Collision clash = Assert.Single(Compose(bases, resize, tile).Collisions);
        Assert.Equal(CollisionKind.ValueClash, clash.Kind);
        Assert.Equal("data", clash.Path);
        Assert.Equal(["a-tin", "b-oak"], clash.ModIds);

        JObject Written(string modId)
        {
            MergePlan plan = Compose(bases, [new Resolution(clash.Id, ResolutionKind.PickMod, modId)], resize, tile);
            return JObject.Parse(Assert.Single(MergedFileWriter.Write(plan, bases, null)).Text!);
        }

        JObject resized = Written("a-tin");
        JObject tiled = Written("b-oak");
        Assert.Equal((3, "[1,2,0,3,4,0]"), ((int)resized["width"]!, Text(resized["data"]!)));
        Assert.Equal((2, "[1,9,3,4]"), ((int)tiled["width"]!, Text(tiled["data"]!)));
    }

    [Fact]
    public void Compose_EqualResizes_MergeWithoutAClash()
    {
        BaseFileSet bases = Bases(Base(Map, VanillaMap));
        string resized = EditMap(map =>
        {
            map["height"] = 1;
            map["data"] = new JArray(1, 2);
        });

        MergePlan plan = Compose(bases, FileMod("a-tin", Map, resized), FileMod("b-oak", Map, resized));

        Assert.Empty(plan.Collisions);
        Assert.Equal(["data", "height"], plan.Ops.Select(op => op.Op.Path).Order(StringComparer.Ordinal));
        Assert.All(plan.Ops, op => Assert.Equal(["a-tin", "b-oak"], op.ModIds));
    }

    [Fact]
    public void Compose_ReshapeOfTheSameTileCountAndATileEdit_AreOneChoice()
    {
        // 2x2 to 4x1 keeps four tiles, so the tiles must still be one value: index 1 is another cell after it.
        BaseFileSet bases = Bases(Base(Map, VanillaMap));
        ModSource reshape = FileMod("a-tin", Map, EditMap(map =>
        {
            map["width"] = 4;
            map["height"] = 1;
            map["data"]![3] = 5;
        }));
        ModSource tile = FileMod("b-oak", Map, EditMap(map => map["data"]![1] = 9));

        Collision clash = Assert.Single(Compose(bases, reshape, tile).Collisions);

        Assert.Equal(CollisionKind.ValueClash, clash.Kind);
        Assert.Equal("data", clash.Path);
        Assert.Equal(["a-tin", "b-oak"], clash.ModIds);
    }

    private static BaseFileSet ItemBases()
    {
        return Bases(Base(Items, VanillaItems));
    }
}
