using System.Globalization;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using MemCheck.Application.Users;
using MemCheck.Database;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace MemCheck.AzureFunctions;

public sealed class DeleteUnconfirmedAccounts : AbstractMemCheckAzureFunction
{
    public DeleteUnconfirmedAccounts(TelemetryConfiguration telemetryConfiguration, MemCheckDbContext memCheckDbContext, MemCheckUserManager userManager, ILogger<DeleteUnconfirmedAccounts> logger)
        : base(telemetryConfiguration, memCheckDbContext, userManager, logger)
    {
    }
    [Function(nameof(DeleteUnconfirmedAccounts))]
    public async Task Run([TimerTrigger(Constants.Cron_DeleteUnconfirmedAccounts)] TimerInfo timer, FunctionContext context)
    {
        await RunAsync(timer, context);
    }
    protected override async Task<RunResult> RunAndCreateReportMailMainPartAsync(string defaultMailSubject)
    {
        var accounts = await UnconfirmedAccountCleanup.PreviewAsync(NewCallContext(), BotUserId, StartTime);
        var report = new StringBuilder()
            .Append("<p><strong>Dry run. No accounts were changed.</strong></p>")
            .Append(CultureInfo.InvariantCulture, $"<p>Accounts that would be permanently deleted: {accounts.Count} (oldest first, daily limit 100, unconfirmed for more than 30 days).</p>");
        if (accounts.Count > 0)
        {
            report.Append("<table><tr><th>Username</th><th>Account ID</th><th>Registered (UTC)</th></tr>");
            foreach (var account in accounts)
                report.Append(CultureInfo.InvariantCulture, $"<tr><td>{WebUtility.HtmlEncode(account.UserName)}</td><td>{account.Id}</td><td>{account.RegistrationUtcDate:yyyy-MM-dd HH:mm:ss}</td></tr>");
            report.Append("</table>");
        }
        return new RunResult($"[Dry run] {defaultMailSubject}", report);
    }
}
