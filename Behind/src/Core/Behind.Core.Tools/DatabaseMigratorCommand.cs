using Behind.Common;

namespace Behind.Core.Tools;

public sealed record DatabaseMigratorCommandRequest(
    Option<string> SourceKey,
    Option<string> SourceConnectionString,
    string SourceProvider,
    Option<string> TargetKey,
    Option<string> TargetConnectionString,
    string TargetProvider,
    string ConfigurationDirectory);

public interface IDatabaseMigratorCommand
{
    Task<int> RunAsync(DatabaseMigratorCommandRequest request, CancellationToken cancellationToken);
}
