using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Configuration;
using Behind.Operator.Common;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorDataWebApiTests
{
    [Fact]
    public async Task RecordsRequireGrantsAndPreserveRevisionsAndDeletion()
    {
        await using var database = await OperatorManualExecutionHttpTests.TestDatabase.Create();
        await using var server = await OperatorManualExecutionHttpTests.TestServer.Start(
            database.Context, new OperatorManualExecutionHttpTests.EchoExecutor());
        var model = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Dataset",
            new OperatorDataModelDefinition(
            [
                new OperatorDataField("id", OperatorDataType.Text, true, true),
                new OperatorDataField("value", OperatorDataType.Number, true, false)
            ]));
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorEntityCommands(database.Context, database.Context.RunStorage).Save(model, 0));
        var collection = $"/operator/data-models/{model.Id.Key}/records";
        var save = $"/operator/data-models/{model.Id.Key}/versions/1/records";
        var body = new { expectedVersion = 0, expectedKey = (Guid?)null, values = new
        {
            id = new { kind = "text", value = "sensitive-id" },
            value = new { kind = "number", value = 42 }
        } };
        Assert.True(ValidBody("dataSaveRequest", JsonSerializer.SerializeToNode(body)!));
        Assert.False(ValidBody("dataSaveRequest", JsonNode.Parse("""{"expectedVersion":1,"values":{}}""")!));
        using (var anonymous = await server.Client.GetAsync(collection))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        using (var denied = await server.Post(save, body, true, ["Operator.Read"]))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var created = await server.Post(save, body, true, ["Operator.Write"]);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal("no-store", created.Headers.CacheControl!.ToString());
        var first = JsonNode.Parse(await created.Content.ReadAsStringAsync())!;
        Assert.True(ValidBody("dataSaved", first));
        var id = first["id"]!.GetValue<Guid>();
        Assert.True(first["changed"]!.GetValue<bool>());
        using (var duplicate = await server.Post(save, body, true, ["Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        }
        var update = new { expectedVersion = 1, expectedKey = id, values = new
        {
            id = new { kind = "text", value = "sensitive-id" },
            value = new { kind = "number", value = 43 }
        } };
        using var updated = await server.Post(save, update, true, ["Operator.Write"]);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(2, JsonNode.Parse(await updated.Content.ReadAsStringAsync())!["version"]!.GetValue<long>());
        using (var stale = await server.Post(save, update, true, ["Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }
        using (var missingFields = await server.Post(save, new { values = body.values }, true, ["Operator.Write"]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingFields.StatusCode);
        }
        using var malformedRequest = new HttpRequestMessage(HttpMethod.Post, save)
        {
            Content = new StringContent("""{"expectedVersion":0,"values":{"id":{"kind":"text","value":"a"},"id":{"kind":"text","value":"b"},"value":{"kind":"number","value":2}}}""",
                Encoding.UTF8, "application/json")
        };
        Authenticate(malformedRequest, "Operator.Write");
        using (var malformed = await server.Client.SendAsync(malformedRequest))
        {
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        }
        using (var listing = await Get(server.Client, collection, "Operator.Read"))
        {
            Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
            Assert.Equal("no-store", listing.Headers.CacheControl!.ToString());
            var json = JsonNode.Parse(await listing.Content.ReadAsStringAsync())!;
            Assert.True(ValidBody("dataList", json));
            Assert.Equal(2, json["records"]!["items"]![0]!["version"]!.GetValue<long>());
            Assert.DoesNotContain("sensitive-id", json.ToJsonString());
        }
        using (var old = await Get(server.Client, $"{collection}/{id}/versions/1", "Operator.Read"))
        {
            Assert.Equal(HttpStatusCode.OK, old.StatusCode);
            var json = JsonNode.Parse(await old.Content.ReadAsStringAsync())!;
            Assert.True(ValidBody("dataRecord", json));
            Assert.Equal(42, json["values"]!["value"]!["value"]!.GetValue<int>());
            Assert.Equal("sensitive-id", json["values"]!["id"]!["value"]!.GetValue<string>());
        }
        using (var other = await Get(server.Client, $"/operator/data-models/{Guid.NewGuid()}/records/{id}/versions/1", "Operator.Read"))
        {
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        }
        using (var history = await Get(server.Client, $"{collection}/{id}/versions", "Operator.Read"))
        {
            var json = JsonNode.Parse(await history.Content.ReadAsStringAsync())!;
            Assert.True(ValidBody("dataHistory", json));
            Assert.Equal(2, json["versions"]!.AsArray().Count);
        }

        using (var delete = await server.Post($"{collection}/{id}/delete", new { }, true, ["Operator.Delete"]))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }
        using (var deletedDenied = await Get(server.Client, collection + "?deleted=true", "Operator.Read"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deletedDenied.StatusCode);
        }
        using (var deletedList = await Get(server.Client, collection + "?deleted=true", "Operator.Read,RawDatabase.Manage"))
        {
            Assert.Single(JsonNode.Parse(await deletedList.Content.ReadAsStringAsync())!["records"]!["items"]!.AsArray());
        }
        using (var restore = await server.Post($"{collection}/{id}/restore", new { }, true, ["RawDatabase.Manage"]))
        {
            Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
        }
        using (var delete = await server.Post($"{collection}/{id}/delete", new { }, true, ["Operator.Delete"]))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }
        using (var hardDelete = await server.Post($"{collection}/{id}/hard/delete", new { }, true, ["RawDatabase.Manage"]))
        {
            Assert.Equal(HttpStatusCode.NoContent, hardDelete.StatusCode);
        }
    }

    private static bool ValidBody(string definition, JsonNode value)
    {
        var schema = JsonSchemas.Describe("operator-api-1.0.0");
        schema.Remove("anyOf");
        schema["$ref"] = $"#/$defs/{definition}";
        var definitions = schema["$defs"]!.AsObject();
        definitions["uuid"] = JsonSchemas.Describe("operator-graph-1.0.0")["$defs"]!["uuid"]!.DeepClone();
        var graph = JsonSchemas.Describe("operator-graph-1.0.0");
        JsonSchemas.RebaseReferences(graph, "/$defs/graph");
        definitions["graph"] = graph;
        definitions["values"]!["additionalProperties"]!["$ref"] = "#/$defs/graph/$defs/value";
        return Json.Schema.JsonSchema.FromText(schema.ToJsonString()).Evaluate(value).IsValid;
    }

    private static async Task<HttpResponseMessage> Get(HttpClient client, string path, string grants)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        Authenticate(request, grants);
        return await client.SendAsync(request);
    }

    private static void Authenticate(HttpRequestMessage request, string grants)
    {
        request.Headers.Add("X-Test-Authenticated", "true");
        request.Headers.Add("X-Test-Grants", grants);
    }
}
