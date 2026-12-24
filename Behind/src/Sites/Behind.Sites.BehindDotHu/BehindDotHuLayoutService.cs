using System.Runtime.CompilerServices;
using Behind.Common.Modules;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Layouts;
using Microsoft.Extensions.Options;

[assembly: InternalsVisibleTo("Behind.Tests")]

namespace Behind.Sites.BehindDotHu;

public sealed class BehindDotHuLayoutService(
    IOptions<BackendConfiguration> backend,
    ModuleCatalog modules) : ILayoutService, IDisposable
{
    private readonly LayoutService inner = new(backend, modules);
    private readonly SemaphoreSlim gate = new(1, 1);
    internal Func<Task> ReadSnapshotBoundary { get; set; } = () => Task.CompletedTask;
    internal Action SaveAcquired { get; set; } = () => { };

    public async Task<LayoutConfiguration> Read(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            var directory = backend.Value.DataDirectory;
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("Backend:DataDirectory must be configured.");
            }

            var configuration = await inner.Read(cancellationToken);
            await ReadSnapshotBoundary();
            return File.Exists(Path.Combine(directory, "layouts.json"))
                ? configuration
                : HomeLayout();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<LayoutSaveResult> Save(
        LayoutConfiguration configuration,
        bool manageDeleted,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            SaveAcquired();
            return await inner.Save(configuration, manageDeleted, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        gate.Dispose();
        inner.Dispose();
    }

    private static LayoutConfiguration HomeLayout()
    {
        var standard = new LayoutConfiguration();
        return standard with
        {
            Layouts =
            [
                ..standard.Layouts,
                new SiteLayout
                {
                    Id = "behind-home",
                    Name = "Behind home",
                    Sections =
                    [
                        new() { Width = "full", Widgets = [new() { Id = "home-header", Type = "core.header" }] },
                        new()
                        {
                            Columns = 12,
                            CssClass = "bh-home-grid",
                            Widgets =
                            [
                                new()
                                {
                                    Id = "home-hero",
                                    Type = "fansub.header",
                                    Title = "Kiemelt projektek",
                                    CssClass = "bh-home-hero",
                                    ColumnSpan = 8
                                },
                                new()
                                {
                                    Id = "home-downloads",
                                    Type = "fansub.releases",
                                    Title = "Friss letöltések",
                                    CssClass = "bh-home-downloads",
                                    Column = 9,
                                    ColumnSpan = 4
                                }
                            ]
                        },
                        new()
                        {
                            Columns = 12,
                            Rows = 2,
                            CssClass = "bh-home-grid",
                            Widgets =
                            [
                                new()
                                {
                                    Id = "home-menu",
                                    Type = "core.menu-vertical",
                                    Title = "Navigáció",
                                    CssClass = "bh-home-menu",
                                    ColumnSpan = 3
                                },
                                new()
                                {
                                    Id = "home-news",
                                    Type = "core.news",
                                    Title = "Friss hírek",
                                    CssClass = "bh-home-news",
                                    Column = 4,
                                    ColumnSpan = 9
                                },
                                new()
                                {
                                    Id = "home-chat",
                                    Type = "core.chat",
                                    Title = "Dumaláda",
                                    CssClass = "bh-home-chat",
                                    Row = 2,
                                    ColumnSpan = 3
                                },
                                new()
                                {
                                    Id = "home-content",
                                    CssClass = "bh-home-content",
                                    Row = 2,
                                    Column = 4,
                                    ColumnSpan = 9
                                }
                            ]
                        },
                        new() { Width = "full", Widgets = [new() { Id = "home-footer", Type = "core.footer" }] }
                    ]
                }
            ],
            Assignments = [new("#/", "behind-home")]
        };
    }
}
