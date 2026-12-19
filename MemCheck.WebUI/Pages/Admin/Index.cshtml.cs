using MemCheck.Application.QueryValidation;
using MemCheck.Basics;
using MemCheck.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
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

    public IndexModel(IWebHostEnvironment currentEnvironment, IMemCheckMailSender emailSender)
    {
        this.currentEnvironment = currentEnvironment;
        EmailSenderAddress = emailSender.SenderAddress.Address;
    }

    public PageResult OnGet()
    {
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
