using MemCheck.Application.Helpers;
using MemCheck.Application.QueryValidation;
using MemCheck.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace MemCheck.Application.Cards;

[TestClass()]
public class CardTextTests
{
    [TestMethod()]
    public void CreateAndUpdateNormalizeAllCardFieldsBeforeValidation()
    {
        const string front = "  Front \r\n   \r\nsecond line  ";
        const string back = "Back    \rsecond line\nthird line";
        const string info = "Info \u0085next\u2028line\u2029end";
        const string references = "  References \fnext\n  indented  ";
        var create = new CreateCard.Request(Guid.NewGuid(), front, back, info, references, Guid.NewGuid(), Array.Empty<Guid>(), Array.Empty<Guid>(), "Create card");
        var update = new UpdateCard.Request(Guid.NewGuid(), create.VersionCreatorId, front, back, info, references, create.LanguageId, create.Tags, create.UsersWithVisibility, "Update card");

        foreach (var request in new ICardInput[] { create, update })
        {
            Assert.AreEqual("Front\n\nsecond line", request.FrontSide);
            Assert.AreEqual("Back  \nsecond line\nthird line", request.BackSide);
            Assert.AreEqual("Info\nnext\nline\nend", request.AdditionalInfo);
            Assert.AreEqual("References\nnext\n  indented", request.References);
        }
    }
    [TestMethod()]
    [DataRow("Plain\nSingle \nDouble  \nTriple   \nMore      \nEnd", "Plain\nSingle\nDouble  \nTriple  \nMore  \nEnd")]
    [DataRow("A\n \n  \n     \nB", "A\n\n\n\nB")]
    [DataRow("A \r\n  Indented  text   \rB", "A\n  Indented  text  \nB")]
    [DataRow("A\t\nB\u00a0\nC\t \nD", "A\t\nB\u00a0\nC\t\nD")]
    [DataRow("  \r\n     \n  ", "")]
    public void NormalizeTrailingSpacesIsIdempotent(string input, string expected)
    {
        var normalized = CardText.Normalize(input);
        Assert.AreEqual(expected, normalized);
        Assert.AreEqual(normalized, CardText.Normalize(normalized));
    }
    [TestMethod()]
    public void UpdateNormalizesFieldsOverriddenOnACopy()
    {
        var request = new UpdateCard.Request(Guid.NewGuid(), Guid.NewGuid(), "Front", "Back", "", "", Guid.NewGuid(), Array.Empty<Guid>(), Array.Empty<Guid>(), "Update card");
        var copy = request with { BackSide = "Back\r\nline", AdditionalInfo = "Info\rline", References = "Ref\r\nline" };

        Assert.AreEqual("Back\nline", copy.BackSide);
        Assert.AreEqual("Info\nline", copy.AdditionalInfo);
        Assert.AreEqual("Ref\nline", copy.References);
    }
    [TestMethod()]
    public async Task ChangingOnlyLineEndingsAndSingleTrailingSpacesDoesNotCreateAVersion()
    {
        var db = DbHelper.GetEmptyTestDB();
        var owner = await UserHelper.CreateInDbAsync(db);
        var card = await CardHelper.CreateAsync(db, owner, frontSide: "First\r\nSecond");
        Assert.AreEqual("First\nSecond", card.FrontSide);

        using var context = new MemCheckDbContext(db);
        var request = UpdateCardHelper.RequestForFrontSideChange(card, "First \rSecond");
        await Assert.ThrowsExactlyAsync<RequestInputException>(async () => await new UpdateCard(context.AsCallContext()).RunAsync(request));
        Assert.IsFalse(await context.CardPreviousVersions.AnyAsync());
    }
}
