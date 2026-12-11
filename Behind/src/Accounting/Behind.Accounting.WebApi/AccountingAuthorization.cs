using Behind.Accounting.Common;
using Behind.Accounting.Domain;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Behind.Accounting.WebApi;

public sealed class AccountingAuthorization(
    IModuleIdentity identity, IAuthorizationService authorization, ModuleAvailability availability,
    IModuleFamilyRelationships relationships)
{
    public Task<bool> CanRead(
        HttpContext context, FamilySpace space, Option<FamilyMembership> membership) =>
        HasGrantInSpace(context, space, membership, AccountingModule.Read, FamilyPermissions.ViewExpenses);

    public Task<bool> CanCreateExpense(
        HttpContext context, FamilySpace space, Option<FamilyMembership> membership) =>
        HasGrantInSpace(context, space, membership, AccountingModule.Write, FamilyPermissions.CreateExpenses);

    public Task<bool> CanManageCategories(
        HttpContext context, FamilySpace space, Option<FamilyMembership> membership) =>
        HasGrantInSpace(context, space, membership, AccountingModule.Write, FamilyPermissions.ManageCategories);

    public async Task<bool> CanManageMembers(HttpContext context, FamilySpace space)
    {
        var userId = await identity.UserId(context);
        return userId is not null && space.IsOwner(userId.Value)
            && await HasGrant(context, AccountingModule.Manage)
            && await relationships.IsActiveMember(space.OwnerId, userId.Value, context.RequestAborted);
    }

    public async Task<bool> CanGrantMemberPermissions(HttpContext context, FamilySpace space, Guid memberId)
    {
        return memberId != space.OwnerId && await CanManageMembers(context, space)
            && await relationships.IsActiveMember(space.OwnerId, memberId, context.RequestAborted);
    }

    public async Task<bool> CanEditExpense(
        HttpContext context, FamilySpace space, Option<FamilyMembership> membership, Expense expense)
    {
        var userId = await identity.UserId(context);
        if (userId is null || expense.FamilySpaceId != space.Id.Key
            || !space.IsParticipant(userId.Value, membership))
        {
            return false;
        }

        var authorized =
            expense.CreatedById == userId.Value
            && space.HasPermission(userId.Value, FamilyPermissions.EditOwnExpenses, membership)
            && await HasGrant(context, AccountingModule.Write)
            || space.HasPermission(userId.Value, FamilyPermissions.EditAnyExpenses, membership)
            && await HasGrant(context, AccountingModule.Manage);

        return authorized && await relationships.IsActiveMember(space.OwnerId, userId.Value, context.RequestAborted);
    }

    private async Task<bool> HasGrantInSpace(
        HttpContext context, FamilySpace space, Option<FamilyMembership> membership, string grant,
        FamilyPermissions permission)
    {
        var userId = await identity.UserId(context);
        return userId is not null && space.HasPermission(userId.Value, permission, membership)
            && await HasGrant(context, grant)
            && await relationships.IsActiveMember(space.OwnerId, userId.Value, context.RequestAborted);
    }

    private async Task<bool> HasGrant(HttpContext context, string grant) =>
        availability.IsEnabled(AccountingModule.Descriptor.Key)
        && (await authorization.AuthorizeAsync(context.User, null, grant)).Succeeded;
}
