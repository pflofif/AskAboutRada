using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rada.Analysis;

/// <summary>
/// A versioned prompt: the system message and the JSON schema of the output (design M3 §5).
/// <see cref="Hash"/>, SHA-256 of the version, the message and the schema, goes into every run and its cache key.
/// </summary>
public sealed partial record SpeechPrompt(string Name, string Version, string System, JsonElement Schema, string Hash)
{
    /// <summary>The prompt as written in Prompts/: front matter with the version, then the system message.</summary>
    /// <param name="markdown">Line endings of either kind: a Windows checkout must not change the hash.</param>
    public static SpeechPrompt Parse(string name, string markdown, string schemaJson)
    {
        var text = markdown.Replace("\r\n", "\n", StringComparison.Ordinal);
        var match = FrontMatter().Match(text);
        if (!match.Success)
        {
            throw new InvalidDataException($"Prompt {name} does not start with front matter naming its version.");
        }

        var system = text[match.Length..].TrimEnd('\n');
        using var document = JsonDocument.Parse(schemaJson);
        var schema = document.RootElement.Clone();
        var version = match.Groups[1].Value;
        return new SpeechPrompt(name, version, system, schema, Sha256(version + "\n" + system + "\n" + Minified(schema)));
    }

    /// <summary>The cache key of one call's input: the prompt and the user message (subject, masked paragraphs).</summary>
    public string InputHash(string userMessage) => Sha256(Hash + "\n" + userMessage);

    internal static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string Minified(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            element.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [GeneratedRegex(@"\A---\nversion: (\d+\.\d+\.\d+)\n---\n")]
    private static partial Regex FrontMatter();
}

/// <summary>The prompts embedded from Prompts/.</summary>
public static class PromptCatalog
{
    /// <summary>Prompt v1: draft 1 with the claim, procedure and irony edits, measured as draft6 of the spike.</summary>
    public static SpeechPrompt SpeechAnalysisV1 { get; } = Load("speech-analysis.v1");

    /// <summary>
    /// Prompt v2: v1 whose claim rule no longer says "only what is said in the paragraph of the quote", measured as
    /// draft8 of the spike: half the rejected quotes with the same labels (design M3 §1).
    /// </summary>
    public static SpeechPrompt SpeechAnalysisV2 { get; } = Load("speech-analysis.v2");

    /// <summary>The prompt <c>analyze</c> calls the model with and the pages show.</summary>
    public static SpeechPrompt Current => SpeechAnalysisV2;

    /// <summary>Every prompt stored runs may have been made with, so their reports and quote checks still read them.</summary>
    public static IReadOnlyList<SpeechPrompt> All { get; } = [SpeechAnalysisV1, SpeechAnalysisV2];

    /// <summary>The prompt a stored run was made with; null for a prompt no longer in the catalog.</summary>
    public static SpeechPrompt? Find(string hash) => All.FirstOrDefault(p => p.Hash == hash);

    public static SpeechPrompt Load(string name) => SpeechPrompt.Parse(name, Read($"Prompts/{name}.md"), Read($"Prompts/{name}.schema.json"));

    private static string Read(string resource)
    {
        using var stream = typeof(PromptCatalog).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Resource {resource} is not embedded in Rada.Analysis.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
