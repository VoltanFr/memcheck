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
public class NormalizeCardTextsTests
{
    // Seed unnormalized text directly so the save-time normalizer does not remove the test cases before the job runs.
    private static async Task<Guid> CreateLegacyCardAsync(DbContextOptions<MemCheckDbContext> db, Guid owner, string frontSide, string backSide = "Back", string additionalInfo = "", string references = "", bool isPrivate = false)
    {
        var id = await CardHelper.CreateIdAsync(db, owner, userWithViewIds: isPrivate ? owner.AsArray() : null);
        using var context = new MemCheckDbContext(db);
        await context.Cards.Where(card => card.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(card => card.FrontSide, frontSide).SetProperty(card => card.BackSide, backSide).SetProperty(card => card.AdditionalInfo, additionalInfo).SetProperty(card => card.References, references));
        return id;
    }
    private static Card CardWithText(string front = "Front", string back = "Back", string info = "", string references = "") => new Card { Id = Guid.NewGuid(), FrontSide = front, BackSide = back, AdditionalInfo = info, References = references };
    [TestMethod()]
    public void EachFieldCanQualifyACardWithoutEllipses()
    {
        var request = new ReplaceTextInAllVisibleCards.NormalizationRequest(Guid.NewGuid(), MaxModifiedCardCount: 100);
        var matches = new[] { CardWithText(front: "Front\r\nNext"), CardWithText(back: "Back \nNext"), CardWithText(info: "First\n    \nLast"), CardWithText(references: "Ref   \nNext") };
        var cards = request.SelectMatchingCards(matches.AsQueryable());

        CollectionAssert.AreEquivalent(matches.Select(card => card.Id).ToArray(), request.Filter(cards).Select(card => card.Id).ToArray());
    }
    [TestMethod()]
    public void UnchangedAndInvalidCardsDoNotConsumeTheBatch()
    {
        var request = new ReplaceTextInAllVisibleCards.NormalizationRequest(Guid.NewGuid(), MaxModifiedCardCount: 1);
        var eligible = CardWithText(info: "Info...\r\nNext");
        eligible.VersionUtcDate = DateTime.UnixEpoch;
        var matches = new[] { CardWithText(), CardWithText(front: "X..."), CardWithText(back: "  "), CardWithText(info: "Wait...  \nNext"), eligible };

        Assert.AreSame(eligible, request.Filter(matches.AsQueryable()).Single());
    }
    [TestMethod()]
    public void BatchTakesTheOldestHundredEligibleCards()
    {
        ReplaceTextInAllVisibleCards.Request request = new ReplaceTextInAllVisibleCards.NormalizationRequest(Guid.NewGuid(), MaxModifiedCardCount: 100);
        var matches = Enumerable.Range(1, 101)
            .Select(i => new Card { Id = Guid.NewGuid(), FrontSide = "Front...", BackSide = "Back", AdditionalInfo = "", References = "", VersionUtcDate = DateTime.UnixEpoch.AddDays(i) })
            .Reverse()
            .Prepend(CardWithText(front: "X..."))
            .Prepend(CardWithText(front: "..."))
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
    public async Task NormalizeAllFieldsOnceInVisibleCardsWithValidFronts()
    {
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var bot = await UserHelper.CreateInDbAsync(db);
        var cardId = await CreateLegacyCardAsync(db, owner, "...Front...", backSide: "Back...\r\nNext", additionalInfo: "Info... … \nNext", references: "Ref. 1..2...   \nNext");
        var hiddenId = await CreateLegacyCardAsync(db, owner, "Private...", isPrivate: true);
        var shortId = await CreateLegacyCardAsync(db, owner, "...");
        var request = new ReplaceTextInAllVisibleCards.NormalizationRequest(bot, MaxModifiedCardCount: 100);

        using (var context = new MemCheckDbContext(db))
        {
            var result = await new ReplaceTextInAllVisibleCards(context.AsCallContext()).RunAsync(request);
            Assert.AreEqual(cardId, result.ChangedCardGuids.Single());
        }

        var card = await CardHelper.GetCardFromDbWithAllfieldsAsync(db, cardId);
        Assert.AreEqual("...Front…", card.FrontSide);
        Assert.AreEqual("Back…\nNext", card.BackSide);
        Assert.AreEqual("Info... …\nNext", card.AdditionalInfo);
        Assert.AreEqual("Ref. 1..2...  \nNext", card.References);
        Assert.AreEqual(bot, card.VersionCreator.Id);
        await CardHelper.AssertCardHasFrontSide(db, hiddenId, "Private...");
        await CardHelper.AssertCardHasFrontSide(db, shortId, "...");

        using var secondContext = new MemCheckDbContext(db);
        var secondResult = await new ReplaceTextInAllVisibleCards(secondContext.AsCallContext()).RunAsync(request);
        Assert.IsTrue(secondResult.ChangedCardGuids.IsEmpty);
    }
    [TestMethod()]
    public async Task SuccessiveRunsAdvancePastNormalizedCards()
    {
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var bot = await UserHelper.CreateInDbAsync(db);
        var first = await CreateLegacyCardAsync(db, owner, "First", backSide: "First\r\nBack");
        var second = await CreateLegacyCardAsync(db, owner, "Second", references: "Ref \nNext");
        using (var setup = new MemCheckDbContext(db))
            await setup.Cards.Where(card => card.Id == first).ExecuteUpdateAsync(setters => setters.SetProperty(card => card.VersionUtcDate, DateTime.UnixEpoch));
        var request = new ReplaceTextInAllVisibleCards.NormalizationRequest(bot, MaxModifiedCardCount: 1);

        foreach (var expected in new[] { first, second })
        {
            using var context = new MemCheckDbContext(db);
            var result = await new ReplaceTextInAllVisibleCards(context.AsCallContext()).RunAsync(request);
            Assert.AreEqual(expected, result.ChangedCardGuids.Single());
        }

        using var finalContext = new MemCheckDbContext(db);
        var finalResult = await new ReplaceTextInAllVisibleCards(finalContext.AsCallContext()).RunAsync(request);
        Assert.IsTrue(finalResult.ChangedCardGuids.IsEmpty);
        Assert.AreEqual(2, await finalContext.CardPreviousVersions.CountAsync());
    }
    [TestMethod()]
    public async Task NormalizationPreservesOriginalTextInHistory()
    {
        // Verify filtering before the batch limit, selective replacement within a card, and no new versions for skipped cards.
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var bot = await UserHelper.CreateInDbAsync(db);
        // The oldest card is already normalized, including the Markdown hard break.
        await CardHelper.CreateIdAsync(db, owner, versionDate: DateTime.UnixEpoch, frontSide: "fn(...args)", backSide: "[title](https://example.com/...)", additionalInfo: "Wait...  \nNext", references: "......");
        // Skip this card because "X…" would be shorter than the three-character minimum.
        await CreateLegacyCardAsync(db, owner, "X...");
        // Replace only the two runs of three dots immediately before line breaks on the back. The four-dot front and the inline code must stay intact.
        const string originalBack = "...\r\nfn(...args)\nWait...\r\nDone....";
        var id = await CreateLegacyCardAsync(db, owner, "....", backSide: originalBack);
        var request = new ReplaceTextInAllVisibleCards.NormalizationRequest(bot, MaxModifiedCardCount: 1);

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
        var request = new ReplaceTextInAllVisibleCards.NormalizationRequest(bot, MaxModifiedCardCount: 100);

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
