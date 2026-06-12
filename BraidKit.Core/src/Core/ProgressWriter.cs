namespace BraidKit.Core.Core;

public static class ProgressWriter
{
    public static TextWriter? Instance =>
        Console.IsErrorRedirected ? null : Console.Error;
}
