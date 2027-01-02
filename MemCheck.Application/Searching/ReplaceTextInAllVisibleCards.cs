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
        var matches = request.SelectMatchingCards(visibleCards);
        // Close the reader before updating cards. Keep only the selected version keys in memory.
        var candidates = request.Filter(matches).Select(card => (card.Id, card.VersionUtcDate)).ToImmutableArray();

        var changedCardIds = ImmutableArray.CreateBuilder<Guid>();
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
        }

        var result = new Result(changedCardIds.ToImmutable());
        var count = IntMetric("ModifiedCardCount", changedCardIds.Count);
        if (request is GeneralPurposeRequest replacement)
            return new ResultWithMetrologyProperties<Result>(result, ("TextToReplace", replacement.TextToReplace), ("ReplacementText", replacement.ReplacementText), ("VersionDescription", request.VersionDescription), count);
        return new ResultWithMetrologyProperties<Result>(result, ("VersionDescription", request.VersionDescription), count);
    }
    #region Request and result classes
    public abstract record Request(Guid UserId, string VersionDescription, int MaxModifiedCardCount) : IRequest
    {
        public const int MinTextToReplaceLength = 3;
        public const string ExceptionMesgPrefix_TextToReplaceTooShort = "Text to replace is less than";
        public const string ExceptionMesgPrefix_InvalidVersionDescriptionLength = "Invalid VersionDescription length:";
        public abstract string ReplaceInCardSide(string text);
        public abstract IQueryable<Card> SelectMatchingCards(IQueryable<Card> cards);
        protected abstract bool IsCandidate(Card card);
        /// <summary>
        /// Order in SQL, then check eligibility in memory before counting a card towards the batch limit.
        /// </summary>
        public IEnumerable<Card> Filter(IQueryable<Card> matches)
        {
            var ordered = matches.OrderBy(card => card.VersionUtcDate).ThenBy(card => card.Id);
            return ordered.AsEnumerable().Where(IsCandidate).Take(MaxModifiedCardCount);
        }
        public virtual async Task CheckValidityAsync(CallContext callContext)
        {
            await QueryValidationHelper.CheckUserExistsAsync(callContext.DbContext, UserId);
            if (VersionDescription != VersionDescription.Trim())
                throw new InvalidOperationException(CardInputValidator.ExceptionMesg_VersionDescriptionNotTrimmed);
            if (VersionDescription.Length is < CardInputValidator.MinVersionDescriptionLength or > CardInputValidator.MaxVersionDescriptionLength)
                throw new RequestInputException($"{ExceptionMesgPrefix_InvalidVersionDescriptionLength} {VersionDescription.Length} (must be between {CardInputValidator.MinVersionDescriptionLength} and {CardInputValidator.MaxVersionDescriptionLength}");
        }
    }
    public sealed record GeneralPurposeRequest(Guid UserId, string TextToReplace, string ReplacementText, string VersionDescription, int MaxModifiedCardCount) : Request(UserId, VersionDescription, MaxModifiedCardCount)
    {
        public override async Task CheckValidityAsync(CallContext callContext)
        {
            await base.CheckValidityAsync(callContext);
            if (TextToReplace.Length < MinTextToReplaceLength)
                throw new RequestInputException($"{ExceptionMesgPrefix_TextToReplaceTooShort} {MinTextToReplaceLength} chars long: '{TextToReplace}'");
        }
        protected override bool IsCandidate(Card card) => CardTextNormalizer.Normalize(ReplaceInCardSide(card.FrontSide)).Length >= CardInputValidator.MinFrontSideLength;
        public override string ReplaceInCardSide(string text) => text.Replace(TextToReplace, ReplacementText, StringComparison.OrdinalIgnoreCase);
        public override IQueryable<Card> SelectMatchingCards(IQueryable<Card> cards)
        {
            return cards.Where(card =>
                EF.Functions.Like(card.FrontSide, $"%{TextToReplace}%")
                || EF.Functions.Like(card.BackSide, $"%{TextToReplace}%")
                || EF.Functions.Like(card.AdditionalInfo, $"%{TextToReplace}%")
                || EF.Functions.Like(card.References, $"%{TextToReplace}%"))
                .Select(card => new Card { Id = card.Id, VersionUtcDate = card.VersionUtcDate, FrontSide = card.FrontSide });
        }
    }
    public sealed record NormalizationRequest(Guid UserId, int MaxModifiedCardCount) : Request(UserId, "Normalize card text", MaxModifiedCardCount)
    {
        public override string ReplaceInCardSide(string text) => CardTextNormalizer.Normalize(text);
        public override IQueryable<Card> SelectMatchingCards(IQueryable<Card> cards)
        {
            // Any field may need normalization. Keep all text rules in CardTextNormalizer.
            return cards.Select(card => new Card { Id = card.Id, VersionUtcDate = card.VersionUtcDate, FrontSide = card.FrontSide, BackSide = card.BackSide, AdditionalInfo = card.AdditionalInfo, References = card.References });
        }
        protected override bool IsCandidate(Card card)
        {
            var front = ReplaceInCardSide(card.FrontSide);
            var back = ReplaceInCardSide(card.BackSide);
            var info = ReplaceInCardSide(card.AdditionalInfo);
            var references = ReplaceInCardSide(card.References);
            if (front.Length is < CardInputValidator.MinFrontSideLength or > CardInputValidator.MaxFrontSideLength || back.Length is < CardInputValidator.MinBackSideLength or > CardInputValidator.MaxBackSideLength || info.Length > CardInputValidator.MaxAdditionalInfoLength || references.Length > CardInputValidator.MaxReferencesLength)
                return false;
            return front != card.FrontSide || back != card.BackSide || info != card.AdditionalInfo || references != card.References;
        }
    }
    public sealed record Result(ImmutableArray<Guid> ChangedCardGuids);
    #endregion
}
