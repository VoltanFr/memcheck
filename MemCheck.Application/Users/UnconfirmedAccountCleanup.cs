using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

public static class UnconfirmedAccountCleanup
{
    public static async Task<int> RunAsync(CallContext context, UserManager<MemCheckUser> userManager, Guid botId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        var db = context.DbContext;
        var cutoff = nowUtc.AddDays(-30);
        var candidates = db.Users.Where(u => !u.EmailConfirmed && u.DeletionDate == null
            && u.RegistrationUtcDate > DateTime.MinValue && u.RegistrationUtcDate < cutoff
            && u.LastSeenUtcDate == DateTime.MinValue && u.Id != botId
            && !db.UserRoles.Any(r => r.UserId == u.Id)
            && !db.UserLogins.Any(l => l.UserId == u.Id)
            && !db.Decks.Any(d => d.Owner.Id == u.Id && (d.Description != MemCheckUserManager.DefaultDeckName || d.CardInDecks.Any()))
            && !u.UserCardRating.Any() && !u.UsersWithView.Any() && !u.UsersWithViewOnPreviousVersion.Any()
            && !db.Cards.Any(c => c.VersionCreator.Id == u.Id)
            && !db.Images.Any(i => i.Owner.Id == u.Id)
            && !db.Tags.Any(t => t.CreatingUser.Id == u.Id)
            && !db.CardDiscussionEntries.Any(e => e.Creator.Id == u.Id)
            && !db.CardNotifications.Any(n => n.UserId == u.Id)
            && !db.SearchSubscriptions.Any(s => s.UserId == u.Id));

        var ids = await candidates.OrderBy(u => u.RegistrationUtcDate).ThenBy(u => u.Id).Select(u => u.Id).Take(100).ToListAsync();
        var deleted = 0;
        foreach (var id in ids)
        {
            // Recheck under lock so confirmation cannot race with password removal and anonymization.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var user = await candidates.SingleOrDefaultAsync(u => u.Id == id);
            if (user == null || await context.RoleChecker.UserIsAdminAsync(user))
                continue;

            await new AccountDeletion(db, userManager, nowUtc).DeleteAsync(id);
            await transaction.CommitAsync();
            deleted++;
        }
        return deleted;
    }
}
