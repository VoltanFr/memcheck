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
    public async Task OnlyUnusedExpiredAccountsAreAnonymizedOnce()
    {
        var options = DbHelper.GetEmptyTestDB();
        using var db = new MemCheckDbContext(options);
        using var manager = UserHelper.GetUserManager(db);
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
        var active = await RegisterAsync();
        (await db.Decks.SingleAsync(d => d.Owner.Id == active.Id)).Description = "Custom";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.AreEqual(1, await UnconfirmedAccountCleanup.RunAsync(context, manager, bot.Id, now));
        db.ChangeTracker.Clear();
        var deleted = await db.Users.SingleAsync(u => u.Id == expired.Id);
        Assert.AreEqual(now, deleted.DeletionDate);
        Assert.IsNull((await db.Users.SingleAsync(u => u.Id == admin.Id)).DeletionDate);
        Assert.AreEqual(DeleteUserAccount.DeletedUserEmail, deleted.Email);
        Assert.IsFalse(await db.Decks.AnyAsync(d => d.Owner.Id == expired.Id));
        Assert.AreEqual(0, await UnconfirmedAccountCleanup.RunAsync(context, manager, bot.Id, now));
    }
}
