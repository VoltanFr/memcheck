using MemCheck.Application.Helpers;
using MemCheck.Application.QueryValidation;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

[TestClass]
public class UnconfirmedAccountCleanupTests
{
    [TestMethod]
    public async Task PreviewListsOnlyEligibleAccountsWithoutChangingThem()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;

        async Task<MemCheckUser> RegisterAsync()
        {
            var id = await UserHelper.CreateInDbAsync(options);
            var user = await db.Users.SingleAsync(u => u.Id == id);
            user.EmailConfirmed = false;
            user.RegistrationUtcDate = now.AddDays(-31);
            return user;
        }

        var expired = await RegisterAsync();
        var admin = await RegisterAsync();
        var context = db.AsCallContext(new TestRoleChecker(admin.Id));
        var bot = await RegisterAsync();
        (await RegisterAsync()).EmailConfirmed = true;
        (await RegisterAsync()).LastSeenUtcDate = now.AddDays(-29);
        (await RegisterAsync()).RegistrationUtcDate = now.AddDays(-30);
        (await RegisterAsync()).RegistrationUtcDate = DateTime.MinValue;
        var formerContributor = await RegisterAsync();
        db.TagPreviousVersions.Add(new TagPreviousVersion
        {
            Tag = Guid.NewGuid(),
            CreatingUser = formerContributor,
            Name = "Archived",
            Description = "Previous tag",
            VersionDescription = "Created",
            VersionUtcDate = now.AddDays(-30)
        });
        var active = await RegisterAsync();
        (await db.Decks.SingleAsync(d => d.Owner.Id == active.Id)).Description = "Custom";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var expected = new UnconfirmedAccountCleanup.Candidate(expired.Id, expired.UserName, expired.RegistrationUtcDate);
        for (var run = 0; run < 2; run++)
        {
            var preview = await UnconfirmedAccountCleanup.PreviewAsync(context, bot.Id, now);
            Assert.AreEqual(1, preview.Count);
            Assert.AreEqual(expected, preview[0]);
            Assert.IsFalse(db.ChangeTracker.HasChanges());
        }

        using var verification = new MemCheckDbContext(options);
        var unchanged = await verification.Users.SingleAsync(u => u.Id == expired.Id);
        Assert.IsNull(unchanged.DeletionDate);
        Assert.AreEqual(expired.Email, unchanged.Email);
        Assert.AreEqual(expired.UserName, unchanged.UserName);
        Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Owner.Id == expired.Id));
    }
}
