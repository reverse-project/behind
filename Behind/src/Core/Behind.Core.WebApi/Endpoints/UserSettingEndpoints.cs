using System.ComponentModel.DataAnnotations;
using Behind.Common.Modules;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Behind.Core.WebApi.Endpoints;

public sealed class UserSettingEndpoints
{
    public sealed record UserSettingRequest([property: MaxLength(UserSettingKeys.MaxValueLength)] string? Value);

    [Authorize]
    [IgnoreETag]
    public static async Task<IResult> Get(
        HttpContext httpContext,
        ISessionQueries sessionQueries,
        IUserSettingQueries userSettingQueries)
    {
        var current = await httpContext.FindCurrentSession(sessionQueries);

        return await current.Match(
            () => Task.FromResult<IResult>(Results.Unauthorized()),
            async session => Results.Json(await userSettingQueries.GetAll(session.UserId, httpContext.RequestAborted)));
    }

    [Authorize]
    [IgnoreETag]
    public static async Task<IResult> Set(
        string key,
        UserSettingRequest request,
        HttpContext httpContext,
        ISessionQueries sessionQueries,
        IUserSettingCommands userSettingCommands,
        LocaleCatalog locales,
        ModuleCatalog modules,
        ModuleAvailability availability)
    {
        var value = request.Value?.Trim() ?? string.Empty;
        var moduleSetting = availability.Active(modules).Modules
            .SelectMany(module => module.UserSettings)
            .SingleOrDefault(setting => setting.Key == key);

        if (!UserSettingKeys.Known.Contains(key) && moduleSetting is null)
        {
            return Results.NotFound();
        }

        if (moduleSetting is not null
            ? value != string.Empty && !moduleSetting.Options.Any(option => option.Value == value)
            : !await key.AcceptsAsync(value, locales, httpContext.RequestAborted))
        {
            return Results.BadRequest();
        }

        var current = await httpContext.FindCurrentSession(sessionQueries);

        return await current.Match(
            () => Task.FromResult<IResult>(Results.Unauthorized()),
            async session =>
            {
                await userSettingCommands.Set(session.UserId, key, value, httpContext.RequestAborted);

                return Results.NoContent();
            });
    }
}
