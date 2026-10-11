namespace BraidKit.Core.Core;

using System.Net;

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

    /// <summary>
    /// Map network-layer exceptions to user-actionable messages, distinguishing
    /// timeout / 404 / HTTP error status / unreachable. Used by the online data-source
    /// commands so a failed HTTP call never escapes as an unhandled stack trace.
    /// </summary>
    public static string FromNetworkException(Exception ex)
    {
        return ex switch
        {
            // HttpClient.Timeout elapsing surfaces as TaskCanceledException whose message
            // names the timeout; user-initiated cancellation (the token) is a plain cancel.
            TaskCanceledException tce when tce.Message.Contains("HttpClient.Timeout") =>
                Error("Request timed out. The sequence may be very large — try a smaller " +
                      "--region, raise --timeout, or retry later."),
            TaskCanceledException =>
                Error("Request was canceled."),
            HttpRequestException hre when hre.StatusCode == HttpStatusCode.NotFound =>
                Error("Not found (404). The endpoint or id does not exist — check the id " +
                      "format for the selected database."),
            HttpRequestException hre when hre.StatusCode is HttpStatusCode.TooManyRequests =>
                Error("Rate limited (429) by the remote service. Wait a moment and retry; " +
                      "an NCBI API key raises the limit (see BRAIDKIT docs)."),
            HttpRequestException hre when hre.StatusCode is not null =>
                Error($"Remote service returned {(int)hre.StatusCode} ({hre.StatusCode}). " +
                      "The service may be temporarily unavailable."),
            HttpRequestException =>
                Error($"Network unreachable. Check your connection. ({ex.Message})"),
            _ =>
                FromException(ex)
        };
    }
}
