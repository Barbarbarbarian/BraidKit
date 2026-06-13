using System.Text.Json;

namespace BraidKit.Core.DataSource;

/// <summary>Shared JSON helpers for the data-source services (was nested inside NcbiService).</summary>
internal static class JsonExtensions
{
    public static JsonElement? GetPropertyOrNull(this JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var prop) ? prop : null;
}
