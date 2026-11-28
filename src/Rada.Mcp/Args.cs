using System.Globalization;
using Rada.Core.Bills;
using Rada.Core.Mcp;

namespace Rada.Mcp;

/// <summary>
/// Checks of tool arguments. The SDK puts the limits into the input schema but does not enforce them, so every tool
/// checks its own and answers an invalid argument with a hint instead of an exception.
/// </summary>
internal static class Args
{
    public static string? Text(string? value, string name, int min, int max) =>
        value is null || value.Trim().Length < min || value.Trim().Length > max
            ? $"{name} must be {min} to {max} characters long."
            : null;

    public static string? Number(string? value) =>
        value is null || BillQuery.Parse(value).Number is null
            ? $"\"{value}\" is not a registration number (such as 5599, 5599-1, 5599-П3); search_bills finds bills by words."
            : null;

    public static string? Range(int value, string name, int min, int max) =>
        value < min || value > max ? $"{name} must be {min} to {max}." : null;

    /// <summary>A stage code in any case: r2 → R2.</summary>
    public static bool Stage(string? value, out string? stage, out string? error)
    {
        stage = value?.Trim().ToUpperInvariant();
        error = null;
        if (stage is null || McpTerms.Stages.Contains(stage))
        {
            return true;
        }

        error = $"stage must be one of {string.Join(", ", McpTerms.Stages)}.";
        return false;
    }

    /// <summary>A date written yyyy-MM-dd.</summary>
    public static bool Date(string? value, string name, out DateOnly? date, out string? error)
    {
        date = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }

        error = $"{name} must be a date written yyyy-MM-dd, such as 2021-09-23.";
        return false;
    }

    public const string CursorError = "cursor is not one this tool gave: pass next_cursor back exactly as it came, or leave it out for the first page.";
}
