using Microsoft.EntityFrameworkCore;
using Rada.Core.ParlaMint;

namespace Rada.Data.Ingest;

/// <summary>Writes the ParlaMint registry (persons, organisations) and sitting transcripts.</summary>
public sealed class ParlaMintStore(IDbContextFactory<RadaDbContext> contexts)
{
    /// <summary>
    /// Persons and organisations are upserted (utterances point at them); their names,
    /// affiliations and relations are replaced. Affiliations to unknown organisations are dropped
    /// and counted.
    /// </summary>
    public async Task<int> WriteRegistryAsync(
        IReadOnlyList<Person> persons,
        IReadOnlyList<Org> orgs,
        IReadOnlyList<OrgRelation> relations,
        IReadOnlyList<SourceFile> files,
        CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = db.Connection();

        await Sql.UpsertAsync(connection, "orgs",
            ["org_id", "kind", "name", "acronym", "from_date", "to_date"], ["org_id"],
            orgs, o => [o.OrgId, o.Kind, o.Name, o.Acronym, o.From, o.To], cancellationToken);

        await db.OrgRelations.ExecuteDeleteAsync(cancellationToken);
        await Sql.CopyAsync(connection, "org_relations",
            ["relation", "mutual", "active", "passive", "from_date", "to_date", "term"],
            relations, r => [r.Relation, r.Mutual.ToArray(), r.Active, r.Passive, r.From, r.To, r.Term], cancellationToken);

        await Sql.UpsertAsync(connection, "persons",
            ["person_id", "full_name", "surname", "forename", "patronymic", "short_key", "birth_date", "birth_year", "sex", "photo_urls"],
            ["person_id"],
            persons,
            p => [p.PersonId, p.CurrentName.FullName, p.CurrentName.Surname, p.CurrentName.Forename, p.CurrentName.Patronymic,
                  p.CurrentName.ShortKey, p.BirthDate, (short?)p.BirthYear, p.Sex, p.PhotoUrls.ToArray()],
            cancellationToken);

        await db.PersonNames.ExecuteDeleteAsync(cancellationToken);
        await Sql.CopyAsync(connection, "person_names",
            ["person_id", "ord", "surname", "forename", "patronymic", "short_key", "from_date", "to_date"],
            persons.SelectMany(p => p.Names.Select((n, i) => (p.PersonId, Ord: (short)(i + 1), Name: n))),
            x => [x.PersonId, x.Ord, x.Name.Surname, x.Name.Forename, x.Name.Patronymic, x.Name.ShortKey, x.Name.From, x.Name.To],
            cancellationToken);

        var orgIds = orgs.Select(o => o.OrgId).ToHashSet(StringComparer.Ordinal);
        var affiliations = persons
            .SelectMany(p => p.Affiliations.Select(a => (p.PersonId, Affiliation: a)))
            .DistinctBy(x => (x.PersonId, x.Affiliation.OrgId, x.Affiliation.Role, x.Affiliation.From))
            .ToList();
        var known = affiliations.Where(x => orgIds.Contains(x.Affiliation.OrgId)).ToList();

        await db.Affiliations.ExecuteDeleteAsync(cancellationToken);
        await Sql.CopyAsync(connection, "affiliations",
            ["person_id", "org_id", "role", "from_date", "to_date", "term"],
            known, x => [x.PersonId, x.Affiliation.OrgId, x.Affiliation.Role, x.Affiliation.From, x.Affiliation.To, x.Affiliation.Term],
            cancellationToken);

        await IngestedFiles.MarkAsync(db, files, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return affiliations.Count - known.Count;
    }

    public async Task<HashSet<string>> ReadPersonIdsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Persons.Select(p => p.PersonId).ToHashSetAsync(cancellationToken);
    }

    /// <summary>
    /// Replaces one sitting. Its utterances lose their question assignment and paragraphs their
    /// embeddings; the align and embed stages recompute what is missing.
    /// </summary>
    public async Task WriteSittingAsync(SittingTranscript transcript, long snapshotId, SourceFile file, CancellationToken cancellationToken)
    {
        var sitting = transcript.Sitting;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = db.Connection();

        await db.StageNotes.Where(n => n.SittingId == sitting.SittingId).ExecuteDeleteAsync(cancellationToken);
        await db.Segments
            .Where(s => db.Utterances.Any(u => u.UtteranceId == s.UtteranceId && u.SittingId == sitting.SittingId))
            .ExecuteDeleteAsync(cancellationToken);
        await db.Utterances.Where(u => u.SittingId == sitting.SittingId).ExecuteDeleteAsync(cancellationToken);

        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO sittings (sitting_id, sitting_date, meeting_no, term, session, source_url, snapshot_id)
            VALUES ({sitting.SittingId}, {sitting.Date}, {(short)sitting.MeetingNo}, {(short?)sitting.Term}, {(short?)sitting.Session},
                    {sitting.SourceUrl}, {snapshotId})
            ON CONFLICT (sitting_id) DO UPDATE SET
                sitting_date = EXCLUDED.sitting_date, meeting_no = EXCLUDED.meeting_no, term = EXCLUDED.term,
                session = EXCLUDED.session, source_url = EXCLUDED.source_url, snapshot_id = EXCLUDED.snapshot_id
            """, cancellationToken);

        await Sql.CopyAsync(connection, "utterances",
            ["utterance_id", "sitting_id", "ord", "person_id", "role", "started_at", "time_exact"],
            transcript.Utterances,
            u => [u.UtteranceId, sitting.SittingId, u.Ord, u.PersonId, u.Role.ToString().ToLowerInvariant(), u.StartedAt, u.TimeExact],
            cancellationToken);

        await Sql.CopyAsync(connection, "segments",
            ["segment_id", "utterance_id", "ord", "lang", "text", "started_at"],
            transcript.Utterances.SelectMany(u => u.Segments.Select(s => (u.UtteranceId, Segment: s))),
            x => [x.Segment.SegmentId, x.UtteranceId, x.Segment.Ord, x.Segment.Lang, x.Segment.Text, x.Segment.StartedAt],
            cancellationToken);

        await Sql.CopyAsync(connection, "stage_notes",
            ["sitting_id", "ord", "utterance_id", "segment_id", "kind", "text"],
            transcript.Notes,
            n => [sitting.SittingId, n.Ord, n.UtteranceId, n.SegmentId, n.Kind, n.Text],
            cancellationToken);

        await IngestedFiles.MarkAsync(db, [file], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
