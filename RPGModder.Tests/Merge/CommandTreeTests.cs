using Newtonsoft.Json.Linq;
using RPGModder.Core.Merge;
using static RPGModder.Tests.Merge.CommandListKit;

namespace RPGModder.Tests.Merge;

public sealed class CommandTreeTests
{
    [Fact]
    public void Parse_TerminatorOnly_GivesOneEndNode()
    {
        IReadOnlyList<CommandNode> nodes = CommandTree.Parse(List(End(0)))!;

        CommandNode node = Assert.Single(nodes);
        Assert.True(CommandTree.IsEnd(node));
        Assert.Empty(node.Continuations);
        Assert.Empty(node.Branches);
        Assert.Null(node.End);
    }

    [Fact]
    public void Parse_ShowTextWithLines_KeepsTheLinesWithTheirHead()
    {
        IReadOnlyList<CommandNode> nodes = CommandTree.Parse(List(Cmd(101, 0, "", 0, 0, 2), Cmd(401, 0, "One"), Cmd(401, 0, "Two"), Wait(0, 5), End(0)))!;

        Assert.Equal(3, nodes.Count);
        Assert.Equal(["One", "Two"], nodes[0].Continuations.Select(line => (string)line["parameters"]![0]!));
        Assert.Empty(nodes[1].Continuations);
    }

    [Fact]
    public void Parse_ConditionalBranchWithElse_HasTwoBodiesAndItsEnd()
    {
        JArray list = List(Cmd(111, 0, 0, 1, 0), Wait(1, 1), End(1), Cmd(411, 0), Wait(1, 2), End(1), Cmd(412, 0), End(0));

        CommandNode branch = CommandTree.Parse(list)![0];

        Assert.Equal(2, branch.Branches.Count);
        Assert.Null(branch.Branches[0].Marker);
        Assert.Equal(411, (int)branch.Branches[1].Marker!["code"]!);
        Assert.Equal(2, branch.Branches[1].Body.Count);
        Assert.Equal(412, (int)branch.End!["code"]!);
    }

    [Fact]
    public void Parse_ShowChoices_HasOneBodyPerChoiceAndCancel()
    {
        JArray list = List(
            Cmd(102, 0, new JArray("Yes", "No"), 1, 0, 2, 0),
            Cmd(402, 0, 0, "Yes"), End(1),
            Cmd(402, 0, 1, "No"), Wait(1, 3), End(1),
            Cmd(403, 0, 6), End(1),
            Cmd(404, 0),
            End(0));

        CommandNode choices = CommandTree.Parse(list)![0];

        Assert.Equal([402, 402, 403], choices.Branches.Select(item => (int)item.Marker!["code"]!));
        Assert.Equal(404, (int)choices.End!["code"]!);
    }

    [Fact]
    public void Parse_Loop_HasOneUnmarkedBodyAndRepeatAbove()
    {
        CommandNode loop = CommandTree.Parse(List(Cmd(112, 0), Cmd(113, 1), End(1), Cmd(413, 0), End(0)))![0];

        CommandBranch body = Assert.Single(loop.Branches);
        Assert.Null(body.Marker);
        Assert.Equal(413, (int)loop.End!["code"]!);
    }

    [Fact]
    public void Parse_BattleWithoutEscapeOrLose_HasNoBodies()
    {
        CommandNode battle = CommandTree.Parse(List(Cmd(301, 0, 0, 1, false, false), Wait(0, 1), End(0)))![0];

        Assert.Empty(battle.Branches);
        Assert.Null(battle.End);
    }

    [Fact]
    public void Parse_BattleWithBranches_HasABodyPerOutcome()
    {
        JArray list = List(Cmd(301, 0, 0, 1, true, true), Cmd(601, 0), End(1), Cmd(602, 0), End(1), Cmd(603, 0), End(1), Cmd(604, 0), End(0));

        CommandNode battle = CommandTree.Parse(list)![0];

        Assert.Equal([601, 602, 603], battle.Branches.Select(item => (int)item.Marker!["code"]!));
        Assert.Equal(604, (int)battle.End!["code"]!);
    }

