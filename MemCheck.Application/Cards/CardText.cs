using System;
using System.Text.RegularExpressions;

namespace MemCheck.Application.Cards;

internal static class CardText
{
    public static string Normalize(string text)
    {
        var normalized = text.ReplaceLineEndings("\n").Trim();
        if (!normalized.Contains(" \n", StringComparison.Ordinal))
            return normalized;

        // Match the entire run of ordinary spaces. Only nonblank lines can end in a Markdown hard break.
        return Regex.Replace(normalized, @"(?<! ) +(?=\n)", match => match.Length >= 2 && match.Index > 0 && normalized[match.Index - 1] != '\n' ? "  " : string.Empty);
    }
}
