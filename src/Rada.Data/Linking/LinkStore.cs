using Microsoft.EntityFrameworkCore;
using Rada.Core.Linking;

namespace Rada.Data.Linking;

/// <summary>A IX-convocation member in ParlaMint without a link to a roll-call id.</summary>
public sealed record UnlinkedMember(string PersonId, string FullName, DateOnly? BirthDate, long Utterances);

public sealed class LinkStore(IDbContextFactory<RadaDbContext> contexts)
{
    /// <summary>Persons with every name they carried ("surname forename patronymic"), in the order of the registry.</summary>
    public async Task<IReadOnlyList<LinkPerson>> ReadPersonsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var persons = await db.Persons
            .Where(p => db.PersonNames.Any(n => n.PersonId == p.PersonId))
            .Select(p => new
            {
                p.PersonId,
                p.BirthDate,
                p.PhotoUrls,
                Names = db.PersonNames.Where(n => n.PersonId == p.PersonId).OrderBy(n => n.Ord)
                    .Select(n => new { n.Surname, n.Forename, n.Patronymic }).ToList(),
            })
            .ToListAsync(cancellationToken);

        return [.. persons.Select(p => new LinkPerson(
            p.PersonId,
            [.. p.Names.Select(n => string.Join(' ', new[] { n.Surname, n.Forename, n.Patronymic }.OfType<string>()))],
            p.BirthDate,
            [.. (p.PhotoUrls ?? []).Select(PersonLinker.PhotoIdFromUrl).OfType<string>().Distinct()]))];
    }

    public async Task<IReadOnlyList<LinkDeputy>> ReadDeputiesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Deputies
            .Select(d => new LinkDeputy(d.RadaId, d.PortalId, d.FullName, d.BirthDate, d.PhotoId))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Replaces computed links; manual links stay and win over a computed link to the same roll-call id.</summary>
    public async Task WriteLinksAsync(IReadOnlyList<PersonLink> links, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.PersonLinks.Where(l => l.Method != "manual").ExecuteDeleteAsync(cancellationToken);
        var manual = await db.PersonLinks.Select(l => l.RadaId).ToHashSetAsync(cancellationToken);
        db.PersonLinks.AddRange(links
            .Where(l => !manual.Contains(l.RadaId))
            .Select(l => new Model.PersonLink { PersonId = l.PersonId, RadaId = l.RadaId, Method = l.Method }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Persons with a IX-convocation membership and no link, the most active speakers first.</summary>
    public async Task<IReadOnlyList<UnlinkedMember>> ReadUnlinkedMembersAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var members = await db.Persons
            .Where(p => db.Affiliations.Any(a => a.PersonId == p.PersonId && a.OrgId == "ВРУ" && a.Role == "member" && a.Term == "ВРУ.9")
                && !db.PersonLinks.Any(l => l.PersonId == p.PersonId))
            .Select(p => new { p.PersonId, p.FullName, p.BirthDate, Utterances = db.Utterances.LongCount(u => u.PersonId == p.PersonId) })
            .OrderByDescending(m => m.Utterances)
            .ThenBy(m => m.FullName)
            .ToListAsync(cancellationToken);
        return [.. members.Select(m => new UnlinkedMember(m.PersonId, m.FullName, m.BirthDate, m.Utterances))];
    }
}
