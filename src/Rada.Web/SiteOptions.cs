namespace Rada.Web;

/// <param name="ShowModelConclusions">
/// Show what the language model read in speeches (Site:ShowModelConclusions). Off until its quality is measured on
/// a gold set (M4): the API serves the conclusions either way.
/// </param>
public sealed record SiteOptions(bool ShowModelConclusions);
