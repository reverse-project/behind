using System.Diagnostics;
using System.Text.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Behind.Core.WebApi;
using Behind.Operator.WebApi;

namespace Behind.Tests.Operator;

public class OperatorFrontendTests
{
    [Fact]
    public async Task UploadSitesCanBeEditedInSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        var root = Path.GetFullPath(Path.Combine(directory.FullName, "../.."));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "Operator/OperatorUploadSettingsFrontend.test.js"));
        start.ArgumentList.Add(Path.Combine(root, "src/Core/Behind.Core.WebApi/Frontend"));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public async Task UploadBatchAndSessionResetClearFileSelection()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        var root = Path.GetFullPath(Path.Combine(directory.FullName, "../.."));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "Operator/OperatorUploadFrontend.test.js"));
        start.ArgumentList.Add(Path.Combine(root, "src/Core/Behind.Core.WebApi/Frontend"));
        start.ArgumentList.Add(Path.Combine(root, "src/Operator/Behind.Operator.WebApi/Frontend/modules/operator"));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public void EntityVersionSelectorSurvivesTranslation()
    {
        var catalog = ModuleCatalog.Create([OperatorModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var file = EmbeddedFrontend.CreateFileProvider(null, catalog)
            .GetFileInfo("modules/operator/views/entity-editor.html");
        using var reader = new StreamReader(file.CreateReadStream());
        var document = new HtmlParser().ParseDocument(reader.ReadToEnd());
        var label = document.QuerySelector("label:has(select[data-bind*='options: versions'])");
        Assert.NotNull(label);
        Assert.DoesNotContain("t:", label.GetAttribute("data-bind") ?? "");
        Assert.NotNull(label.QuerySelector("span[data-bind*='operator.entityManager.version']"));
    }

    [Fact]
    public void EditorVirtualBindingsAreClosedWithinTheSameParent()
    {
        var catalog = ModuleCatalog.Create([OperatorModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var file = EmbeddedFrontend.CreateFileProvider(null, catalog)
            .GetFileInfo("modules/operator/views/editor.html");
        using var reader = new StreamReader(file.CreateReadStream());
        var document = new HtmlParser().ParseDocument(reader.ReadToEnd());

        static void Check(INode parent)
        {
            var open = new Stack<string>();
            foreach (var child in parent.ChildNodes)
            {
                if (child is IComment comment)
                {
                    var text = comment.Data.Trim();
                    if (text.StartsWith("ko ", StringComparison.Ordinal)) { open.Push(text); }
                    else if (text == "/ko")
                    {
                        Assert.True(open.Count > 0, $"Unmatched Knockout closing marker in {parent.NodeName}.");
                        open.Pop();
                    }
                }
                Check(child);
            }
            Assert.True(open.Count == 0, $"Unclosed Knockout binding in {parent.NodeName}: {string.Join(", ", open)}");
        }

        Check(document);
    }

    [Fact]
    public async Task ReportsExploreCapturedDataAndClearOnSessionChanges()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        var root = Path.GetFullPath(Path.Combine(directory.FullName, "../.."));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "Operator/OperatorReportFrontend.test.js"));
        start.ArgumentList.Add(Path.Combine(root, "src/Core/Behind.Core.WebApi/Frontend"));
        start.ArgumentList.Add(Path.Combine(root, "src/Operator/Behind.Operator.WebApi/Frontend/modules/operator"));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public async Task DatasetEditorHandlesRevisionsAndSessionChanges()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        var root = Path.GetFullPath(Path.Combine(directory.FullName, "../.."));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "Operator/OperatorDataFrontend.test.js"));
        start.ArgumentList.Add(Path.Combine(root, "src/Core/Behind.Core.WebApi/Frontend"));
        start.ArgumentList.Add(Path.Combine(root, "src/Operator/Behind.Operator.WebApi/Frontend/modules/operator"));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public async Task ReusableEntityEditorHandlesHistoryAndConflicts()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        var root = Path.GetFullPath(Path.Combine(directory.FullName, "../.."));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "Operator/OperatorEntityFrontend.test.js"));
        start.ArgumentList.Add(Path.Combine(root, "src/Core/Behind.Core.WebApi/Frontend"));
        start.ArgumentList.Add(Path.Combine(root, "src/Operator/Behind.Operator.WebApi/Frontend/modules/operator"));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public async Task EditorPreservesGraphsAndHandlesRevisions()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var root = Path.GetFullPath(Path.Combine(directory.FullName, "../.."));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "Operator/OperatorFrontend.test.js"));
        start.ArgumentList.Add(Path.Combine(root, "src/Core/Behind.Core.WebApi/Frontend"));
        start.ArgumentList.Add(Path.Combine(root, "src/Operator/Behind.Operator.WebApi/Frontend/modules/operator"));
        start.ArgumentList.Add(Path.Combine(root, "docs/schemas/operator-graph-map-1.0.0.schema.json"));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public void EmbeddedEditorAndSchemaAreAvailableOnlyWithTheModule()
    {
        var catalog = ModuleCatalog.Create([OperatorModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var installed = EmbeddedFrontend.CreateFileProvider(null, catalog);
        var empty = EmbeddedFrontend.CreateFileProvider(null, ModuleCatalog.Empty);
        foreach (var path in new[] { "controllers/editor.js", "viewmodels/editor.js", "views/editor.html",
            "models/graphform.js", "models/numbers.js", "models/operator.js", "models/canvas.js",
            "styles/operator.css", "operator-graph-1.0.0.schema.json", "operator-graph-1.1.0.schema.json",
            "operator-graph-map-1.0.0.schema.json",
            "models/graphmap.js",
            "controllers/entities.js", "viewmodels/entities.js", "views/entities.html", "views/entity-editor.html",
            "models/entities.js", "models/entityform.js", "models/entityeditorcomponent.js",
            "models/datarecords.js", "models/datarecordscomponent.js", "viewmodels/datarecords.js", "views/datarecords.html",
            "controllers/reports.js", "viewmodels/reports.js", "views/reports.html", "styles/reports.css",
            "controllers/uploads.js", "viewmodels/uploads.js", "views/uploads.html",
            "models/reports.js", "models/reportexplorer.js", "models/reportexplorercanvas.js",
            "locales/en-US.json", "locales/hu-HU.json" })
        {
            var file = "modules/operator/" + path;
            Assert.True(installed.GetFileInfo(file).Exists, file);
            Assert.False(empty.GetFileInfo(file).Exists, file);
        }

        Assert.All(OperatorModule.Descriptor.Routes,
            route => Assert.True(installed.GetFileInfo(route.Controller + ".js").Exists));
        var locales = new[] { "en-US", "hu-HU" }.Select(code =>
        {
            using var stream = installed.GetFileInfo($"modules/operator/locales/{code}.json").CreateReadStream();
            return JsonDocument.Parse(stream).RootElement.GetProperty("messages")
                .EnumerateObject().Select(property => property.Name).Order().ToArray();
        }).ToArray();
        Assert.Equal(locales[0], locales[1]);
        Assert.Contains("operator.administration", locales[0]);
        foreach (var code in new[] { "en-US", "hu-HU" })
        {
            using var stream = installed.GetFileInfo($"modules/operator/locales/{code}.json").CreateReadStream();
            using var locale = JsonDocument.Parse(stream);
            Assert.Equal("Operator", locale.RootElement.GetProperty("messages").GetProperty("operator.administration").GetString());
        }
    }
}
