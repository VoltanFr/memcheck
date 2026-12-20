using MemCheck.Application.Heaping;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

public static class UnconfirmedAccountCleanup
{
    public sealed record Candidate(Guid Id, string? UserName, DateTime RegistrationUtcDate);

    public static async Task<IReadOnlyList<Candidate>> PreviewAsync(CallContext context, Guid botId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        var db = context.DbContext;
        var cutoff = nowUtc.AddDays(-30);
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

        var batch = await candidates.AsNoTracking().OrderBy(u => u.RegistrationUtcDate).ThenBy(u => u.Id).Take(100).ToListAsync();
        var result = new List<Candidate>();
        foreach (var user in batch)
            if (!await context.RoleChecker.UserIsAdminAsync(user))
                result.Add(new Candidate(user.Id, user.UserName, user.RegistrationUtcDate));
        return result;
    }
}
