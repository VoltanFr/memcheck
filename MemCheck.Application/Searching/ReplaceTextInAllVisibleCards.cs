using MemCheck.Application.Cards;
using MemCheck.Application.QueryValidation;
using MemCheck.Domain;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MemCheck.Application.Searching;

public sealed class ReplaceTextInAllVisibleCards : RequestRunner<ReplaceTextInAllVisibleCards.Request, ReplaceTextInAllVisibleCards.Result>
{
    #region Field
    private readonly DateTime? newVersionUtcDate;
    #endregion
    public ReplaceTextInAllVisibleCards(CallContext callContext, DateTime? newVersionUtcDate = null) : base(callContext)
    {
        this.newVersionUtcDate = newVersionUtcDate;
    }
    protected override async Task<ResultWithMetrologyProperties<Result>> DoRunAsync(Request request)
    {
        var candidates = DbContext.Cards
            .AsNoTracking()
            .Where(card => !card.UsersWithView.Any() || card.UsersWithView.Any(userWithView => userWithView.UserId == request.UserId));
        candidates = request.FilterMatches(candidates);
        candidates = request.ApplyBatchLimit(candidates);

        var changedCardIds = ImmutableArray.CreateBuilder<Guid>();

        foreach (var candidate in candidates.Select(card => new { card.Id, card.VersionUtcDate }).ToImmutableArray())
        {
            // Leave cards edited since selection for the next run.
            var card = await DbContext.Cards
                .AsNoTracking()
                .Include(card => card.CardLanguage)
                .Include(card => card.TagsInCards)
                .Include(card => card.UsersWithView)
                .SingleOrDefaultAsync(card => card.Id == candidate.Id && card.VersionUtcDate == candidate.VersionUtcDate);
            if (card == null)
                continue;

            var updateRequest = new UpdateCard.Request(
                card.Id,
                request.UserId,
                request.Replace(card.FrontSide),
                request.Replace(card.BackSide),
                request.Replace(card.AdditionalInfo),
                request.Replace(card.References),
                card.CardLanguage.Id,
                card.TagsInCards.Select(t => t.TagId),
                card.UsersWithView.Select(uwv => uwv.UserId),
                request.VersionDescription);

            await new UpdateCard(CallContext, newVersionUtcDate).RunAsync(updateRequest);
            changedCardIds.Add(card.Id);
        }

        var result = new Result(changedCardIds.ToImmutable());
        return new ResultWithMetrologyProperties<Result>(result,
            ("TextToReplace", request.TextToReplace),
            ("ReplacementText", request.ReplacementText),
            ("VersionDescription", request.VersionDescription),
            IntMetric("ModifiedCardCount", changedCardIds.Count));
    }
    #region Request and result classes
    public abstract record Request(Guid UserId, string TextToReplace, string ReplacementText, string VersionDescription, int MaxModifiedCardCount) : IRequest
    {
        public const int MinTextToReplaceLength = 3;
        public const string ExceptionMesgPrefix_TextToReplaceTooShort = "Text to replace is less than";
        public const string ExceptionMesgPrefix_InvalidVersionDescriptionLength = "Invalid VersionDescription length:";
        internal abstract string Replace(string text);
        internal abstract IQueryable<Card> FilterMatches(IQueryable<Card> cards);
        protected abstract IQueryable<Card> FilterValidFronts(IQueryable<Card> matches);
        /// <summary>
        /// Excludes cards whose front would be too short after replacement, then limits the batch
        /// to MaxModifiedCardCount so that skipped cards do not take up slots on every run.
        /// </summary>
        internal IQueryable<Card> ApplyBatchLimit(IQueryable<Card> matches)
        {
            var eligible = FilterValidFronts(matches);
            if (MaxModifiedCardCount == int.MaxValue)
                return eligible;

            return eligible
                .OrderBy(card => card.VersionUtcDate)
                .ThenBy(card => card.Id)
                .Take(MaxModifiedCardCount);
        }
        public async Task CheckValidityAsync(CallContext callContext)
        {
            await QueryValidationHelper.CheckUserExistsAsync(callContext.DbContext, UserId);

            if (TextToReplace.Length < MinTextToReplaceLength)
                throw new RequestInputException($"{ExceptionMesgPrefix_TextToReplaceTooShort} {MinTextToReplaceLength} chars long: '{TextToReplace}'");
            if (VersionDescription != VersionDescription.Trim())
                throw new InvalidOperationException(CardInputValidator.ExceptionMesg_VersionDescriptionNotTrimmed);
            if (VersionDescription.Length is < CardInputValidator.MinVersionDescriptionLength or > CardInputValidator.MaxVersionDescriptionLength)
                throw new RequestInputException($"{ExceptionMesgPrefix_InvalidVersionDescriptionLength} {VersionDescription.Length} (must be between {CardInputValidator.MinVersionDescriptionLength} and {CardInputValidator.MaxVersionDescriptionLength}");
        }
    }
    public sealed record GeneralPurposeRequest(Guid UserId, string TextToReplace, string ReplacementText, string VersionDescription, int MaxModifiedCardCount) : Request(UserId, TextToReplace, ReplacementText, VersionDescription, MaxModifiedCardCount)
    {
        internal override string Replace(string text) => text.Replace(TextToReplace, ReplacementText, StringComparison.OrdinalIgnoreCase);
        internal override IQueryable<Card> FilterMatches(IQueryable<Card> cards)
        {
            return cards.Where(card =>
                EF.Functions.Like(card.FrontSide, $"%{TextToReplace}%")
                || EF.Functions.Like(card.BackSide, $"%{TextToReplace}%")
                || EF.Functions.Like(card.AdditionalInfo, $"%{TextToReplace}%")
                || EF.Functions.Like(card.References, $"%{TextToReplace}%"));
        }
        protected override IQueryable<Card> FilterValidFronts(IQueryable<Card> matches) => matches.Where(card => card.FrontSide.Replace(TextToReplace, ReplacementText).Trim().Length >= CardInputValidator.MinFrontSideLength);
    }
    public sealed record EllipsesReplacementRequest : Request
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
    public sealed record Result(ImmutableArray<Guid> ChangedCardGuids);
    #endregion
}
