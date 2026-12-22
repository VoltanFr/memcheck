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

    public sealed record DeletedUser(Guid Id, string? UserName, DateTime RegistrationUtcDate);

    public sealed record DeletionResult(IReadOnlyList<DeletedUser> DeletedUsers, Exception? ExceptionCaught);

    public static async Task<DeletionResult> DeleteAsync(CallContext context, Guid botId, DateTime nowUtc)
    {
        if (botId == Guid.Empty)
            throw new ArgumentException("The bot account must be configured before cleanup.", nameof(botId));
        var cutoffDate = nowUtc.AddDays(-DayCountBeforeDeletion);
        var candidateAccounts = context.DbContext.Users.Where(u => !u.EmailConfirmed
            && u.DeletionDate == null
            && u.RegistrationUtcDate > DateTime.MinValue
            && u.RegistrationUtcDate < cutoffDate
            && u.LastSeenUtcDate == DateTime.MinValue
            && u.Id != botId
            && !context.DbContext.UserRoles.Any(r => r.UserId == u.Id)
            && !context.DbContext.UserLogins.Any(l => l.UserId == u.Id)
            && context.DbContext.Decks.Count(d => d.Owner.Id == u.Id) <= 1
            && !context.DbContext.Decks.Any(d => d.Owner.Id == u.Id && (d.Description != MemCheckUserManager.DefaultDeckName || d.HeapingAlgorithmId != HeapingAlgorithms.DefaultAlgoId || d.CardInDecks.Any()))
            && !u.UserCardRating.Any()
            && !u.UsersWithView.Any()
            && !u.UsersWithViewOnPreviousVersion.Any()
            && !context.DbContext.Cards.Any(c => c.VersionCreator.Id == u.Id)
            && !context.DbContext.CardPreviousVersions.Any(c => c.VersionCreator.Id == u.Id)
            && !context.DbContext.Images.Any(i => i.Owner.Id == u.Id)
            && !context.DbContext.ImagePreviousVersions.Any(i => i.Owner.Id == u.Id)
            && !context.DbContext.Tags.Any(t => t.CreatingUser.Id == u.Id)
            && !context.DbContext.TagPreviousVersions.Any(t => t.CreatingUser.Id == u.Id)
            && !context.DbContext.CardDiscussionEntries.Any(e => e.Creator.Id == u.Id)
            && !context.DbContext.CardDiscussionEntryPreviousVersions.Any(e => e.Creator.Id == u.Id)
            && !context.DbContext.CardDiscussionDeletedEntries.Any(e => e.DeletetionAuthor.Id == u.Id)
            && !context.DbContext.CardNotifications.Any(n => n.UserId == u.Id)
            && !context.DbContext.SearchSubscriptions.Any(s => s.UserId == u.Id));

        var deletedAccounts = new List<DeletedUser>();
        try
        {
            foreach (var id in await candidateAccounts.OrderBy(u => u.RegistrationUtcDate).ThenBy(u => u.Id).Select(u => u.Id).Take(MaxCountOfDeletionsPerRun).ToListAsync())
            {
                // Keep the eligibility check and both deletes atomic, including the absence of cards in the default deck.
                await using var transaction = await context.DbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                var user = await candidateAccounts.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id);
                if (user != null && !await context.RoleChecker.UserIsAdminAsync(user))
                {
                    await context.DbContext.Decks.Where(d => d.Owner.Id == id).ExecuteDeleteAsync();
                    // Identity claims and tokens cascade from the user. Manual deletion still uses anonymization.
                    var deletedCount = await context.DbContext.Users.Where(u => u.Id == id && !u.EmailConfirmed).ExecuteDeleteAsync();
                    if (deletedCount != 1)
                        throw new DbUpdateConcurrencyException($"Expected to delete 1 unconfirmed account, but ExecuteDeleteAsync returned {deletedCount}.");

                    await transaction.CommitAsync();
                    deletedAccounts.Add(new DeletedUser(user.Id, user.UserName, user.RegistrationUtcDate));
                }
            }
        }
        catch (Exception ex) when (deletedAccounts.Count > 0)
        {
            // Previous transactions are already committed. Include them in the failure report.
            return new DeletionResult(deletedAccounts, ex);
        }
        return new DeletionResult(deletedAccounts, null);
    }
}
