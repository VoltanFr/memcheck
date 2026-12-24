using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using MemCheck.Application.Searching;
using MemCheck.Application.Users;
using MemCheck.Database;
using Microsoft.ApplicationInsights;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace MemCheck.AzureFunctions;

/// <summary>
/// Periodically replaces three consecutive periods (...) with a single ellipsis (…, U+2026) in cards visible to the bot.
/// This keeps punctuation consistent across cards and prevents line breaks between the dots.
/// </summary>
public sealed class ReplaceCardEllipses : AbstractMemCheckAzureFunction
{
    public ReplaceCardEllipses(TelemetryClient telemetryClient, MemCheckDbContext memCheckDbContext, MemCheckUserManager userManager, ILogger<ReplaceCardEllipses> logger)
        : base(telemetryClient, memCheckDbContext, userManager, logger)
    {
    }
    [Function(nameof(ReplaceCardEllipses))]
    public async Task Run([TimerTrigger(Constants.Cron_ReplaceCardEllipses)] TimerInfo timer, FunctionContext context)
    {
        await RunAsync(timer, context);
    }
    protected override async Task<RunResult> RunAndCreateReportMailMainPartAsync(string defaultMailSubject)
    {
        var replacer = new ReplaceTextInAllVisibleCards(NewCallContext());
        var result = await replacer.RunAsync(ReplaceTextInAllVisibleCards.Request.ForEllipses(BotUserId, maxModifiedCardCount: 100));
        var count = result.ChangedCardGuids.Length;
        var report = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<p>Cards updated with typographic ellipses: {count}</p>");

        report.AppendChangedCardLinks(result.ChangedCardGuids);
        return new RunResult($"{defaultMailSubject} ({count})", report);
    }
}
