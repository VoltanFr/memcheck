using System.Globalization;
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
    private readonly MemCheckUserManager manager;
    public DeleteUnconfirmedAccounts(TelemetryConfiguration telemetryConfiguration, MemCheckDbContext memCheckDbContext, MemCheckUserManager userManager, ILogger<DeleteUnconfirmedAccounts> logger)
        : base(telemetryConfiguration, memCheckDbContext, userManager, logger)
    {
        manager = userManager;
    }
    [Function(nameof(DeleteUnconfirmedAccounts))]
    public async Task Run([TimerTrigger(Constants.Cron_DeleteUnconfirmedAccounts)] TimerInfo timer, FunctionContext context)
    {
        await RunAsync(timer, context);
    }
    protected override async Task<RunResult> RunAndCreateReportMailMainPartAsync(string defaultMailSubject)
    {
        var count = await UnconfirmedAccountCleanup.RunAsync(NewCallContext(), manager, AdminUserId, BotUserId, StartTime);
        var report = new StringBuilder().Append(CultureInfo.InvariantCulture, $"<p>Unconfirmed accounts anonymized after 30 days: {count}</p>");
        return new RunResult(defaultMailSubject, report);
    }
}
