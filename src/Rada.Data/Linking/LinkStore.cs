using Npgsql;
using Rada.Core.Linking;

namespace Rada.Data.Linking;

/// <summary>A IX-convocation member in ParlaMint without a link to a roll-call id.</summary>
public sealed record UnlinkedMember(string PersonId, string FullName, DateOnly? BirthDate, long Utterances);

public sealed class LinkStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<LinkPerson>> ReadPersonsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT p.person_id, p.birth_date, p.photo_urls,
                   array_agg(concat_ws(' ', n.surname, n.forename, n.patronymic) ORDER BY n.ord)
            FROM persons p JOIN person_names n USING (person_id)
            GROUP BY p.person_id, p.birth_date, p.photo_urls
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var persons = new List<LinkPerson>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var photoIds = reader.GetFieldValue<string[]>(2).Select(PersonLinker.PhotoIdFromUrl).OfType<string>().Distinct().ToList();
            persons.Add(new LinkPerson(
                reader.GetString(0),
                reader.GetFieldValue<string[]>(3),
                reader.IsDBNull(1) ? null : reader.GetFieldValue<DateOnly>(1),
                photoIds));
        }

        return persons;
    }

    public async Task<IReadOnlyList<LinkDeputy>> ReadDeputiesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, "SELECT rada_id, portal_id, full_name, birth_date, photo_id FROM deputies");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var deputies = new List<LinkDeputy>();
        while (await reader.ReadAsync(cancellationToken))
        {
            deputies.Add(new LinkDeputy(
                reader.GetInt32(0),
                reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<DateOnly>(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return deputies;
    }

    /// <summary>Replaces computed links; manual links stay and win over a computed link to the same roll-call id.</summary>
    public async Task WriteLinksAsync(IReadOnlyList<PersonLink> links, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.ExecuteAsync(connection, "DELETE FROM person_links WHERE method <> 'manual'", cancellationToken);
        await Sql.ExecuteAsync(connection, "CREATE TEMP TABLE staging_links (LIKE person_links) ON COMMIT DROP", cancellationToken);
        await Sql.CopyAsync(connection, "staging_links", ["person_id", "rada_id", "method"], links, l => [l.PersonId, l.RadaId, l.Method], cancellationToken);
        await Sql.ExecuteAsync(connection, """
            INSERT INTO person_links (person_id, rada_id, method)
            SELECT person_id, rada_id, method FROM staging_links
            WHERE rada_id NOT IN (SELECT rada_id FROM person_links)
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Persons with a IX-convocation membership and no link, the most active speakers first.</summary>
    public async Task<IReadOnlyList<UnlinkedMember>> ReadUnlinkedMembersAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT p.person_id, p.full_name, p.birth_date, count(u.utterance_id)
            FROM persons p
            LEFT JOIN utterances u ON u.person_id = p.person_id
            WHERE EXISTS (SELECT 1 FROM affiliations a
                          WHERE a.person_id = p.person_id AND a.org_id = 'ВРУ' AND a.role = 'member' AND a.term = 'ВРУ.9')
              AND NOT EXISTS (SELECT 1 FROM person_links l WHERE l.person_id = p.person_id)
            GROUP BY p.person_id, p.full_name, p.birth_date
            ORDER BY count(u.utterance_id) DESC, p.full_name
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var members = new List<UnlinkedMember>();
        while (await reader.ReadAsync(cancellationToken))
        {
            members.Add(new UnlinkedMember(reader.GetString(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<DateOnly>(2), reader.GetInt64(3)));
        }

        return members;
    }
}
