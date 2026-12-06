using System.Security.Claims;
using Behind.Common;
using Behind.Common.WebApi;
using Behind.Core.Database;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Scheduling;

public sealed class VfsCleanupScheduledAction(VfsReconciler reconciler) : IScheduledAction
{
    public static ScheduledActionDescriptor ActionDescriptor { get; } =
        new("core.vfs-cleanup", "schedules.vfsCleanup.action", []);

    public ScheduledActionDescriptor Descriptor => ActionDescriptor;

    public Task<IReadOnlyList<ScheduledActionOption>> Options(
        ClaimsPrincipal user, string parameter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ScheduledActionOption>>([]);

    public Task<Option<string>> Validate(
        ClaimsPrincipal user, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken) =>
        Task.FromResult<Option<string>>(None);

    public async Task<ScheduledActionResult> Run(
        ScheduledActionInvocation invocation, CancellationToken cancellationToken)
    {
        var result = await reconciler.Run(cancellationToken);
        return new ScheduledActionResult(true,
            $"Examined {result.Examined} VFS files, removed {result.Removed}, and left {result.Unrecognized} unrecognized paths.", None);
    }
}
