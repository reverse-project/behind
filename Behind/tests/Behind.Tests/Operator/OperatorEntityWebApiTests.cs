using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Behind.Operator.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Behind.Tests.Operator;

public sealed class OperatorEntityWebApiTests
{
    [Theory]
    [InlineData("GET", "/operator/entities", "Operator.Read")]
    [InlineData("GET", "/operator/entities/{id:guid}", "Operator.Read")]
    [InlineData("GET", "/operator/entities/{id:guid}/versions", "Operator.Read")]
    [InlineData("GET", "/operator/entities/{id:guid}/versions/{version:long}", "Operator.Read")]
    [InlineData("POST", "/operator/entities", "Operator.Write")]
    [InlineData("POST", "/operator/entities/{id:guid}/versions/{version:long}/activate", "Operator.Write")]
    [InlineData("POST", "/operator/entities/{id:guid}/delete", "Operator.Delete")]
    [InlineData("POST", "/operator/entities/{id:guid}/restore", "RawDatabase.Manage")]
    [InlineData("POST", "/operator/entities/{id:guid}/hard/delete", "RawDatabase.Manage")]
    public async Task EntityRoutesRequireGrantsAndModuleAvailability(string method, string path, string grant)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped(_ => Substitute.For<IOperatorContext>());
        builder.Services.AddSingleton(Substitute.For<IOperatorRunStorage>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddSingleton(Substitute.For<Behind.Common.WebApi.IModuleServiceUserAuthorization>());
        builder.Services.AddScoped<OperatorGraphCommands>();
        builder.Services.AddScoped<OperatorEntityCommands>();
        builder.Services.AddScoped<OperatorSecretAccess>();
        builder.Services.AddSingleton(Substitute.For<Behind.Common.Database.Modules.IModulePrincipals>());
        builder.Services.AddScoped<OperatorGraphMaterializer>();
        builder.Services.AddScoped<OperatorRunCommands>();
        builder.Services.AddScoped<OperatorDataCommands>();
        builder.Services.AddScoped(_ => Substitute.For<Behind.Common.WebApi.IModuleIdentity>());
        builder.Services.AddScoped(_ => Substitute.For<IAuthorizationService>());
        builder.Services.AddSingleton(Behind.Common.Modules.ModuleCatalog.Empty);
        builder.Services.AddSingleton<Behind.Common.Modules.ModuleAvailability>();
        builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
        builder.Services.AddHostedService<OperatorExecutionDrainService>();
        await using var application = builder.Build();
        application.UseOperator();
        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        var route = endpoints.Single(endpoint => endpoint.RoutePattern.RawText == path
            && endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));
        Assert.Equal(grant, Assert.Single(route.Metadata.GetOrderedMetadata<IAuthorizeData>()).Policy);
        Assert.Equal("operator", route.Metadata.GetMetadata<ModuleEndpoint>()!.Key);
    }

    [Fact]
    public async Task EntityHttpSupportsRevisionsActivationAndSafeLifecycle()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var core = new CoreContextSqlite(new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(connection).Options);
        await core.Database.MigrateAsync();
        await using var versioning = new VersioningContextSqlite(new DbContextOptionsBuilder<VersioningContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        await using var migration = new OperatorContextSqlite(new DbContextOptionsBuilder<OperatorContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        await migration.Database.MigrateAsync();
        await using var database = new OperatorTestContext(new DbContextOptionsBuilder<OperatorTestContext>()
            .UseSqlite(connection).Options);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthorization(options =>
        {
            foreach (var grant in new[] { "Operator.Read", "Operator.Write", "Operator.Delete", "RawDatabase.Manage" })
            {
                options.AddPolicy(grant, policy => policy.RequireAssertion(_ => true));
            }
        });
        builder.Services.AddSingleton<IOperatorContext>(database);
        builder.Services.AddSingleton(database.RunStorage);
        builder.Services.AddSingleton(database.DataStorage);
        builder.Services.AddSingleton(database.ModuleFiles);
        builder.Services.AddSingleton(Substitute.For<Behind.Common.WebApi.IModuleServiceUserAuthorization>());
        builder.Services.AddScoped<OperatorGraphCommands>();
        builder.Services.AddScoped<OperatorEntityCommands>();
        builder.Services.AddScoped<OperatorSecretAccess>();
        builder.Services.AddSingleton(Substitute.For<Behind.Common.Database.Modules.IModulePrincipals>());
        builder.Services.AddScoped<OperatorGraphMaterializer>();
        builder.Services.AddScoped<OperatorRunCommands>();
        builder.Services.AddScoped<OperatorDataCommands>();
        builder.Services.AddScoped(_ => Substitute.For<Behind.Common.WebApi.IModuleIdentity>());
        builder.Services.AddSingleton(Behind.Common.Modules.ModuleCatalog.Empty);
        builder.Services.AddSingleton<Behind.Common.Modules.ModuleAvailability>();
        builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
        builder.Services.AddHostedService<OperatorExecutionDrainService>();
        builder.Services.AddOpenApi();
        await using var app = builder.Build();
        app.UseAuthorization();
        app.UseOperator();
        app.MapOpenApi();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        var id = Guid.NewGuid();
        var first = new OperatorEntityDocument(new VersionedKey<Guid>(id, 1), "First",
            new OperatorNodeDefinition(new OperatorCapabilityReference("test.node", new Version(1, 0)))
            {
                Configuration = ImmutableDictionary<string, OperatorValue>.Empty.Add("n", new OperatorNumber(decimal.MaxValue))
            });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/operator/entities", new OperatorEntitySaveRequest(0, first))).StatusCode);
        Assert.NotNull(JsonSchemas.Describe("operator-api-1.0.0"));
        var schema = JsonSchemas.Describe("operator-api-1.0.0");
        schema.Remove("anyOf");
        schema["$ref"] = "#/$defs/entitySaveRequest";
        var requestJson = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(
            new OperatorEntitySaveRequest(0, first), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.True(Json.Schema.JsonSchema.FromText(schema.ToJsonString()).Evaluate(requestJson).IsValid);
        var second = first with { Id = new VersionedKey<Guid>(id, 2), Name = "Latest" };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/operator/entities", new OperatorEntitySaveRequest(1, second))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/operator/entities", new OperatorEntitySaveRequest(1, second))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/operator/entities", new { expectedVersion = 0, document = new { } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/operator/entities/{id}/versions/1/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/operator/entities/{id}/versions/3/activate", null)).StatusCode);
        var latest = await client.GetAsync($"/operator/entities/{id}");
        Assert.Equal("no-store", latest.Headers.CacheControl!.ToString());
        var latestJson = await latest.Content.ReadAsStringAsync();
        Assert.Equal("Latest", JsonNode.Parse(latestJson)!["name"]!.GetValue<string>());
        Assert.Contains("79228162514264337593543950335", latestJson);
        var history = await client.GetFromJsonAsync<JsonNode>($"/operator/entities/{id}/versions");
        Assert.Equal(2, history!["latestVersion"]!.GetValue<long>());
        Assert.Equal(1, history["activeVersion"]!.GetValue<long>());
        Assert.Equal(2, history["versions"]!.AsArray().Count);
        Assert.Equal("First", (await client.GetFromJsonAsync<JsonNode>($"/operator/entities/{id}/versions/1"))!["name"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/operator/entities/{id}/versions/0")).StatusCode);
        var list = await client.GetFromJsonAsync<JsonNode>("/operator/entities");
        Assert.Single(list!["entities"]!["items"]!.AsArray());
        Assert.Equal("node", list["entities"]!["items"]![0]!["definitionType"]!.GetValue<string>());
        schema["$ref"] = "#/$defs/entityList";
        Assert.True(Json.Schema.JsonSchema.FromText(schema.ToJsonString()).Evaluate(list).IsValid);
        var denied = Substitute.For<IAuthorizationService>();
        denied.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        Assert.Equal(403, ((IStatusCodeHttpResult)await OperatorEntityEndpoints.List(
            new DefaultHttpContext(), database, denied, deleted: true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/operator/entities/{id}/hard/delete", null)).StatusCode);
        var graphId = Guid.NewGuid();
        var map = new OperatorGraphMap(new VersionedKey<Guid>(graphId, 1), "Referencing graph",
            [], [new OperatorMappedFixture(Guid.NewGuid(), id)], [], [], [], [], [],
            OperatorErrorPolicy.Stop, Behind.Common.FunctionalExtensions.None);
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorGraphCommands(database, database.ModuleFiles)
            .Save(new OperatorGraphMapDocument(map), 0));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/entities/{id}/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/operator/entities/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/operator/entities/{id}/versions/1/activate", null)).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<JsonNode>("/operator/entities?deleted=true"))!["entities"]!["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/operator/entities/{id}/hard/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/graphs/{graphId}/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/operator/entities/{id}/hard/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/entities/{id}/restore", null)).StatusCode);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonNode>($"/operator/entities/{id}/versions"))!["activeVersion"]!.GetValue<long>());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/graphs/{graphId}/hard/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/entities/{id}/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/entities/{id}/hard/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/operator/entities/{id}/hard/delete", null)).StatusCode);
        Assert.Empty(await database.ActiveVersionsAsync(OperatorEntityCommands.ActiveEntityType, [id.ToString()]));
        var modelId = Guid.NewGuid();
        var model = new OperatorEntityDocument(new VersionedKey<Guid>(modelId, 1), "Dataset",
            new OperatorDataModelDefinition([new OperatorDataField("id", OperatorDataType.Text, true, true)]));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/operator/entities",
            new OperatorEntitySaveRequest(0, model))).StatusCode);
        var modelJson = await client.GetFromJsonAsync<JsonNode>($"/operator/entities/{modelId}");
        Assert.Equal("1.0.0", modelJson!["schemaVersion"]!.GetValue<string>());
        Assert.Equal("dataModel", modelJson["definition"]!["definitionType"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/entities/{modelId}/delete", null)).StatusCode);
        var deletedModel = (await client.GetFromJsonAsync<JsonNode>("/operator/entities?deleted=true"))!["entities"]!["items"]![0]!;
        Assert.Equal("dataModel", deletedModel["definitionType"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/operator/entities/{modelId}/restore", null)).StatusCode);
        var invalidJson = System.Text.Json.JsonSerializer.Serialize(new OperatorEntitySaveRequest(0, model),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            .Replace("\"identifier\":true", "\"identifier\":false", StringComparison.Ordinal);
        using var invalidBody = new StringContent(invalidJson, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/operator/entities", invalidBody)).StatusCode);
        var openApi = await client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("/operator/entities/{id}/versions", openApi);
    }

    [Fact]
    public async Task OperatorOpenApiDescribesEntityAndBothGraphDocuments()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddOperator();
        builder.Services.AddAuthorization();
        builder.Services.AddOpenApi();
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddSingleton(Substitute.For<Behind.Common.WebApi.IModuleServiceUserAuthorization>());
        builder.Services.AddScoped(_ => Substitute.For<Behind.Common.WebApi.IModuleIdentity>());
        builder.Services.AddSingleton(Behind.Common.Modules.ModuleCatalog.Empty);
        builder.Services.AddSingleton<Behind.Common.Modules.ModuleAvailability>();
        await using var app = builder.Build();
        app.UseOperator();
        app.MapOpenApi();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        var openApi = await client.GetFromJsonAsync<JsonNode>("/openapi/v1.json");
        var schemas = openApi!["components"]!["schemas"]!;
        Assert.NotNull(schemas["OperatorEntityDocument"]!["properties"]!["definition"]);
        Assert.NotNull(schemas["OperatorGraphMapDocument"]!["properties"]!["graph"]);
        foreach (var path in new[] { "/operator/graphs/{id}", "/operator/graphs/{id}/versions/{version}" })
        {
            var schema = openApi["paths"]![path]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!;
            Assert.EndsWith("/OperatorGraphMapDocument", schema["$ref"]!.GetValue<string>());
        }
        Assert.NotNull(openApi["paths"]!["/operator/graph-maps"]!["post"]);
        Assert.Null(openApi["paths"]!["/operator/graphs"]!["post"]);
        Assert.Null(openApi["paths"]!["/operator/validate"]);
        Assert.Equal("#/components/schemas/OperatorGraphMapValidateRequest",
            openApi["paths"]!["/operator/graph-maps/validate"]!["post"]!["requestBody"]!
                ["content"]!["application/json"]!["schema"]!["$ref"]!.GetValue<string>());
    }
}
