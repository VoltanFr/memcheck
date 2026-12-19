using MemCheck.Application.QueryValidation;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MemCheck.WebUI;

public static class Program
{
    public static async Task Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "enroll-admin")
        {
            if (args.Length != 2 || Console.IsOutputRedirected || Console.IsInputRedirected)
                throw new InvalidOperationException("Run enroll-admin <username> in a private interactive terminal.");

            using var host = CreateHostBuilder(Array.Empty<string>()).Build();
            await EnrollAdminAsync(host.Services, args[1]);
            return;
        }

        await CreateHostBuilder(args).Build().RunAsync();
    }

    private static async Task EnrollAdminAsync(IServiceProvider services, string name)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<MemCheckUser>>();
        var db = scope.ServiceProvider.GetRequiredService<MemCheckDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await users.FindByNameAsync(name);
        if (user == null || !await users.IsInRoleAsync(user, IRoleChecker.AdminRoleName)
            || !await users.IsEmailConfirmedAsync(user))
            throw new InvalidOperationException("Expected a confirmed administrator account.");

        Console.WriteLine($"Replace the authenticator for {user.UserName} ({user.Id})? Type YES to proceed.");
        if (Console.ReadLine() != "YES")
            return;

        if (!(await users.ResetAuthenticatorKeyAsync(user)).Succeeded)
            throw new InvalidOperationException("Could not create an authenticator key.");

        Console.WriteLine($"Enter this private key in your authenticator: {await users.GetAuthenticatorKeyAsync(user)}");
        Console.WriteLine("Enter the six-digit code to confirm:");
        var code = Console.ReadLine();
        if (code?.Length != 6 || !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)
            || !(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
            throw new InvalidOperationException("Enrollment failed. Changes rolled back.");

        await transaction.CommitAsync();
        Console.WriteLine("Authenticator enabled.");
    }
    public static IHostBuilder CreateHostBuilder(string[] args)
    {
        var result = Host.CreateDefaultBuilder(args);
        result = result.ConfigureWebHostDefaults(webBuilder => webBuilder.UseStartup<Startup>());
        result = result.ConfigureLogging((context, builder) => builder.AddFilter("", context.HostingEnvironment.IsProduction() ? LogLevel.Warning : LogLevel.Debug));
        return result;
    }
}
