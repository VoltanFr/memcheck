using Azure;
using MemCheck.AzureComponents;
using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using System;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

namespace MemCheck.WebUI;

public enum EmailCodeSendResult
{
    Failed,
    Sent,
    RateLimited
}

public sealed class EmailCodeSender : IDisposable
{
    private readonly AzureMailSender sender;
    private readonly IStringLocalizer<EmailCodeSender> localizer;
    private readonly PartitionedRateLimiter<(Guid UserId, bool Setup)> limiter =
        PartitionedRateLimiter.Create<(Guid, bool), (Guid, bool)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 1,
                Window = TimeSpan.FromSeconds(30)
            }));

    public EmailCodeSender(AzureMailSender sender, IStringLocalizer<EmailCodeSender> localizer)
    {
        this.sender = sender;
        this.localizer = localizer;
    }

    public async Task<EmailCodeSendResult> SendAsync(UserManager<MemCheckUser> manager, MemCheckUser user, bool setup)
    {
        if (!user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email) || user.TwoFactorEnabled == setup)
            return EmailCodeSendResult.Failed;

        using var lease = limiter.AttemptAcquire((user.Id, setup));
        if (!lease.IsAcquired)
            return EmailCodeSendResult.RateLimited;

        var code = setup
            ? await manager.GenerateUserTokenAsync(user, EmailCodeProvider.ProviderName, EmailCodeProvider.SetupPurpose)
            : await manager.GenerateTwoFactorTokenAsync(user, EmailCodeProvider.ProviderName);
        if (string.IsNullOrEmpty(code))
            return EmailCodeSendResult.Failed;

        var text = localizer[setup ? "Setup" : "Login", code].Value;
        try
        {
            await sender.SendAuthenticationAsync(user.GetEmail(), localizer["Subject"].Value, text);
            return EmailCodeSendResult.Sent;
        }
        catch (RequestFailedException)
        {
            // Do not surface the provider response or the message contents.
        }
        catch (OperationCanceledException)
        {
            // A transport timeout must not leave a usable code.
        }

        await manager.RemoveAuthenticationTokenAsync(user, EmailCodeProvider.ProviderName, EmailCodeProvider.ChallengeName);
        return EmailCodeSendResult.Failed;
    }

    public void Dispose() => limiter.Dispose();
}
