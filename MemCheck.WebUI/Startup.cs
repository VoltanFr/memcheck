using MemCheck.Application.Languages;
using MemCheck.Application.QueryValidation;
using MemCheck.Application.Users;
using MemCheck.AzureComponents;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace MemCheck.WebUI;

public sealed class Startup
{
    #region Fields
    private readonly bool prodEnvironment;
    private readonly IConfiguration configuration;
    #endregion
    #region Private methods
    private static ILogger<AppSettings> CreateLogger()
    {
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddConsole();
            builder.AddEventSourceLogger();
        });

        return loggerFactory.CreateLogger<AppSettings>();
    }
    private static async Task ControllerExceptionHandlerAsync(HttpContext context)
    {
        var e = context.Features.Get<IExceptionHandlerPathFeature>()!.Error;
        var french = MemCheckSupportedCultures.French.Equals(context.Features.Get<IRequestCultureFeature>()?.RequestCulture?.Culture);
        var ToastTitle = french ? "Échec" : "Failure";
        var ShowStatus = e is not RequestInputException;
        string ToastText;
        if (e is RequestInputException)
            ToastText = e.Message;
        else
        {
            var correlationId = context.TraceIdentifier;
            var logger = context.RequestServices.GetRequiredService<ILogger<Startup>>();
            logger.LogError(e, "Unhandled request exception. Correlation ID: {CorrelationId}", correlationId);
            ToastText = french
                ? $"Une erreur interne est survenue. Référence : {correlationId}"
                : $"An internal error occurred. Reference: {correlationId}";
        }
        await context.Response.WriteAsJsonAsync(new { ToastTitle, ToastText, ShowStatus });
    }
    #endregion
    public Startup(IConfiguration configuration, IWebHostEnvironment currentEnvironment)
    {
        this.configuration = configuration;
        prodEnvironment = currentEnvironment.IsProduction();
    }
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<LoginRateLimitFilter>();
        services.AddLocalization(option => option.ResourcesPath = "Resources");
        services.AddMvc(option =>
        {
            option.EnableEndpointRouting = false;
            option.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
        });

        var appSettings = new AppSettings(configuration, prodEnvironment, CreateLogger());

        //if (!prodEnvironment)
        //    services.AddDatabaseDeveloperPageExceptionFilter();

        services.AddDbContext<MemCheckDbContext>(options => options.UseSqlServer(appSettings.ConnectionString));

        var httpClientBuilder = services.AddHttpClient<ITurnstileValidator, TurnstileValidator>(httpClient => new TurnstileValidator(httpClient, appSettings.TurnstileSiteKey, appSettings.TurnstileSecretKey));

        services.AddIdentity<MemCheckUser, MemCheckUserRole>(options => MemCheckUserManager.SetupIdentityOptions(options))
            .AddEntityFrameworkStores<MemCheckDbContext>()
            .AddDefaultTokenProviders()
            .AddUserManager<MemCheckUserManager>()
            //.AddDefaultUI()
            .AddErrorDescriber<LocalizedIdentityErrorDescriber>()
            .AddSignInManager<MemCheckSignInManager>()
            .AddClaimsPrincipalFactory<MemCheckClaimsFactory>();

        var authorizationBuilder = services.AddAuthorizationBuilder();
        authorizationBuilder.AddPolicy("AdminPolicy", policy => policy.RequireRole(IRoleChecker.AdminRoleName));

        services.AddSingleton<IMemCheckMailSender>(s => s.GetRequiredService<AzureMailSender>());
        services.AddSingleton(s => new AzureMailSender(appSettings.AzureMailConnectionString, appSettings.RecipientToAddInBccOfAllMails));

        services.AddRazorPages().AddRazorPagesOptions(config =>
            {
                config.Conventions.AuthorizeFolder("/Decks");
                config.Conventions.AuthorizeFolder("/RepeatExpired");
                config.Conventions.AuthorizeFolder("/Authoring");
                config.Conventions.AuthorizeFolder("/Media");

                config.Conventions.AuthorizePage("/Tags/Authoring");

                config.Conventions.AuthorizeAreaFolder("Identity", "/Account/Manage");
                config.Conventions.AuthorizeAreaPage("Identity", "/Account/Logout");

                config.Conventions.AuthorizeFolder("/Admin", "AdminPolicy");
            })
            .AddViewLocalization(LanguageViewLocationExpanderFormat.Suffix)
            .AddDataAnnotationsLocalization();

        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.OnRefreshingPrincipal = context =>
            {
                if (context.CurrentPrincipal?.HasClaim("amr", "mfa") == true
                    && context.NewPrincipal?.Identity is ClaimsIdentity identity && !identity.HasClaim("amr", "mfa"))
                    identity.AddClaim(new Claim("amr", "mfa"));
                return Task.CompletedTask;
            };
        });

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = ".MemCheck.Totp.v1";
            options.LoginPath = "/Identity/Account/Login";
            options.LogoutPath = "/Identity/Account/Logout";
            options.AccessDeniedPath = "/Identity/Account/AccessDenied";
            options.ExpireTimeSpan = TimeSpan.FromDays(10);
            options.SlidingExpiration = true;
            var validateStamp = options.Events.OnValidatePrincipal;
            options.Events.OnValidatePrincipal = async context =>
            {
                await validateStamp(context);
                var principal = context.Principal;
                if (principal == null)
                    return;

                var services = context.HttpContext.RequestServices;
                var users = services.GetRequiredService<UserManager<MemCheckUser>>();
                if (principal.IsInRole(IRoleChecker.AdminRoleName))
                {
                    // Invalidate pre-enrollment cookies and revoked keys immediately.
                    var signIn = services.GetRequiredService<SignInManager<MemCheckUser>>();
                    var user = await signIn.ValidateSecurityStampAsync(principal);
                    if (user == null || !await users.IsInRoleAsync(user, IRoleChecker.AdminRoleName)
                        || !principal.HasClaim("amr", "mfa") || !await users.GetTwoFactorEnabledAsync(user)
                        || string.IsNullOrEmpty(await users.GetAuthenticatorKeyAsync(user)))
                        context.RejectPrincipal();
                    return;
                }

                // Some application checks read roles from the DB. Reject stale cookies after promotion.
                var db = services.GetRequiredService<MemCheckDbContext>();
                var admin = users.NormalizeName(IRoleChecker.AdminRoleName);
                if (!Guid.TryParse(users.GetUserId(principal), out var id)
                    || await db.UserRoles.AnyAsync(link => link.UserId == id
                        && db.Roles.Any(role => role.Id == link.RoleId && role.NormalizedName == admin)))
                    context.RejectPrincipal();
            };
        });

        services.Configure<CookiePolicyOptions>(options =>
        {
            options.CheckConsentNeeded = context => true;
            options.MinimumSameSitePolicy = SameSiteMode.Strict;
        });

        services.AddApplicationInsightsTelemetry();
        services.AddSingleton<ITelemetryInitializer, MemCheckTelemetryInitializer>();
    }
    public void Configure(IApplicationBuilder app)
    {
        app.UseExceptionHandler(a => a.Run(async context => await ControllerExceptionHandlerAsync(context)));
        app.UseHttpsRedirection();
        app.UseStaticFiles();
        app.UseCookiePolicy();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();

        app.UseRequestLocalization(options =>
        {
            options.DefaultRequestCulture = new RequestCulture(MemCheckSupportedCultures.English);
            options.SupportedCultures = MemCheckSupportedCultures.All;    //Culture is used for numbers, dates, etc.
            options.SupportedUICultures = MemCheckSupportedCultures.All; //UI culture is used for looking up translations from resource files
            options.RequestCultureProviders = new IRequestCultureProvider[] { new MemCheckRequestCultureProvider(), new AcceptLanguageHeaderRequestCultureProvider() };
        });

        app.UseMvc();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapRazorPages();
        });
    }
}
