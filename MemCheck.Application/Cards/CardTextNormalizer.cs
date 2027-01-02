using System.Text.RegularExpressions;

namespace MemCheck.Application.Cards;

internal static class CardTextNormalizer
{
    /// <summary>
    /// Converts line endings to LF and trims whitespace around the entire card field.
    /// Before each LF, removes a single space and clears lines made entirely of spaces.
    /// On nonblank lines, keeps exactly two trailing spaces when there are two or more to preserve Markdown hard breaks.
    /// Replaces exactly three dots at the end of a line or field with a single ellipsis.
    /// </summary>
    public static string Normalize(string text)
    {
        var normalized = text.ReplaceLineEndings("\n").Trim();
        normalized = NormalizeTrailingSpaces(normalized);
        return NormalizeEllipses(normalized);
    }
    private static string NormalizeTrailingSpaces(string text) => Regex.Replace(text, @"(?<! ) +(?=\n)", match => match.Length >= 2 && match.Index > 0 && text[match.Index - 1] != '\n' ? "  " : string.Empty);
    private static string NormalizeEllipses(string text) => Regex.Replace(text, @"(?<!\.)\.{3}(?=\n|\z)", "…");
}
