using MemCheck.Application.Cards;
using MemCheck.Application.QueryValidation;
using MemCheck.Domain;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
        var visibleCards = DbContext.Cards
            .AsNoTracking()
            .Where(card => !card.UsersWithView.Any() || card.UsersWithView.Any(userWithView => userWithView.UserId == request.UserId));
        var matchingCards = request.SelectMatchingCards(visibleCards);
        var matchingCardsWithMinimizedFootprint = matchingCards.Select(card => new Card { Id = card.Id, VersionUtcDate = card.VersionUtcDate, FrontSide = card.FrontSide });
        var changedCardIds = ImmutableArray.CreateBuilder<Guid>();

        var candidates = EnumerateCandidates(request, matchingCardsWithMinimizedFootprint);
        foreach (var candidate in candidates)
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
                request.ReplaceInCardSide(card.FrontSide),
                request.ReplaceInCardSide(card.BackSide),
                request.ReplaceInCardSide(card.AdditionalInfo),
                request.ReplaceInCardSide(card.References),
                card.CardLanguage.Id,
                card.TagsInCards.Select(t => t.TagId),
                card.UsersWithView.Select(uwv => uwv.UserId),
                request.VersionDescription);

            // SQL can match text that the replacement leaves unchanged. Compare the normalized values before creating a version.
            if (updateRequest.FrontSide == card.FrontSide && updateRequest.BackSide == card.BackSide && updateRequest.AdditionalInfo == card.AdditionalInfo && updateRequest.References == card.References)
                continue;

            await new UpdateCard(CallContext, newVersionUtcDate).RunAsync(updateRequest);
            changedCardIds.Add(card.Id);
            if (changedCardIds.Count == request.MaxModifiedCardCount)
                break;
        }

        var result = new Result(changedCardIds.ToImmutable());
        return new ResultWithMetrologyProperties<Result>(result,
            ("TextToReplace", request.TextToReplace),
            ("ReplacementText", request.ReplacementText),
            ("VersionDescription", request.VersionDescription),
            IntMetric("ModifiedCardCount", changedCardIds.Count));
    }
    /// <summary>
    /// Yields eligible cards in batches, oldest first. If the caller skips cards and still needs more
    /// after a full batch, the next query excludes every card already examined in this run.
    /// </summary>
    private static IEnumerable<Card> EnumerateCandidates(Request request, IQueryable<Card> matchingCards)
    {
        var candidates = request.Filter(matchingCards).ToImmutableArray();
        var visited = new HashSet<Guid>();
        while (!candidates.IsEmpty)
        {
            foreach (var candidate in candidates)
                yield return candidate;

            if (candidates.Length < request.MaxModifiedCardCount)
                yield break;
            visited.UnionWith(candidates.Select(card => card.Id));
            candidates = request.Filter(matchingCards.Where(card => !visited.Contains(card.Id))).ToImmutableArray();
        }
    }
    #region Request and result classes
    public abstract record Request(Guid UserId, string TextToReplace, string ReplacementText, string VersionDescription, int MaxModifiedCardCount) : IRequest
    {
        public const int MinTextToReplaceLength = 3;
        public const string ExceptionMesgPrefix_TextToReplaceTooShort = "Text to replace is less than";
        public const string ExceptionMesgPrefix_InvalidVersionDescriptionLength = "Invalid VersionDescription length:";
        public abstract string ReplaceInCardSide(string text);
        public abstract IQueryable<Card> SelectMatchingCards(IQueryable<Card> cards);
        private IEnumerable<Card> FilterValidFronts(IEnumerable<Card> matches)
        {
            return matches.Where(card => ReplaceInCardSide(card.FrontSide).Trim().Length >= CardInputValidator.MinFrontSideLength);
        }
        /// <summary>
        /// Returns the original cards unchanged, oldest version first, with ties ordered by card ID.
        /// Excludes cards whose front would be too short after replacement before applying the batch limit.
        /// </summary>
        public IEnumerable<Card> Filter(IQueryable<Card> matches)
        {
            var ordered = matches.OrderBy(card => card.VersionUtcDate).ThenBy(card => card.Id);
            var validCards = FilterValidFronts(ordered);
            return validCards.Take(MaxModifiedCardCount);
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
        public override string ReplaceInCardSide(string text) => text.Replace(TextToReplace, ReplacementText, StringComparison.OrdinalIgnoreCase);
        public override IQueryable<Card> SelectMatchingCards(IQueryable<Card> cards)
        {
            return cards.Where(card =>
                EF.Functions.Like(card.FrontSide, $"%{TextToReplace}%")
                || EF.Functions.Like(card.BackSide, $"%{TextToReplace}%")
                || EF.Functions.Like(card.AdditionalInfo, $"%{TextToReplace}%")
                || EF.Functions.Like(card.References, $"%{TextToReplace}%"));
        }
    }
    public sealed record Result(ImmutableArray<Guid> ChangedCardGuids);
    #endregion
}
