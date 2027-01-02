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
/// Normalizes up to 100 cards visible to the bot per run, starting with the oldest versions.
/// </summary>
public sealed class NormalizeCardTexts : AbstractMemCheckAzureFunction
{
    public NormalizeCardTexts(TelemetryClient telemetryClient, MemCheckDbContext memCheckDbContext, MemCheckUserManager userManager, ILogger<NormalizeCardTexts> logger)
        : base(telemetryClient, memCheckDbContext, userManager, logger)
    {
    }
    [Function(nameof(NormalizeCardTexts))]
    public async Task Run([TimerTrigger(Constants.Cron_NormalizeCardTexts)] TimerInfo timer, FunctionContext context)
    {
        await RunAsync(timer, context);
    }
    protected override async Task<RunResult> RunAndCreateReportMailMainPartAsync(string defaultMailSubject)
    {
        var replacer = new ReplaceTextInAllVisibleCards(NewCallContext());
        var result = await replacer.RunAsync(new ReplaceTextInAllVisibleCards.NormalizationRequest(BotUserId, MaxModifiedCardCount: 100));
        var count = result.ChangedCardGuids.Length;
        var report = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<p>Cards with normalized text: {count}</p>");

        report.AppendChangedCardLinks(result.ChangedCardGuids);
        return new RunResult($"{defaultMailSubject} ({count})", report);
    }
}
