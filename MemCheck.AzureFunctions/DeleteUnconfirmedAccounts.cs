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
        // Cache recipients before deletion so a database outage cannot prevent reporting partial progress.
        await AdminsAsync();
        var result = await Application.Users.DeleteUnconfirmedAccounts.DeleteAsync(NewCallContext(), BotUserId, StartTime);
        var report = new StringBuilder();
        if (result.ExceptionCaught != null)
        {
            defaultMailSubject = $"[Partial failure] {defaultMailSubject}";
            report.Append("<p><strong>Cleanup stopped after an error. Only committed deletions are listed below.</strong></p>");
        }
        report.Append(CultureInfo.InvariantCulture, $"<p>Accounts permanently deleted: {result.DeletedUsers.Count} (oldest first, limit per run {Application.Users.DeleteUnconfirmedAccounts.MaxCountOfDeletionsPerRun}, unconfirmed for more than {Application.Users.DeleteUnconfirmedAccounts.DayCountBeforeDeletion} days).</p>");
        if (result.DeletedUsers.Count > 0)
        {
            report.Append("<table><tr><th>Username</th><th>Account ID</th><th>Registered (UTC)</th></tr>");
            foreach (var account in result.DeletedUsers)
                report.Append(CultureInfo.InvariantCulture, $"<tr><td>{WebUtility.HtmlEncode(account.UserName)}</td><td>{account.Id}</td><td>{account.RegistrationUtcDate:yyyy-MM-dd HH:mm:ss}</td></tr>");
            report.Append("</table>");
        }
        if (result.ExceptionCaught != null)
            report.Append("<h2>Error</h2><pre>").Append(WebUtility.HtmlEncode(result.ExceptionCaught.ToString())).Append("</pre>");
        return new RunResult($"{defaultMailSubject} ({result.DeletedUsers.Count})", report);
    }
}
