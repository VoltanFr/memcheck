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
    [TestMethod()]
    public void EllipsisReplacementPreservesOtherDotsAndLineEndings()
    {
        ReplaceTextInAllVisibleCards.Request request = new EllipsesReplacementRequest(Guid.NewGuid(), maxModifiedCardCount: 100);
        const string input = "...\r\nfn(...args)\nWait... \n...\n....\n......\n[title](https://example.com/...)\nEnd...";
        const string expected = "…\r\nfn(...args)\nWait... \n…\n....\n......\n[title](https://example.com/...)\nEnd…";
        Assert.AreEqual(expected, request.ReplaceInCardSide(input));
        Assert.AreEqual(expected, request.ReplaceInCardSide(expected));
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
        var cardId = await CardHelper.CreateIdAsync(db, owner, frontSide: "...Front...", backSide: "Back...", additionalInfo: "Info... …", references: "Ref. 1..2...");
        var hiddenId = await CardHelper.CreateIdAsync(db, owner, userWithViewIds: owner.AsArray(), frontSide: "Private...");
        var shortId = await CardHelper.CreateIdAsync(db, owner, frontSide: "...");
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
        await CardHelper.CreateIdAsync(db, owner, frontSide: "X...");
        // Replace only the two runs of three dots immediately before line breaks on the back. The four-dot front and the inline code must stay intact.
        var id = await CardHelper.CreateIdAsync(db, owner, frontSide: "....");
        // Simulate a card saved before line endings were normalized.
        const string originalBack = "...\r\nfn(...args)\nWait...\r\nDone....";
        using (var setup = new MemCheckDbContext(db))
            await setup.Cards.Where(card => card.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(card => card.BackSide, originalBack));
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
        await CardHelper.CreateIdAsync(db, owner, frontSide: "First...");
        await CardHelper.CreateIdAsync(db, owner, frontSide: "Second...");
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
