using Newtonsoft.Json.Linq;

namespace RPGModder.Core.Merge;

/// <summary>
/// One body of a block (guide 3.6). <c>Marker</c> is <c>null</c> for an unmarked body, as the first body of a
/// Conditional Branch or a Loop. <c>Body</c> ends with its code 0 node.
/// </summary>
internal sealed record CommandBranch(
    JObject? Marker,
    IReadOnlyList<CommandNode> Body);
