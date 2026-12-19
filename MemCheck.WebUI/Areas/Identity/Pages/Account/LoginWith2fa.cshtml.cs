using MemCheck.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace MemCheck.WebUI.Areas.Identity.Pages.Account;

[AllowAnonymous]
[ServiceFilter(typeof(LoginRateLimitFilter))]
public sealed class LoginWith2faModel : PageModel
{
    private readonly SignInManager<MemCheckUser> signInManager;
    private readonly IStringLocalizer<LoginModel> localizer;

    public LoginWith2faModel(SignInManager<MemCheckUser> signInManager, IStringLocalizer<LoginModel> localizer)
    {
        this.signInManager = signInManager;
        this.localizer = localizer;
    }

    [BindProperty, Required, RegularExpression("^[0-9]{6}$")]
    public string Code { get; set; } = null!;

    public async Task<IActionResult> OnGetAsync() =>
        await signInManager.GetTwoFactorAuthenticationUserAsync() == null ? RedirectToPage("./Login") : Page();

    public async Task<IActionResult> OnPostAsync(bool rememberMe)
    {
        if (!ModelState.IsValid)
            return Page();

        var result = await signInManager.TwoFactorSignInAsync(EmailCodeProvider.ProviderName, Code, rememberMe, rememberClient: false);
        if (result.Succeeded)
            return LocalRedirect("/");
        if (result.IsLockedOut)
            return RedirectToPage("./Lockout");

        ModelState.AddModelError(string.Empty, localizer["InvalidEmailCode"].Value);
        return Page();
    }
}
