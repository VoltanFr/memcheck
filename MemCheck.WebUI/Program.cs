using MemCheck.Application.QueryValidation;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;

namespace MemCheck.WebUI;

public static class Program
{
    private static async Task RecoverAdminAsync(IServiceProvider services, string userName)
    {
        if (Console.IsOutputRedirected || Console.IsInputRedirected)
            throw new InvalidOperationException("Use a private interactive console.");

        var manager = services.GetRequiredService<UserManager<MemCheckUser>>();
        var user = await manager.FindByNameAsync(userName);
        if (user == null || !user.EmailConfirmed || !await manager.IsInRoleAsync(user, IRoleChecker.AdminRoleName)
            || !await manager.GetTwoFactorEnabledAsync(user))
            throw new InvalidOperationException("An enrolled administrator is required.");

        // Roll back the key change if enrollment is interrupted or verification fails.
        var db = services.GetRequiredService<MemCheckDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!(await manager.ResetAuthenticatorKeyAsync(user)).Succeeded)
            throw new InvalidOperationException("Could not generate key.");

        Console.WriteLine($"Enter this time-based key in the authenticator for {user.UserName} then enter the six-digit code.");
        Console.WriteLine(await manager.GetAuthenticatorKeyAsync(user));
        var code = Console.ReadLine();
        if (string.IsNullOrEmpty(code) || !await manager.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)
            || !(await manager.SetTwoFactorEnabledAsync(user, true)).Succeeded)
            throw new InvalidOperationException("Enrollment failed.");

        await transaction.CommitAsync();
        Console.WriteLine("Authenticator enabled.");
    }

    public static async Task Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--recover-admin")
        {
            if (args.Length != 2)
                throw new ArgumentException("Expected --recover-admin <username>.", nameof(args));

            using var host = CreateHostBuilder(Array.Empty<string>()).Build();
            using var scope = host.Services.CreateScope();
            await RecoverAdminAsync(scope.ServiceProvider, args[1]);
            return;
        }
        await CreateHostBuilder(args).Build().RunAsync();
    }
    public static IHostBuilder CreateHostBuilder(string[] args)
    {
        var result = Host.CreateDefaultBuilder(args);
        result = result.ConfigureWebHostDefaults(webBuilder => webBuilder.UseStartup<Startup>());
        result = result.ConfigureLogging((context, builder) => builder.AddFilter("", context.HostingEnvironment.IsProduction() ? LogLevel.Warning : LogLevel.Debug));
        return result;
    }
}
