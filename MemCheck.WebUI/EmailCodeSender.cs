using Azure;
using Azure.Communication.Email;
using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using System;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

namespace MemCheck.WebUI;

public sealed class EmailCodeSender : IDisposable
{
    private readonly EmailClient client;
    private readonly string from;
    private readonly IStringLocalizer<EmailCodeSender> localizer;
    private readonly PartitionedRateLimiter<(Guid UserId, bool Setup)> limiter =
        PartitionedRateLimiter.Create<(Guid, bool), (Guid, bool)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 1,
                Window = TimeSpan.FromSeconds(30)
            }));

    public EmailCodeSender(EmailClient client, IMemCheckMailSender sender, IStringLocalizer<EmailCodeSender> localizer)
    {
        this.client = client;
        from = sender.SenderAddress.Address;
        this.localizer = localizer;
    }

    public async Task<bool> SendAsync(UserManager<MemCheckUser> manager, MemCheckUser user, bool setup)
    {
        if (!user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email) || user.TwoFactorEnabled == setup)
            return false;

        using var lease = limiter.AttemptAcquire((user.Id, setup));
        if (!lease.IsAcquired)
            return false;

        var code = setup
            ? await manager.GenerateUserTokenAsync(user, EmailCodeProvider.ProviderName, EmailCodeProvider.SetupPurpose)
            : await manager.GenerateTwoFactorTokenAsync(user, EmailCodeProvider.ProviderName);
        if (string.IsNullOrEmpty(code))
            return false;

        var text = localizer[setup ? "Setup" : "Login", code].Value;
        try
        {
            // The general mail sender adds a BCC. Codes must go to the confirmed mailbox alone.
            var operation = await client.SendAsync(WaitUntil.Completed, from, user.Email,
                localizer["Subject"].Value, htmlContent: null, plainTextContent: text);
            if (operation.HasValue && operation.Value.Status == EmailSendStatus.Succeeded)
                return true;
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
        return false;
    }

    public void Dispose() => limiter.Dispose();
}
