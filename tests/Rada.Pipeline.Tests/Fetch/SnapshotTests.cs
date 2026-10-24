using Rada.Pipeline.Fetch;

namespace Rada.Pipeline.Tests.Fetch;

public sealed class SnapshotTests : IDisposable
{
    private readonly DirectoryInfo _corpus = Directory.CreateTempSubdirectory("parlamint-");

    public void Dispose() => _corpus.Delete(recursive: true);

    [Fact]
    public void Snapshot_version_does_not_depend_on_file_order()
    {
        var a = SnapshotVersion.Compute([("b.xml", "22"), ("a.xml", "11")]);
        var b = SnapshotVersion.Compute([("a.xml", "11"), ("b.xml", "22")]);

        Assert.Equal(a, b);
        Assert.Equal(16, a.Length);
        Assert.NotEqual(a, SnapshotVersion.Compute([("a.xml", "11"), ("b.xml", "23")]));
    }

    [Fact]
    public async Task ParlaMint_snapshot_reads_edition_and_fingerprints_every_xml_file()
    {
        await File.WriteAllTextAsync(Path.Combine(_corpus.FullName, ParlaMintSnapshotReader.CorpusRootFile), """
            <?xml version="1.0" encoding="UTF-8"?>
            <teiCorpus xmlns="http://www.tei-c.org/ns/1.0">
              <teiHeader><fileDesc><editionStmt><edition>4.0.1</edition></editionStmt></fileDesc></teiHeader>
            </teiCorpus>
            """);
        Directory.CreateDirectory(Path.Combine(_corpus.FullName, "2021"));
        await File.WriteAllTextAsync(Path.Combine(_corpus.FullName, "2021", "ParlaMint-UA_2021-07-01-m1.xml"), "<TEI/>");

        var snapshot = await ParlaMintSnapshotReader.ReadAsync(_corpus, CancellationToken.None);

        Assert.NotNull(snapshot);
        Assert.Equal("4.0.1", snapshot.Edition);
        Assert.Equal(2, snapshot.FileCount);

        var again = await ParlaMintSnapshotReader.ReadAsync(_corpus, CancellationToken.None);
        Assert.Equal(snapshot.Version, again!.Version);
    }

    [Fact]
    public async Task Missing_corpus_gives_no_snapshot()
    {
        var missing = new DirectoryInfo(Path.Combine(_corpus.FullName, "absent"));

        Assert.Null(await ParlaMintSnapshotReader.ReadAsync(missing, CancellationToken.None));
    }
}
