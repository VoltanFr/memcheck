using System.Text.RegularExpressions;

namespace MemCheck.Application.Cards;

internal static class CardTextNormalizer
{
    /// <summary>
    /// Converts line endings to LF and trims whitespace around the entire card field.
    /// Before each LF, removes a single space and clears lines made entirely of spaces.
    /// On nonblank lines, keeps exactly two trailing spaces when there are two or more to preserve Markdown hard breaks.
    /// </summary>
    public static string Normalize(string text)
    {
        var normalized = text.ReplaceLineEndings("\n").Trim();
        return Regex.Replace(normalized, @"(?<! ) +(?=\n)", match => match.Length >= 2 && match.Index > 0 && normalized[match.Index - 1] != '\n' ? "  " : string.Empty);
    }
}
