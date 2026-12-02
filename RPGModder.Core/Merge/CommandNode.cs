using Newtonsoft.Json.Linq;

namespace RPGModder.Core.Merge;

/// <summary>
/// One command of a list with what belongs to it (guide 3.6): the continuation lines of its block, its branches, and
/// the end marker that closes them. The code 0 command that ends a body or the list is a node of its own with
/// nothing below it. <c>End</c> is kept, and not rebuilt, so a list comes back unchanged (GR-T1).
/// </summary>
internal sealed record CommandNode(
    JObject Head,
    IReadOnlyList<JObject> Continuations,
    IReadOnlyList<CommandBranch> Branches,
    JObject? End);
