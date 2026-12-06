using Behind.Common.WebApi.Middleware;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Operator.Domain;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Behind.Operator.WebApi.Endpoints;

public static class OperatorConnectionEndpoints
{
    public sealed record SecretValueResponse([property: Sensible] string Value)
    {
        public override string ToString() => "SecretValueResponse { [REDACTED] }";
    }

    public static void MapOperatorConnections(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/operator/secrets", ListSecrets).WithSummary("List secret fixtures")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<IReadOnlyList<OperatorSecretItem>>();
        routes.MapGet("/operator/secrets/owners", ListOwners).WithSummary("Find secret fixture owners")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<IReadOnlyList<IModulePrincipals.Principal>>().Produces(400);
        routes.MapPost("/operator/secrets", CreateSecret).WithSummary("Create a protected secret fixture")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<OperatorSecretItem>(201).Produces(400);
        routes.MapGet("/operator/secrets/{id:guid}", GetSecret).WithSummary("Get secret fixture metadata")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<OperatorSecretItem>().Produces(404);
        routes.MapPut("/operator/secrets/{id:guid}", UpdateSecret).WithSummary("Rotate a secret fixture or change its owners")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<OperatorSecretItem>()
            .Produces(400).Produces(403).Produces(404).Produces(409);
        routes.MapPost("/operator/secrets/{id:guid}/value", ReadSecret).WithSummary("Explicitly read an active secret fixture revision")
            .RequireAuthorization(OperatorModule.ReadGrant, OperatorModule.SecretReadGrant)
            .Produces<SecretValueResponse>().Produces(400).Produces(403).Produces(404).Produces(409).ProducesProblem(422);
        routes.MapGet("/operator/connections", ListConnections).WithSummary("List connections")
            .RequireAuthorization(OperatorModule.ReadGrant).Produces<IReadOnlyList<OperatorConnectionItem>>();
        routes.MapPut("/operator/connections/{id:guid}", SaveConnection).WithSummary("Save a Snowflake connection")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<OperatorConnectionItem>().Produces(400);
        routes.MapDelete("/operator/connections/{id:guid}", DeleteConnection).WithSummary("Delete a connection")
            .RequireAuthorization(OperatorModule.DeleteGrant).Produces(204).Produces(404);
    }

    [IgnoreETag]
    private static async Task<IResult> ListSecrets(HttpContext http, [FromServices] OperatorConnectionManagement management, IModuleIdentity identity,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await management.Secrets(await identity.UserId(http), cancellationToken));
    }

    [IgnoreETag]
    private static async Task<IResult> ListOwners(HttpContext http, [FromServices] IModulePrincipals principals,
        CancellationToken cancellationToken, string? search = null, int limit = 50)
    {
        http.Response.Headers.CacheControl = "no-store";
        return limit is < 1 or > 100 ? Results.BadRequest() :
            Results.Ok(await principals.FindAsync(search, limit, cancellationToken));
    }

    [IgnoreETag]
    private static async Task<IResult> CreateSecret(OperatorSecretInput input, HttpContext http,
        [FromServices] OperatorConnectionManagement management, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await management.CreateSecret(input, cancellationToken);
        return result is null ? Results.BadRequest() : Results.Created($"/operator/secrets/{result.Id}", result);
    }

    [IgnoreETag]
    private static async Task<IResult> GetSecret(Guid id, HttpContext http,
        [FromServices] OperatorConnectionManagement management, IModuleIdentity identity, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = (await management.Secrets(await identity.UserId(http), cancellationToken)).SingleOrDefault(item => item.Id == id);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    [IgnoreETag]
    private static async Task<IResult> UpdateSecret(Guid id, OperatorSecretUpdate input, HttpContext http,
        [FromServices] OperatorConnectionManagement management, IModuleIdentity identity, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await management.UpdateSecret(id, input, await identity.UserId(http), cancellationToken);
        return result.Status switch
        {
            OperatorSecretUpdateStatus.Saved => Results.Ok(result.Item ?? throw new InvalidOperationException("Missing secret metadata.")),
            OperatorSecretUpdateStatus.Invalid => Results.BadRequest(),
            OperatorSecretUpdateStatus.NotFound => Results.NotFound(),
            OperatorSecretUpdateStatus.Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden),
            OperatorSecretUpdateStatus.Conflict => Results.Conflict(),
            _ => throw new InvalidOperationException("Unexpected secret update result.")
        };
    }

    [IgnoreETag]
    private static async Task<IResult> ReadSecret(Guid id, long version, HttpContext http,
        [FromServices] OperatorConnectionManagement management, IModuleIdentity identity, ILogger<OperatorConnectionManagement> logger,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (id == Guid.Empty || version < 1) { return Results.BadRequest(); }
        try
        {
            var (forbidden, conflict, value) = await management.ReadSecretVersion(id, version, await identity.UserId(http), cancellationToken);
            if (forbidden) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
            if (conflict) { return Results.Conflict(); }
            if (value is null) { return Results.NotFound(); }
            try
            {
                return Results.Ok(new SecretValueResponse(Encoding.UTF8.GetString(value)));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(value);
            }
        }
        catch (Exception error) when (error is CryptographicException or FormatException)
        {
            logger.LogError("Operator fixture credential could not be read: {ExceptionType}.", error.GetType().Name);
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "invalid-fixture-secret");
        }
    }

    [IgnoreETag]
    private static async Task<IResult> ListConnections(HttpContext http, [FromServices] OperatorConnectionManagement management,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await management.Connections(cancellationToken));
    }

    [IgnoreETag]
    private static async Task<IResult> SaveConnection(Guid id, OperatorConnectionInput input, HttpContext http,
        [FromServices] OperatorConnectionManagement management, IModuleIdentity identity, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await management.SaveConnection(id, input, await identity.UserId(http), cancellationToken);
        return result is null ? Results.BadRequest() : Results.Ok(result);
    }

    [IgnoreETag]
    private static async Task<IResult> DeleteConnection(Guid id, HttpContext http,
        [FromServices] OperatorConnectionManagement management, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await management.DeleteConnection(id, cancellationToken) ? Results.NoContent() : Results.NotFound();
    }
}
