using System.Globalization;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using MemCheck.Application.Users;
using MemCheck.Database;
using Microsoft.ApplicationInsights;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace MemCheck.AzureFunctions;

public sealed class DeleteUnconfirmedAccounts : AbstractMemCheckAzureFunction
{
    public DeleteUnconfirmedAccounts(TelemetryClient telemetryClient, MemCheckDbContext memCheckDbContext, MemCheckUserManager userManager, ILogger<DeleteUnconfirmedAccounts> logger)
        : base(telemetryClient, memCheckDbContext, userManager, logger)
    {
    }
    [Function(nameof(DeleteUnconfirmedAccounts))]
    public async Task Run([TimerTrigger(Constants.Cron_DeleteUnconfirmedAccounts)] TimerInfo timer, FunctionContext context)
    {
        await RunAsync(timer, context);
    }
    protected override async Task<RunResult> RunAndCreateReportMailMainPartAsync(string defaultMailSubject)
    {
        var deletedAccounts = await Application.Users.DeleteUnconfirmedAccounts.DeleteAsync(NewCallContext(), BotUserId, StartTime);
        var report = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<p>Accounts permanently deleted: {deletedAccounts.Count} (oldest first, limit per run {Application.Users.DeleteUnconfirmedAccounts.MaxCountOfDeletionsPerRun}, unconfirmed for more than {Application.Users.DeleteUnconfirmedAccounts.DayCountBeforeDeletion} days).</p>");
        if (deletedAccounts.Count > 0)
        {
            report.Append("<table><tr><th>Username</th><th>Account ID</th><th>Registered (UTC)</th></tr>");
            foreach (var account in deletedAccounts)
                report.Append(CultureInfo.InvariantCulture, $"<tr><td>{WebUtility.HtmlEncode(account.UserName)}</td><td>{account.Id}</td><td>{account.RegistrationUtcDate:yyyy-MM-dd HH:mm:ss}</td></tr>");
            report.Append("</table>");
        }
        return new RunResult($"{defaultMailSubject} ({deletedAccounts.Count})", report);
    }
}
