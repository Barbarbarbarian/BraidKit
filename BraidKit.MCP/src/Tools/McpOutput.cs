using BraidKit.Core.Core;

namespace BraidKit.MCP.Tools;

internal static class McpOutput
{
    public static string Truncate(string output)
    {
        var maxLength = BraidKitConfig.McpOutputMaxLength;
        if (output.Length <= maxLength) return output;

        var cut = maxLength - 200;
        var lastNewline = output.LastIndexOf('\n', cut);
        if (lastNewline > cut / 2) cut = lastNewline;

        return output[..cut]
               + $"\n\n[Output truncated at {maxLength / 1024} KB."
               + " Use CLI or narrow parameters for full results.]";
    }
}
