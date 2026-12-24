using MemCheck.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace MemCheck.WebUI.Areas.Identity.Pages.Account;

[AllowAnonymous]
[ServiceFilter(typeof(LoginRateLimitFilter))]
public class LoginModel : PageModel
{
    #region Fields
    private readonly IStringLocalizer<LoginModel> localizer;
    private readonly SignInManager<MemCheckUser> _signInManager;
    #endregion

    public LoginModel(SignInManager<MemCheckUser> signInManager, IStringLocalizer<LoginModel> localizer)
    {
        this.localizer = localizer;
        _signInManager = signInManager;
    }

    [BindProperty]
    public InputModel Input { get; set; } = null!;

    [TempData]
    public string ErrorMessage { get; set; } = null!;

    public class InputModel
    {
        [Required]
        public string UserName { get; set; } = null!;

        [Required]
        [DataType(DataType.Password)]
        public string Password { get; set; } = null!;

        [Display(Name = "Remember me?")]
        public bool RememberMe { get; set; }
    }

    public async Task OnGetAsync()
    {
        if (!string.IsNullOrEmpty(ErrorMessage))
            ModelState.AddModelError(string.Empty, ErrorMessage);

        // Clear the existing external cookie to ensure a clean login process
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (ModelState.IsValid)
        {
            var result = await _signInManager.PasswordSignInAsync(Input.UserName, Input.Password, Input.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
                return LocalRedirect("/");

            if (result.RequiresTwoFactor)
            {
                var codes = HttpContext.RequestServices.GetRequiredService<EmailCodeSender>();
                var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
                var delivery = user == null ? EmailCodeSendResult.Failed : await codes.SendAsync(_signInManager.UserManager, user, setup: false);
                if (delivery == EmailCodeSendResult.Sent)
                    return RedirectToPage("./LoginWith2fa", new { Input.RememberMe });

                await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
                ModelState.AddModelError(string.Empty, localizer[delivery == EmailCodeSendResult.RateLimited ? "CodeRateLimited" : "CodeUnavailable"].Value);
                return Page();
            }

            if (result.IsLockedOut)
                return RedirectToPage("./Lockout");

            ModelState.AddModelError(string.Empty, localizer["InvalidLoginAttempt"].Value);
            return Page();
        }

        // If we got this far, something failed, redisplay form
        return Page();
    }
}
