using MemCheck.Application.Cards;
using MemCheck.Application.QueryValidation;
using Microsoft.EntityFrameworkCore;
using System;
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
        var cardIds = DbContext.Cards
            .AsNoTracking()
            .Where(card => !card.UsersWithView.Any() || card.UsersWithView.Any(userWithView => userWithView.UserId == request.UserId))
            .Where(card =>
                EF.Functions.Like(card.FrontSide, $"%{request.TextToReplace}%")
                || EF.Functions.Like(card.BackSide, $"%{request.TextToReplace}%")
                || EF.Functions.Like(card.AdditionalInfo, $"%{request.TextToReplace}%")
                || EF.Functions.Like(card.References, $"%{request.TextToReplace}%")
            )
            .Select(card => card.Id)
            .ToImmutableArray();

        var changedCardIds = ImmutableArray.CreateBuilder<Guid>();

        foreach (var cardId in cardIds)
        {
            //Reload card because in case of massive matches we don't want to hold all the cards in memory.

            var card = await DbContext.Cards
                .AsNoTracking()
                .Include(card => card.CardLanguage)
                .Include(card => card.TagsInCards)
                .Include(card => card.UsersWithView)
                .SingleAsync(card => card.Id == cardId);

            var updateRequest = new UpdateCard.Request(
                cardId,
                request.UserId,
                card.FrontSide.Replace(request.TextToReplace, request.ReplacementText, StringComparison.OrdinalIgnoreCase),
                card.BackSide.Replace(request.TextToReplace, request.ReplacementText, StringComparison.OrdinalIgnoreCase),
                card.AdditionalInfo.Replace(request.TextToReplace, request.ReplacementText, StringComparison.OrdinalIgnoreCase),
                card.References.Replace(request.TextToReplace, request.ReplacementText, StringComparison.OrdinalIgnoreCase),
                card.CardLanguage.Id,
                card.TagsInCards.Select(t => t.TagId),
                card.UsersWithView.Select(uwv => uwv.UserId),
                request.VersionDescription);

            // A card may have changed since the initial query.
            if (updateRequest.FrontSide == card.FrontSide && updateRequest.BackSide == card.BackSide
                && updateRequest.AdditionalInfo == card.AdditionalInfo && updateRequest.References == card.References)
                continue;

            // A front such as "..." would become too short to save.
            if (updateRequest.FrontSide.Length < CardInputValidator.MinFrontSideLength)
                continue;

            await new UpdateCard(CallContext, newVersionUtcDate).RunAsync(updateRequest);
            changedCardIds.Add(cardId);
        }

        var result = new Result(changedCardIds.ToImmutable());
        return new ResultWithMetrologyProperties<Result>(result,
            ("TextToReplace", request.TextToReplace),
            ("ReplacementText", request.ReplacementText),
            ("VersionDescription", request.VersionDescription),
            IntMetric("ModifiedCardCount", changedCardIds.Count));
    }
    #region Request and result classes
    public sealed record Request(Guid UserId, string TextToReplace, string ReplacementText, string VersionDescription) : IRequest
    {
        public const int MinTextToReplaceLength = 3;
        public const string ExceptionMesgPrefix_TextToReplaceTooShort = "Text to replace is less than";
        public const string ExceptionMesgPrefix_InvalidVersionDescriptionLength = "Invalid VersionDescription length:";
        public static Request ForEllipses(Guid userId)
        {
            return new Request(userId, "...", "…", "Replace three consecutive dots with an ellipsis");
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
    public sealed record Result(ImmutableArray<Guid> ChangedCardGuids);
    #endregion
}
