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
        var candidates = request.Filter(matchingCards).ToImmutableArray();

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
                candidate.FrontSide,
                request.ReplaceInCardSide(card.BackSide),
                request.ReplaceInCardSide(card.AdditionalInfo),
                request.ReplaceInCardSide(card.References),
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
        public abstract string ReplaceInCardSide(string text);
        public abstract IQueryable<Card> SelectMatchingCards(IQueryable<Card> cards);
        private IEnumerable<Candidate> FilterValidFronts(IEnumerable<Candidate> matches)
        {
            foreach (var card in matches)
            {
                var front = ReplaceInCardSide(card.FrontSide).Trim();
                if (front.Length >= CardInputValidator.MinFrontSideLength)
                    yield return card with { FrontSide = front };
            }
        }
        public IEnumerable<Candidate> Filter(IQueryable<Card> matches)
        {
            if (MaxModifiedCardCount != int.MaxValue)
                matches = matches.OrderBy(card => card.VersionUtcDate).ThenBy(card => card.Id);

            // Stream only the fields needed for validation. Apply the limit after the actual replacement so short fronts never consume a slot.
            var candidates = matches.Select(card => new Candidate(card.Id, card.VersionUtcDate, card.FrontSide));
            return FilterValidFronts(candidates).Take(MaxModifiedCardCount);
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
    public sealed record Candidate(Guid Id, DateTime VersionUtcDate, string FrontSide);
    public sealed record Result(ImmutableArray<Guid> ChangedCardGuids);
    #endregion
}
