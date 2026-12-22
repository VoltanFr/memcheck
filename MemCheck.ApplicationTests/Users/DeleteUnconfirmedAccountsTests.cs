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
    private static async Task<MemCheckUser> CreateUnconfirmedNonexpiredUserAsync(DbContextOptions<MemCheckDbContext> options, MemCheckDbContext db, DateTime now)
    {
        var id = await UserHelper.CreateInDbAsync(options);
        var createdUser = await db.Users.SingleAsync(u => u.Id == id);
        createdUser.EmailConfirmed = false;
        createdUser.RegistrationUtcDate = now;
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
        var expiredUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        expiredUser.RegistrationUtcDate = expiredRegistrationDate;

        var adminUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        adminUser.RegistrationUtcDate = expiredRegistrationDate;
        var context = db.AsCallContext(new TestRoleChecker(adminUser.Id));

        var botUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        botUser.RegistrationUtcDate = expiredRegistrationDate;

        var confirmedUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        confirmedUser.RegistrationUtcDate = expiredRegistrationDate;
        confirmedUser.EmailConfirmed = true;

        var previouslySeenUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        previouslySeenUser.RegistrationUtcDate = expiredRegistrationDate;
        previouslySeenUser.LastSeenUtcDate = cutoffDate.AddDays(1);

        var registeredAtCutoffUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        registeredAtCutoffUser.RegistrationUtcDate = cutoffDate;

        var missingRegistrationDateUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        missingRegistrationDateUser.RegistrationUtcDate = DateTime.MinValue;

        var formerContributorUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        formerContributorUser.RegistrationUtcDate = expiredRegistrationDate;
        db.TagPreviousVersions.Add(new TagPreviousVersion
        {
            Tag = Guid.NewGuid(),
            CreatingUser = formerContributorUser,
            Name = "Archived",
            Description = "Previous tag",
            VersionDescription = "Created",
            VersionUtcDate = cutoffDate
        });

        var customDeckUser = await CreateUnconfirmedNonexpiredUserAsync(options, db, now);
        customDeckUser.RegistrationUtcDate = expiredRegistrationDate;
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
        Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Owner.Id == customDeckUser.Id));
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
