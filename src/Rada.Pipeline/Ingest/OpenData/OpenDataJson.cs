using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Rada.Pipeline.Ingest.OpenData;

/// <summary>
/// JSON from data.rada.gov.ua: UTF-8 with a BOM, except some chronology days in cp1251; numbers
/// arrive as numbers, as strings or as "" for "no value".
/// </summary>
internal static class OpenDataJson
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    static OpenDataJson() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static JsonDocument Load(string path) => Parse(File.ReadAllBytes(path));

    public static JsonDocument Parse(ReadOnlySpan<byte> bytes)
    {
        var body = bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;
        string text;
        try
        {
            text = StrictUtf8.GetString(body);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.GetEncoding(1251).GetString(body);
        }

        return JsonDocument.Parse(text);
    }

    public static JsonElement? Property(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    public static long? Long(this JsonElement element, string name) => element.Property(name) switch
    {
        { ValueKind: JsonValueKind.Number } number => number.GetInt64(),
        { ValueKind: JsonValueKind.String } text when long.TryParse(text.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    public static int? Int(this JsonElement element, string name) => element.Long(name) is { } value ? checked((int)value) : null;

    /// <summary>The value as text, trimmed; numbers keep their literal form; "" becomes <c>null</c>.</summary>
    public static string? Text(this JsonElement element, string name) => element.Property(name) switch
    {
        { ValueKind: JsonValueKind.String } text when !string.IsNullOrWhiteSpace(text.GetString()) => text.GetString()!.Trim(),
        { ValueKind: JsonValueKind.Number } number => number.GetRawText(),
        _ => null,
    };

    public static DateOnly? Date(this JsonElement element, string name, string format) =>
        element.Text(name) is { } text && DateOnly.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    public static DateTime? DateTime(this JsonElement element, string name, string format) =>
        element.Text(name) is { } text && System.DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : null;

    public static IEnumerable<JsonElement> Array(this JsonElement element, string name) =>
        element.Property(name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];
}