    [Fact]
    public void Parse_UnknownCodeWithDeeperCommands_HoldsOneUnmarkedBody()
    {
        CommandNode node = CommandTree.Parse(List(Cmd(999, 0), Wait(1, 1), End(1), End(0)))![0];

        CommandBranch body = Assert.Single(node.Branches);
        Assert.Null(body.Marker);
        Assert.Null(node.End);
        Assert.Equal(2, body.Body.Count);
    }

    public static TheoryData<string, string> Malformed => new()
    {
        { "empty", "[]" },
        { "no final terminator", "[{\"code\":230,\"indent\":0,\"parameters\":[1]}]" },
        { "command after the final terminator", "[{\"code\":0,\"indent\":0,\"parameters\":[]},{\"code\":230,\"indent\":0,\"parameters\":[1]}]" },
        { "line without its head", "[{\"code\":401,\"indent\":0,\"parameters\":[\"x\"]},{\"code\":0,\"indent\":0,\"parameters\":[]}]" },
        { "else without its branch", "[{\"code\":411,\"indent\":0,\"parameters\":[]},{\"code\":0,\"indent\":1,\"parameters\":[]},{\"code\":0,\"indent\":0,\"parameters\":[]}]" },
        { "branch without its end", "[{\"code\":111,\"indent\":0,\"parameters\":[]},{\"code\":0,\"indent\":1,\"parameters\":[]},{\"code\":0,\"indent\":0,\"parameters\":[]}]" },
        { "loop without repeat above", "[{\"code\":112,\"indent\":0,\"parameters\":[]},{\"code\":0,\"indent\":1,\"parameters\":[]},{\"code\":0,\"indent\":0,\"parameters\":[]}]" },
        { "body without its terminator", "[{\"code\":112,\"indent\":0,\"parameters\":[]},{\"code\":230,\"indent\":1,\"parameters\":[1]},{\"code\":413,\"indent\":0,\"parameters\":[]},{\"code\":0,\"indent\":0,\"parameters\":[]}]" },
        { "indent step of two", "[{\"code\":999,\"indent\":0,\"parameters\":[]},{\"code\":0,\"indent\":2,\"parameters\":[]},{\"code\":0,\"indent\":0,\"parameters\":[]}]" },
        { "no indent", "[{\"code\":0}]" },
        { "code as text", "[{\"code\":\"0\",\"indent\":0,\"parameters\":[]}]" },
        { "fractional indent", "[{\"code\":0,\"indent\":0.5,\"parameters\":[]}]" },
        { "command that is not an object", "[0]" }
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Parse_MalformedList_IsNull(string reason, string json)
    {
        Assert.True(CommandTree.Parse(JArray.Parse(json)) is null, reason);
        Assert.False(CommandTree.Validate(JArray.Parse(json)), reason);
    }

    [Theory]
    [InlineData(CommandTree.MaxDepth, true)]
    [InlineData(CommandTree.MaxDepth + 1, false)]
    public void Parse_NestedBodies_StopAtTheDepthBound(int depth, bool parses)
    {
        var list = new JArray();
        for (int level = 0; level < depth; level++)
        {
            list.Add(Cmd(999, level));
        }

        for (int level = depth; level >= 0; level--)
        {
            list.Add(End(level));
        }

        Assert.Equal(parses, CommandTree.Parse(list) is not null);
    }

    [Fact]
    public void Flatten_ParsedList_GivesTheListBack()
    {
        JArray list = List(
            Cmd(101, 0, "", 0, 0, 2), Cmd(401, 0, "Hello"),
            Cmd(111, 0, 0, 1, 0), Cmd(112, 1), Wait(2, 1), End(2), Cmd(413, 1), End(1), Cmd(411, 0), End(1), Cmd(412, 0),
            End(0));

        Assert.True(JToken.DeepEquals(list, CommandTree.Flatten(CommandTree.Parse(list)!)));
    }

    [Fact]
    public void Flatten_NodeFromADeeperBody_TakesTheIndentOfItsNewPlace()
    {
        CommandNode inner = CommandTree.Parse(List(Cmd(112, 0), Wait(1, 4), End(1), Cmd(413, 0), End(0)))![0].Branches[0].Body[0];

        JArray flat = CommandTree.Flatten(inner, 3);

        Assert.Equal(3, (int)Assert.Single(flat)["indent"]!);
        Assert.Equal(1, (int)inner.Head["indent"]!);
    }
}
