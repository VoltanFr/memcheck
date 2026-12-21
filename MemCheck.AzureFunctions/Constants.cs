namespace MemCheck.AzureFunctions;

internal static class Constants
{
    public const string Cron_RateAllPublicCards = "0 0 1 * * *";
    public const string Cron_SendStatsToAdministrators = "0 30 1 * * *";
    public const string Cron_ReportTagUpdatesToAdministrators = "0 45 1 * * *";
    public const string Cron_RefreshAverageRatings = "0 0 2 * * *";
    public const string Cron_MakeWikipediaLinksDesktop = "0 30 2 * * *";
    public const string Cron_ReplaceCardEllipses = "0 45 2 * * *";
    public const string Cron_UpdateTagStats = "0 0 3 * * *";
    public const string Cron_RefreshImageUsages = "0 30 3 * * *";
    public const string Cron_SendNotifications = "0 0 4 * * *";
    public const string Cron_DeleteUnconfirmedAccounts = "0 30 4 * * *";
    //public const string CronEachMin = "0 */1 * * * *";
}
