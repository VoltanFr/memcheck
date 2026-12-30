using MemCheck.Application.QueryValidation;
using MemCheck.Domain;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace MemCheck.Application.Searching;

public sealed record EllipsesReplacementRequest : ReplaceTextInAllVisibleCards.Request
{
    public EllipsesReplacementRequest(Guid userId, int maxModifiedCardCount) : base(userId, "...", "…", "Replace three consecutive dots with an ellipsis", maxModifiedCardCount)
    {
    }
    internal override string Replace(string text) => Regex.Replace(text, @"(?<!\.)\.{3}(?=\r?\n|\z)", ReplacementText);
    internal override IQueryable<Card> FilterMatches(IQueryable<Card> cards)
    {
        // Pad both boundaries and normalize CRLF only for SQL selection. [^.] excludes longer runs.
        const string pattern = "%[^.]...\n%";
        return cards.Where(card =>
            EF.Functions.Like(" " + card.FrontSide.Replace("\r\n", "\n") + "\n", pattern)
            || EF.Functions.Like(" " + card.BackSide.Replace("\r\n", "\n") + "\n", pattern)
            || EF.Functions.Like(" " + card.AdditionalInfo.Replace("\r\n", "\n") + "\n", pattern)
            || EF.Functions.Like(" " + card.References.Replace("\r\n", "\n") + "\n", pattern));
    }
    protected override IQueryable<Card> FilterValidFronts(IQueryable<Card> matches)
    {
        // With a three-character minimum, only "..." and a single non-dot followed by "..." can become too short.
        return matches.Where(card => card.FrontSide.Length >= CardInputValidator.MinFrontSideLength + 2 || !card.FrontSide.EndsWith("...") || card.FrontSide.EndsWith("...."));
    }
}
