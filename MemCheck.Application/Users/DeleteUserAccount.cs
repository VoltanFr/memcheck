using MemCheck.Application.QueryValidation;
using MemCheck.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;

namespace MemCheck.Application.Users;

/// <summary>
/// We don't really delete a user account, we just mark it as deleted and anonymize it.
/// Anonymize means that we replace the user name with DeleteUserAccount.DeletedUserName.
/// Note that we don't replace the NormalizedUserName, so that the user name may not be reused (I prefer to forbid the reusing of a user name because I think it would be error prone for users: one could think another user is a person he is not).
/// This is because the user id is used in many places, such as card version creator, image uploader, or tag creator.
/// </summary>
public sealed class DeleteUserAccount : RequestRunner<DeleteUserAccount.Request, DeleteUserAccount.Result>
{
    #region Fields
    private readonly UserManager<MemCheckUser> userManager;
    private readonly DateTime? runDate;
    public const string DeletedUserName = "!DeletedUserName!";
    public const string DeletedUserEmail = "!DeletedUserEmail!";
    #endregion
    public DeleteUserAccount(CallContext callContext, UserManager<MemCheckUser> userManager, DateTime? runDate = null) : base(callContext)
    {
        this.userManager = userManager;
        this.runDate = runDate;
    }
    protected override async Task<ResultWithMetrologyProperties<Result>> DoRunAsync(Request request)
    {
        await new AccountDeletion(DbContext, userManager, runDate).DeleteAsync(request.UserToDeleteId);
        return new ResultWithMetrologyProperties<Result>(new Result(), ("LoggedUserId", request.LoggedUserId.ToString()));
    }
    #region Request & Result
    public sealed record Request(Guid LoggedUserId, Guid UserToDeleteId) : IRequest
    {
        public async Task CheckValidityAsync(CallContext callContext)
        {
            if (LoggedUserId != UserToDeleteId)
                await QueryValidationHelper.CheckUserExistsAndIsAdminAsync(callContext.DbContext, LoggedUserId, callContext.RoleChecker);

            await QueryValidationHelper.CheckUserExistsAsync(callContext.DbContext, UserToDeleteId);
            var userToDelete = await callContext.DbContext.Users.AsNoTracking().SingleAsync(user => user.Id == UserToDeleteId);
            if (await callContext.RoleChecker.UserIsAdminAsync(userToDelete))
                //Additional security: forbid deleting an admin account
                throw new InvalidOperationException("User to delete is admin");
        }
    }
    public sealed record Result();
    #endregion
}
