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
    private static async Task<MemCheckUser> CreateUnconfirmedNonexpiredUserAsync(DbContextOptions<MemCheckDbContext> options, MemCheckDbContext db, DateTime registrationUtcDate, bool emailConfirmed, DateTime lastSeenUtcDate)
    {
        var id = await UserHelper.CreateInDbAsync(options);
        var createdUser = await db.Users.SingleAsync(u => u.Id == id);
        createdUser.RegistrationUtcDate = registrationUtcDate;
        createdUser.EmailConfirmed = emailConfirmed;
        createdUser.LastSeenUtcDate = lastSeenUtcDate;
        return createdUser;
    }

    [TestMethod]
    public async Task PermanentlyDeletesOnlyEligibleAccountsAndTheirDefaultDecks()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var cutoffDate = now.AddDays(-DeleteUnconfirmedAccounts.DayCountBeforeDeletion);
        var expiredRegistrationDate = cutoffDate.AddDays(-1);

        var expiredUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var adminUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var context = db.AsCallContext(new TestRoleChecker(adminUser.Id));
        var botUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var confirmedUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: true, lastSeenUtcDate: DateTime.MinValue);
        var recentlySeenUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: cutoffDate.AddDays(1));
        var registeredAtCutoffUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, cutoffDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var missingRegistrationDateUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, DateTime.MinValue, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);

        var formerTagContributorUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        db.TagPreviousVersions.Add(new TagPreviousVersion
        {
            Tag = Guid.NewGuid(),
            CreatingUser = formerTagContributorUser,
            Name = "Archived",
            Description = "Previous tag",
            VersionDescription = "Created",
            VersionUtcDate = cutoffDate
        });
        var customDeckUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        (await db.Decks.SingleAsync(d => d.Owner.Id == customDeckUser.Id)).Description = "Custom";
        db.UserTokens.Add(new Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>
        {
            UserId = expiredUser.Id,
            LoginProvider = "Test",
            Name = "Token",
            Value = "Value"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var expectedDeletedUser = new DeleteUnconfirmedAccounts.DeletedUser(expiredUser.Id, expiredUser.UserName, expiredUser.RegistrationUtcDate);
        var userCountBeforeDeletion = await db.Users.CountAsync();
        var deletedUsers = await DeleteUnconfirmedAccounts.DeleteAsync(context, botUser.Id, now);
        Assert.AreEqual(1, deletedUsers.Count);
        Assert.AreEqual(expectedDeletedUser, deletedUsers[0]);
        Assert.AreEqual(0, (await DeleteUnconfirmedAccounts.DeleteAsync(context, botUser.Id, now)).Count);

        using var verification = new MemCheckDbContext(options);
        Assert.AreEqual(userCountBeforeDeletion - 1, await verification.Users.CountAsync());
        Assert.IsFalse(await verification.Users.AnyAsync(u => u.Id == expiredUser.Id));
        Assert.IsFalse(await verification.Decks.AnyAsync(d => d.Owner.Id == expiredUser.Id));
        Assert.IsFalse(await verification.UserTokens.AnyAsync(t => t.UserId == expiredUser.Id));

        var retainedUsers = new[] { adminUser, botUser, confirmedUser, recentlySeenUser, registeredAtCutoffUser, missingRegistrationDateUser, formerTagContributorUser, customDeckUser };
        foreach (var retainedUser in retainedUsers)
        {
            var storedUser = await verification.Users.SingleAsync(u => u.Id == retainedUser.Id);
            Assert.AreEqual(retainedUser.UserName, storedUser.UserName);
            Assert.AreEqual(retainedUser.RegistrationUtcDate, storedUser.RegistrationUtcDate);
            Assert.AreEqual(retainedUser.EmailConfirmed, storedUser.EmailConfirmed);
            Assert.AreEqual(retainedUser.LastSeenUtcDate, storedUser.LastSeenUtcDate);
            Assert.IsNull(storedUser.DeletionDate);
            Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Owner.Id == retainedUser.Id));
        }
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
