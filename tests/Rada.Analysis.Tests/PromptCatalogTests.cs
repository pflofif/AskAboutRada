using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rada.Core.Analysis;

namespace Rada.Analysis.Tests;

public class PromptCatalogTests
{
    private static readonly SpeechPrompt V1 = PromptCatalog.SpeechAnalysisV1;
    private static readonly SpeechPrompt V2 = PromptCatalog.SpeechAnalysisV2;

    [Fact]
    public void Prompt_v1_is_the_draft6_measured_in_the_spike()
    {
        Assert.Equal("a87bebad693fc232", SpikeHash(V1));
        Assert.Equal("1.0.0", V1.Version);
    }

    [Fact]
    public void Prompt_v2_is_the_draft8_measured_in_the_spike()
    {
        Assert.Equal("34c4d9e134be6743", SpikeHash(V2));
        Assert.Equal("2.0.0", V2.Version);
        Assert.Equal(V1.System.Replace(" лише те, що сказано в абзаці з цитатою,", "", StringComparison.Ordinal), V2.System);
        Assert.True(JsonElement.DeepEquals(V1.Schema, V2.Schema));
    }

    [Fact]
    public void Analyze_calls_with_v2_and_the_catalog_still_finds_runs_of_v1()
    {
        Assert.Same(V2, PromptCatalog.Current);
        Assert.Same(V1, PromptCatalog.Find(V1.Hash));
        Assert.Same(V2, PromptCatalog.Find(V2.Hash));
        Assert.NotEqual(V1.Hash, V2.Hash);
    }

    [Fact]
    public void Schema_asks_for_the_fields_and_values_of_the_output_types()
    {
        var properties = V1.Schema.GetProperty("properties");
        var argument = properties.GetProperty("arguments").GetProperty("items");
        var stance = properties.GetProperty("stance");

        Assert.Equal(Names<SpeechAnalysisOutput>(), Required(V1.Schema));
        Assert.Equal(Names<ArgumentOutput>(), Required(argument));
        Assert.Equal(Names<QuoteOutput>(), Required(argument.GetProperty("properties").GetProperty("quote")));
        Assert.Equal(Names<StanceOutput>(), Required(stance));
        Assert.Equal(Values<ArgumentPolarity>(), Enum(argument, "polarity"));
        Assert.Equal(Values<StanceTarget>(), Enum(stance, "target"));
        Assert.Equal(Values<StanceLabel>(), Enum(stance, "label"));
        Assert.Equal(OutputValidator.MaxArguments, properties.GetProperty("arguments").GetProperty("maxItems").GetInt32());
    }

    [Fact]
    public void Line_endings_of_a_checkout_do_not_change_the_prompt()
    {
        var lf = SpeechPrompt.Parse("p", "---\nversion: 1.0.0\n---\nПерший рядок.\nДругий рядок.\n", """{"type":"object"}""");
        var crlf = SpeechPrompt.Parse("p", "---\r\nversion: 1.0.0\r\n---\r\nПерший рядок.\r\nДругий рядок.\r\n", "{\r\n  \"type\": \"object\"\r\n}\r\n");

        Assert.Equal(lf.Hash, crlf.Hash);
        Assert.Equal("Перший рядок.\nДругий рядок.", crlf.System);
    }

    [Fact]
    public void Version_text_and_schema_each_change_the_hash()
    {
        string[] hashes =
        [
            SpeechPrompt.Parse("p", "---\nversion: 1.0.0\n---\nТекст.", """{"type":"object"}""").Hash,
            SpeechPrompt.Parse("p", "---\nversion: 1.0.1\n---\nТекст.", """{"type":"object"}""").Hash,
            SpeechPrompt.Parse("p", "---\nversion: 1.0.0\n---\nТекст!", """{"type":"object"}""").Hash,
            SpeechPrompt.Parse("p", "---\nversion: 1.0.0\n---\nТекст.", """{"type":"array"}""").Hash,
        ];

        Assert.Equal(hashes.Length, hashes.Distinct().Count());
    }

    [Fact]
    public void Prompt_without_a_version_is_refused() =>
        Assert.Throws<InvalidDataException>(() => SpeechPrompt.Parse("p", "Текст без версії.", "{}"));

    [Fact]
    public void Input_hash_depends_on_the_prompt_and_the_message()
    {
        var other = SpeechPrompt.Parse("p", "---\nversion: 1.0.0\n---\nТекст.", "{}");

        Assert.Equal(V1.InputHash("Промова"), V1.InputHash("Промова"));
        Assert.NotEqual(V1.InputHash("Промова"), V1.InputHash("Промова."));
        Assert.NotEqual(V1.InputHash("Промова"), other.InputHash("Промова"));
    }

    [Fact]
    public void Settings_are_stored_as_json_and_each_change_their_hash()
    {
        Assert.Equal("""{"temperature":0.7,"think":false,"seed":42}""", new AnalysisSettings(0.7).Json);
        Assert.Equal(3, new[] { new AnalysisSettings(0.7), new AnalysisSettings(0), new AnalysisSettings(0.7, Seed: 7) }.Select(s => s.Hash).Distinct().Count());
    }

    /// <summary>research/spikes/m3_local_llm.py: sha256(SYSTEM + json.dumps(SCHEMA, ensure_ascii=False, sort_keys=True) + "user_message")[:16].</summary>
    private static string SpikeHash(SpeechPrompt prompt) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prompt.System + PythonJson(prompt.Schema) + "user_message")))[..16];

    private static IEnumerable<string> Names<T>() => typeof(T).GetProperties().Select(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name)).Order();

    private static List<string> Required(JsonElement schema)
    {
        var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).Order().ToList();
        Assert.Equal(required, schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order());
        return required;
    }

    private static IEnumerable<string> Values<T>() where T : struct, System.Enum => System.Enum.GetValues<T>().Select(v => JsonSerializer.Serialize(v).Trim('"'));

    private static IEnumerable<string> Enum(JsonElement schema, string property) =>
        schema.GetProperty("properties").GetProperty(property).GetProperty("enum").EnumerateArray().Select(e => e.GetString()!);

    /// <summary>Python's json.dumps(ensure_ascii=False, sort_keys=True) for the strings and numbers of a schema.</summary>
    private static string PythonJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(", ", element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => Quoted(p.Name) + ": " + PythonJson(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(", ", element.EnumerateArray().Select(PythonJson)) + "]",
        JsonValueKind.String => Quoted(element.GetString()!),
        _ => element.GetRawText(),
    };

    private static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
