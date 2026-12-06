using Behind.Common.Configuration;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Reader;

namespace Behind.Operator.WebApi;

internal sealed class OperatorOpenApi(IOptionsMonitor<OpenApiOptions> options) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return Task.CompletedTask;
        }
        foreach (var (name, resource) in new[]
                 {
                     ("OperatorGraphMapDocument", "operator-graph-map-1.0.0"),
                     ("OperatorEntityDocument", "operator-entity-1.0.0")
                 })
        {
            if (!schemas.ContainsKey(name) && name != "OperatorGraphMapDocument")
            {
                continue;
            }
            if (options.Get(context.DocumentName).OpenApiVersion < OpenApiSpecVersion.OpenApi3_1)
            {
                throw new InvalidOperationException("The Operator document schemas require OpenAPI 3.1 or later.");
            }
            var source = JsonSchemas.Describe(resource);
            JsonSchemas.RebaseReferences(source, "/components/schemas/" + name);
            var schema = new OpenApiJsonReader().ReadFragment<OpenApiSchema>(
                source, OpenApiSpecVersion.OpenApi3_1, document, out var diagnostic);
            if (schema is null || diagnostic.Errors.Count > 0)
            {
                throw new InvalidOperationException("The Operator schema could not be exported to OpenAPI: " +
                    string.Join("; ", diagnostic.Errors.Select(error => error.Message)));
            }
            schemas[name] = schema;
        }
        return Task.CompletedTask;
    }
}
