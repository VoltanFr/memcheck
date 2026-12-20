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
    public async Task PermanentlyDeletesOnlyEligibleAccountsAndTheirDefaultDecks()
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
        db.UserTokens.Add(new Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>
        {
            UserId = expired.Id,
            LoginProvider = "Test",
            Name = "Token",
            Value = "Value"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var expected = new UnconfirmedAccountCleanup.Candidate(expired.Id, expired.UserName, expired.RegistrationUtcDate);
        var before = await db.Users.CountAsync();
        var deleted = await UnconfirmedAccountCleanup.DeleteAsync(context, bot.Id, now);
        Assert.AreEqual(1, deleted.Count);
        Assert.AreEqual(expected, deleted[0]);
        Assert.AreEqual(0, (await UnconfirmedAccountCleanup.DeleteAsync(context, bot.Id, now)).Count);

        using var verification = new MemCheckDbContext(options);
        Assert.AreEqual(before - 1, await verification.Users.CountAsync());
        Assert.IsFalse(await verification.Users.AnyAsync(u => u.Id == expired.Id));
        Assert.IsFalse(await verification.Decks.AnyAsync(d => d.Owner.Id == expired.Id));
        Assert.IsFalse(await verification.UserTokens.AnyAsync(t => t.UserId == expired.Id));
        Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Owner.Id == active.Id));
    }

    [TestMethod]
    public async Task DeletesAtMostOneHundredOldestAccountsPerRun()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var newest = Guid.NewGuid();
        for (var i = 0; i <= 100; i++)
        {
            var user = UserHelper.Create();
            user.Id = i == 0 ? newest : Guid.NewGuid();
            user.EmailConfirmed = false;
            user.RegistrationUtcDate = now.AddDays(-31 - i);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var context = db.AsCallContext();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => UnconfirmedAccountCleanup.DeleteAsync(context, Guid.Empty, now));
        var deleted = await UnconfirmedAccountCleanup.DeleteAsync(context, Guid.NewGuid(), now);
        Assert.AreEqual(100, deleted.Count);
        Assert.AreEqual(newest, (await db.Users.SingleAsync()).Id);
    }
}
