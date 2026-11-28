using Microsoft.Extensions.Logging;
using Rada.Core.Linking;
using Rada.Data.Linking;
using Rada.Pipeline.Review;

namespace Rada.Pipeline.Linking;

/// <summary>
/// <c>link-persons</c>: ParlaMint persons ↔ roll-call ids (docs/en/algorithms.md §1). Conflicts and IX-convocation
/// members left unlinked go to <c>person_link_conflicts.csv</c> and <c>unresolved_speakers.csv</c>.
/// </summary>
public sealed partial class LinkPersonsStage(LinkStore store, ILogger<LinkPersonsStage> logger)
{
    public async Task<IReadOnlyDictionary<string, object>> RunAsync(DirectoryInfo reviewDirectory, CancellationToken cancellationToken)
    {
        var persons = await store.ReadPersonsAsync(cancellationToken);
        var deputies = await store.ReadDeputiesAsync(cancellationToken);
        var (links, conflicts) = PersonLinker.Link(persons, deputies);
        await store.WriteLinksAsync(links, cancellationToken);

        var unlinked = await store.ReadUnlinkedMembersAsync(cancellationToken);
        await ReviewCsv.WriteAsync(reviewDirectory, "person_link_conflicts.csv", ["person_id", "detail"],
            conflicts.Select(c => (IReadOnlyList<object?>)[c.PersonId, c.Detail]), cancellationToken);
        await ReviewCsv.WriteAsync(reviewDirectory, "unresolved_speakers.csv", ["person_id", "full_name", "birth_date", "utterances"],
            unlinked.Select(m => (IReadOnlyList<object?>)[m.PersonId, m.FullName, m.BirthDate, m.Utterances]), cancellationToken);

        var linkedPersons = links.Select(l => l.PersonId).Distinct().Count();
        LogLinked(logger, linkedPersons, links.Count, conflicts.Count, unlinked.Count);

        var stats = new Dictionary<string, object>
        {
            ["persons_linked"] = linkedPersons,
            ["roll_call_ids_linked"] = links.Count,
            ["conflicts"] = conflicts.Count,
            ["unlinked_members"] = unlinked.Count,
            ["unlinked_members_who_spoke"] = unlinked.Count(m => m.Utterances > 0),
        };
        foreach (var method in links.GroupBy(l => l.Method))
        {
            stats["persons_by_" + method.Key] = method.Select(l => l.PersonId).Distinct().Count();
        }

        return stats;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Linked {Persons} persons to {Ids} roll-call ids; {Conflicts} conflicts, {Unlinked} IX-convocation members unlinked (data/review)")]
    private static partial void LogLinked(ILogger logger, int persons, int ids, int conflicts, int unlinked);
}
