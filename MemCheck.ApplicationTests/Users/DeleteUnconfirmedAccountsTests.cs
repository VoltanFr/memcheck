using MemCheck.Application.Helpers;
using MemCheck.Application.QueryValidation;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

[TestClass]
public class DeleteUnconfirmedAccountsTests
{
    private static async Task<MemCheckUser> CreateUserAsync(DbContextOptions<MemCheckDbContext> options, MemCheckDbContext db, DateTime registrationUtcDate, bool emailConfirmed, DateTime lastSeenUtcDate)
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

        var expiredUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var adminUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var context = db.AsCallContext(new TestRoleChecker(adminUser.Id));
        var botUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var confirmedUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: true, lastSeenUtcDate: DateTime.MinValue);
        var recentlySeenUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: cutoffDate.AddDays(1));
        var registeredAtCutoffUser = await CreateUserAsync(options, db, cutoffDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        var missingRegistrationDateUser = await CreateUserAsync(options, db, DateTime.MinValue, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);

        var formerTagContributorUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        db.TagPreviousVersions.Add(new TagPreviousVersion
        {
            Tag = Guid.NewGuid(),
            CreatingUser = formerTagContributorUser,
            Name = "Archived",
            Description = "Previous tag",
            VersionDescription = "Created",
            VersionUtcDate = cutoffDate
        });
        var customDeckUser = await CreateUserAsync(options, db, expiredRegistrationDate, emailConfirmed: false, lastSeenUtcDate: DateTime.MinValue);
        (await db.Decks.SingleAsync(d => d.Owner.Id == customDeckUser.Id)).Description = "Custom";
        db.UserTokens.Add(new IdentityUserToken<Guid>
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
        var result = await DeleteUnconfirmedAccounts.DeleteAsync(context, botUser.Id, now);
        Assert.IsNull(result.ExceptionCaught);
        var deletedUsers = result.DeletedUsers;
        Assert.AreEqual(1, deletedUsers.Count);
        Assert.AreEqual(expectedDeletedUser, deletedUsers[0]);
        Assert.AreEqual(0, (await DeleteUnconfirmedAccounts.DeleteAsync(context, botUser.Id, now)).DeletedUsers.Count);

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
        var result = await DeleteUnconfirmedAccounts.DeleteAsync(context, Guid.NewGuid(), now);
        Assert.IsNull(result.ExceptionCaught);
        Assert.AreEqual(DeleteUnconfirmedAccounts.MaxCountOfDeletionsPerRun, result.DeletedUsers.Count);
        Assert.AreEqual(newest, (await db.Users.SingleAsync()).Id);
    }

    [TestMethod]
    public async Task PreservesNonemptyDefaultDeckAndMultipleDefaultDecks()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var expiredDate = now.AddDays(-DeleteUnconfirmedAccounts.DayCountBeforeDeletion - 1);
        var deckOwnerUser = await CreateUserAsync(options, db, expiredDate, false, DateTime.MinValue);
        var multipleDecksUser = await CreateUserAsync(options, db, expiredDate, false, DateTime.MinValue);
        var defaultDeck = await db.Decks.SingleAsync(d => d.Owner.Id == deckOwnerUser.Id);
        // Keep both decks indistinguishable from the original so only the deck count protects this user.
        db.Decks.Add(new Deck { Owner = multipleDecksUser, Description = defaultDeck.Description, HeapingAlgorithmId = defaultDeck.HeapingAlgorithmId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // A public card created by another user only protects the owner through deck membership.
        var authorId = await UserHelper.CreateInDbAsync(options);
        var cardId = await CardHelper.CreateIdAsync(options, authorId);
        await DeckHelper.AddNeverLearntCardAsync(options, defaultDeck.Id, cardId);

        var result = await DeleteUnconfirmedAccounts.DeleteAsync(db.AsCallContext(), Guid.NewGuid(), now);
        Assert.IsNull(result.ExceptionCaught);
        Assert.AreEqual(0, result.DeletedUsers.Count);
        Assert.IsTrue(await db.Users.AnyAsync(u => u.Id == deckOwnerUser.Id));
        Assert.IsTrue(await db.CardsInDecks.AnyAsync(c => c.DeckId == defaultDeck.Id && c.CardId == cardId));
        Assert.IsTrue(await db.Users.AnyAsync(u => u.Id == multipleDecksUser.Id));
        Assert.AreEqual(2, await db.Decks.CountAsync(d => d.Owner.Id == multipleDecksUser.Id));
    }

    [TestMethod]
    public async Task PreservesRoleMembershipExternalLoginAndAnonymizedAccount()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var expiredDate = now.AddDays(-DeleteUnconfirmedAccounts.DayCountBeforeDeletion - 1);
        var roleUser = await CreateUserAsync(options, db, expiredDate, false, DateTime.MinValue);
        var externalLoginUser = await CreateUserAsync(options, db, expiredDate, false, DateTime.MinValue);
        var anonymizedUser = await CreateUserAsync(options, db, expiredDate, false, DateTime.MinValue);
        var role = new MemCheckUserRole { Id = Guid.NewGuid(), Name = "Editor", NormalizedName = "EDITOR" };
        db.Roles.Add(role);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = roleUser.Id, RoleId = role.Id });
        db.UserLogins.Add(new IdentityUserLogin<Guid> { UserId = externalLoginUser.Id, LoginProvider = "Test", ProviderKey = "External" });
        anonymizedUser.DeletionDate = now.AddDays(-1);
        anonymizedUser.UserName = DeleteUserAccount.DeletedUserName;
        anonymizedUser.Email = DeleteUserAccount.DeletedUserEmail;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await DeleteUnconfirmedAccounts.DeleteAsync(db.AsCallContext(), Guid.NewGuid(), now);
        Assert.IsNull(result.ExceptionCaught);
        Assert.AreEqual(0, result.DeletedUsers.Count);
        Assert.IsTrue(await db.UserRoles.AnyAsync(r => r.UserId == roleUser.Id && r.RoleId == role.Id));
        Assert.IsTrue(await db.UserLogins.AnyAsync(l => l.UserId == externalLoginUser.Id));
        Assert.AreEqual(anonymizedUser.DeletionDate, (await db.Users.SingleAsync(u => u.Id == anonymizedUser.Id)).DeletionDate);
    }

    private sealed class FailSecondUserDeletion : DbCommandInterceptor
    {
        private int deleteCommands;

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            // Each account has two deletes (deck, then user). Return zero after the second user delete executes.
            if (eventData.CommandSource == CommandSource.ExecuteDelete && ++deleteCommands == 4)
                return ValueTask.FromResult(0);
            return ValueTask.FromResult(result);
        }
    }

    [TestMethod]
    public async Task PartialFailureReportsCommittedDeletionAndRollsBackUserAndDeck()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        var now = DateTime.UtcNow;
        var expiredDate = now.AddDays(-DeleteUnconfirmedAccounts.DayCountBeforeDeletion - 1);
        var firstUser = await CreateUserAsync(options, db, expiredDate.AddDays(-2), false, DateTime.MinValue);
        var failingUser = await CreateUserAsync(options, db, expiredDate.AddDays(-1), false, DateTime.MinValue);
        var pendingUser = await CreateUserAsync(options, db, expiredDate, false, DateTime.MinValue);
        await db.SaveChangesAsync();
        var failingDeck = await db.Decks.SingleAsync(d => d.Owner.Id == failingUser.Id);

        var interceptedOptions = new DbContextOptionsBuilder<MemCheckDbContext>(options).AddInterceptors(new FailSecondUserDeletion()).Options;
        using var cleanup = new MemCheckDbContext(interceptedOptions);
        var result = await DeleteUnconfirmedAccounts.DeleteAsync(cleanup.AsCallContext(), Guid.NewGuid(), now);
        Assert.IsInstanceOfType<DbUpdateConcurrencyException>(result.ExceptionCaught);
        Assert.AreEqual(1, result.DeletedUsers.Count);
        Assert.AreEqual(firstUser.Id, result.DeletedUsers[0].Id);

        using var verification = new MemCheckDbContext(options);
        Assert.IsFalse(await verification.Users.AnyAsync(u => u.Id == firstUser.Id));
        Assert.IsFalse(await verification.Decks.AnyAsync(d => d.Owner.Id == firstUser.Id));
        Assert.IsTrue(await verification.Users.AnyAsync(u => u.Id == failingUser.Id));
        Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Id == failingDeck.Id && d.Owner.Id == failingUser.Id));
        Assert.IsTrue(await verification.Users.AnyAsync(u => u.Id == pendingUser.Id));
        Assert.IsTrue(await verification.Decks.AnyAsync(d => d.Owner.Id == pendingUser.Id));
    }
}
