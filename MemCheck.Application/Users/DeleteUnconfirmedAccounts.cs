using MemCheck.Application.Heaping;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

/// <summary>
/// Permanently deletes unused accounts whose email has remained unconfirmed for more than <see cref="DayCountBeforeDeletion"/> days.
/// Each run considers up to <see cref="MaxCountOfDeletionsPerRun"/> accounts, oldest first.
/// Each account is rechecked and deleted together with its empty default deck, if present, in a separate transaction.
/// </summary>
public static class DeleteUnconfirmedAccounts
{
    public const int DayCountBeforeDeletion = 29;
    public const int MaxCountOfDeletionsPerRun = 34;

    public sealed record Candidate(Guid Id, string? UserName, DateTime RegistrationUtcDate);

    public static async Task<IReadOnlyList<Candidate>> DeleteAsync(CallContext context, Guid botId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (botId == Guid.Empty)
            throw new ArgumentException("The bot account must be configured before cleanup.", nameof(botId));
        var db = context.DbContext;
        var cutoff = nowUtc.AddDays(-DayCountBeforeDeletion);
        var candidates = db.Users.Where(u => !u.EmailConfirmed && u.DeletionDate == null
            && u.RegistrationUtcDate > DateTime.MinValue && u.RegistrationUtcDate < cutoff
            && u.LastSeenUtcDate == DateTime.MinValue && u.Id != botId
            && !db.UserRoles.Any(r => r.UserId == u.Id)
            && !db.UserLogins.Any(l => l.UserId == u.Id)
            && db.Decks.Count(d => d.Owner.Id == u.Id) <= 1
            && !db.Decks.Any(d => d.Owner.Id == u.Id && (d.Description != MemCheckUserManager.DefaultDeckName || d.HeapingAlgorithmId != HeapingAlgorithms.DefaultAlgoId || d.CardInDecks.Any()))
            && !u.UserCardRating.Any() && !u.UsersWithView.Any() && !u.UsersWithViewOnPreviousVersion.Any()
            && !db.Cards.Any(c => c.VersionCreator.Id == u.Id)
            && !db.CardPreviousVersions.Any(c => c.VersionCreator.Id == u.Id)
            && !db.Images.Any(i => i.Owner.Id == u.Id)
            && !db.ImagePreviousVersions.Any(i => i.Owner.Id == u.Id)
            && !db.Tags.Any(t => t.CreatingUser.Id == u.Id)
            && !db.TagPreviousVersions.Any(t => t.CreatingUser.Id == u.Id)
            && !db.CardDiscussionEntries.Any(e => e.Creator.Id == u.Id)
            && !db.CardDiscussionEntryPreviousVersions.Any(e => e.Creator.Id == u.Id)
            && !db.CardDiscussionDeletedEntries.Any(e => e.DeletetionAuthor.Id == u.Id)
            && !db.CardNotifications.Any(n => n.UserId == u.Id)
            && !db.SearchSubscriptions.Any(s => s.UserId == u.Id));

        var ids = await candidates.OrderBy(u => u.RegistrationUtcDate).ThenBy(u => u.Id).Select(u => u.Id).Take(MaxCountOfDeletionsPerRun).ToListAsync();
        var result = new List<Candidate>();
        foreach (var id in ids)
        {
            // Keep the eligibility check and both deletes atomic, including the absence of cards in the default deck.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var user = await candidates.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id);
            if (user == null || await context.RoleChecker.UserIsAdminAsync(user))
                continue;

            await db.Decks.Where(d => d.Owner.Id == id).ExecuteDeleteAsync();
            // Identity claims and tokens cascade from the user. Manual deletion still uses anonymization.
            var deletedCount = await db.Users.Where(u => u.Id == id && !u.EmailConfirmed).ExecuteDeleteAsync();
            if (deletedCount != 1)
                throw new DbUpdateConcurrencyException($"Expected to delete 1 unconfirmed account, but ExecuteDeleteAsync returned {deletedCount}.");

            await transaction.CommitAsync();
            result.Add(new Candidate(user.Id, user.UserName, user.RegistrationUtcDate));
        }
        return result;
    }
}
