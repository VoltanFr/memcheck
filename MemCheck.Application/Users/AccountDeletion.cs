using MemCheck.Database;
using MemCheck.Application.QueryValidation;
using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

// Callers must validate authorization or maintenance eligibility before deletion.
internal sealed class AccountDeletion
{
    private readonly MemCheckDbContext db;
    private readonly UserManager<MemCheckUser> userManager;
    private readonly DateTime? runDate;

    internal AccountDeletion(MemCheckDbContext db, UserManager<MemCheckUser> userManager, DateTime? runDate)
    {
        this.db = db;
        this.userManager = userManager;
        this.runDate = runDate;
    }

    #region Private methods
    private void DeleteDecks(Guid userToDeleteId)
    {
        var decks = db.Decks.Where(d => d.Owner.Id == userToDeleteId);
        db.Decks.RemoveRange(decks);
    }
    private async Task AnonymizeUser(Guid userToDeleteId)
    {
        var userToDelete = await db.Users.SingleAsync(user => user.Id == userToDeleteId);
        var passwordRemovalResult = await userManager.RemovePasswordAsync(userToDelete);
        if (!passwordRemovalResult.Succeeded)
            throw new RequestRunException($"Failed to remove password of user '{userToDelete.UserName}' - {string.Join('-', passwordRemovalResult.Errors.Select(err => err.Description))}");
        userToDelete.UserName = DeleteUserAccount.DeletedUserName;
        userToDelete.Email = DeleteUserAccount.DeletedUserEmail;
        userToDelete.EmailConfirmed = false;
        userToDelete.LockoutEnabled = true;
        userToDelete.LockoutEnd = DateTime.MaxValue;
        userToDelete.DeletionDate = runDate ?? DateTime.UtcNow;
    }
    private void DeleteRatings(Guid userToDeleteId)
    {
        var ratings = db.UserCardRatings.Where(rating => rating.UserId == userToDeleteId);
        db.UserCardRatings.RemoveRange(ratings);
    }
    private void DeleteSearchSubscriptions(Guid userToDeleteId)
    {
        var subscriptions = db.SearchSubscriptions.Where(subscription => subscription.UserId == userToDeleteId);
        db.SearchSubscriptions.RemoveRange(subscriptions);
    }
    private async Task DeletePrivateCardsAsync(Guid userToDeleteId)
    {
        //We delete the user's private cards, with all previous versions, without considerations of what happened in the history of the card
        //We completely ignore non-private cards, including previous versions which were private (this could be subject to debate)
        var privateCards = db.Cards.Where(card => card.UsersWithView.Count() == 1 && card.UsersWithView.Any(userWithView => userWithView.UserId == userToDeleteId));
        var privateCardIds = await privateCards.Select(card => card.Id).ToListAsync();
        var previousVersions = db.CardPreviousVersions.Where(previous => privateCardIds.Contains(previous.Card));
        db.CardPreviousVersions.RemoveRange(previousVersions);
        db.Cards.RemoveRange(privateCards);
    }
    private void UpdateCardsVisibility(Guid userToDeleteId)
    {
        //I don't care about deleted cards (table UsersWithViewOnCardPreviousVersions), because I think it won't be a problem. This can be debated.
        var usersWithViewOnCards = db.UsersWithViewOnCards.Where(user => user.UserId == userToDeleteId);
        db.UsersWithViewOnCards.RemoveRange(usersWithViewOnCards);
    }
    private void DeleteCardNotificationSubscriptions(Guid userToDeleteId)
    {
        var subscriptions = db.CardNotifications.Where(subscription => subscription.UserId == userToDeleteId);
        db.CardNotifications.RemoveRange(subscriptions);
    }
    #endregion
    internal async Task DeleteAsync(Guid userId)
    {
        DeleteDecks(userId);
        DeleteRatings(userId);
        DeleteSearchSubscriptions(userId);
        await DeletePrivateCardsAsync(userId);
        UpdateCardsVisibility(userId);
        DeleteCardNotificationSubscriptions(userId);
        await AnonymizeUser(userId);
        await db.SaveChangesAsync();
    }
}
