namespace MemCheck.Application.Cards;

internal static class CardText
{
    public static string Normalize(string text) => text.ReplaceLineEndings("\n").Trim();
}
