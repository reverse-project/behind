using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using Behind.Common.Configuration;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Behind.Operator.WebApi.Endpoints;
using Behind.Web.Database.Sqlite;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorWebApiTests
{
    private sealed class SecretTestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = Request.Headers.ContainsKey("X-Test-Secret-Read")
                ? new[] { new Claim("grant", OperatorModule.SecretReadGrant) }
                : Array.Empty<Claim>();
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    [Fact]
    public void DescriptorIsValid()
    {
        Assert.True(ModuleCatalog.Create([OperatorModule.Descriptor]).IsValid);
        var page = Assert.Single(OperatorModule.Descriptor.AdministrationPages, item => item.Name == "operator.administration");
        Assert.Equal("operator.administration", page.Name);
        Assert.Equal("fa-robot", page.Icon);
        Assert.Contains(OperatorModule.Descriptor.AdministrationPages, item =>
            item.Name == "operator.uploads.title" && item.Grant == OperatorModule.UploadReadGrant);
    }

    [Fact]
    public async Task InstalledOperatorExposesBuiltInCapabilities()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddOperator();
        builder.Services.AddSingleton(Substitute.For<IOperatorContext>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddSingleton(Substitute.For<IModuleServiceUserAuthorization>());
        builder.Services.AddSingleton(Substitute.For<IModuleSiteVersions>());
        await using var application = builder.Build();
        await using var scope = application.Services.CreateAsyncScope();
        var executors = scope.ServiceProvider.GetServices<IOperatorNodeExecutor>().ToArray();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        var catalog = ModuleCatalog.Create([OperatorModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var response = await OperatorEndpoints.Capabilities(executors, catalog,
            new ModuleAvailability(builder.Configuration), authorization,
            new DefaultHttpContext { RequestServices = scope.ServiceProvider });
        var capabilities = Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(
            ((IValueHttpResult)response).Value);
        Assert.Contains(capabilities, item => item.Key == "operator.generator.uuid");
        Assert.Contains(capabilities, item => item.Key == "operator.entity.site-version");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.template");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.text-records");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.parse-csv");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.parse-tsv");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.parse-fixed-length");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.parse-csv.execution");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.validate-json");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.validate-json-schema");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.parse-json");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.minify-json");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.beautify-json");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.validate-yaml");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.parse-yaml");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.minify-yaml");
        Assert.Contains(capabilities, item => item.Key == "operator.transform.beautify-yaml");
        foreach (var key in new[] { "list-graph", "list-job" })
        {
            Assert.Contains(capabilities, item => item.Key == $"operator.files.{key}");
            Assert.Contains(capabilities, item => item.Key == $"operator.files.{key}.execution");
        }
        foreach (var key in new[] { "read-graph", "read-job", "read-text-graph", "read-text-job" })
        {
            Assert.Contains(capabilities, item => item.Key == $"operator.files.{key}");
            Assert.Contains(capabilities, item => item.Key == $"operator.files.{key}.execution");
        }
        foreach (var key in new[] { "exists-graph", "exists-job", "info-graph", "info-job" })
        {
            Assert.Contains(capabilities, item => item.Key == $"operator.files.{key}");
            Assert.Contains(capabilities, item => item.Key == $"operator.files.{key}.execution");
        }
        foreach (var key in new[] { "validate-xml", "validate-xml-dtd", "validate-xml-standalone-dtd", "validate-xml-schema",
            "parse-xml", "minify-xml", "beautify-xml" })
        {
            Assert.Contains(capabilities, item => item.Key == $"operator.transform.{key}");
            Assert.Contains(capabilities, item => item.Key == $"operator.transform.{key}.execution");
        }
        foreach (var format in new[] { "zip", "tar", "gzip", "tar-gz", "xz", "tar-xz" })
        {
            foreach (var operation in new[] { "compress", "decompress" })
            {
                Assert.Contains(capabilities, item => item.Key == $"operator.transform.{operation}-{format}");
                Assert.Contains(capabilities, item => item.Key == $"operator.transform.{operation}-{format}.execution");
            }
        }
        Assert.DoesNotContain(capabilities, item => item.Key == "operator.query.integration");
        Assert.Contains(capabilities, item => item.Key == "operator.query.snowflake");
        Assert.Contains(capabilities, item => item.Key == "operator.http.request");
        Assert.Contains(capabilities, item => item.Key == "operator.classification.rule");
        builder.Configuration["Backend:Modules:operator"] = "false";
        var disabled = await OperatorEndpoints.Capabilities(executors, catalog,
            new ModuleAvailability(builder.Configuration), authorization, new DefaultHttpContext());
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(
            ((IValueHttpResult)disabled).Value));
    }

    [Theory]
    [InlineData("GET", "/operator/graphs", "Operator.Read")]
    [InlineData("GET", "/operator/graphs/{id:guid}", "Operator.Read")]
    [InlineData("GET", "/operator/graphs/{id:guid}/versions", "Operator.Read")]
    [InlineData("GET", "/operator/graphs/{id:guid}/versions/{version:long}", "Operator.Read")]
    [InlineData("POST", "/operator/graphs/{id:guid}/versions/{version:long}/activate", "Operator.Write")]
    [InlineData("GET", "/operator/capabilities", "Operator.Read")]
    [InlineData("GET", "/operator/secrets", "Operator.Write")]
    [InlineData("POST", "/operator/secrets", "Operator.Write")]
    [InlineData("GET", "/operator/secrets/{id:guid}", "Operator.Write")]
    [InlineData("PUT", "/operator/secrets/{id:guid}", "Operator.Write")]
    [InlineData("GET", "/operator/secrets/owners", "Operator.Write")]
    [InlineData("POST", "/operator/secrets/{id:guid}/value", "OperatorFixtureSecrets.Read")]
    [InlineData("GET", "/operator/connections", "Operator.Read")]
    [InlineData("PUT", "/operator/connections/{id:guid}", "Operator.Write")]
    [InlineData("DELETE", "/operator/connections/{id:guid}", "Operator.Delete")]
    [InlineData("POST", "/operator/graph-maps", "Operator.Write")]
    [InlineData("POST", "/operator/graph-maps/validate", "Operator.Write")]
    [InlineData("POST", "/operator/graphs/{id:guid}/delete", "Operator.Delete")]
    [InlineData("POST", "/operator/graphs/{id:guid}/restore", "RawDatabase.Manage")]
    [InlineData("POST", "/operator/graphs/{id:guid}/hard/delete", "RawDatabase.Manage")]
    public async Task RoutesRequireGrantsAndModuleAvailability(string method, string path, string grant)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped(_ => Substitute.For<IOperatorContext>());
        builder.Services.AddSingleton(Substitute.For<IOperatorRunStorage>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddScoped<OperatorGraphCommands>();
        builder.Services.AddScoped<OperatorEntityCommands>();
        builder.Services.AddScoped<OperatorSecretAccess>();
        builder.Services.AddSingleton(Substitute.For<IModulePrincipals>());
        builder.Services.AddScoped<OperatorGraphMaterializer>();
        builder.Services.AddScoped<OperatorRunCommands>();
        builder.Services.AddScoped<OperatorDataCommands>();
        builder.Services.AddScoped(_ => Substitute.For<IModuleIdentity>());
        builder.Services.AddScoped(_ => Substitute.For<IAuthorizationService>());
        builder.Services.AddSingleton(ModuleCatalog.Empty);
        builder.Services.AddSingleton<ModuleAvailability>();
        builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
        builder.Services.AddHostedService<OperatorExecutionDrainService>();
        await using var application = builder.Build();
        application.UseOperator();
        var route = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == path
                && endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));
        Assert.Contains(route.Metadata.GetOrderedMetadata<IAuthorizeData>(), item => item.Policy == grant);
        if (path == "/operator/secrets/{id:guid}/value")
        {
            Assert.Contains(route.Metadata.GetOrderedMetadata<IAuthorizeData>(), item => item.Policy == OperatorModule.ReadGrant);
        }
        Assert.Equal("operator", route.Metadata.GetMetadata<Behind.Common.WebApi.Middleware.ModuleEndpoint>()!.Key);
    }

    [Fact]
    public async Task GraphEndpointsUseRevisionsAndDeletionPermissions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var core = new CoreContextSqlite(new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(connection).Options);
        await core.Database.MigrateAsync();
        await using var versions = new VersioningContextSqlite(new DbContextOptionsBuilder<VersioningContextSqlite>()
            .UseSqlite(connection, options => options.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versions.Database.MigrateAsync();
        await using var migration = new OperatorContextSqlite(new DbContextOptionsBuilder<OperatorContextSqlite>()
            .UseSqlite(connection, options => options.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        await migration.Database.MigrateAsync();
        await using var context = new OperatorTestContext(new DbContextOptionsBuilder<OperatorTestContext>()
            .UseSqlite(connection).Options);
        await ExerciseGraphEndpoints(context);
        await ExerciseDraftMapValidation(context);
        await ExerciseHttp(context);
        var modules = WebModules();
        await using var web = new WebContextSqlite(new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection).Options, modules);
        Assert.True(await web.OperatorGraphs.AnyAsync());
    }

    internal static ModuleCatalog WebModules() =>
        ModuleCatalog.Create([
            OperatorModule.Descriptor,
            Behind.Contact.WebApi.ContactModule.Descriptor,
            Behind.Forum.WebApi.ForumModule.Descriptor,
            Behind.Quotes.WebApi.QuotesModule.Descriptor,
            Behind.Sport.WebApi.SportModule.Descriptor
        ]).Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);

    private static async Task ExerciseHttp(OperatorTestContext context)
    {
        using var protection = new OperatorTestContext.TestRunStorage();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, SecretTestAuthenticationHandler>("test", _ => { });
        builder.Services.AddAuthorization(options =>
        {
            foreach (var grant in new[] { "Operator.Read", "Operator.Write", "Operator.Delete", "RawDatabase.Manage" })
            {
                options.AddPolicy(grant, policy => policy.RequireAssertion(_ => true));
            }
            options.AddPolicy(OperatorModule.SecretReadGrant, policy =>
                policy.RequireClaim("grant", OperatorModule.SecretReadGrant));
        });
        builder.Services.AddSingleton<IOperatorContext>(context);
        builder.Services.AddSingleton(context.RunStorage);
        builder.Services.AddSingleton(context.DataStorage);
        builder.Services.AddSingleton(context.ModuleFiles);
        builder.Services.AddSingleton(Substitute.For<IModuleServiceUserAuthorization>());
        builder.Services.AddScoped<OperatorGraphCommands>();
        builder.Services.AddScoped<OperatorEntityCommands>();
        builder.Services.AddScoped<OperatorSecretAccess>();
        var ownerId = Guid.NewGuid();
        var principals = Substitute.For<IModulePrincipals>();
        principals.ExistsAsync("user", ownerId, Arg.Any<CancellationToken>()).Returns(true);
        builder.Services.AddSingleton(principals);
        builder.Services.AddScoped<OperatorGraphMaterializer>();
        builder.Services.AddScoped<OperatorRunCommands>();
        builder.Services.AddScoped<OperatorDataCommands>();
        builder.Services.AddSingleton(protection.Protection);
        builder.Services.AddScoped<OperatorConnectionManagement>();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(call =>
        {
            var value = call.Arg<HttpContext>().Request.Headers["X-Test-User"].ToString();
            return Task.FromResult<Guid?>(Guid.TryParse(value, out var id) ? id : null);
        });
        builder.Services.AddSingleton(identity);
        builder.Services.AddSingleton(ModuleCatalog.Empty);
        builder.Services.AddSingleton<ModuleAvailability>();
        builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
        builder.Services.AddHostedService<OperatorExecutionDrainService>();
        builder.Services.AddOpenApi();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseOperator();
        app.MapOpenApi();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        var secretResponse = await client.PostAsJsonAsync("/operator/secrets", new { name = "HTTP token", value = "sensitive-http-value" });
        Assert.Equal(HttpStatusCode.Created, secretResponse.StatusCode);
        Assert.True(secretResponse.Headers.CacheControl!.NoStore);
        var secretBody = await secretResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sensitive-http-value", secretBody);
        var secret = JsonNode.Parse(secretBody)!;
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", secret));
        var secretRead = await client.GetAsync(secretResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, secretRead.StatusCode);
        Assert.True(secretRead.Headers.CacheControl!.NoStore);
        Assert.DoesNotContain("sensitive-http-value", await secretRead.Content.ReadAsStringAsync());
        var revealUrl = $"/operator/secrets/{secret["id"]!.GetValue<Guid>()}/value";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"{revealUrl}?version=1", null)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Secret-Read", "true");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"{revealUrl}?version=2", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"{revealUrl}?version=0", null)).StatusCode);
        var reveal = await client.PostAsync($"{revealUrl}?version={secret["version"]!.GetValue<long>()}", null);
        Assert.Equal(HttpStatusCode.OK, reveal.StatusCode);
        Assert.True(reveal.Headers.CacheControl!.NoStore);
        var revealed = JsonNode.Parse(await reveal.Content.ReadAsStringAsync())!;
        Assert.Equal("sensitive-http-value", revealed["value"]!.GetValue<string>());
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", revealed));
        var storedSecret = await context.Set<OperatorSecretRecord>().SingleAsync();
        var ciphertext = storedSecret.ProtectedValue;
        context.Entry(storedSecret).Property(item => item.ProtectedValue).CurrentValue = "invalid";
        await context.SaveChangesAsync();
        var corrupt = await client.PostAsync($"{revealUrl}?version=1", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, corrupt.StatusCode);
        Assert.True(corrupt.Headers.CacheControl!.NoStore);
        Assert.DoesNotContain("sensitive-http-value", await corrupt.Content.ReadAsStringAsync());
        context.Entry(storedSecret).Property(item => item.ProtectedValue).CurrentValue = ciphertext;
        await context.SaveChangesAsync();
        var ownedResponse = await client.PostAsJsonAsync("/operator/secrets", new
        {
            name = "Owned", value = "owned-value", owners = new[] { new { kind = "user", id = ownerId } }
        });
        Assert.Equal(HttpStatusCode.Created, ownedResponse.StatusCode);
        var ownedId = JsonNode.Parse(await ownedResponse.Content.ReadAsStringAsync())!["id"]!.GetValue<Guid>();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/operator/secrets/{ownedId}/value?version=1", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/operator/entities/{ownedId}/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/operator/entities/{ownedId}/versions/1/activate", null)).StatusCode);
        var update = new { expectedVersion = 1, value = "new-value", generate = false, passphrase = (string?)null,
            owners = new[] { new { kind = "user", id = ownerId } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/operator/secrets/{ownedId}", update)).StatusCode);
        var forbiddenRevision = new OperatorEntityDocument(new VersionedKey<Guid>(ownedId, 2), "Changed",
            new OperatorFixtureDefinition(new OperatorText("not owned")));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/operator/entities",
            new OperatorEntitySaveRequest(1, forbiddenRevision))).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-User", ownerId.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/operator/secrets/{ownedId}/value?version=1", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/operator/secrets/{ownedId}", update)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/operator/secrets/{ownedId}", update)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/operator/secrets/{ownedId}/value?version=1", null)).StatusCode);
        var rotated = await client.PostAsync($"/operator/secrets/{ownedId}/value?version=2", null);
        Assert.Equal("new-value", JsonNode.Parse(await rotated.Content.ReadAsStringAsync())!["value"]!.GetValue<string>());
        var connectionId = Guid.NewGuid();
        var connectionResponse = await client.PutAsJsonAsync($"/operator/connections/{connectionId}", new
        {
            name = "Warehouse", account = "account", user = "user", warehouse = "", database = "",
            schema = "", role = "READ_ROLE", authentication = "PersonalAccessToken", secretId = secret["id"]!.GetValue<Guid>()
        });
        Assert.Equal(HttpStatusCode.OK, connectionResponse.StatusCode);
        Assert.True(connectionResponse.Headers.CacheControl!.NoStore);
        var connectionBody = await connectionResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sensitive-http-value", connectionBody);
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", JsonNode.Parse(connectionBody)));
        var browserId = Guid.NewGuid();
        var browserInput = new
        {
            name = "Interactive", account = "account", user = "user", warehouse = "", database = "",
            schema = "", role = "READ_ROLE", authentication = "ExternalBrowser",
            secretId = (Guid?)null, passphraseSecretId = (Guid?)null
        };
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", System.Text.Json.JsonSerializer.SerializeToNode(browserInput)));
        Assert.False(JsonSchemas.IsValid("operator-api-1.0.0",
            System.Text.Json.JsonSerializer.SerializeToNode(browserInput with { secretId = secret["id"]!.GetValue<Guid>() })));
        Assert.False(JsonSchemas.IsValid("operator-api-1.0.0",
            System.Text.Json.JsonSerializer.SerializeToNode(browserInput with { passphraseSecretId = secret["id"]!.GetValue<Guid>() })));
        Assert.False(JsonSchemas.IsValid("operator-api-1.0.0",
            System.Text.Json.JsonSerializer.SerializeToNode(browserInput with { authentication = "Password" })));
        var browserResponse = await client.PutAsJsonAsync($"/operator/connections/{browserId}", browserInput);
        Assert.Equal(HttpStatusCode.OK, browserResponse.StatusCode);
        var browserBody = JsonNode.Parse(await browserResponse.Content.ReadAsStringAsync())!;
        Assert.Null(browserBody["secretId"]);
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", browserBody));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/operator/connections/{browserId}",
            browserInput with { secretId = secret["id"]!.GetValue<Guid>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/operator/connections/{browserId}",
            browserInput with { authentication = "Password" })).StatusCode);
        var deletion = await client.DeleteAsync($"/operator/connections/{connectionId}");
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.True(deletion.Headers.CacheControl!.NoStore);
        var fixtureId = Guid.NewGuid();
        var fixture = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Precise",
            new OperatorFixtureDefinition(new OperatorNumber(decimal.MaxValue)));
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorEntityCommands(context, context.RunStorage).Save(fixture, 0));
        var graph = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "HTTP",
            [], [new OperatorMappedFixture(fixtureId, fixture.Id.Key)], [], [], [], [], [],
            OperatorErrorPolicy.Stop, None);
        var document = new OperatorGraphMapDocument(graph);
        var save = await client.PostAsJsonAsync("/operator/graph-maps", new OperatorGraphMapSaveRequest(0, document));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Assert.Equal(graph.Id.Key, (await save.Content.ReadFromJsonAsync<JsonNode>())!["id"]!.GetValue<Guid>());
        var get = await client.GetAsync($"/operator/graphs/{graph.Id.Key}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var read = await get.Content.ReadAsStringAsync();
        var savedDocument = System.Text.Json.JsonSerializer.Deserialize<OperatorGraphMapDocument>(read)!;
        Assert.Equal("HTTP", savedDocument.Graph.Name);
        Assert.Equal(fixture.Id.Key, Assert.Single(savedDocument.Graph.Fixtures).EntityId);
        var history = await client.GetFromJsonAsync<JsonNode>($"/operator/graphs/{graph.Id.Key}/versions");
        Assert.Equal(1, history!["activeVersion"]!.GetValue<long>());
        Assert.Single(history["versions"]!.AsArray());
        var schema = JsonSchemas.Describe("operator-api-1.0.0");
        schema.Remove("anyOf");
        schema["$ref"] = "#/$defs/history";
        Assert.True(Json.Schema.JsonSchema.FromText(schema.ToJsonString()).Evaluate(history).IsValid);
        var historical = await client.GetFromJsonAsync<OperatorGraphMapDocument>(
            $"/operator/graphs/{graph.Id.Key}/versions/1");
        Assert.Equal(graph.Id.Key, historical!.Graph.Id.Key);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/operator/graphs/{graph.Id.Key}/versions/2/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/operator/graphs/{graph.Id.Key}/versions/1/activate", null)).StatusCode);
        var draft = new OperatorGraphMapDocument(new OperatorGraphMap(
            new VersionedKey<Guid>(Guid.NewGuid(), 1), "Unsaved", [], [], [], [], [], [], [],
            OperatorErrorPolicy.Stop, None));
        var validation = await client.PostAsJsonAsync("/operator/graph-maps/validate", new OperatorGraphMapValidateRequest(draft));
        Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
        Assert.Equal("no-store", validation.Headers.CacheControl!.ToString());
        Assert.True((await validation.Content.ReadFromJsonAsync<OperatorValidationResponse>())!.Valid);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/operator/graph-maps/validate",
            new { schemaVersion = "1.0.0" })).StatusCode);
        Assert.False(await context.OperatorGraphs.OfKey(draft.Graph.Id.Key).AnyAsync());
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsJsonAsync("/operator/graphs", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/operator/validate", new { })).StatusCode);
        var openApi = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        var openApiJson = JsonNode.Parse(await openApi.Content.ReadAsStringAsync())!;
        Assert.Null(openApiJson["paths"]!["/operator/graphs"]!["post"]);
        Assert.Null(openApiJson["paths"]!["/operator/validate"]);
        Assert.NotNull(openApiJson["paths"]!["/operator/graph-maps"]!["post"]);
    }

    internal static async Task ExerciseDraftMapValidation(OperatorTestContext context)
    {
        var entities = new OperatorEntityCommands(context, context.RunStorage);
        var graphs = new OperatorGraphCommands(context, context.ModuleFiles);
        var materializer = new OperatorGraphMaterializer(context, entities);
        var capability = new OperatorCapability(new OperatorCapabilityReference("sample.node", new Version(1, 0)),
            "sample.node", OperatorNodeKind.Query, OperatorStage.DataCollection, [], [],
            [OperatorHost.Web], ["Sample.Read"], false, OperatorRetrySafety.Never);
        var executor = Substitute.For<IOperatorNodeExecutor>();
        executor.Capability.Returns(capability);
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        var configuration = new ConfigurationManager();
        var availability = new ModuleAvailability(configuration);
        var modules = new ModuleCatalog([new ModuleDescriptor("sample", "Sample")]);
        var http = new DefaultHttpContext();
        var entity = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Node",
            new OperatorNodeDefinition(capability.Reference));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(entity, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(entity.Id));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(entity with
        {
            Id = new VersionedKey<Guid>(entity.Id.Key, 2),
            Definition = new OperatorNodeDefinition(new OperatorCapabilityReference("sample.missing", new Version(1, 0)))
        }, 1));
        var child = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Child",
            [new OperatorMappedNode(Guid.NewGuid(), entity.Id.Key, ImmutableDictionary<string, OperatorInput>.Empty, None)],
            [], [], [], [], [], [], OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await graphs.Save(new OperatorGraphMapDocument(child), 0));
        var invocation = new OperatorSubgraphInvocation(Guid.NewGuid(), "Child", child.Id,
            ImmutableDictionary<string, OperatorInput>.Empty, ImmutableDictionary<string, string>.Empty, None);
        var draft = new OperatorGraphMapDocument(new OperatorGraphMap(
            new VersionedKey<Guid>(Guid.NewGuid(), 1), "Draft",
            [new OperatorMappedNode(Guid.NewGuid(), entity.Id.Key, ImmutableDictionary<string, OperatorInput>.Empty, None)],
            [], [], [], [], [], [invocation], OperatorErrorPolicy.Stop, None));

        async Task<OperatorValidationResponse> Validate(OperatorGraphMapDocument value) =>
            Assert.IsType<OperatorValidationResponse>(((IValueHttpResult)await OperatorGraphMapEndpoints.Validate(
                new OperatorGraphMapValidateRequest(value), materializer, [executor], new OperatorDataCommands(context, context.DataStorage),
                context, modules, availability, authorization, http, CancellationToken.None)).Value);

        Assert.True((await Validate(draft)).Valid);
        var newEntity = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Draft node",
            new OperatorNodeDefinition(capability.Reference));
        var newDraft = draft with { Graph = draft.Graph with
        {
            Nodes = [draft.Graph.Nodes[0] with { EntityId = newEntity.Id.Key }]
        } };
        var preview = await OperatorGraphMapEndpoints.Validate(
            new OperatorGraphMapValidateRequest(newDraft, [newEntity]), materializer, [executor],
            new OperatorDataCommands(context, context.DataStorage), context, modules, availability, authorization,
            http, CancellationToken.None);
        Assert.True(Assert.IsType<OperatorValidationResponse>(((IValueHttpResult)preview).Value).Valid);
        Assert.False(await context.OperatorEntities.OfKey(newEntity.Id.Key).AnyAsync());
        var collision = await OperatorGraphMapEndpoints.Validate(
            new OperatorGraphMapValidateRequest(draft, [entity]), materializer, [executor],
            new OperatorDataCommands(context, context.DataStorage), context, modules, availability, authorization,
            http, CancellationToken.None);
        Assert.Equal(409, ((IStatusCodeHttpResult)collision).StatusCode);
        var resolved = (await materializer.Resolve(draft)).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(entity.Id, Assert.Single(resolved.EntityRevisions));
        Assert.Equal(child.Id, Assert.Single(resolved.Document.ChildGraphs).Id);
        Assert.False(await context.OperatorGraphs.OfKey(draft.Graph.Id.Key).AnyAsync());
        Assert.True(await graphs.Delete(child.Id.Key));
        Assert.True((await Validate(draft)).Valid);
        Assert.True(await graphs.Restore(child.Id.Key));
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        Assert.False((await Validate(draft)).Valid);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        configuration["Backend:Modules:sample"] = "false";
        Assert.False((await Validate(draft)).Valid);
        configuration["Backend:Modules:sample"] = "true";
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(new VersionedKey<Guid>(entity.Id.Key, 2)));
        Assert.False((await Validate(draft)).Valid);
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(entity.Id));
        Assert.True(await entities.Delete(entity.Id.Key));
        Assert.Contains((await Validate(draft)).Errors, error => error.Contains("entityUnavailable"));
        Assert.True(await entities.Restore(entity.Id.Key));
        var fixture = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Fixture",
            new OperatorFixtureDefinition(new OperatorText("value")));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(fixture, 0));
        var wrongType = draft with { Graph = draft.Graph with
        {
            Nodes = [draft.Graph.Nodes[0] with { EntityId = fixture.Id.Key }]
        } };
        Assert.Contains((await Validate(wrongType)).Errors, error => error.Contains("entityTypeMismatch"));
        var missing = draft with { Graph = draft.Graph with
        {
            Subgraphs = [invocation with { ChildGraphId = new VersionedKey<Guid>(Guid.NewGuid(), 1) }]
        } };
        Assert.Contains((await Validate(missing)).Errors, error => error.Contains("childUnavailable"));
        var recursive = draft with { Graph = draft.Graph with
        {
            Id = child.Id,
            Subgraphs = [invocation]
        } };
        Assert.Contains((await Validate(recursive)).Errors, error => error.Contains("recursiveGraph"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => materializer.Resolve(draft, cancelled.Token));
    }

    internal static async Task ExerciseGraphEndpoints(OperatorTestContext context)
    {
        var http = new DefaultHttpContext();
        var commands = new OperatorGraphCommands(context, context.ModuleFiles);
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "First",
            [], [], [], [], OperatorErrorPolicy.Stop, None);
        var document = OperatorGraphMapTestHelper.Map(graph);
        var entities = new OperatorEntityCommands(context, context.RunStorage);
        var fixture = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Draft fixture",
            new OperatorFixtureDefinition(new OperatorText("draft")));
        var withFixture = document with { Graph = document.Graph with
        {
            Fixtures = [new OperatorMappedFixture(Guid.NewGuid(), fixture.Id.Key)]
        } };
        var rejected = await OperatorGraphMapEndpoints.Save(
            new OperatorGraphMapSaveRequest(1, withFixture with
            {
                Graph = withFixture.Graph with { Id = new VersionedKey<Guid>(withFixture.Graph.Id.Key, 2) }
            }, [fixture]), http, commands, entities, context);
        Assert.Equal(404, ((IStatusCodeHttpResult)rejected).StatusCode);
        Assert.False(await context.OperatorEntities.OfKey(fixture.Id.Key).AnyAsync());
        var savedWithFixture = await OperatorGraphMapEndpoints.Save(
            new OperatorGraphMapSaveRequest(0, withFixture, [fixture]), http, commands, entities, context);
        Assert.IsType<VersionedSavedResponse>(((IValueHttpResult)savedWithFixture).Value);
        Assert.True(await context.OperatorEntities.OfKey(fixture.Id.Key).AnyAsync());
        graph = graph with { Id = new VersionedKey<Guid>(Guid.NewGuid(), 1) };
        document = OperatorGraphMapTestHelper.Map(graph);
        var saved = await OperatorGraphMapEndpoints.Save(new OperatorGraphMapSaveRequest(0, document), http, commands, entities, context);
        Assert.IsType<Behind.Common.WebApi.VersionedSavedResponse>(((IValueHttpResult)saved).Value);
        context.ChangeTracker.Clear();
        var read = await OperatorEndpoints.Get(graph.Id.Key, http, context);
        Assert.Equal("First", Assert.IsType<OperatorGraphMapDocument>(((IValueHttpResult)read).Value).Graph.Name);

        var updated = OperatorGraphMapTestHelper.Map(graph with
        {
            Id = new VersionedKey<Guid>(graph.Id.Key, 2), Name = "Updated",
            Layout = ImmutableDictionary<string, OperatorCanvasPosition>.Empty.Add("nodes:test", new OperatorCanvasPosition(32, -16))
        });
        Assert.IsType<Behind.Common.WebApi.VersionedSavedResponse>(((IValueHttpResult)await OperatorGraphMapEndpoints.Save(
            new OperatorGraphMapSaveRequest(1, updated), http, commands, entities, context)).Value);
        Assert.Equal(409, ((IStatusCodeHttpResult)await OperatorGraphMapEndpoints.Save(
            new OperatorGraphMapSaveRequest(1, updated), http, commands, entities, context)).StatusCode);
        context.ChangeTracker.Clear();
        var savedLayout = await OperatorEndpoints.Get(graph.Id.Key, http, context);
        Assert.Equal(new OperatorCanvasPosition(32, -16),
            Assert.IsType<OperatorGraphMapDocument>(((IValueHttpResult)savedLayout).Value).Graph.Layout["nodes:test"]);
        var history = Assert.IsType<OperatorGraphHistoryResponse>(
            ((IValueHttpResult)await OperatorEndpoints.History(graph.Id.Key, http, context)).Value);
        Assert.Equal(2, history.ActiveVersion);
        Assert.Equal(new long[] { 2, 1 }, history.Versions.Select(item => item.Version));
        Assert.IsType<VersionedSavedResponse>(((IValueHttpResult)
            await OperatorEndpoints.ActivateVersion(graph.Id.Key, 1, http, commands)).Value);
        context.ChangeTracker.Clear();
        history = Assert.IsType<OperatorGraphHistoryResponse>(
            ((IValueHttpResult)await OperatorEndpoints.History(graph.Id.Key, http, context)).Value);
        Assert.Equal(1, history.ActiveVersion);
        Assert.Equal("First", Assert.IsType<OperatorGraphMapDocument>(((IValueHttpResult)
            await OperatorEndpoints.GetVersion(graph.Id.Key, 1, http, context)).Value).Graph.Name);
        Assert.Equal(404, ((IStatusCodeHttpResult)await OperatorEndpoints.ActivateVersion(graph.Id.Key, 99, http, commands)).StatusCode);
        var authorization = Substitute.For<IAuthorizationService>();
        var list = await OperatorEndpoints.List(http, context, authorization);
        var response = Assert.IsType<OperatorGraphsResponse>(((IValueHttpResult)list).Value);
        var item = Assert.Single(response.Graphs.Items, item => item.Id == graph.Id.Key);
        Assert.Equal("Updated", item.Name);
        Assert.Equal(2, item.Version);
        Assert.IsType<VersionedSavedResponse>(((IValueHttpResult)await OperatorGraphMapEndpoints.Save(
            new OperatorGraphMapSaveRequest(2, updated with { Graph = updated.Graph with
            {
                Id = new VersionedKey<Guid>(graph.Id.Key, 3), Name = "Draft"
            } }), http, commands, entities, context)).Value);
        context.ChangeTracker.Clear();
        history = Assert.IsType<OperatorGraphHistoryResponse>(
            ((IValueHttpResult)await OperatorEndpoints.History(graph.Id.Key, http, context)).Value);
        Assert.Equal(3, history.LatestVersion);
        Assert.Equal(1, history.ActiveVersion);
        Assert.Equal(204, ((IStatusCodeHttpResult)await OperatorEndpoints.Delete(graph.Id.Key, http, commands)).StatusCode);
        Assert.Equal(404, ((IStatusCodeHttpResult)await OperatorEndpoints.Get(graph.Id.Key, http, context)).StatusCode);
        Assert.Equal(404, ((IStatusCodeHttpResult)await OperatorEndpoints.ActivateVersion(graph.Id.Key, 1, http, commands)).StatusCode);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        var denied = await OperatorEndpoints.List(http, context, authorization, deleted: true);
        Assert.Equal(403, ((IStatusCodeHttpResult)denied).StatusCode);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        var deleted = await OperatorEndpoints.List(http, context, authorization, deleted: true);
        Assert.Single(Assert.IsType<OperatorGraphsResponse>(((IValueHttpResult)deleted).Value).Graphs.Items,
            item => item.Id == graph.Id.Key);
        Assert.Equal(204, ((IStatusCodeHttpResult)await OperatorEndpoints.Restore(graph.Id.Key, http, commands)).StatusCode);
        history = Assert.IsType<OperatorGraphHistoryResponse>(
            ((IValueHttpResult)await OperatorEndpoints.History(graph.Id.Key, http, context)).Value);
        Assert.Equal(1, history.ActiveVersion);
        Assert.Equal(204, ((IStatusCodeHttpResult)await OperatorEndpoints.Delete(graph.Id.Key, http, commands)).StatusCode);
        Assert.Equal(204, ((IStatusCodeHttpResult)await OperatorEndpoints.HardDelete(graph.Id.Key, http, commands)).StatusCode);
        Assert.Empty(await context.ActiveVersionsAsync(OperatorGraphCommands.ActiveEntityType, [graph.Id.Key.ToString()]));
    }

    [Fact]
    public async Task CapabilitiesRequireInstalledEnabledModuleAndGrants()
    {
        var capability = new OperatorCapability(new OperatorCapabilityReference("sample.node", new Version(1, 0)),
            "sample.node", OperatorNodeKind.Query, OperatorStage.DataCollection, [], [],
            [OperatorHost.Web], ["Sample.Read"], false, OperatorRetrySafety.Never);
        var executor = Substitute.For<IOperatorNodeExecutor>();
        executor.Capability.Returns(capability);
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new DefaultHttpContext();
        var config = new ConfigurationManager();
        var availability = new ModuleAvailability(config);
        var modules = new ModuleCatalog([new ModuleDescriptor("sample", "Sample")]);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        var denied = await OperatorEndpoints.Capabilities([executor], modules, availability, authorization, http);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)denied).Value));
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        var allowed = await OperatorEndpoints.Capabilities([executor], modules, availability, authorization, http);
        var available = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)allowed).Value));
        Assert.Equal(("sample.node", "query", "dataCollection"), (available.Key, available.Kind, available.Stage));
        config["Backend:Modules:sample"] = "false";
        var disabled = await OperatorEndpoints.Capabilities([executor], modules, availability, authorization, http);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)disabled).Value));
        var missing = await OperatorEndpoints.Capabilities([executor], ModuleCatalog.Empty, availability, authorization, http);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)missing).Value));
    }

    [Fact]
    public async Task CapabilitiesRespectContributedExecutorAvailability()
    {
        var executor = Substitute.For<IOperatorNodeExecutor, IOperatorNodeExecutorAvailability>();
        executor.Capability.Returns(new OperatorCapability(
            new OperatorCapabilityReference("sample.node", new Version(1, 0)), "sample.node",
            OperatorNodeKind.Query, OperatorStage.DataCollection, [], [],
            [OperatorHost.Web], [], false, OperatorRetrySafety.Never));
        var providerAvailability = (IOperatorNodeExecutorAvailability)executor;
        var modules = new ModuleCatalog([new ModuleDescriptor("sample", "Sample")]);
        var availability = new ModuleAvailability(new ConfigurationManager());
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new DefaultHttpContext();

        providerAvailability.IsAvailable.Returns(false);
        var hidden = await OperatorEndpoints.Capabilities([executor], modules, availability, authorization, http);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)hidden).Value));
        providerAvailability.IsAvailable.Returns(true);
        var visible = await OperatorEndpoints.Capabilities([executor], modules, availability, authorization, http);
        Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<OperatorCapabilityResponse>>(((IValueHttpResult)visible).Value));
    }
}
