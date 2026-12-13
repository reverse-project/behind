using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database;
using Behind.Common.WebApi;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.WebApi.Authorization;

public sealed class VfsFileLocalePermission(AbstractCoreContext database, IAuthorizationService authorization) : IContentLocalePermission
{
    public string EntityType => nameof(VfsFile);

    public async Task<bool> CanEdit(HttpContext context, Guid entityId)
    {
        var file = await database.VfsFiles.OfKey(entityId).LatestOf(database.VfsFiles)
            .SingleOrDefaultAsync(context.RequestAborted);
        return await file.ToOption().Match(
            () => Task.FromResult(false),
            async current =>
            {
                if (current.Type == UserProfiles.FileType || current.Type == VfsTypes.AccessSettings
                    || current.Type == VfsTypes.Layouts)
                {
                    return false;
                }
                var policies = database.LocalizedContentTypes.Where(type =>
                    current.Type == type.Name || current.Type.EndsWith(type.Name + "s", StringComparison.Ordinal)
                    || type.Name.EndsWith("y", StringComparison.Ordinal)
                        && current.Type.EndsWith(type.Name[..^1] + "ies", StringComparison.Ordinal))
                    .SelectMany(type => ContentLocaleEndpoints.EditPolicy(database, type.Name).AsEnumerable())
                    .Distinct();
                foreach (var policy in policies)
                {
                    if (await authorization.HoldsGrantAsync(context.User, policy))
                    {
                        return true;
                    }
                }
                return false;
            });
    }
}
