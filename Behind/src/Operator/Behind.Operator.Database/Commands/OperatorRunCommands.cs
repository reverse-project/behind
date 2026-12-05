using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Database;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Database.Commands;

public sealed class OperatorRunCommands(IOperatorContext context)
    : OperatorRevisionCommands<OperatorRunRecord>(context, "OperatorRuns")
{
    public Task<VersionedSaveResult> Save(
        OperatorRun state, long expectedVersion, CancellationToken cancellationToken = default) =>
        SaveRevision(new OperatorRunRecord(state), state.Id, expectedVersion, cancellationToken);

    protected override async Task<Option<string>> Prepare(OperatorRunRecord record, CancellationToken cancellationToken)
    {
        var state = record.State;
        if (state.GraphId.Key == Guid.Empty || state.GraphId.Version < 1
            || state.Context.IdentityId == Guid.Empty || string.IsNullOrWhiteSpace(state.Context.CorrelationId)
            || !Enum.IsDefined(state.Context.Trigger) || !Enum.IsDefined(state.Stage) || !Enum.IsDefined(state.Status)
            || state.Context.Clock.Offset != TimeSpan.Zero || state.Outcomes.IsDefault)
        {
            return Some("operator.database.invalidRun");
        }
        using var scope = Context.SoftDelete.IncludeDeleted();
        var graph = await Context.OperatorGraphs.OfVersion(state.GraphId).SingleOrDefaultAsync(cancellationToken);
        if (graph is null)
        {
            return Some("operator.database.missingGraphRevision");
        }
        if (state.ClassificationEnabled != graph.Document.Graph.Classification.Match(() => false, _ => true))
        {
            return Some("operator.database.invalidRun");
        }
        var previous = await Context.OperatorRuns.OfKey(state.Id.Key)
            .OrderByDescending(row => EF.Property<long>(row, VersionedColumns.Version))
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is not null && (previous.State.GraphId != state.GraphId || previous.State.Context != state.Context))
        {
            return Some("operator.database.changedRunIdentity");
        }
        if (previous is not null)
        {
            var prefix = state with
            {
                Id = previous.State.Id,
                Stage = previous.State.Stage,
                Status = previous.State.Status,
                Outcomes = state.Outcomes.Take(previous.State.Outcomes.Length).ToImmutableArray(),
                Classification = previous.State.Classification,
                Diagnostic = previous.State.Diagnostic
            };
            if (previous.State.Status != OperatorRunStatus.Running || state.Stage < previous.State.Stage
                || !JsonNode.DeepEquals(JsonNode.Parse(OperatorRunValueConverter.Serialize(previous.State)),
                    JsonNode.Parse(OperatorRunValueConverter.Serialize(prefix))))
            {
                return Some("operator.database.invalidRunTransition");
            }
        }
        OperatorRunValueConverter.Serialize(state);
        return None;
    }

    protected override void Stamp(OperatorRunRecord record)
    {
        var entry = Context.Context.Entry(record);
        entry.Property("GraphKey").CurrentValue = record.State.GraphId.Key;
        entry.Property("GraphVersion").CurrentValue = record.State.GraphId.Version;
    }
}
