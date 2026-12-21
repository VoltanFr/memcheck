using MemCheck.Application.Decks;
using MemCheck.Application.QueryValidation;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ApplicationInsights;
using MemCheck.Application;
using MemCheck.Application.Tags;

namespace MemCheck.WebUI.Controllers;

[Route("[controller]")]
public class HomeController : MemCheckController
{
    #region Fields
    private readonly CallContext callContext;
    private readonly UserManager<MemCheckUser> userManager;
    #endregion
    public HomeController(MemCheckDbContext dbContext, UserManager<MemCheckUser> userManager, IStringLocalizer<HomeController> localizer, TelemetryClient telemetryClient) : base(localizer)
    {
        callContext = new CallContext(dbContext, new MemCheckTelemetryClient(telemetryClient), this, new ProdRoleChecker(userManager));
        this.userManager = userManager;
    }
    #region GetAll
    [HttpGet("GetAll")]
    public async Task<IActionResult> GetAllAsync()
    {
        var user = await userManager.GetUserAsync(HttpContext.User);
        if (user == null)
        {
            var recommendedTagsForDemo = await new GetRecommendedTagsForDemo(callContext).RunAsync(new GetRecommendedTagsForDemo.Request(100, 4.7));
            return Ok(new GetAllResult(null, false, 0, Array.Empty<GetDecksWithLearnCounts.Result>(), DateTime.UtcNow, recommendedTagsForDemo.Tags.Select(resultTag => new GetAllResult_Tag(resultTag.TagId, resultTag.TagName))));
        }

        var userDecks = await new GetDecksWithLearnCounts(callContext).RunAsync(new GetDecksWithLearnCounts.Request(user.Id));
        var anythingToLearn = userDecks.Any(deck => deck.ExpiredCardCount > 0 || deck.UnknownCardCount > 0);
        var cardCount = userDecks.Sum(deck => deck.CardCount);

        return Ok(new GetAllResult(user.UserName, anythingToLearn, cardCount, userDecks, DateTime.UtcNow, Array.Empty<GetAllResult_Tag>()));
    }
    #region Result classes
    public sealed class GetAllResult
    {
        private static TimeSpan GetReloadWaitTime(IEnumerable<GetDecksWithLearnCounts.Result> userDecks)
        {
            if (!userDecks.Any())
                //Refreshing is useless
                return TimeSpan.Zero;

            if (userDecks.Any(deck => deck.ExpiredCardCount > 0))
                return TimeSpan.FromMinutes(10);

            var sleepTimeForDecks = userDecks.Min(deck => deck.ExpiredCardCount > 0 ? TimeSpan.FromMinutes(10) : deck.NextExpiryUTCDate - DateTime.UtcNow);
            return new[] { TimeSpan.FromMinutes(1), sleepTimeForDecks }.Max().Add(TimeSpan.FromMinutes(1));    //Not less than 2'
        }
        public GetAllResult(string? userName, bool anythingToLearn, int totalCardCountInDecksOfUser, IEnumerable<GetDecksWithLearnCounts.Result> userDecks, DateTime dataUTCDate, IEnumerable<GetAllResult_Tag> recommendedTagsForDemo)
        {
            UserName = userName;
            AnythingToLearn = anythingToLearn;
            TotalCardCountInDecksOfUser = totalCardCountInDecksOfUser;
            //Formula below: if a deck is expired, it will not make us refresh before 10'. And anyway we won't refresh before 2'
            ReloadWaitTime = (int)GetReloadWaitTime(userDecks).TotalMilliseconds;
            UserDecks = userDecks;
            DataUTCDate = dataUTCDate;
            RecommendedTagsForDemo = recommendedTagsForDemo;
        }
        public string? UserName { get; }    //null if no user
        public bool AnythingToLearn { get; }
        public int TotalCardCountInDecksOfUser { get; }
        public int ReloadWaitTime { get; }  //milliseconds
        public IEnumerable<GetDecksWithLearnCounts.Result> UserDecks { get; }
        public DateTime DataUTCDate { get; }
        public IEnumerable<GetAllResult_Tag> RecommendedTagsForDemo { get; } //Empty if a user is logged in
    }
    public sealed record GetAllResult_Tag(Guid TagId, string TagName);
    #endregion
    #endregion
}
