using MemCheck.Application.QueryValidation;
using MemCheck.Basics;
using MemCheck.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Connections.Features;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Diagnostics;

namespace MemCheck.WebUI.Pages.Admin;

[Authorize(Roles = IRoleChecker.AdminRoleName)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ServiceFilter(typeof(LoginRateLimitFilter))]
public sealed class IndexModel : PageModel
{
    private readonly IWebHostEnvironment currentEnvironment;

    public string WebRootPath { get; set; } = null!;
    public string ApplicationName { get; set; } = null!;
    public string EntryAssembly { get; set; } = null!;
    public string EnvironmentName { get; set; } = null!;
    public string EmailSenderAddress { get; set; } = null!;
    public bool Is64BitProcess { get; set; }
    public string OSVersion { get; set; } = null!;
    public int ProcessorCount { get; set; }
    public string ProcessWorkingSet { get; set; } = null!;
    public string ProcessRunningDuration { get; set; } = null!;
    public string TlsVersion { get; set; } = null!;
    public string EnvironmentVersion { get; set; } = null!;
    public IEnumerable<string> MemCheckAssemblies { get; set; } = null!;

    private readonly SignInManager<MemCheckUser> signIn;
    private readonly IDataProtectionProvider protection;
    private UserManager<MemCheckUser> Users => signIn.UserManager;
    public bool Enabled { get; private set; }
    public string? SetupKey { get; private set; }
    public string? Ticket { get; private set; }
    public string? Error { get; private set; }

    public IndexModel(IWebHostEnvironment currentEnvironment, IMemCheckMailSender emailSender,
        SignInManager<MemCheckUser> signIn, IDataProtectionProvider protection)
    {
        this.signIn = signIn;
        this.protection = protection;
        this.currentEnvironment = currentEnvironment;
        EmailSenderAddress = emailSender.SenderAddress.Address;
    }
    private ITimeLimitedDataProtector SetupProtector(MemCheckUser user) =>
        protection.CreateProtector("MemCheck.Admin.TotpSetup.v1", user.Id.ToString(), user.SecurityStamp!).ToTimeLimitedDataProtector();

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await Users.GetUserAsync(User);
        if (user == null)
            return Forbid();
        Enabled = await Users.GetTwoFactorEnabledAsync(user);
        return RenderPage();
    }

    public async Task<IActionResult> OnPostStartAsync([FromForm] string? password)
    {
        var user = await Users.GetUserAsync(User);
        if (user == null || !await Users.IsInRoleAsync(user, IRoleChecker.AdminRoleName) || user.TwoFactorEnabled)
            return Forbid();

        if (string.IsNullOrEmpty(password) || !(await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded)
            return RenderPage("Password verification failed. Check your password or try again later.");

        SetupKey = Users.GenerateNewAuthenticatorKey();
        Ticket = SetupProtector(user).Protect(SetupKey, TimeSpan.FromMinutes(10));
        return RenderPage();
    }

    public async Task<IActionResult> OnPostEnableAsync([FromForm] string? ticket, [FromForm] string? code,
        [FromServices] IUserStore<MemCheckUser> store)
    {
        var user = await Users.GetUserAsync(User);
        if (user == null || !await Users.IsInRoleAsync(user, IRoleChecker.AdminRoleName)
            || user.TwoFactorEnabled || await Users.IsLockedOutAsync(user))
            return Forbid();

        if (string.IsNullOrEmpty(ticket))
            return BadRequest();
        try
        {
            SetupKey = SetupProtector(user).Unprotect(ticket);
        }
        catch (CryptographicException)
        {
            return RenderPage("Setup expired or invalid. Start again.");
        }

        // The EF store tracks the key without saving it. Identity commits it with the flag and security stamp.
        var keys = (IUserAuthenticatorKeyStore<MemCheckUser>)store;
        await keys.SetAuthenticatorKeyAsync(user, SetupKey, HttpContext.RequestAborted);
        if (code?.Length != 6 || !await Users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code))
        {
            Ticket = ticket;
            return RenderPage("Invalid code. Check the time on your device and try again.");
        }
        if (!(await Users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
            return RedirectToPage();

        await signIn.SignOutAsync();
        return RedirectToPage("/Account/Login", new { area = "Identity" });
    }

    private PageResult RenderPage(string? error = null)
    {
        Error = error;
        WebRootPath = currentEnvironment.WebRootPath;
        ApplicationName = currentEnvironment.ApplicationName;
        EnvironmentName = currentEnvironment.EnvironmentName;
        Is64BitProcess = Environment.Is64BitProcess;
        OSVersion = Environment.OSVersion.VersionString;
        ProcessorCount = Environment.ProcessorCount;
        EnvironmentVersion = Environment.Version.ToString();
        ProcessWorkingSet = Environment.WorkingSet.ToString("N0", CultureInfo.CurrentCulture);
        var process = Process.GetCurrentProcess();
        ProcessRunningDuration = (DateTime.Now - process.StartTime).ToStringWithoutMs();
        var tlsHandshakeFeature = HttpContext.Features.Get<ITlsHandshakeFeature>();
        TlsVersion = tlsHandshakeFeature == null ? "Not available" : tlsHandshakeFeature.Protocol.ToString();
        EntryAssembly = AssemblyServices.GetDisplayInfoForAssembly(Assembly.GetEntryAssembly());
        var assemblies = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.FullName!.StartsWith("MemCheck", StringComparison.OrdinalIgnoreCase));
        MemCheckAssemblies = assemblies.Select(a => AssemblyServices.GetDisplayInfoForAssembly(a)).OrderBy(a => a);
        return Page();
    }
}
