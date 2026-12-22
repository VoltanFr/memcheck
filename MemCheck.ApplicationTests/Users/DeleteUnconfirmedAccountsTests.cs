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
public class DeleteUnconfirmedAccountsTests
{
    private static async Task<MemCheckUser> CreateUnconfirmedExpiredUser(DbContextOptions<MemCheckDbContext> options, MemCheckDbContext db, DateTime cutoffDate)
    {
        var id = await UserHelper.CreateInDbAsync(options);
        var createdUser = await db.Users.SingleAsync(u => u.Id == id);
        createdUser.EmailConfirmed = false;
        createdUser.RegistrationUtcDate = cutoffDate.AddDays(-1);
        return createdUser;
    }

    [TestMethod]
    public async Task PermanentlyDeletesOnlyEligibleAccountsAndTheirDefaultDecks()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var cutoffDate = now.AddDays(-DeleteUnconfirmedAccounts.DayCountBeforeDeletion);

        var expiredUser = await CreateUnconfirmedExpiredUser(options, db, cutoffDate);
        var adminUser = await CreateUnconfirmedExpiredUser(options, db, cutoffDate);
        var context = db.AsCallContext(new TestRoleChecker(adminUser.Id));
        var botUser = await CreateUnconfirmedExpiredUser(options, db, cutoffDate);
        (await CreateUnconfirmedExpiredUser(options, db, cutoffDate)).EmailConfirmed = true;
        (await CreateUnconfirmedExpiredUser(options, db, cutoffDate)).LastSeenUtcDate = cutoffDate.AddDays(1);
        (await CreateUnconfirmedExpiredUser(options, db, cutoffDate)).RegistrationUtcDate = cutoffDate;
        (await CreateUnconfirmedExpiredUser(options, db, cutoffDate)).RegistrationUtcDate = DateTime.MinValue;
        var formerContributorUser = await CreateUnconfirmedExpiredUser(options, db, cutoffDate);
        db.TagPreviousVersions.Add(new TagPreviousVersion
        {
            Tag = Guid.NewGuid(),
            CreatingUser = formerContributorUser,
            Name = "Archived",
            Description = "Previous tag",
            VersionDescription = "Created",
            VersionUtcDate = cutoffDate
        });
        var activeUser = await CreateUnconfirmedExpiredUser(options, db, cutoffDate);
        (await db.Decks.SingleAsync(d => d.Owner.Id == activeUser.Id)).Description = "Custom";
        db.UserTokens.Add(new Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>
        {
            UserId = expiredUser.Id,
            LoginProvider = "Test",
            Name = "Token",
            Value = "Value"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var expected = new DeleteUnconfirmedAccounts.Candidate(expiredUser.Id, expiredUser.UserName, expiredUser.RegistrationUtcDate);
        var before = await db.Users.CountAsync();
        var deleted = await DeleteUnconfirmedAccounts.DeleteAsync(context, botUser.Id, now);
        Assert.AreEqual(1, deleted.Count);
        Assert.AreEqual(expected, deleted[0]);
        Assert.AreEqual(0, (await DeleteUnconfirmedAccounts.DeleteAsync(context, botUser.Id, now)).Count);

        using var verification = new MemCheckDbContext(options);
        Assert.AreEqual(before - 1, await verification.Users.CountAsync());
        Assert.IsFalse(await verification.Users.AnyAsync(u => u.Id == expiredUser.Id));
        Assert.IsFalse(await verification.Decks.AnyAsync(d => d.Owner.Id == expiredUser.Id));
        Assert.IsFalse(await verification.UserTokens.AnyAsync(t => t.UserId == expiredUser.Id));
        Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Owner.Id == activeUser.Id));
    }

    [TestMethod]
    public async Task DeletesOldestAccountsUpToThePerRunLimit()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(-DeleteUnconfirmedAccounts.DayCountBeforeDeletion);
        var newest = Guid.NewGuid();
        for (var i = 0; i <= DeleteUnconfirmedAccounts.MaxCountOfDeletionsPerRun; i++)
        {
            var user = UserHelper.Create();
            user.Id = i == 0 ? newest : Guid.NewGuid();
            user.EmailConfirmed = false;
            user.RegistrationUtcDate = cutoff.AddDays(-1 - i);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var context = db.AsCallContext();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => DeleteUnconfirmedAccounts.DeleteAsync(context, Guid.Empty, now));
        var deleted = await DeleteUnconfirmedAccounts.DeleteAsync(context, Guid.NewGuid(), now);
        Assert.AreEqual(DeleteUnconfirmedAccounts.MaxCountOfDeletionsPerRun, deleted.Count);
        Assert.AreEqual(newest, (await db.Users.SingleAsync()).Id);
    }
}
