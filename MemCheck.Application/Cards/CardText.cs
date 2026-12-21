using System;

namespace MemCheck.Application.Cards;

internal static class CardText
{
    public static string Normalize(string text)
    {
        return text.Trim().Replace("...", "…", StringComparison.Ordinal);
    }
}
