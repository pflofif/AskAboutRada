using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Rada.Core.Mcp;

/// <summary>
/// The size budget of an answer (docs/en/plans/mcp.md §9.2): under Claude Code's warning of 10,000 tokens, far under
/// every client's hard limit. Longer lists are paged with a cursor, never cut silently.
/// </summary>
public static class McpBudget
{
    /// <summary>The hard cap of one answer, in bytes of UTF-8 JSON.</summary>
    public const int MaxBytes = 24 * 1024;

    /// <summary>What the rows of a paged answer may take: the cap less room for the header, the next steps and the stamp.</summary>
    public const int RowBytes = 20 * 1024;

    /// <summary>At most this many rows of one list per page while another list shares the page, however small.</summary>
    public const int MaxRows = 25;

    /// <summary>At most this many rows of a list that has the page to itself.</summary>
    public const int MaxRowsAlone = 100;

    public static int Bytes<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(value, type).Length;

    /// <summary>
    /// How many rows, starting at <paramref name="from"/>, fit in <paramref name="budget"/> bytes and
    /// <paramref name="maxRows"/> rows. At least one while rows remain, so that paging always moves on.
    /// </summary>
    public static int Fit<T>(IReadOnlyList<T> rows, int from, int budget, int maxRows, Func<T, int> size)
    {
        var count = 0;
        var used = 0;
        for (var i = from; i < rows.Count && count < maxRows; i++)
        {
            var bytes = size(rows[i]) + 1;
            if (count > 0 && used + bytes > budget)
            {
                break;
            }

            used += bytes;
            count++;
        }

        return count;
    }

    /// <summary>The bytes the rows from <paramref name="from"/> take, <paramref name="count"/> of them, with their commas.</summary>
    public static int Used<T>(IReadOnlyList<T> rows, int from, int count, Func<T, int> size)
    {
        var used = 0;
        for (var i = from; i < from + count && i < rows.Count; i++)
        {
            used += size(rows[i]) + 1;
        }

        return used;
    }
}

/// <summary>
/// The cursor of a paged answer: the offsets of the next page in each of its lists, written "23" or "23.17". Opaque to
/// the caller, who passes <c>next_cursor</c> back as it came.
/// </summary>
public static class McpCursor
{
    public static string? Next(IReadOnlyList<int> offsets, IReadOnlyList<int> totals)
    {
        var more = false;
        for (var i = 0; i < offsets.Count; i++)
        {
            more |= offsets[i] < totals[i];
        }

        return more ? string.Join('.', offsets.Select(o => o.ToString(CultureInfo.InvariantCulture))) : null;
    }

    /// <summary>The offsets of a cursor with <paramref name="parts"/> lists; all zero for no cursor; <c>null</c> when malformed.</summary>
    public static int[]? Parse(string? cursor, int parts)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return new int[parts];
        }

        var pieces = cursor.Split('.');
        if (pieces.Length != parts)
        {
            return null;
        }

        var offsets = new int[parts];
        for (var i = 0; i < parts; i++)
        {
            if (pieces[i].Length is 0 or > 7 || !pieces[i].All(char.IsAsciiDigit))
            {
                return null;
            }

            offsets[i] = int.Parse(pieces[i], CultureInfo.InvariantCulture);
        }

        return offsets;
    }
}
