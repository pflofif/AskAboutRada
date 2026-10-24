using System.Security.Cryptography;
using System.Xml;

namespace Rada.Pipeline.Fetch;

/// <summary>
/// Fingerprints the local ParlaMint-UA copy. The corpus is not downloaded by the pipeline
/// (it is a large CLARIN.SI release), so the manifest records exactly which files were used.
/// </summary>
public static class ParlaMintSnapshotReader
{
    public const string CorpusRootFile = "ParlaMint-UA.xml";

    public static async Task<ParlaMintSnapshot?> ReadAsync(DirectoryInfo directory, CancellationToken cancellationToken)
    {
        if (!directory.Exists)
        {
            return null;
        }

        var files = new List<(string Path, string Sha256)>();
        long totalBytes = 0;
        foreach (var file in directory.EnumerateFiles("*.xml", SearchOption.AllDirectories))
        {
            await using var stream = file.OpenRead();
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            files.Add((Path.GetRelativePath(directory.FullName, file.FullName).Replace('\\', '/'), Convert.ToHexStringLower(hash)));
            totalBytes += file.Length;
        }

        var edition = ReadEdition(Path.Combine(directory.FullName, CorpusRootFile));
        return new ParlaMintSnapshot(edition, files.Count, totalBytes, SnapshotVersion.Compute(files));
    }

    /// <summary>The corpus edition from <c>teiHeader/fileDesc/editionStmt/edition</c>, e.g. "4.0.1".</summary>
    public static string? ReadEdition(string corpusRootPath)
    {
        if (!File.Exists(corpusRootPath))
        {
            return null;
        }

        using var reader = XmlReader.Create(corpusRootPath, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "edition")
            {
                return reader.ReadElementContentAsString().Trim();
            }
        }

        return null;
    }
}
