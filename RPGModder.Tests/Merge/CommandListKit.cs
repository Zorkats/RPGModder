using Newtonsoft.Json.Linq;

namespace RPGModder.Tests.Merge;

/// <summary>Builders for command lists in the editor's form. Codes are the engine's; parameters are invented (TST-2).</summary>
internal static class CommandListKit
{
    public static JObject Cmd(int code, int indent, params object[] parameters)
    {
        return new JObject
        {
            ["code"] = code,
            ["indent"] = indent,
            ["parameters"] = new JArray(parameters)
        };
    }

    public static JObject End(int indent)
    {
        return Cmd(0, indent);
    }

    /// <summary>Wait, a command with no lines or bodies; the frame count tells waits apart.</summary>
    public static JObject Wait(int indent, int frames)
    {
        return Cmd(230, indent, frames);
    }

    public static JArray List(params JObject[] commands)
    {
        return new JArray(commands.Select(command => command.DeepClone()));
    }

    public static string Text(JToken token)
    {
        return token.ToString(Newtonsoft.Json.Formatting.None);
    }
}
