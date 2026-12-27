using MemCheck.Application.Helpers;
using MemCheck.Basics;
using MemCheck.Database;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Threading.Tasks;

namespace MemCheck.Application.Tags;

[TestClass()]
public class GetRecommendedTagsForDemoTests
{
    [TestMethod()]
    public async Task HighestRatedTagComesFirst()
    {
        var db = DbHelper.GetEmptyTestDB();
        var user = await UserHelper.CreateUserInDbAsync(db);
        var lower = await TagHelper.CreateAsync(db, user);
        var higher = await TagHelper.CreateAsync(db, user);
        foreach (var tagId in new[] { lower, higher })
        {
            for (var i = 0; i < 10; i++)
            {
                var cardId = await CardHelper.CreateIdAsync(db, user.Id, tagIds: tagId.AsArray());
                await RatingHelper.RecordForUserAsync(db, user.Id, cardId, tagId == higher ? 5 : 4);
            }
        }
        await TagHelper.RefreshAllAsync(db);

        using var dbContext = new MemCheckDbContext(db);
        var result = await new GetRecommendedTagsForDemo(dbContext.AsCallContext()).RunAsync(new GetRecommendedTagsForDemo.Request(10, 4));
        Assert.AreEqual(2, result.Tags.Length);
        Assert.AreEqual(higher, result.Tags[0].TagId);
        Assert.AreEqual(lower, result.Tags[1].TagId);
    }
    [TestMethod()]
    public async Task EmptyDb()
    {
        using var dbContext = new MemCheckDbContext(DbHelper.GetEmptyTestDB());
        var result = await new GetRecommendedTagsForDemo(dbContext.AsCallContext()).RunAsync(new GetRecommendedTagsForDemo.Request(100, 3));
        Assert.IsFalse(result.Tags.Any());
    }
    [TestMethod()]
    public async Task DbHasOneTagWithNotEnoughCards()
    {
        var db = DbHelper.GetEmptyTestDB();
        var user = await UserHelper.CreateUserInDbAsync(db);
        var tagId = await TagHelper.CreateAsync(db, user);
        var cardIds = await 9.TimesAsync(async () => await CardHelper.CreateIdAsync(db, user.Id, tagIds: tagId.AsArray()));
        foreach (var cardId in cardIds)
            await RatingHelper.RecordForUserAsync(db, user.Id, cardId, RandomHelper.Int(3, 5));

        using var dbContext = new MemCheckDbContext(db);
        var result = await new GetRecommendedTagsForDemo(dbContext.AsCallContext()).RunAsync(new GetRecommendedTagsForDemo.Request(10, 3));
        Assert.IsFalse(result.Tags.Any());
    }
    [TestMethod()]
    public async Task DbHasOneTagWithTooLowRating()
    {
        var db = DbHelper.GetEmptyTestDB();
        var user = await UserHelper.CreateUserInDbAsync(db);
        var tagId = await TagHelper.CreateAsync(db, user);
        var cardIds = await 10.TimesAsync(async () => await CardHelper.CreateIdAsync(db, user.Id, tagIds: tagId.AsArray()));
        await cardIds.ForEachWaitingForEachAsync(async cardId => await RatingHelper.RecordForUserAsync(db, user.Id, cardId, RandomHelper.Int(1, 3)));

        using var dbContext = new MemCheckDbContext(db);
        var result = await new GetRecommendedTagsForDemo(dbContext.AsCallContext()).RunAsync(new GetRecommendedTagsForDemo.Request(10, 4));
        Assert.IsFalse(result.Tags.Any());
    }
    [TestMethod()]
    public async Task DbHasOneTagToBeSelected()
    {
        var db = DbHelper.GetEmptyTestDB();
        var user = await UserHelper.CreateUserInDbAsync(db);
        var tagId = await TagHelper.CreateAsync(db, user);
        var cardIds = await 10.TimesAsync(async () => await CardHelper.CreateIdAsync(db, user.Id, tagIds: tagId.AsArray()));
        await cardIds.ForEachWaitingForEachAsync(async cardId => await RatingHelper.RecordForUserAsync(db, user.Id, cardId, RandomHelper.Int(4, 5)));
        await TagHelper.RefreshAllAsync(db);

        using var dbContext = new MemCheckDbContext(db);
        var result = await new GetRecommendedTagsForDemo(dbContext.AsCallContext()).RunAsync(new GetRecommendedTagsForDemo.Request(10, 4));
        Assert.AreEqual(1, result.Tags.Length);
    }
}
