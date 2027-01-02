using MemCheck.Application.Helpers;
using MemCheck.Application.Searching;
using MemCheck.Basics;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace MemCheck.AzureFunctions;

[TestClass()]
public class ReplaceCardEllipsesTests
{
    // Seed unnormalized text directly so the save-time normalizer does not remove the test cases before the job runs.
    private static async Task<Guid> CreateLegacyCardAsync(DbContextOptions<MemCheckDbContext> db, Guid owner, string frontSide, string backSide = "Back", string additionalInfo = "", string references = "", bool isPrivate = false)
    {
        var id = await CardHelper.CreateIdAsync(db, owner, userWithViewIds: isPrivate ? owner.AsArray() : null);
        using var context = new MemCheckDbContext(db);
        await context.Cards.Where(card => card.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(card => card.FrontSide, frontSide).SetProperty(card => card.BackSide, backSide).SetProperty(card => card.AdditionalInfo, additionalInfo).SetProperty(card => card.References, references));
        return id;
    }
    [TestMethod()]
    public void EllipsisBatchTakesTheOldestHundredEligibleCards()
    {
        ReplaceTextInAllVisibleCards.Request request = new EllipsesReplacementRequest(Guid.NewGuid(), maxModifiedCardCount: 100);
        var matches = Enumerable.Range(1, 101)
            .Select(i => new Card { Id = Guid.NewGuid(), FrontSide = "Front...", VersionUtcDate = DateTime.UnixEpoch.AddDays(i) })
            .Reverse()
            .Prepend(new Card { FrontSide = "X..." })
            .Prepend(new Card { FrontSide = "..." })
            .ToArray();

        var batch = request.Filter(matches.AsQueryable()).ToArray();
        Assert.AreEqual(100, batch.Length);
        Assert.AreEqual(DateTime.UnixEpoch.AddDays(1), batch[0].VersionUtcDate);
        Assert.AreSame(matches[^1], batch[0]);
        Assert.AreEqual("Front...", batch[0].FrontSide);
        var remaining = matches.Except(batch).AsQueryable();
        Assert.AreEqual(DateTime.UnixEpoch.AddDays(101), request.Filter(remaining).Single().VersionUtcDate);
    }
    [TestMethod()]
    public async Task ReplaceEllipsesOnceInVisibleCardsWithValidFronts()
    {
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var bot = await UserHelper.CreateInDbAsync(db);
        var cardId = await CreateLegacyCardAsync(db, owner, "...Front...", backSide: "Back...", additionalInfo: "Info... …", references: "Ref. 1..2...");
        var hiddenId = await CreateLegacyCardAsync(db, owner, "Private...", isPrivate: true);
        var shortId = await CreateLegacyCardAsync(db, owner, "...");
        var request = new EllipsesReplacementRequest(bot, maxModifiedCardCount: 100);

        using (var context = new MemCheckDbContext(db))
        {
            var result = await new ReplaceTextInAllVisibleCards(context.AsCallContext()).RunAsync(request);
            Assert.AreEqual(cardId, result.ChangedCardGuids.Single());
        }

        var card = await CardHelper.GetCardFromDbWithAllfieldsAsync(db, cardId);
        Assert.AreEqual("...Front…", card.FrontSide);
        Assert.AreEqual("Back…", card.BackSide);
        Assert.AreEqual("Info... …", card.AdditionalInfo);
        Assert.AreEqual("Ref. 1..2…", card.References);
        Assert.AreEqual(bot, card.VersionCreator.Id);
        await CardHelper.AssertCardHasFrontSide(db, hiddenId, "Private...");
        await CardHelper.AssertCardHasFrontSide(db, shortId, "...");

        using var secondContext = new MemCheckDbContext(db);
        var secondResult = await new ReplaceTextInAllVisibleCards(secondContext.AsCallContext()).RunAsync(request);
        Assert.IsTrue(secondResult.ChangedCardGuids.IsEmpty);
    }
    [TestMethod()]
    public async Task OnlyLineEndEllipsesConsumeBatchSlots()
    {
        // Verify filtering before the batch limit, selective replacement within a card, and no new versions for skipped cards.
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var bot = await UserHelper.CreateInDbAsync(db);
        // Skip the oldest card. Its dots are inside code or a link, followed by a Markdown hard break, or part of a longer run.
        await CardHelper.CreateIdAsync(db, owner, versionDate: DateTime.UnixEpoch, frontSide: "fn(...args)", backSide: "[title](https://example.com/...)", additionalInfo: "Wait...  \nNext", references: "......");
        // Skip this card because "X…" would be shorter than the three-character minimum.
        await CreateLegacyCardAsync(db, owner, "X...");
        // Replace only the two runs of three dots immediately before line breaks on the back. The four-dot front and the inline code must stay intact.
        const string originalBack = "...\r\nfn(...args)\nWait...\r\nDone....";
        var id = await CreateLegacyCardAsync(db, owner, "....", backSide: originalBack);
        var request = new EllipsesReplacementRequest(bot, maxModifiedCardCount: 1);

        using var context = new MemCheckDbContext(db);
        var result = await new ReplaceTextInAllVisibleCards(context.AsCallContext()).RunAsync(request);
        Assert.AreEqual(id, result.ChangedCardGuids.Single());
        var card = await CardHelper.GetCardFromDbWithAllfieldsAsync(db, id);
        Assert.AreEqual("....", card.FrontSide);
        Assert.AreEqual("…\nfn(...args)\nWait…\nDone....", card.BackSide);
        Assert.AreEqual(originalBack, (await context.CardPreviousVersions.SingleAsync()).BackSide);
    }
    [TestMethod()]
    public async Task CardEditedAfterSelectionIsDeferredUntilNextRun()
    {
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var bot = await UserHelper.CreateInDbAsync(db);
        await CreateLegacyCardAsync(db, owner, "First...");
        await CreateLegacyCardAsync(db, owner, "Second...");
        var request = new EllipsesReplacementRequest(bot, maxModifiedCardCount: 100);

        using (var context = new MemCheckDbContext(db))
        {
            // Edit whichever card is still pending after the first replacement.
            context.SavedChanges += (_, _) =>
            {
                using var editor = new MemCheckDbContext(db);
                editor.Cards.Where(card => card.VersionCreator.Id == owner)
                    .ExecuteUpdate(setters => setters
                        .SetProperty(card => card.FrontSide, "Edited...")
                        .SetProperty(card => card.VersionUtcDate, card => card.VersionUtcDate.AddMinutes(1)));
            };
            var result = await new ReplaceTextInAllVisibleCards(context.AsCallContext()).RunAsync(request);
            Assert.AreEqual(1, result.ChangedCardGuids.Length);
        }

        using var nextContext = new MemCheckDbContext(db);
        var pendingId = await nextContext.Cards.Where(card => card.FrontSide == "Edited...").Select(card => card.Id).SingleAsync();
        var nextResult = await new ReplaceTextInAllVisibleCards(nextContext.AsCallContext()).RunAsync(request);
        Assert.AreEqual(pendingId, nextResult.ChangedCardGuids.Single());
        await CardHelper.AssertCardHasFrontSide(db, pendingId, "Edited…");
    }
}
