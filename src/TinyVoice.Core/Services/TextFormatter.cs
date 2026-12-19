using System.Text;
using TinyVoice.Core.Models;

namespace TinyVoice.Core.Services;

/// <summary>
/// Formats TinyASR word tokens cleanly, respecting join flags (CJK, Khmer, punctuation,
/// and TinyPar paragraph newlines), spacing across consecutive commits, and RTL detection.
/// </summary>
public static class TextFormatter
{
    private static readonly HashSet<char> NoSpaceBeforeChars =
    [
        '.', ',', '!', '?', ';', ':', ')', ']', '}', '»', '”', '’', '%',
        '。', '，', '！', '？', '；', '：', '、', '）', '】', '」', '』'
    ];

    private static readonly HashSet<char> NoSpaceAfterChars =
    [
        '(', '[', '{', '«', '“', '‘', '（', '【', '「', '『'
    ];

    /// <summary>
    /// Joins a sequence of TinyASR word tokens into natural display/insertion text.
    /// </summary>
    public static string JoinWords(IEnumerable<WordToken> words)
    {
        var sb = new StringBuilder();
        var hasContent = false;
        char lastChar = '\0';

        foreach (var word in words)
        {
            if (string.IsNullOrEmpty(word.Text))
            {
                continue;
            }

            if (IsNewlineToken(word.Text))
            {
                // Trim trailing horizontal spaces before inserting newline(s)
                while (sb.Length > 0 && sb[^1] == ' ')
                {
                    sb.Length--;
                }
                sb.Append(word.Text);
                hasContent = true;
                lastChar = word.Text[^1];
                continue;
            }

            var firstChar = word.Text[0];
            var needsSpace = hasContent
                             && !word.Join
                             && lastChar is not (' ' or '\n' or '\r')
                             && !NoSpaceAfterChars.Contains(lastChar)
                             && !NoSpaceBeforeChars.Contains(firstChar);

            if (needsSpace)
            {
                sb.Append(' ');
            }

            sb.Append(word.Text);
            hasContent = true;
            lastChar = word.Text[^1];
        }

        return sb.ToString();
    }

    /// <summary>
    /// Formats a committed segment for direct insertion into another application,
    /// adding optional trailing space for smooth multi-sentence dictation.
    /// </summary>
    public static string FormatForInjection(string segment, bool addTrailingSpace, bool hasPriorText)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            return string.Empty;
        }

        var normalized = segment.Replace("\r\n", "\n").Replace('\r', '\n');
        var trimmed = normalized.TrimStart(' ');

        if (hasPriorText && trimmed.Length > 0 && !trimmed.StartsWith('\n') && !NoSpaceBeforeChars.Contains(trimmed[0]))
        {
            // Prior insertion already carries a trailing space when addTrailingSpace is true;
            // callers manage inter-segment spacing explicitly via needsLeadingSpace.
        }

        if (addTrailingSpace && !trimmed.EndsWith('\n') && !trimmed.EndsWith(' '))
        {
            return trimmed + " ";
        }

        return trimmed;
    }

    /// <summary>
    /// Appends a new committed text chunk onto an existing transcript with clean spacing.
    /// </summary>
    public static string AppendSegment(string existing, string next)
    {
        if (string.IsNullOrEmpty(next))
        {
            return existing;
        }
        if (string.IsNullOrEmpty(existing))
        {
            return next;
        }
        if (next.StartsWith('\n') || existing.EndsWith('\n') || existing.EndsWith(' '))
        {
            return existing + next;
        }
        if (NoSpaceBeforeChars.Contains(next[0]) || NoSpaceAfterChars.Contains(existing[^1]))
        {
            return existing + next;
        }
        return existing + " " + next;
    }

    /// <summary>
    /// Returns true if the text predominantly uses a right-to-left script (Arabic, Persian, Hebrew, Urdu, etc.).
    /// </summary>
    public static bool IsRightToLeft(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsDigit(ch))
            {
                continue;
            }
            return IsRtlCharacter(ch);
        }

        return false;
    }

    /// <summary>
    /// Returns true if the ISO language code is written right-to-left.
    /// </summary>
    public static bool IsRightToLeftLanguage(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
        {
            return false;
        }
        var code = languageCode.Split('-', '_')[0].ToLowerInvariant();
        return code is "ar" or "fa" or "he" or "ur" or "ku" or "yi" or "ps" or "sd";
    }

    private static bool IsNewlineToken(string text)
    {
        foreach (var ch in text)
        {
            if (ch is not ('\n' or '\r'))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsRtlCharacter(char ch) =>
        ch is (>= '\u0590' and <= '\u08FF')
            or (>= '\uFB1D' and <= '\uFDFF')
            or (>= '\uFE70' and <= '\uFEFF');
}
