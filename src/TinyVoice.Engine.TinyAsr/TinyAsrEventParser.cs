using System.Text.Json;
using TinyVoice.Core.Models;

namespace TinyVoice.Engine.TinyAsr;

/// <summary>
/// Parses UTF-8 JSON payloads returned by tinyasr_session_push, tinyasr_session_finish,
/// and tinyasr_file_next into strongly typed Core models.
/// </summary>
public static class TinyAsrEventParser
{
    public static IReadOnlyList<SpeechSessionEvent> ParseSessionEvents(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "[]")
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var events = new List<SpeechSessionEvent>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (!el.TryGetProperty("type", out var typeProp))
            {
                continue;
            }

            switch (typeProp.GetString())
            {
                case "commit":
                    events.Add(new CommitEvent(ParseWordsElement(el, "words")));
                    break;

                case "replace":
                    events.Add(new ReplaceEvent(ParseWordsElement(el, "words")));
                    break;

                case "partial":
                    events.Add(new PartialEvent(
                        ParseWordsElement(el, "open"),
                        ParseWordsElement(el, "tail")));
                    break;

                case "language":
                    if (el.TryGetProperty("lang", out var langProp))
                    {
                        var code = langProp.GetString();
                        if (!string.IsNullOrEmpty(code))
                        {
                            events.Add(new LanguageChangedEvent(code));
                        }
                    }
                    break;

                case "eou":
                    var at = el.TryGetProperty("at", out var atProp) ? atProp.GetDouble() : 0.0;
                    var p = el.TryGetProperty("p", out var pProp) ? pProp.GetDouble() : 0.0;
                    events.Add(new EndOfTurnEvent(at, p));
                    break;
            }
        }

        return events;
    }

    public static IReadOnlyList<WordToken> ParseWordArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "[]")
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array
            ? ParseWordArrayElement(doc.RootElement)
            : [];
    }

    private static List<WordToken> ParseWordsElement(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return ParseWordArrayElement(arr);
    }

    private static List<WordToken> ParseWordArrayElement(JsonElement array)
    {
        var list = new List<WordToken>(array.GetArrayLength());
        foreach (var item in array.EnumerateArray())
        {
            var text = item.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            var start = item.TryGetProperty("start", out var s) ? s.GetDouble() : 0.0;
            var end = item.TryGetProperty("end", out var e) ? e.GetDouble() : 0.0;
            var join = item.TryGetProperty("join", out var j) && j.ValueKind == JsonValueKind.True;
            list.Add(new WordToken(text, start, end, join));
        }
        return list;
    }
}
