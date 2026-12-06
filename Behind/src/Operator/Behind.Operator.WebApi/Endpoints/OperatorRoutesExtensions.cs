using Behind.Common.WebApi;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.Operator.WebApi.Endpoints;

public static class OperatorRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapOperatorEndpoints()
        {
            application.MapOperatorEntityEndpoints();
            application.MapOperatorDataEndpoints();
            application.MapOperatorReportEndpoints();
            application.MapOperatorConnections();
            application.MapGet("/operator/upload-sites", OperatorUploadEndpoints.List)
                .WithSummary("List configured Operator upload sites")
                .RequireAuthorization(OperatorModule.UploadReadGrant)
                .Produces<IReadOnlyList<OperatorUploadSiteResponse>>().Produces(401).Produces(403).Produces(503);
            application.MapPost("/operator/upload-sites/{id:guid}/runs", OperatorUploadEndpoints.Upload)
                .AddEndpointFilter<OperatorExecutionDrainFilter>()
                .WithSummary("Upload a batch and run its pinned graph")
                .WithDescription("Accepts multipart files and optional typed inputs. All files belong to one run.")
                .Accepts<OperatorUploadMultipartRequest>("multipart/form-data")
                .RequireAuthorization(OperatorModule.UploadReadGrant, OperatorModule.UploadWriteGrant)
                .Produces<OperatorExecuteResponse>().Produces<OperatorExecutionErrorResponse>(400)
                .Produces<OperatorExecutionErrorResponse>(413).Produces<OperatorExecutionErrorResponse>(500)
                .Produces(401).Produces(403).Produces(404).Produces(415).Produces(503);
            application.MapGet("/operator/graphs", OperatorEndpoints.List)
                .WithSummary("List Operator graphs")
                .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorGraphsResponse>().Produces(401).Produces(403);
            application.MapGet("/operator/graphs/{id:guid}", OperatorEndpoints.Get)
                .WithSummary("Read the latest Operator graph")
                .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorGraphMapDocument>().Produces(401).Produces(403).Produces(404);
            application.MapGet("/operator/graphs/{id:guid}/versions", OperatorEndpoints.History)
                .WithSummary("List graph revisions and the active revision")
                .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorGraphHistoryResponse>().Produces(401).Produces(403).Produces(404).Produces(500);
            application.MapGet("/operator/graphs/{id:guid}/versions/{version:long}", OperatorEndpoints.GetVersion)
                .WithSummary("Read a saved graph revision")
                .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorGraphMapDocument>().Produces(400).Produces(401).Produces(403).Produces(404);
            application.MapPost("/operator/graphs/{id:guid}/versions/{version:long}/activate", OperatorEndpoints.ActivateVersion)
                .WithSummary("Select the active graph revision")
                .RequireAuthorization(OperatorModule.WriteGrant).Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404).Produces<VersionedConflictResponse>(409);
            application.MapPost("/operator/graph-maps", OperatorGraphMapEndpoints.Save)
                .WithSummary("Save a graph map revision")
                .RequireAuthorization(OperatorModule.WriteGrant).Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404).Produces<VersionedConflictResponse>(409);
            application.MapPost("/operator/graph-maps/validate", OperatorGraphMapEndpoints.Validate)
                .WithSummary("Validate an unsaved graph map")
                .WithDescription("Resolves active reusable entities and pinned child graphs, then validates against capabilities available to the caller without saving or executing.")
                .Accepts<OperatorGraphMapValidateRequest>("application/json")
                .RequireAuthorization(OperatorModule.WriteGrant).Produces<OperatorValidationResponse>().Produces(400).Produces(401).Produces(403);
            application.MapPost("/operator/graphs/{id:guid}/versions/{version:long}/runs", OperatorEndpoints.Execute)
                .AddEndpointFilter<OperatorExecutionDrainFilter>()
                .WithSummary("Execute a saved pinned Operator graph revision")
                .WithDescription("Runs the exact saved graph and pinned child revisions using caller-authorized web capabilities. Responses omit all input and output values.")
                .Accepts<OperatorExecuteRequest>("application/json")
                .RequireAuthorization(OperatorModule.WriteGrant)
                .Produces<OperatorExecuteResponse>()
                .Produces<OperatorExecutionErrorResponse>(400)
                .Produces<OperatorExecutionErrorResponse>(500)
                .Produces(401).Produces(403).Produces(404).Produces(415).Produces(503);
            application.MapGet("/operator/capabilities", OperatorEndpoints.Capabilities)
                .WithSummary("List available Operator capabilities")
                .RequireAuthorization(OperatorModule.ReadGrant).Produces<IReadOnlyList<OperatorCapabilityResponse>>().Produces(401).Produces(403);
            application.MapPost("/operator/graphs/{id:guid}/delete", OperatorEndpoints.Delete)
                .WithSummary("Soft-delete a graph")
                .RequireAuthorization(OperatorModule.DeleteGrant).Produces(204).Produces(401).Produces(403).Produces(404);
            application.MapPost("/operator/graphs/{id:guid}/restore", OperatorEndpoints.Restore)
                .WithSummary("Restore a deleted graph")
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant).Produces(204).Produces(401).Produces(403).Produces(404);
            application.MapPost("/operator/graphs/{id:guid}/hard/delete", OperatorEndpoints.HardDelete)
                .WithSummary("Permanently delete a graph")
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant).Produces(204).Produces(401).Produces(403).Produces(404).Produces(409);
        }
    }
}
