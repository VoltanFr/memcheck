using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;

namespace MemCheck.Domain;

// Manual account deletion anonymizes the user and preserves the ID for existing references.
// Scheduled cleanup permanently removes eligible unused accounts with unconfirmed email addresses.
public sealed class MemCheckUser : IdentityUser<Guid>
{
    public string? UILanguage { get; set; } //This is the value returned by MemCheckSupportedCultures.IdFromCulture for one of the MemCheckSupportedCultures.All
    public CardLanguage? PreferredCardCreationLanguage { get; set; }
    public int MinimumCountOfDaysBetweenNotifs { get; set; }   //A number of days. <= 0 means never send any email
    public DateTime LastNotificationUtcDate { get; set; }
    public bool SubscribeToCardOnEdit { get; set; }
    public DateTime RegistrationUtcDate { get; set; }
    public DateTime LastSeenUtcDate { get; set; }
    public DateTime? DeletionDate { get; set; } //UTC
    public IEnumerable<UserCardRating> UserCardRating { get; set; } = null!;
    public IEnumerable<UserWithViewOnCard> UsersWithView { get; set; } = null!; //Empty list means public ; If not empty, version creator has to be in the list (only version creator in list means private)
    public IEnumerable<UserWithViewOnCardPreviousVersion> UsersWithViewOnPreviousVersion { get; set; } = null!; //Empty list means public ; If not empty, version creator has to be in the list (only version creator in list means private)
}
