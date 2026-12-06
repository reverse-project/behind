using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Configuration;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Behind.Operator.WebApi.Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorManualExecutionHttpTests
{
    private static readonly Guid UserId = Guid.Parse("9b4016ee-2cf8-4e8a-9bda-97bf4df3f165");

    [Fact]
    public async Task DatasetGraphRunsAndRetainsPinnedReport()
    {
        await using var database = await TestDatabase.Create();
        await ExerciseDatasetGraph(database.Context);
    }

    [Fact]
    public async Task CatalogExecutorSupportsManualAndScheduledRuns()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor, catalogExecutor: true);
        var graph = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Catalog");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/operator/capabilities"))
        {
            request.Headers.Add("X-Test-Authenticated", "true");
            request.Headers.Add("X-Test-Grants", "Operator.Read");
            using var capabilities = await server.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, capabilities.StatusCode);
            Assert.Contains((await capabilities.Content.ReadFromJsonAsync<OperatorCapabilityResponse[]>())!,
                item => item.Key == "operator.test.echo");
        }
        var savedMap = await database.Context.OperatorGraphs.SingleAsync();
        using (var validation = await server.Post("/operator/graph-maps/validate",
                   new OperatorGraphMapValidateRequest(savedMap.Content), true, ["Operator.Read", "Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
            Assert.True((await validation.Content.ReadFromJsonAsync<OperatorValidationResponse>())!.Valid);
        }

        using var response = await server.Post($"/operator/graphs/{graph.Id.Key}/versions/1/runs",
            new { inputs = new { requestText = new { kind = "text", value = "input" } } },
            true, ["Operator.Read", "Operator.Write"]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("succeeded", (await response.Content.ReadFromJsonAsync<OperatorExecuteResponse>())!.Status);

        var user = Guid.NewGuid();
        var options = Substitute.For<IOptionsMonitor<OperatorScheduleConfiguration>>();
        options.CurrentValue.Returns(new OperatorScheduleConfiguration { ServiceUserId = user.ToString() });
        var serviceUsers = Substitute.For<IModuleServiceUserAuthorization>();
        serviceUsers.HoldsGrants(user, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(true);
        await using var scope = server.Services.CreateAsyncScope();
        var action = new OperatorGraphScheduledAction(database.Context,
            new OperatorRunCommands(database.Context, database.Context.RunStorage, database.Context.ModuleFiles),
            new OperatorGraphMaterializer(database.Context, new OperatorEntityCommands(database.Context, database.Context.RunStorage)),
            new OperatorDataCommands(database.Context, database.Context.DataStorage), [], serviceUsers,
            scope.ServiceProvider.GetRequiredService<IAuthorizationService>(),
            scope.ServiceProvider.GetRequiredService<ModuleCatalog>(), scope.ServiceProvider.GetRequiredService<ModuleAvailability>(),
            options, scope.ServiceProvider.GetRequiredService<ILogger<OperatorExecutionEngine>>(), scope.ServiceProvider);
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("grant", "Operator.Read"), new Claim("grant", "Operator.Write")], "test"));
        var parameters = new Dictionary<string, string>
        {
            ["graph"] = $"{graph.Id.Key:D}@1",
            ["inputs"] = """{"requestText":{"kind":"text","value":"input"}}"""
        };
        Assert.True((await action.Validate(caller, parameters, CancellationToken.None)).IsNone());
        Assert.True((await action.Run(new ScheduledActionInvocation(Guid.NewGuid(), "Catalog", DateTimeOffset.UtcNow, parameters),
            CancellationToken.None)).Succeeded);
        Assert.Equal(2, executor.ExecutionCount);
    }

    [Fact]
    public async Task CatalogExecutorSupportsUploadRuns()
    {
        await using var database = await TestDatabase.Create();
        var original = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Catalog upload");
        var graph = original with
        {
            Nodes = [original.Nodes[0] with
            {
                Inputs = ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorLiteralInput(new OperatorText("input")))
            }],
            Inputs = [new OperatorPort("files", OperatorDataType.TextList, true)]
        };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));
        var user = Guid.NewGuid();
        var site = new OperatorUploadSite
        {
            Id = Guid.NewGuid(), Name = "Catalog", GraphId = graph.Id.Key, GraphVersion = 1,
            ServiceUserId = user, FileInput = "files"
        };
        var serviceUsers = Substitute.For<IModuleServiceUserAuthorization>();
        serviceUsers.HoldsGrants(user, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(true);
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor,
            uploads: new OperatorUploadConfiguration { Sites = [site] }, serviceUsers: serviceUsers, catalogExecutor: true);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/operator/upload-sites/{site.Id:D}/runs");
        request.Headers.Add("X-Test-Authenticated", "true");
        request.Headers.Add("X-Test-Grants", $"{OperatorModule.UploadReadGrant},{OperatorModule.UploadWriteGrant}");
        using var content = new MultipartFormDataContent();
        var part = new ByteArrayContent([1]);
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        content.Add(part, "files", "test.bin");
        request.Content = content;
        using var response = await server.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("succeeded", (await response.Content.ReadFromJsonAsync<OperatorExecuteResponse>())!.Status);
        Assert.Equal(1, executor.ExecutionCount);
    }

    internal static async Task ExerciseDatasetGraph(OperatorTestContext context)
    {
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(context, executor);
        var entities = new OperatorEntityCommands(context, context.RunStorage);
        var model = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Dataset",
            new OperatorDataModelDefinition([
                new OperatorDataField("id", OperatorDataType.Text, true, true),
                new OperatorDataField("value", OperatorDataType.Text, true, false)
            ]));
        var port = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Text",
            new OperatorPortDefinition(OperatorDataType.Text, true));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(port, 0));
        var writeId = Guid.NewGuid();
        var readId = Guid.NewGuid();
        var map = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Dataset graph",
            [
                new OperatorMappedNode(writeId, model.Id.Key, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("id", new OperatorLiteralInput(new OperatorText("identity")))
                    .Add("value", new OperatorLiteralInput(new OperatorText("private-value"))), None)
                    { DatasetOperation = OperatorDatasetOperation.Write },
                new OperatorMappedNode(readId, model.Id.Key, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("id", new OperatorOutputInput(writeId, "id")), None)
                    { DatasetOperation = OperatorDatasetOperation.Read }
            ], [], [], [new OperatorMappedOutput(port.Id.Key, "result", new OperatorOutputInput(readId, "value"))],
            [], [], [], OperatorErrorPolicy.Stop, None);
        var document = new OperatorGraphMapDocument(map);
        var json = JsonSerializer.Serialize(document);
        Assert.Contains("\"schemaVersion\":\"1.0.0\"", json);
        Assert.Equal(OperatorDatasetOperation.Write,
            JsonSerializer.Deserialize<OperatorGraphMapDocument>(json)!.Graph.Nodes[0].DatasetOperation);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorGraphMapDocument>(
            json.Replace("\"schemaVersion\":\"1.0.0\"", "\"schemaVersion\":\"2.0.0\"")));
        using (var validation = await server.Post("/operator/graph-maps/validate", new OperatorGraphMapValidateRequest(document, [model]), true,
                   ["Operator.Read", "Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
            Assert.True((await validation.Content.ReadFromJsonAsync<OperatorValidationResponse>())!.Valid);
        }
        Assert.False(await context.OperatorEntities.OfKey(model.Id.Key).AnyAsync());
        using (var saved = await server.Post("/operator/graph-maps",
                   new OperatorGraphMapSaveRequest(0, document, [model]), true, ["Operator.Read", "Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }
        Assert.True(await context.OperatorEntities.OfKey(model.Id.Key).AnyAsync());
        using var response = await server.Post($"/operator/graphs/{map.Id.Key}/versions/1/runs",
            new { inputs = new { } }, true, ["Operator.Read", "Operator.Write"]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var run = (await response.Content.ReadFromJsonAsync<OperatorExecuteResponse>())!;
        Assert.Equal("succeeded", run.Status);
        var data = new OperatorDataCommands(context, context.DataStorage);
        var found = Assert.IsType<OperatorDataReadResult.Found>(await data.Find(model.Id,
            ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText("identity"))));
        Assert.Equal(new OperatorText("private-value"), found.Record.Values["value"]);

        var revised = model with { Id = model.Id with { Version = 2 }, Name = "Updated dataset" };
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(revised, 1));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(revised.Id));
        using var reportRequest = new HttpRequestMessage(HttpMethod.Get, $"/operator/reports/{run.RunId}");
        reportRequest.Headers.Add("X-Test-Authenticated", "true");
        reportRequest.Headers.Add("X-Test-Grants", "Operator.Read");
        using var report = await server.Client.SendAsync(reportRequest);
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        using var reportJson = JsonDocument.Parse(await report.Content.ReadAsStringAsync());
        var root = reportJson.RootElement.GetProperty("root");
        Assert.Equal("private-value", root.GetProperty("run").GetProperty("outputs")
            .GetProperty("result").GetProperty("value").GetString());
        Assert.Equal("Dataset", root.GetProperty("graph").GetProperty("nodes")[0].GetProperty("name").GetString());

        var serviceUser = Guid.NewGuid();
        var options = Substitute.For<IOptionsMonitor<OperatorScheduleConfiguration>>();
        options.CurrentValue.Returns(new OperatorScheduleConfiguration { ServiceUserId = serviceUser.ToString() });
        var serviceAuthorization = Substitute.For<IModuleServiceUserAuthorization>();
        serviceAuthorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var action = new OperatorGraphScheduledAction(context,
            new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles),
            new OperatorGraphMaterializer(context, entities), data, [executor], serviceAuthorization,
            server.Services.GetRequiredService<IAuthorizationService>(),
            server.Services.GetRequiredService<ModuleCatalog>(), server.Services.GetRequiredService<ModuleAvailability>(),
            options, server.Services.GetRequiredService<ILogger<OperatorExecutionEngine>>(), server.Services);
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("grant", "Operator.Read"), new Claim("grant", "Operator.Write")], "test"));
        var parameters = new Dictionary<string, string> { ["graph"] = $"{map.Id.Key:D}@1", ["inputs"] = "{}" };
        Assert.True((await action.Validate(caller, parameters, CancellationToken.None)).IsNone());
        var invocation = new ScheduledActionInvocation(Guid.NewGuid(), "Dataset", DateTimeOffset.UtcNow, parameters);
        Assert.True((await action.Run(invocation, CancellationToken.None)).Succeeded);
        serviceAuthorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(false);
        Assert.False((await action.Run(invocation, CancellationToken.None)).Succeeded);

        var changed = revised with
        {
            Id = revised.Id with { Version = 3 },
            Definition = new OperatorDataModelDefinition([
                new OperatorDataField("id", OperatorDataType.Text, true, true),
                new OperatorDataField("value", OperatorDataType.Text, true, false),
                new OperatorDataField("newRequired", OperatorDataType.Text, true, false)
            ])
        };
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(changed, 2));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(changed.Id));
        var readOnly = map with
        {
            Id = new VersionedKey<Guid>(Guid.NewGuid(), 1),
            Nodes = [map.Nodes[1] with
            {
                Inputs = ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("id", new OperatorLiteralInput(new OperatorText("identity")))
            }]
        };
        Assert.IsType<VersionedSaveResult.Saved>(
            await new OperatorGraphCommands(context, context.ModuleFiles).Save(new OperatorGraphMapDocument(readOnly), 0));
        using var mismatch = await server.Post($"/operator/graphs/{readOnly.Id.Key}/versions/1/runs",
            new { inputs = new { } }, true, ["Operator.Read", "Operator.Write"]);
        Assert.Equal(HttpStatusCode.OK, mismatch.StatusCode);
        Assert.Equal("failed", (await mismatch.Content.ReadFromJsonAsync<OperatorExecuteResponse>())!.Status);
    }

    [Fact]
    public async Task ScheduledGraphRunsPinnedRevisionAsAuthorizedServiceUser()
    {
        await using var database = await TestDatabase.Create();
        await ExerciseScheduledGraph(database.Context);
    }

    [Fact]
    public async Task UploadSiteStartsOnePinnedRunPerBatch()
    {
        await using var database = await TestDatabase.Create();
        await ExerciseUploadSite(database.Context);
    }

    internal static async Task ExerciseUploadSite(OperatorTestContext context)
    {
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Upload",
            [], [], [], [], OperatorErrorPolicy.Stop, None)
        {
            Inputs = [new OperatorPort("files", OperatorDataType.TextList, true)]
        };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context,
            graph with { Id = graph.Id with { Version = 2 }, Name = "Later" }, [], 1));
        var serviceUser = Guid.NewGuid();
        var site = new OperatorUploadSite
        {
            Id = Guid.NewGuid(), Name = "Incoming", GraphId = graph.Id.Key, GraphVersion = 1,
            ServiceUserId = serviceUser, FileInput = "files"
        };
        var settings = new OperatorUploadConfiguration
        {
            MaximumFileBytes = 4, MaximumBatchBytes = 6, MaximumFilesPerBatch = 2,
            MaximumRequestOverheadBytes = 16384, MaximumBoundaryCharacters = 5000, Sites = [site]
        };
        var serviceUsers = Substitute.For<IModuleServiceUserAuthorization>();
        serviceUsers.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(true);
        await using var server = await TestServer.Start(context, new EchoExecutor(), uploads: settings, serviceUsers: serviceUsers);
        var endpoint = $"/operator/upload-sites/{site.Id:D}/runs";
        var existingRuns = await context.OperatorRuns.CountAsync();
        var existingFiles = await context.VfsFiles.CountAsync();

        using (var list = new HttpRequestMessage(HttpMethod.Get, "/operator/upload-sites"))
        {
            list.Headers.Add("X-Test-Authenticated", "true");
            list.Headers.Add("X-Test-Grants", OperatorModule.UploadReadGrant);
            using var response = await server.Client.SendAsync(list);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", json));
            Assert.Equal(site.Id, json[0]!["id"]!.GetValue<Guid>());
        }
        using (var anonymous = await Post(endpoint, false, [], [1]))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        using (var forbidden = await Post(endpoint, true, [OperatorModule.UploadReadGrant], [1]))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        using (var oversized = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant], [1, 2, 3], [4, 5, 6, 7]))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
        }
        using (var noFiles = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noFiles.StatusCode);
        }
        using (var tooMany = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant], [1], [2], [3]))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooMany.StatusCode);
        }
        using (var tooLargeFile = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant], [1, 2, 3, 4, 5]))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLargeFile.StatusCode);
        }
        using (var truncated = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            truncated.Headers.Add("X-Test-Authenticated", "true");
            truncated.Headers.Add("X-Test-Grants", $"{OperatorModule.UploadReadGrant},{OperatorModule.UploadWriteGrant}");
            truncated.Content = new StringContent("--test\r\nContent-Disposition: form-data; name=\"files\"; filename=\"a\"\r\nContent-Type: application/octet-stream\r\n\r\nx");
            truncated.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data; boundary=test");
            using var invalid = await server.Client.SendAsync(truncated);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using (var duplicateInputs = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            duplicateInputs.Headers.Add("X-Test-Authenticated", "true");
            duplicateInputs.Headers.Add("X-Test-Grants", $"{OperatorModule.UploadReadGrant},{OperatorModule.UploadWriteGrant}");
            duplicateInputs.Content = new StringContent(
                "--test\r\nContent-Disposition: form-data; name=\"inputs\"\r\n\r\n{}\r\n" +
                "--test\r\nContent-Disposition: form-data; name=\"inputs\"\r\n\r\n{}\r\n" +
                "--test\r\nContent-Disposition: form-data; name=\"files\"; filename=\"a\"\r\nContent-Type: application/octet-stream\r\n\r\nx\r\n--test--\r\n");
            duplicateInputs.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data; boundary=test");
            using var invalid = await server.Client.SendAsync(duplicateInputs);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using (var unknownSection = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            unknownSection.Headers.Add("X-Test-Authenticated", "true");
            unknownSection.Headers.Add("X-Test-Grants", $"{OperatorModule.UploadReadGrant},{OperatorModule.UploadWriteGrant}");
            unknownSection.Content = new StringContent(
                "--test\r\nContent-Disposition: form-data; name=\"unknown\"\r\n\r\nvalue\r\n" +
                "--test\r\nContent-Disposition: form-data; name=\"files\"; filename=\"a\"\r\nContent-Type: application/octet-stream\r\n\r\nx\r\n--test--\r\n");
            unknownSection.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data; boundary=test");
            using var invalid = await server.Client.SendAsync(unknownSection);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using (var missingContentType = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            missingContentType.Headers.Add("X-Test-Authenticated", "true");
            missingContentType.Headers.Add("X-Test-Grants", $"{OperatorModule.UploadReadGrant},{OperatorModule.UploadWriteGrant}");
            missingContentType.Content = new StringContent(
                "--test\r\nContent-Disposition: form-data; name=\"files\"; filename=\"a\"\r\n\r\nx\r\n--test--\r\n");
            missingContentType.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data; boundary=test");
            using var invalid = await server.Client.SendAsync(missingContentType);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        Assert.Equal(existingRuns, await context.OperatorRuns.CountAsync());
        Assert.Equal(existingFiles, await context.VfsFiles.CountAsync());

        using (var response = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant], [1, 2, 3], [4, 5]))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<OperatorExecuteResponse>())!;
            Assert.Equal("succeeded", result.Status);
            Assert.Equal(1, result.GraphVersion);
            context.ChangeTracker.Clear();
            var records = await context.OperatorRuns.OfKey(result.RunId).ToListAsync();
            Assert.Equal(2, records.Count);
            var initial = context.ReadRun(records.Single(record =>
                (long)context.Entry(record).Property("Version").CurrentValue! == 1));
            Assert.Equal(serviceUser, initial.Context.IdentityId);
            var ids = Assert.IsType<OperatorTextList>(initial.Inputs.Match(
                () => throw new InvalidOperationException(), values => values["files"])).Values;
            Assert.Equal(2, ids.Length);
            foreach (var id in ids.Select(Guid.Parse))
            {
                Assert.NotEqual(None, await context.ModuleFiles.GetScoped(OperatorFileTypes.RunFiles, result.RunId, id));
            }
        }
        using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            var boundary = new string('b', 4090);
            request.Headers.Add("X-Test-Authenticated", "true");
            request.Headers.Add("X-Test-Grants", $"{OperatorModule.UploadReadGrant},{OperatorModule.UploadWriteGrant}");
            request.Content = new StringContent($"--{boundary}\r\nContent-Disposition: form-data; name=\"files\"; filename=\"a\"\r\nContent-Type: application/octet-stream\r\n\r\nx\r\n--{boundary}--\r\n");
            request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={boundary}");
            using var response = await server.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        server.Configuration["Backend:Modules:operator"] = "false";
        using (var disabled = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant], [1]))
        {
            Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
        }
        Assert.Equal(existingRuns + 4, await context.OperatorRuns.CountAsync());
        server.Configuration["Backend:Modules:operator"] = "true";
        serviceUsers.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(false);
        using (var deniedService = await Post(endpoint, true,
                   [OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant], [1]))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, deniedService.StatusCode);
        }
        Assert.Equal(existingRuns + 4, await context.OperatorRuns.CountAsync());

        async Task<HttpResponseMessage> Post(string url, bool authenticated, string[] grants, params byte[][] contents)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            if (authenticated)
            {
                request.Headers.Add("X-Test-Authenticated", "true");
                request.Headers.Add("X-Test-Grants", string.Join(",", grants));
            }
            var form = new MultipartFormDataContent();
            foreach (var bytes in contents)
            {
                var part = new ByteArrayContent(bytes);
                part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                form.Add(part, "files", "test.bin");
            }
            request.Content = form;
            return await server.Client.SendAsync(request);
        }
    }

    [Fact]
    public async Task ManualAndScheduledRunsPreserveNestedScopeRelationships()
    {
        await using var database = await TestDatabase.Create();
        await ExerciseNestedScopes(database.Context);
    }

    internal static async Task ExerciseNestedScopes(OperatorTestContext context)
    {
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(context, executor);
        var leaf = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Leaf");
        var inner = new OperatorSubgraphInvocation(Guid.NewGuid(), "Inner", leaf.Id,
            ImmutableDictionary<string, OperatorInput>.Empty.Add("requestText", new OperatorGraphInput("requestText")),
            ImmutableDictionary<string, string>.Empty, None);
        var child = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Child") with { Subgraphs = [inner] };
        var outer = new OperatorSubgraphInvocation(Guid.NewGuid(), "Outer", child.Id,
            ImmutableDictionary<string, OperatorInput>.Empty.Add("requestText", new OperatorGraphInput("requestText")),
            ImmutableDictionary<string, string>.Empty, None);
        var another = outer with { Id = Guid.NewGuid(), Name = "Another" };
        var root = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Root") with { Subgraphs = [outer, another] };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, root, [child, leaf], 0));
        using var response = await server.Post($"/operator/graphs/{root.Id.Key}/versions/1/runs",
            Input("private-input"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var manual = await response.Content.ReadFromJsonAsync<OperatorExecuteResponse>();
        Assert.NotNull(manual);

        using (var anonymous = await server.Client.GetAsync("/operator/reports"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        using (var deniedRequest = new HttpRequestMessage(HttpMethod.Get, $"/operator/reports/{manual.RunId}"))
        {
            deniedRequest.Headers.Add("X-Test-Authenticated", "true");
            using var denied = await server.Client.SendAsync(deniedRequest);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using (var listRequest = new HttpRequestMessage(HttpMethod.Get, "/operator/reports?page=1&pageSize=10"))
        {
            listRequest.Headers.Add("X-Test-Authenticated", "true");
            listRequest.Headers.Add("X-Test-Grants", "Operator.Read");
            using var responseList = await server.Client.SendAsync(listRequest);
            Assert.Equal(HttpStatusCode.OK, responseList.StatusCode);
            Assert.Contains("no-store", responseList.Headers.CacheControl!.ToString());
            var listBody = await responseList.Content.ReadAsStringAsync();
            Assert.True(ValidReportBody("reportList", System.Text.Json.Nodes.JsonNode.Parse(listBody)!));
            using var list = JsonDocument.Parse(listBody);
            Assert.Contains(list.RootElement.GetProperty("reports").GetProperty("items").EnumerateArray(),
                item => item.GetProperty("id").GetGuid() == manual.RunId);
        }
        using (var reportRequest = new HttpRequestMessage(HttpMethod.Get, $"/operator/reports/{manual.RunId}"))
        {
            reportRequest.Headers.Add("X-Test-Authenticated", "true");
            reportRequest.Headers.Add("X-Test-Grants", "Operator.Read");
            using var reportResponse = await server.Client.SendAsync(reportRequest);
            Assert.Equal(HttpStatusCode.OK, reportResponse.StatusCode);
            Assert.Contains("no-store", reportResponse.Headers.CacheControl!.ToString());
            var reportBody = await reportResponse.Content.ReadAsStringAsync();
            Assert.True(ValidReportBody("report", System.Text.Json.Nodes.JsonNode.Parse(reportBody)!));
            using var report = JsonDocument.Parse(reportBody);
            Assert.Equal("private-input", report.RootElement.GetProperty("root").GetProperty("run")
                .GetProperty("inputs").GetProperty("requestText").GetProperty("value").GetString());
            Assert.Equal(4, report.RootElement.GetProperty("children").GetArrayLength());
        }

        var serviceUser = Guid.NewGuid();
        var options = Substitute.For<IOptionsMonitor<OperatorScheduleConfiguration>>();
        options.CurrentValue.Returns(new OperatorScheduleConfiguration { ServiceUserId = serviceUser.ToString() });
        var authorization = Substitute.For<IModuleServiceUserAuthorization>();
        authorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var action = new OperatorGraphScheduledAction(context,
            new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles),
            new OperatorGraphMaterializer(context, new OperatorEntityCommands(context, context.RunStorage)),
            new OperatorDataCommands(context, context.DataStorage), [executor], authorization, server.Services.GetRequiredService<IAuthorizationService>(),
            server.Services.GetRequiredService<ModuleCatalog>(), server.Services.GetRequiredService<ModuleAvailability>(),
            options, server.Services.GetRequiredService<ILogger<OperatorExecutionEngine>>(), server.Services);
        var parameters = new Dictionary<string, string>
        {
            ["graph"] = $"{root.Id.Key:D}@1",
            ["inputs"] = """{"requestText":{"kind":"text","value":"private-input"}}"""
        };
        var scheduled = await action.Run(
            new ScheduledActionInvocation(Guid.NewGuid(), "Schedule", DateTimeOffset.UtcNow, parameters),
            CancellationToken.None);
        Assert.True(scheduled.Succeeded);

        context.ChangeTracker.Clear();
        var rows = await context.OperatorRuns.ToListAsync();
        var runs = rows.Select(context.ReadRun).Where(run => run.GraphId.Key == root.Id.Key
            || run.GraphId.Key == child.Id.Key || run.GraphId.Key == leaf.Id.Key).ToList();
        var scheduledRoot = runs.Single(run => run.GraphId == root.Id && run.Id.Version == 2
            && run.Context.Trigger == OperatorTriggerKind.Schedule);
        foreach (var rootId in new[] { manual.RunId, scheduledRoot.Id.Key })
        {
            var children = runs.Where(run => run.Scope?.RootRunId == rootId).ToList();
            Assert.Equal(4, children.Count);
            Assert.Contains(children, run => run.GraphId == child.Id && run.Scope!.InvocationPath.SequenceEqual([outer.Id]));
            Assert.Contains(children, run => run.GraphId == child.Id && run.Scope!.InvocationPath.SequenceEqual([another.Id]));
            Assert.Contains(children, run => run.GraphId == leaf.Id && run.Scope!.InvocationPath.SequenceEqual([outer.Id, inner.Id]));
            Assert.Contains(children, run => run.GraphId == leaf.Id && run.Scope!.InvocationPath.SequenceEqual([another.Id, inner.Id]));
        }
        Assert.All(rows.Where(row => runs.Any(run => run.Id == context.ReadRun(row).Id)),
            row => Assert.StartsWith("operator-run:v1:", row.State));
    }

    [Fact]
    public async Task MappedManualRunFollowsActiveEntityAndChecksCurrentPermissions()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor);
        var entities = new OperatorEntityCommands(database.Context, database.Context.RunStorage);
        var nodeKey = Guid.NewGuid();
        var portKey = Guid.NewGuid();
        var node = new OperatorEntityDocument(new VersionedKey<Guid>(nodeKey, 1), "Echo",
            new OperatorNodeDefinition(executor.Capability.Reference));
        var port = new OperatorEntityDocument(new VersionedKey<Guid>(portKey, 1), "Text",
            new OperatorPortDefinition(OperatorDataType.Text, true));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(node, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(node.Id));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(port, 0));
        var graphId = Guid.NewGuid();
        var map = new OperatorGraphMap(new VersionedKey<Guid>(graphId, 1), "Mapped",
            [new OperatorMappedNode(Guid.NewGuid(), nodeKey,
                ImmutableDictionary<string, OperatorInput>.Empty.Add("value", new OperatorGraphInput("requestText")), None)],
            [], [new OperatorMappedInput(portKey, "requestText")], [], [], [], [],
            OperatorErrorPolicy.Stop, None);
        var document = new OperatorGraphMapDocument(map);
        using (var validation = await server.Post("/operator/graph-maps/validate", new OperatorGraphMapValidateRequest(document), true,
                   ["Operator.Write", "Operator.Read"]))
        {
            Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
            Assert.True((await validation.Content.ReadFromJsonAsync<OperatorValidationResponse>())!.Valid);
        }
        using (var save = await server.Post("/operator/graph-maps",
                   new OperatorGraphMapSaveRequest(0, document), true, ["Operator.Write", "Operator.Read"]))
        {
            Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        }
        var path = $"/operator/graphs/{graphId}/versions/1/runs";

        using (var denied = await server.Post(path, Input("test"), true, ["Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(0, executor.ExecutionCount);
        }
        using var firstResponse = await server.Post(path, Input("test"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var firstRun = await firstResponse.Content.ReadFromJsonAsync<OperatorExecuteResponse>();
        Assert.NotNull(firstRun);
        Assert.Equal("succeeded", firstRun.Status);

        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(node with
        {
            Id = new VersionedKey<Guid>(nodeKey, 2), Name = "Updated echo"
        }, 1));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(new VersionedKey<Guid>(nodeKey, 2)));
        using var secondResponse = await server.Post(path, Input("test"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var secondRun = await secondResponse.Content.ReadFromJsonAsync<OperatorExecuteResponse>();
        Assert.NotNull(secondRun);
        Assert.Equal("succeeded", secondRun.Status);
        database.Context.ChangeTracker.Clear();
        var first = await database.Context.OperatorRuns
            .OfVersion(new VersionedKey<Guid>(firstRun.RunId, firstRun.Version)).SingleAsync();
        var second = await database.Context.OperatorRuns
            .OfVersion(new VersionedKey<Guid>(secondRun.RunId, secondRun.Version)).SingleAsync();
        Assert.Contains(node.Id, database.Context.ReadRun(first).EntityRevisions);
        Assert.Contains(new VersionedKey<Guid>(nodeKey, 2), database.Context.ReadRun(second).EntityRevisions);
        Assert.Contains(port.Id, database.Context.ReadRun(first).EntityRevisions);
        Assert.Equal(2, executor.ExecutionCount);
    }

    [Fact]
    public async Task MappedScheduleFollowsActiveEntityAndRechecksServiceUser()
    {
        await using var database = await TestDatabase.Create();
        await ExerciseMappedSchedule(database.Context);
    }

    internal static async Task ExerciseMappedSchedule(OperatorTestContext context)
    {
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(context, executor);
        var entities = new OperatorEntityCommands(context, context.RunStorage);
        var nodeKey = Guid.NewGuid();
        var portKey = Guid.NewGuid();
        var node = new OperatorEntityDocument(new VersionedKey<Guid>(nodeKey, 1), "Echo",
            new OperatorNodeDefinition(executor.Capability.Reference));
        var port = new OperatorEntityDocument(new VersionedKey<Guid>(portKey, 1), "Text",
            new OperatorPortDefinition(OperatorDataType.Text, true));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(node, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(node.Id));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(port, 0));
        var graphId = Guid.NewGuid();
        var map = new OperatorGraphMap(new VersionedKey<Guid>(graphId, 1), "Mapped schedule",
            [new OperatorMappedNode(Guid.NewGuid(), nodeKey,
                ImmutableDictionary<string, OperatorInput>.Empty.Add("value", new OperatorGraphInput("requestText")), None)],
            [], [new OperatorMappedInput(portKey, "requestText")], [], [], [], [],
            OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorGraphCommands(context, context.ModuleFiles)
            .Save(new OperatorGraphMapDocument(map), 0));
        var serviceUser = Guid.NewGuid();
        var options = Substitute.For<IOptionsMonitor<OperatorScheduleConfiguration>>();
        options.CurrentValue.Returns(new OperatorScheduleConfiguration { ServiceUserId = serviceUser.ToString() });
        var authorization = Substitute.For<IModuleServiceUserAuthorization>();
        authorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var action = new OperatorGraphScheduledAction(context,
            new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles),
            new OperatorGraphMaterializer(context, entities), new OperatorDataCommands(context, context.DataStorage), [executor], authorization,
            server.Services.GetRequiredService<IAuthorizationService>(),
            server.Services.GetRequiredService<ModuleCatalog>(), server.Services.GetRequiredService<ModuleAvailability>(),
            options, server.Services.GetRequiredService<ILogger<OperatorExecutionEngine>>(), server.Services);
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("grant", "Operator.Read"), new Claim("grant", "Operator.Write")], "test"));
        var parameters = new Dictionary<string, string>
        {
            ["graph"] = $"{graphId:D}@1",
            ["inputs"] = """{"requestText":{"kind":"text","value":"test"}}"""
        };
        Assert.True((await action.Validate(caller, parameters, CancellationToken.None)).IsNone());
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(node with
        {
            Id = new VersionedKey<Guid>(nodeKey, 2), Name = "Updated echo"
        }, 1));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(new VersionedKey<Guid>(nodeKey, 2)));
        var invocation = new ScheduledActionInvocation(Guid.NewGuid(), "Schedule", DateTimeOffset.UtcNow, parameters);
        Assert.True((await action.Run(invocation, CancellationToken.None)).Succeeded);
        context.ChangeTracker.Clear();
        var saved = (await context.OperatorRuns.ToListAsync()).Select(context.ReadRun).Single(row =>
            row.Id.Version == 2 && row.GraphId.Key == graphId);
        Assert.Contains(new VersionedKey<Guid>(nodeKey, 2), saved.EntityRevisions);
        Assert.Equal(serviceUser, saved.Context.IdentityId);
        authorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(false);
        Assert.False((await action.Run(invocation, CancellationToken.None)).Succeeded);
        Assert.Equal(1, executor.ExecutionCount);
    }

    internal static async Task ExerciseScheduledGraph(OperatorTestContext context)
    {
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(context, executor);
        var graphId = Guid.NewGuid();
        var graph = CreateGraph(graphId, 1, Guid.NewGuid(), "Scheduled");
        var graphCommands = new OperatorGraphCommands(context, context.ModuleFiles);
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(
            context, graph with { Id = new VersionedKey<Guid>(graphId, 2), Name = "Later" }, [], 1));

        var serviceUser = Guid.NewGuid();
        var options = Substitute.For<IOptionsMonitor<OperatorScheduleConfiguration>>();
        options.CurrentValue.Returns(new OperatorScheduleConfiguration { ServiceUserId = serviceUser.ToString() });
        var serviceAuthorization = Substitute.For<IModuleServiceUserAuthorization>();
        serviceAuthorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var action = new OperatorGraphScheduledAction(context,
            new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles),
            new OperatorGraphMaterializer(context, new OperatorEntityCommands(context, context.RunStorage)),
            new OperatorDataCommands(context, context.DataStorage), [executor], serviceAuthorization, server.Services.GetRequiredService<IAuthorizationService>(),
            server.Services.GetRequiredService<ModuleCatalog>(), server.Services.GetRequiredService<ModuleAvailability>(),
            options, server.Services.GetRequiredService<ILogger<OperatorExecutionEngine>>(), server.Services);
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("grant", "Operator.Read"), new Claim("grant", "Operator.Write")], "test"));
        Assert.Contains(await action.Options(caller, "graph", CancellationToken.None),
            item => item.Value == $"{graphId:D}@2");
        Assert.IsType<VersionedSaveResult.Saved>(await graphCommands.Activate(graph.Id));
        context.ChangeTracker.Clear();
        Assert.Contains(await action.Options(caller, "graph", CancellationToken.None),
            item => item.Value == $"{graphId:D}@1");
        var parameters = new Dictionary<string, string>
        {
            ["graph"] = $"{graphId:D}@1",
            ["inputs"] = """{"requestText":{"kind":"text","value":"private-input"}}"""
        };
        Assert.True((await action.Validate(caller, parameters, CancellationToken.None)).IsNone());
        var scheduledFor = DateTimeOffset.UtcNow;
        var result = await action.Run(new ScheduledActionInvocation(Guid.NewGuid(), "Schedule", scheduledFor, parameters),
            CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.DoesNotContain("private-input", result.Summary);
        context.ChangeTracker.Clear();
        var records = await context.OperatorRuns.ToListAsync();
        var persisted = records.Select(context.ReadRun).Single(row =>
            row.Id.Version == 2 && row.GraphId.Key == graphId);
        var stored = records.Single(row => context.ReadRun(row).Id == persisted.Id);
        Assert.StartsWith("operator-run:v1:", stored.State);
        Assert.DoesNotContain("private-output-value", stored.State);
        Assert.Equal(graph.Id, persisted.GraphId);
        Assert.Equal(serviceUser, persisted.Context.IdentityId);
        Assert.Equal(OperatorTriggerKind.Schedule, persisted.Context.Trigger);
        Assert.Equal(scheduledFor, persisted.Context.Clock);

        serviceAuthorization.HoldsGrants(serviceUser, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var denied = await action.Run(new ScheduledActionInvocation(Guid.NewGuid(), "Schedule", scheduledFor, parameters),
            CancellationToken.None);
        Assert.False(denied.Succeeded);
        Assert.Equal(1, executor.ExecutionCount);
    }

    [Fact]
    public async Task ManualRunExecutesPinnedRevisionPersistsOutcomesAndRedactsValues()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor);
        var graphId = Guid.NewGuid();
        var nodeId = Guid.NewGuid();
        var original = CreateGraph(graphId, 1, nodeId, "Pinned revision");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, original, [], 0));
        var newer = original with { Id = new VersionedKey<Guid>(graphId, 2), Name = "Later revision" };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, newer, [], 1));

        var path = $"/operator/graphs/{graphId}/versions/1/runs";
        using (var anonymous = await server.Client.PostAsJsonAsync(path, Input("private-input-value")))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var noWrite = await server.Post(path, Input("private-input-value"), authenticated: true))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noWrite.StatusCode);
        }

        using (var noCapabilityGrant = await server.Post(path, Input("private-input-value"),
                   authenticated: true, grants: ["Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noCapabilityGrant.StatusCode);
        }

        using (var missingInput = await server.Post(path, new { inputs = new { } },
                   authenticated: true, grants: ["Operator.Write", "Operator.Read"]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingInput.StatusCode);
        }

        using (var invalidInput = await server.Post(path, new
                   {
                       inputs = new
                       {
                           requestText = new { kind = "number", value = 42 }
                       }
                   }, authenticated: true, grants: ["Operator.Write", "Operator.Read"]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalidInput.StatusCode);
        }

        using var success = await server.Post(path, Input("private-input-value"),
            authenticated: true, grants: ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        var responseBody = await success.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-input-value", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain("private-output-value", responseBody, StringComparison.Ordinal);
        var result = await success.Content.ReadFromJsonAsync<OperatorExecuteResponse>();
        Assert.NotNull(result);
        Assert.Equal((graphId, 1L), (result.GraphId, result.GraphVersion));
        Assert.Equal("succeeded", result.Status);
        var nodeOutcome = Assert.Single(result.Outcomes);
        Assert.Equal(nodeId, nodeOutcome.NodeId);
        Assert.Equal("succeeded", nodeOutcome.Status);

        database.Context.ChangeTracker.Clear();
        var savedRun = await database.Context.OperatorRuns
            .OfVersion(new VersionedKey<Guid>(result.RunId, result.Version))
            .SingleAsync();
        Assert.Equal(original.Id, database.Context.ReadRun(savedRun).GraphId);
        Assert.Equal(OperatorRunStatus.Succeeded, database.Context.ReadRun(savedRun).Status);
        Assert.Equal(new OperatorText("private-output-value"),
            database.Context.ReadRun(savedRun).Outcomes.Single().Outputs["result"]);
        Assert.DoesNotContain("private-output-value", savedRun.State);

        executor.FailNext();
        using var providerFailure = await server.Post(path, Input("another-private-input"),
            authenticated: true, grants: ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.OK, providerFailure.StatusCode);
        var failureBody = await providerFailure.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-provider-detail", failureBody, StringComparison.Ordinal);
        var failure = await providerFailure.Content.ReadFromJsonAsync<OperatorExecuteResponse>();
        Assert.NotNull(failure);
        Assert.Equal("failed", failure.Status);
        database.Context.ChangeTracker.Clear();
        var persistedFailure = await database.Context.OperatorRuns
            .OfVersion(new VersionedKey<Guid>(failure.RunId, failure.Version))
            .SingleAsync();
        var failureDiagnostic = database.Context.ReadRun(persistedFailure).Outcomes.Single().Diagnostic
            .Match(() => throw new InvalidOperationException("The failed outcome must be diagnosed."),
                diagnostic => diagnostic);
        Assert.Contains("private-provider-detail", failureDiagnostic.Reason, StringComparison.Ordinal);

        server.Configuration["Backend:Modules:operator"] = "false";
        using var disabled = await server.Post(path, Input("not-run"),
            authenticated: true, grants: ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
    }

    [Fact]
    public async Task ManualRunPersistsCancellationWithoutReturningProviderDetails()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor);
        var graphId = Guid.NewGuid();
        var graph = CreateGraph(graphId, 1, Guid.NewGuid(), "Cancellation");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));

        executor.BlockNext();
        using var cancellation = new CancellationTokenSource();
        using var scope = server.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, UserId.ToString()),
            new Claim("grant", "Operator.Write"),
            new Claim("grant", "Operator.Read")
        ], "test"));
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(Input("private-input-value")));
        var request = OperatorEndpoints.Execute(graphId, 1, http, database.Context,
            new OperatorGraphMaterializer(database.Context, new OperatorEntityCommands(database.Context, database.Context.RunStorage)),
            new OperatorRunCommands(database.Context, database.Context.RunStorage, database.Context.ModuleFiles),
            new OperatorDataCommands(database.Context, database.Context.DataStorage),
            server.Services.GetRequiredService<IModuleIdentity>(),
            server.Services.GetRequiredService<IAuthorizationService>(),
            server.Services.GetRequiredService<ModuleCatalog>(),
            server.Services.GetRequiredService<ModuleAvailability>(),
            [executor],
            server.Services.GetRequiredService<ILogger<OperatorExecutionEngine>>(),
            cancellation.Token);
        var runId = await executor.NextRunStarted.WaitAsync(TimeSpan.FromSeconds(10));
        database.Context.ChangeTracker.Clear();
        var inProgress = await database.Context.OperatorRuns.OfVersion(new VersionedKey<Guid>(runId, 1)).SingleAsync();
        Assert.Equal(OperatorRunStatus.Running, database.Context.ReadRun(inProgress).Status);
        Assert.Null(database.Context.Database.CurrentTransaction);
        Assert.False(request.IsCompleted);
        cancellation.Cancel();
        var execution = await request;
        var response = Assert.IsType<OperatorExecuteResponse>(((IValueHttpResult)execution).Value);
        Assert.Equal("cancelled", response.Status);
        Assert.DoesNotContain("private-input-value", JsonSerializer.Serialize(response), StringComparison.Ordinal);
        Assert.Equal(runId, response.RunId);
        database.Context.ChangeTracker.Clear();
        var persisted = await database.Context.OperatorRuns
            .OfVersion(new VersionedKey<Guid>(runId, response.Version))
            .SingleAsync();
        Assert.Equal(OperatorRunStatus.Cancelled, database.Context.ReadRun(persisted).Status);
    }

    [Fact]
    public async Task ManualRunFailsBeforeExecutionWithoutCertificateProtectedStorage()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor();
        using var services = new ServiceCollection().BuildServiceProvider();
        var storage = new OperatorRunSnapshotProtection(new OperatorPayloadProtection(services));
        await using var server = await TestServer.Start(database.Context, executor, storage);
        var graph = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Unprotected host");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));
        using var response = await server.Post($"/operator/graphs/{graph.Id.Key}/versions/1/runs",
            Input("private-input"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(0, executor.ExecutionCount);
        Assert.Empty(await database.Context.OperatorRuns.ToListAsync());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PersistenceFailureNeverExecutesBeforeInitialSaveOrClaimsCompletion(int failedRevision)
    {
        await using var database = await TestDatabase.Create(new FailRunSaveInterceptor(failedRevision));
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor);
        var graph = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Persistence failure");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));
        using var response = await server.Post($"/operator/graphs/{graph.Id.Key}/versions/1/runs",
            Input("private-input"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("private-database-detail", await response.Content.ReadAsStringAsync());
        Assert.Equal(failedRevision == 1 ? 0 : 1, executor.ExecutionCount);
        database.Context.ChangeTracker.Clear();
        var runs = await database.Context.OperatorRuns.ToListAsync();
        if (failedRevision == 1)
        {
            Assert.Empty(runs);
        }
        else
        {
            Assert.Equal(OperatorRunStatus.Running, database.Context.ReadRun(Assert.Single(runs)).Status);
            Assert.Equal(1, database.Context.ReadRun(runs[0]).Id.Version);
        }
    }

    [Fact]
    public async Task UnexpectedExecutorFailurePersistsSafeFailedRevision()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor { ThrowUnexpected = true };
        await using var server = await TestServer.Start(database.Context, executor);
        var graph = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Unexpected failure");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));
        using var response = await server.Post($"/operator/graphs/{graph.Id.Key}/versions/1/runs",
            Input("private-input"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("private-exception-detail", await response.Content.ReadAsStringAsync());
        database.Context.ChangeTracker.Clear();
        var terminal = await database.Context.OperatorRuns
            .Where(row => EF.Property<long>(row, "Version") == 2).SingleAsync();
        var terminalRun = database.Context.ReadRun(terminal);
        Assert.Equal(OperatorRunStatus.Failed, terminalRun.Status);
        Assert.Equal("operator.execution.unexpected",
            terminalRun.Diagnostic.Match(() => string.Empty, diagnostic => diagnostic.Code));
        Assert.DoesNotContain("private-exception-detail", JsonSerializer.Serialize(terminalRun));
    }

    private sealed class FailRunSaveInterceptor(int revision) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<OperatorRunRecord>()
                .Any(entry => entry.State == EntityState.Added
                    && (long)entry.Property("Version").CurrentValue! == revision))
            {
                throw new InvalidOperationException("private-database-detail");
            }
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task ManualRunDoesNotExecuteInsideAnUncommittedTransaction()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor();
        await using var server = await TestServer.Start(database.Context, executor);
        var graph = CreateGraph(Guid.NewGuid(), 1, Guid.NewGuid(), "Uncommitted transaction");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));
        await using var transaction = await database.Context.Database.BeginTransactionAsync();
        using var response = await server.Post($"/operator/graphs/{graph.Id.Key}/versions/1/runs",
            Input("private-input"), true, ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(0, executor.ExecutionCount);
        Assert.Empty(await database.Context.OperatorRuns.ToListAsync());
    }

    [Fact]
    public async Task ManualRunRejectsCapabilityUnavailableToWebHost()
    {
        await using var database = await TestDatabase.Create();
        var executor = new EchoExecutor(OperatorHost.Console);
        await using var server = await TestServer.Start(database.Context, executor);
        var graphId = Guid.NewGuid();
        var graph = CreateGraph(graphId, 1, Guid.NewGuid(), "Console-only");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(database.Context, graph, [], 0));

        using var response = await server.Post($"/operator/graphs/{graphId}/versions/1/runs",
            Input("must-not-execute"), authenticated: true, grants: ["Operator.Write", "Operator.Read"]);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, executor.ExecutionCount);
        Assert.Empty(await database.Context.OperatorRuns.ToListAsync());
    }

    private static object Input(string value) => new
    {
        inputs = new
        {
            requestText = new { kind = "text", value }
        }
    };

    private static OperatorGraph CreateGraph(Guid graphId, long version, Guid nodeId, string name)
    {
        var capability = EchoExecutor.CreateCapability();
        return new OperatorGraph(new VersionedKey<Guid>(graphId, version), name,
            [
                new OperatorNode(nodeId, "Echo", capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorGraphInput("requestText")), None)
            ],
            [], [], [], OperatorErrorPolicy.Stop, None)
        {
            Inputs = [new OperatorPort("requestText", OperatorDataType.Text, true)]
        };
    }

    internal sealed class EchoExecutor : IOperatorNodeExecutor
    {
        private readonly TaskCompletionSource<Guid> _nextRunStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _blockNext;
        private int _failNext;

        public EchoExecutor(OperatorHost host = OperatorHost.Web) => Capability = CreateCapability(host);

        public OperatorCapability Capability { get; }
        public int ExecutionCount { get; private set; }
        public bool ThrowUnexpected { get; init; }
        public Task<Guid> NextRunStarted => _nextRunStarted.Task;
        public void FailNext() => Interlocked.Exchange(ref _failNext, 1);

        public static OperatorCapability CreateCapability(OperatorHost host = OperatorHost.Web) =>
            new(new OperatorCapabilityReference("operator.test.echo", new Version(1, 0, 0)),
                "operator.test.echo", OperatorNodeKind.Transformer, OperatorStage.Execution,
                [new OperatorPort("value", OperatorDataType.Text, true)],
                [new OperatorPort("result", OperatorDataType.Text, true)],
                ImmutableHashSet.Create(host), ["Operator.Read"], false,
                OperatorRetrySafety.Idempotent);

        public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution,
            CancellationToken cancellationToken)
        {
            ExecutionCount++;
            if (ThrowUnexpected)
            {
                throw new InvalidOperationException("private-exception-detail");
            }
            var input = Assert.IsType<OperatorText>(execution.Inputs["value"]);
            if (Interlocked.Exchange(ref _blockNext, 0) == 1)
            {
                var runId = Guid.Parse(execution.IdempotencyKey.Split(':')[0]);
                _nextRunStarted.TrySetResult(runId);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            if (Interlocked.Exchange(ref _failNext, 0) == 1)
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("private-provider-detail"));
            }

            return Valid(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("result", new OperatorText("private-output-value")));
        }

        public void BlockNext() => Interlocked.Exchange(ref _blockNext, 1);
    }

    internal sealed class TestDatabase : IAsyncDisposable
    {
        private TestDatabase(
            SqliteConnection connection,
            CoreContextSqlite core,
            VersioningContextSqlite versioning,
            OperatorContextSqlite migration,
            OperatorTestContext context)
        {
            Connection = connection;
            Core = core;
            Versioning = versioning;
            Migration = migration;
            Context = context;
        }

        public SqliteConnection Connection { get; }
        public CoreContextSqlite Core { get; }
        public VersioningContextSqlite Versioning { get; }
        public OperatorContextSqlite Migration { get; }
        public OperatorTestContext Context { get; }

        public static async Task<TestDatabase> Create(params IInterceptor[] interceptors)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var core = new CoreContextSqlite(new DbContextOptionsBuilder<CoreContextSqlite>()
                .UseSqlite(connection).Options);
            await core.Database.MigrateAsync();
            var versioning = new VersioningContextSqlite(new DbContextOptionsBuilder<VersioningContextSqlite>()
                .UseSqlite(connection, options => options.MigrationsHistoryTable(
                    VersioningContextSqlite.MigrationsHistoryTable)).Options);
            await versioning.Database.MigrateAsync();
            var migration = new OperatorContextSqlite(new DbContextOptionsBuilder<OperatorContextSqlite>()
                .UseSqlite(connection, options => options.MigrationsHistoryTable(
                    OperatorDatabase.Module.MigrationsHistoryTable)).Options);
            await migration.Database.MigrateAsync();
            var context = new OperatorTestContext(new DbContextOptionsBuilder<OperatorTestContext>()
                .UseSqlite(connection).AddInterceptors(interceptors).Options);
            return new TestDatabase(connection, core, versioning, migration, context);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await Migration.DisposeAsync();
            await Versioning.DisposeAsync();
            await Core.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }

    private static bool ValidReportBody(string definition, System.Text.Json.Nodes.JsonNode value)
    {
        var schema = JsonSchemas.Describe("operator-api-1.0.0");
        schema.Remove("anyOf");
        schema["$ref"] = $"#/$defs/{definition}";
        return Json.Schema.JsonSchema.FromText(schema.ToJsonString()).Evaluate(value).IsValid;
    }

    internal sealed class TestServer : IAsyncDisposable
    {
        private TestServer(WebApplication application, HttpClient client, IConfiguration configuration)
        {
            Application = application;
            Client = client;
            Configuration = configuration;
        }

        private WebApplication Application { get; }
        public HttpClient Client { get; }
        public IConfiguration Configuration { get; }
        public IServiceProvider Services => Application.Services;

        public static async Task<TestServer> Start(OperatorTestContext context, IOperatorNodeExecutor executor,
            IOperatorRunStorage? storage = null, OperatorUploadConfiguration? uploads = null,
            IModuleServiceUserAuthorization? serviceUsers = null, bool catalogExecutor = false)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddAuthentication("test")
                .AddScheme<AuthenticationSchemeOptions, GrantAuthenticationHandler>("test", _ => { });
            builder.Services.AddAuthorization(options =>
            {
                foreach (var grant in new[] { "Operator.Write", "Operator.Read", "Operator.Delete", "RawDatabase.Manage",
                             OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant })
                {
                    options.AddPolicy(grant, policy => policy.RequireClaim("grant", grant));
                }
            });
            builder.Services.AddSingleton<IOperatorContext>(context);
            builder.Services.AddSingleton(storage ?? context.RunStorage);
            builder.Services.AddSingleton(context.DataStorage);
            builder.Services.AddSingleton(context.ModuleFiles);
            builder.Services.AddScoped<OperatorGraphCommands>();
            builder.Services.AddScoped<OperatorEntityCommands>();
            builder.Services.AddScoped<OperatorGraphMaterializer>();
            builder.Services.AddScoped<OperatorRunCommands>();
            builder.Services.AddScoped<OperatorDataCommands>();
            builder.Services.AddScoped<IOperatorDataManagement, OperatorDataManagement>();
            builder.Services.AddScoped<IOperatorReportManagement, OperatorReportManagement>();
            builder.Services.AddSingleton<IModuleCreationOrder>(new ModuleCreationOrder(context));
            builder.Services.AddSingleton<IModuleIdentity, ClaimModuleIdentity>();
            builder.Services.AddSingleton(serviceUsers ?? Substitute.For<IModuleServiceUserAuthorization>());
            var monitor = Substitute.For<IOptionsMonitor<OperatorUploadConfiguration>>();
            monitor.CurrentValue.Returns(uploads ?? new OperatorUploadConfiguration());
            builder.Services.AddSingleton(monitor);
            var snapshot = Substitute.For<IOptionsSnapshot<OperatorUploadConfiguration>>();
            snapshot.Value.Returns(uploads ?? new OperatorUploadConfiguration());
            builder.Services.AddSingleton(snapshot);
            builder.Services.AddOptions<OperatorBuiltInNodeConfiguration>();
            builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
            builder.Services.AddHostedService<OperatorExecutionDrainService>();
            var descriptor = catalogExecutor
                ? OperatorModule.Descriptor with { ServiceContributions = [OperatorExecutorContribution.For<EchoExecutor>()] }
                : OperatorModule.Descriptor;
            if (catalogExecutor)
            {
                builder.Services.AddSingleton((EchoExecutor)executor);
            }
            else
            {
                builder.Services.AddSingleton<IOperatorNodeExecutor>(executor);
            }
            builder.Services.AddModule(descriptor);
            builder.Services.AddSingleton<ModuleAvailability>();
            var application = builder.Build();
            application.UseAuthentication();
            application.UseAuthorization();
            application.UseOperator();
            await application.StartAsync();
            var address = application.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.Single();
            return new TestServer(application, new HttpClient { BaseAddress = new Uri(address) }, builder.Configuration);
        }

        public async Task<HttpResponseMessage> Post(
            string path,
            object body,
            bool authenticated,
            string[]? grants = null,
            CancellationToken cancellationToken = default)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            if (authenticated)
            {
                request.Headers.Add("X-Test-Authenticated", "true");
                if (grants is { Length: > 0 })
                {
                    request.Headers.Add("X-Test-Grants", string.Join(',', grants));
                }
            }

            return await Client.SendAsync(request, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Application.DisposeAsync();
        }
    }

    private sealed class ClaimModuleIdentity : IModuleIdentity
    {
        public Task<Guid?> UserId(HttpContext httpContext)
        {
            var value = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Task.FromResult(Guid.TryParse(value, out var userId) ? (Guid?)userId : null);
        }
    }

    private sealed class GrantAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Authenticated", out var authenticated)
                || authenticated != "true")
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, UserId.ToString())
            };
            claims.AddRange(Request.Headers["X-Test-Grants"].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(grant => new Claim("grant", grant)));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
