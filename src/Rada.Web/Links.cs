using Rada.Core.Pages;

namespace Rada.Web;

/// <summary>
/// Site paths, relative to the base href "/". A bill number can contain a slash (5599/П): each
/// segment is escaped on its own, so the route still sees the slash.
/// </summary>
public static class Links
{
    public static string Bill(string number) => "bills/" + string.Join('/', number.Split('/').Select(Uri.EscapeDataString));

    /// <summary>A debate on its bill page; a fragment alone would resolve against the base href, i.e. the home page.</summary>
    public static string Debate(string number, StagePage stage) => $"{Bill(number)}#{DebateAnchor(stage)}";

    /// <summary>A debate on a page of its own, for families too large for one page.</summary>
    public static string DebatePage(string familyKey, StagePage stage) =>
        $"bills/{Uri.EscapeDataString(familyKey)}/debates/{stage.Date:yyyy-MM-dd}/{stage.QuestionId}";

    public static string DebateAnchor(StagePage stage) => $"d{stage.Date:yyyyMMdd}-{stage.QuestionId}";

    public static string Deputy(int radaId) => $"deputies/{radaId}";

    public static string DeputyVotes(int radaId, bool keyOnly, bool deviationsOnly, int page = 1) =>
        $"deputies/{radaId}/votes?votes={(keyOnly ? "key" : "all")}&deviations={(deviationsOnly ? "true" : "false")}&page={page}";

    public static string Speech(string speechId) => "speeches/" + Uri.EscapeDataString(speechId);

    public static string Search(string query) => "?q=" + Uri.EscapeDataString(query);
}
