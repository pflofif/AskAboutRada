using Rada.Core.Names;

namespace Rada.Core.OpenData;

/// <summary>A roll-call id with the profile that belongs to it, if any.</summary>
public sealed record DeputyRow(int RadaId, string FullName, DeputyProfile? Profile);

/// <summary>A profile ↔ roll-call id link that the roster rejected or repaired, for manual review.</summary>
public sealed record DeputyIdIssue(int RadaId, string IdName, int PortalId, string ProfileName, string Resolution);

/// <summary>
/// Joins the roll-call dictionary (authoritative for id → name) with deputy profiles.
/// <para>
/// A profile claims ids through <c>rada_id</c>; the claim stands when forename and patronymic
/// match the name the id carries (the surname may have changed: Клименко → Сірко). The source
/// has wrong claims: Коваленко Анна Миколаївна claims 467, which is Сірко Юлія Леонідівна's,
/// while her own id 234 has no profile. Rejected claims are reported; an id left without a
/// profile takes the one profile with exactly its full name.
/// </para>
/// </summary>
public static class DeputyRoster
{
    public static (IReadOnlyList<DeputyRow> Rows, IReadOnlyList<DeputyIdIssue> Issues) Build(
        IReadOnlyList<VoteIdentity> identities,
        IReadOnlyList<DeputyProfile> profiles)
    {
        var issues = new List<DeputyIdIssue>();
        var nameById = identities.ToDictionary(i => i.RadaId, i => i.FullName);
        var profileById = new Dictionary<int, DeputyProfile>();

        foreach (var profile in profiles)
        {
            foreach (var radaId in profile.RadaIds)
            {
                if (!nameById.TryGetValue(radaId, out var idName))
                {
                    issues.Add(new DeputyIdIssue(radaId, "", profile.PortalId, profile.FullName, "id not in the roll-call dictionary"));
                }
                else if (!SamePerson(idName, profile))
                {
                    issues.Add(new DeputyIdIssue(radaId, idName, profile.PortalId, profile.FullName, "rejected: names differ"));
                }
                else
                {
                    profileById[radaId] = profile;
                }
            }
        }

        var byFullName = profiles.ToLookup(p => Normalize(p.FullName));
        foreach (var identity in identities.Where(i => !profileById.ContainsKey(i.RadaId)))
        {
            var candidates = byFullName[Normalize(identity.FullName)].ToList();
            if (candidates.Count == 1)
            {
                profileById[identity.RadaId] = candidates[0];
                issues.Add(new DeputyIdIssue(identity.RadaId, identity.FullName, candidates[0].PortalId, candidates[0].FullName, "repaired: matched by full name"));
            }
        }

        var rows = identities
            .Select(i => new DeputyRow(i.RadaId, i.FullName, profileById.GetValueOrDefault(i.RadaId)))
            .ToList();
        return (rows, issues);
    }

    /// <summary>"Сірко Юлія Леонідівна" and a profile of Клименко Юлія Леонідівна: same forename and patronymic.</summary>
    private static bool SamePerson(string idName, DeputyProfile profile)
    {
        var parts = idName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            && Normalize(parts[1]) == Normalize(profile.FirstName)
            && Normalize(parts.ElementAtOrDefault(2) ?? "") == Normalize(profile.Patronymic ?? "");
    }

    private static string Normalize(string text) => string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ShortNameKey.NormalizeWord));
}
