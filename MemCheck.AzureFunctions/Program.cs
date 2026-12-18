using System;
using System.Threading.Tasks;
using MemCheck.Application.Users;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MemCheck.AzureFunctions;

internal static class Program
{
    public static async Task Main(string[] args)
    {
        Console.WriteLine($"MemCheck.AzureFunctions, {DateTime.Now:s}");

        var builder = FunctionsApplication.CreateBuilder(args);

        builder.Services.AddApplicationInsightsTelemetryWorkerService();
        builder.Services.AddOpenTelemetry().UseFunctionsWorkerDefaults();

        builder.Services.AddDbContext<MemCheckDbContext>(options =>
        {
            var connectionString = Environment.GetEnvironmentVariable("MemCheckDbConnectionString");
            if (connectionString == null)
                throw new InvalidOperationException("MemCheckDbConnectionString not found");
            SqlServerDbContextOptionsExtensions.UseSqlServer(options, connectionString);
        });

        builder.Services.AddIdentityCore<MemCheckUser>(opt => { opt.SignIn.RequireConfirmedAccount = true; opt.User.RequireUniqueEmail = false; })
            .AddRoles<MemCheckUserRole>()
            .AddUserManager<MemCheckUserManager>()
            .AddEntityFrameworkStores<MemCheckDbContext>();

        var host = builder.Build();

        await host.RunAsync();
    }
}
