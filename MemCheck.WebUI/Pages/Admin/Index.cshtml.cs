using MemCheck.Application.QueryValidation;
using MemCheck.Basics;
using MemCheck.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Connections.Features;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;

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
    private UserManager<MemCheckUser> Users => signIn.UserManager;
    public bool Enabled { get; private set; }
    public bool CodeSent { get; private set; }
    public string? Error { get; private set; }

    public IndexModel(IWebHostEnvironment currentEnvironment, IMemCheckMailSender emailSender,
        SignInManager<MemCheckUser> signIn)
    {
        this.signIn = signIn;
        this.currentEnvironment = currentEnvironment;
        EmailSenderAddress = emailSender.SenderAddress.Address;
    }
    public async Task<IActionResult> OnGetAsync()
    {
        var user = await Users.GetUserAsync(User);
        if (user == null)
            return Forbid();
        Enabled = await Users.GetTwoFactorEnabledAsync(user);
        return RenderPage();
    }

    public async Task<IActionResult> OnPostStartAsync([FromForm] string? password, [FromServices] EmailCodeSender codes)
    {
        var user = await Users.GetUserAsync(User);
        if (user == null || !await Users.IsInRoleAsync(user, IRoleChecker.AdminRoleName) || user.TwoFactorEnabled)
            return Forbid();

        if (string.IsNullOrEmpty(password) || !(await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded)
            return RenderPage("Password verification failed. Check your password or try again later.");

        var delivery = await codes.SendAsync(Users, user, setup: true);
        if (delivery == EmailCodeSendResult.RateLimited)
            return RenderPage("You already requested a code. Wait 30 seconds between requests.");

        CodeSent = delivery == EmailCodeSendResult.Sent;
        return RenderPage(CodeSent ? null : "Could not send the code. Wait 30 seconds before trying again.");
    }

    public async Task<IActionResult> OnPostEnableAsync([FromForm] string? code)
    {
        var user = await Users.GetUserAsync(User);
        if (user == null || !await Users.IsInRoleAsync(user, IRoleChecker.AdminRoleName)
            || user.TwoFactorEnabled || await Users.IsLockedOutAsync(user))
            return Forbid();

        if (code?.Length != 6 || !await Users.VerifyUserTokenAsync(user, EmailCodeProvider.ProviderName, EmailCodeProvider.SetupPurpose, code))
        {
            if (!(await Users.AccessFailedAsync(user)).Succeeded || await Users.IsLockedOutAsync(user))
                return RedirectToPage("/Account/Lockout", new { area = "Identity" });
            CodeSent = true;
            return RenderPage("Invalid or expired code. Check your email or start again.");
        }
        if (!(await Users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
            return RenderPage("Could not enable two-factor authentication. Start again.");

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
