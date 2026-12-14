using Behind.Common;
using Microsoft.AspNetCore.Http;

namespace Behind.Common.WebApi;

public interface IModuleIdentity
{
    Task<Option<Guid>> UserId(HttpContext httpContext);
}
