using System.Globalization;
using System.Xml.Linq;
using Rada.Core.ParlaMint;

namespace Rada.Pipeline.Ingest.ParlaMint;

/// <summary>Reads <c>ParlaMint-UA-listPerson.xml</c> and <c>ParlaMint-UA-listOrg.xml</c>.</summary>
public static class RegistryReader
{
    private static readonly XNamespace Ns = Tei.Ns;

    public static IReadOnlyList<Person> ReadPersons(XDocument document) =>
        [.. document.Descendants(Ns + "person").Select(ReadPerson)];

    public static IReadOnlyList<Org> ReadOrgs(XDocument document) =>
        [.. document.Descendants(Ns + "org").Select(ReadOrg)];

    public static IReadOnlyList<OrgRelation> ReadRelations(XDocument document) =>
        [.. document.Descendants(Ns + "relation").Select(ReadRelation)];

    private static Person ReadPerson(XElement person)
    {
        var personId = (string?)person.Attribute(Tei.XmlId)
            ?? throw new InvalidDataException("A person has no xml:id.");
        var names = person.Elements(Ns + "persName")
            .Where(n => (string?)n.Attribute(Tei.XmlLang) != "uk-Latn")
            .Select(ReadName)
            .ToList();
        if (names.Count == 0)
        {
            throw new InvalidDataException($"Person {personId} has no Ukrainian name.");
        }

        var birth = (string?)person.Element(Ns + "birth")?.Attribute("when");
        int? birthYear = birth is { Length: >= 4 } && int.TryParse(birth[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            ? year
            : null;

        var photos = person.Elements(Ns + "figure")
            .SelectMany(f => f.Elements(Ns + "graphic"))
            .Select(g => (string?)g.Attribute("url"))
            .OfType<string>()
            .ToList();

        var affiliations = person.Elements(Ns + "affiliation")
            .Select(a => new Affiliation(
                Tei.Ref((string?)a.Attribute("ref")) ?? "",
                (string?)a.Attribute("role") ?? "",
                TeiDate.Parse((string?)a.Attribute("from")),
                TeiDate.Parse((string?)a.Attribute("to"), endOfPeriod: true),
                Tei.Ref((string?)a.Attribute("ana"))))
            .Where(a => a.OrgId.Length > 0)
            .ToList();

        return new Person(
            personId,
            names,
            birth is { Length: >= 10 } ? TeiDate.Parse(birth) : null,
            birthYear,
            (string?)person.Element(Ns + "sex")?.Attribute("value"),
            photos,
            affiliations);
    }

    private static PersonName ReadName(XElement name)
    {
        var surnames = name.Elements(Ns + "surname").Where(s => (string?)s.Attribute("type") != "patronym").Select(s => s.Value.Trim());
        var patronymic = name.Elements(Ns + "surname").FirstOrDefault(s => (string?)s.Attribute("type") == "patronym")?.Value.Trim();
        return new PersonName(
            string.Join(' ', surnames),
            name.Element(Ns + "forename")?.Value.Trim() ?? "",
            string.IsNullOrEmpty(patronymic) ? null : patronymic,
            TeiDate.Parse((string?)name.Attribute("from")),
            TeiDate.Parse((string?)name.Attribute("to"), endOfPeriod: true));
    }

    private static Org ReadOrg(XElement org)
    {
        var orgId = (string?)org.Attribute(Tei.XmlId) ?? throw new InvalidDataException("An org has no xml:id.");
        var names = org.Elements(Ns + "orgName").ToList();
        string? NameOf(string lang, string full) => names.FirstOrDefault(n =>
            (string?)n.Attribute(Tei.XmlLang) == lang && ((string?)n.Attribute("full") ?? "yes") == full)?.Value.Trim();

        var existence = org.Elements(Ns + "event").FirstOrDefault();
        return new Org(
            orgId,
            (string?)org.Attribute("role") ?? "",
            NameOf("uk", "yes") ?? NameOf("en", "yes") ?? names.FirstOrDefault()?.Value.Trim() ?? orgId,
            NameOf("uk", "abb"),
            TeiDate.Parse((string?)existence?.Attribute("from")),
            TeiDate.Parse((string?)existence?.Attribute("to"), endOfPeriod: true));
    }

    private static OrgRelation ReadRelation(XElement relation)
    {
        // Renamings are dated with @when, alliances with @from / @to.
        var when = (string?)relation.Attribute("when");
        return new OrgRelation(
            (string?)relation.Attribute("name") ?? "",
            [.. (Tei.Ref((string?)relation.Attribute("mutual")) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)],
            Tei.Ref((string?)relation.Attribute("active")),
            Tei.Ref((string?)relation.Attribute("passive")),
            TeiDate.Parse((string?)relation.Attribute("from") ?? when),
            TeiDate.Parse((string?)relation.Attribute("to") ?? when, endOfPeriod: true),
            Tei.Ref((string?)relation.Attribute("ana")));
    }
}
