using System.Text.RegularExpressions;
using Rada.Core.Names;

namespace Rada.Core.Linking;

/// <summary>A ParlaMint person as the linker sees it: every name spelling, birth date, IX-convocation photo ids.</summary>
public sealed record LinkPerson(string PersonId, IReadOnlyList<string> FullNames, DateOnly? BirthDate, IReadOnlyList<string> PhotoIds);

/// <summary>A roll-call id. Ids sharing a <see cref="PortalId"/> belong to one person (a surname change).</summary>
public sealed record LinkDeputy(int RadaId, int? PortalId, string FullName, DateOnly? BirthDate, string? PhotoId);

public sealed record PersonLink(string PersonId, int RadaId, string Method);

public sealed record LinkConflict(string PersonId, string Detail);

/// <summary>
/// Links ParlaMint persons to roll-call ids by two independent keys: the photo id in
/// <c>static.rada.gov.ua/dep_img9/&lt;photo_id&gt;.jpg</c> and the full name with the birth date.
/// A person and a deputy link when either key matches and the keys do not disagree; a deputy
/// claimed by two persons is not linked at all. Every refusal is reported as a conflict.
/// </summary>
public static partial class PersonLinker
{
    public static string? PhotoIdFromUrl(string url) => PhotoUrl().Match(url) is { Success: true } m ? m.Groups["id"].Value : null;

    public static (IReadOnlyList<PersonLink> Links, IReadOnlyList<LinkConflict> Conflicts) Link(
        IReadOnlyList<LinkPerson> persons,
        IReadOnlyList<LinkDeputy> deputies)
    {
        // A deputy "group" is one person on the Rada side: every roll-call id with the same portal id.
        var groups = deputies
            .GroupBy(d => d.PortalId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? $"id:{d.RadaId}")
            .Select(g => new DeputyGroup(g.Key, [.. g]))
            .ToList();
        var byPhoto = groups
            .SelectMany(g => g.Ids.Where(d => d.PhotoId is not null).Select(d => (d.PhotoId!, g)))
            .ToLookup(x => x.Item1, x => x.g);
        var byNameAndBirth = groups
            .SelectMany(g => g.Ids.Where(d => d.BirthDate is not null).Select(d => ((Normalize(d.FullName), d.BirthDate!.Value), g)))
            .ToLookup(x => x.Item1, x => x.g);

        var conflicts = new List<LinkConflict>();
        var claims = new List<(string PersonId, DeputyGroup Group, string Method)>();
        foreach (var person in persons)
        {
            var viaPhoto = person.PhotoIds.SelectMany(id => byPhoto[id]).Distinct().ToList();
            var viaName = person.BirthDate is { } birth
                ? person.FullNames.SelectMany(n => byNameAndBirth[(Normalize(n), birth)]).Distinct().ToList()
                : [];

            if (viaPhoto.Count > 1 || viaName.Count > 1)
            {
                conflicts.Add(new LinkConflict(person.PersonId, $"several deputies match: {Describe(viaPhoto.Union(viaName))}"));
            }
            else if (viaPhoto.Count == 1 && viaName.Count == 1 && viaPhoto[0] != viaName[0])
            {
                conflicts.Add(new LinkConflict(person.PersonId, $"photo says {Describe(viaPhoto)}, name and birth say {Describe(viaName)}"));
            }
            else if (viaPhoto.Count == 1 || viaName.Count == 1)
            {
                var group = viaPhoto.Count == 1 ? viaPhoto[0] : viaName[0];
                var method = (viaPhoto.Count == 1, viaName.Count == 1) switch
                {
                    (true, true) => "photo+name_birth",
                    (true, false) => "photo",
                    _ => "name_birth",
                };
                claims.Add((person.PersonId, group, method));
            }
        }

        var links = new List<PersonLink>();
        foreach (var byGroup in claims.GroupBy(c => c.Group))
        {
            if (byGroup.Count() > 1)
            {
                conflicts.AddRange(byGroup.Select(c => new LinkConflict(
                    c.PersonId, $"{Describe([byGroup.Key])} is claimed by {string.Join(", ", byGroup.Select(x => x.PersonId))}")));
                continue;
            }

            var claim = byGroup.Single();
            links.AddRange(claim.Group.Ids.Select(d => new PersonLink(claim.PersonId, d.RadaId, claim.Method)));
        }

        return (links, conflicts);
    }

    private static string Normalize(string fullName) =>
        string.Join(' ', fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ShortNameKey.NormalizeWord));

    private static string Describe(IEnumerable<DeputyGroup> groups) =>
        string.Join("; ", groups.Select(g => string.Join(" / ", g.Ids.Select(d => $"{d.FullName} [{d.RadaId}]"))));

    private sealed record DeputyGroup(string Key, IReadOnlyList<LinkDeputy> Ids);

    [GeneratedRegex(@"/dep_img9/(?<id>[^/.]+)\.\w+$")]
    private static partial Regex PhotoUrl();
}
