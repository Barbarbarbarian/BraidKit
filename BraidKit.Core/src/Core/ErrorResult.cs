namespace BraidKit.Core.Core;

public static class ErrorResult
{
    public static string Error(string message) => $"Error: {message}";

    public static string? ValidateFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Error("File path cannot be empty");

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Error($"Invalid file path: {ex.Message}");
        }

        if (!File.Exists(fullPath))
            return Error($"File not found: {fullPath}");
        return null;
    }

    public static string FromException(Exception ex)
    {
        return ex switch
        {
            FileNotFoundException fnf =>
                Error($"File not found: {fnf.FileName}. Check the file path."),
            DirectoryNotFoundException =>
                Error($"Directory not found. Check the path and try again. ({ex.Message})"),
            UnauthorizedAccessException =>
                Error($"Permission denied. Check file access permissions. ({ex.Message})"),
            PathTooLongException =>
                Error($"Path too long. Move the file or use a shorter path. ({ex.Message})"),
            FormatException =>
                Error($"Invalid input format. Check the parameter value. ({ex.Message})"),
            ArgumentOutOfRangeException =>
                Error($"Value out of range. Check start/end parameters. ({ex.Message})"),
            ArgumentException =>
                Error($"Invalid argument. ({ex.Message})"),
            InvalidOperationException =>
                Error($"Operation failed. {ex.Message}"),
            IOException =>
                Error($"I/O error. The file may be locked or corrupt. ({ex.Message})"),
            _ =>
                Error($"An unexpected error occurred. ({ex.GetType().FullName}: {ex.Message})")
        };
    }
}
