using MemCheck.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using System;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace MemCheck.WebUI;

public sealed class EmailCodeProvider : EmailTokenProvider<MemCheckUser>
{
    public const string ProviderName = "MemCheckEmail";
    public const string SetupPurpose = "EnableEmail";
    public const string ChallengeName = "PendingCode";
    private readonly ITimeLimitedDataProtector protector;

    public EmailCodeProvider(IDataProtectionProvider protection)
    {
        protector = protection.CreateProtector("MemCheck.EmailCode.v1").ToTimeLimitedDataProtector();
    }

    public override async Task<string> GenerateAsync(string purpose, UserManager<MemCheckUser> manager, MemCheckUser user)
    {
        // Give each send a distinct Identity purpose. Only the latest challenge can be redeemed.
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var challenge = protector.Protect(nonce, TimeSpan.FromMinutes(5));
        if (!(await manager.SetAuthenticationTokenAsync(user, ProviderName, ChallengeName, challenge)).Succeeded)
            return string.Empty;

        return await base.GenerateAsync(purpose + nonce, manager, user);
    }

    public override async Task<bool> ValidateAsync(string purpose, string token, UserManager<MemCheckUser> manager, MemCheckUser user)
    {
        var challenge = await manager.GetAuthenticationTokenAsync(user, ProviderName, ChallengeName);
        if (challenge == null || !await CanGenerateTwoFactorTokenAsync(manager, user))
            return false;

        string nonce;
        try
        {
            nonce = protector.Unprotect(challenge);
        }
        catch (CryptographicException)
        {
            return false;
        }

        // Concurrent redemptions must also succeed at the Identity concurrency check.
        return await base.ValidateAsync(purpose + nonce, token, manager, user)
            && (await manager.RemoveAuthenticationTokenAsync(user, ProviderName, ChallengeName)).Succeeded;
    }
}
