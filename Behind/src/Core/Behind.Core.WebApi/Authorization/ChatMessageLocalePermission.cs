using Behind.Common;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Behind.Core.WebApi.Authorization;

public sealed class ChatMessageLocalePermission(
    IModuleIdentity identity, IChatStore messages, IAuthorizationService authorization, TimeProvider time) : IContentLocalePermission
{
    public string EntityType => nameof(ChatMessage);

    public async Task<bool> CanEdit(HttpContext context, Guid entityId)
    {
        var user = await identity.UserId(context);
        if (user.IsNone() || !await authorization.HoldsGrantAsync(context.User, ChatEndpoints.ReadGrant)
            || !await authorization.HoldsGrantAsync(context.User, ChatEndpoints.WriteGrant))
        {
            return false;
        }
        var userId = user.Match(() => throw new InvalidOperationException(), value => value);
        var message = (await messages.Find([entityId], context.RequestAborted)).SingleOrDefault().ToOption();
        return message.Match(
            () => false,
            found => found.AuthorId == userId
                && time.GetUtcNow() < found.CreatedAt + ChatMessage.EditWindow);
    }
}
