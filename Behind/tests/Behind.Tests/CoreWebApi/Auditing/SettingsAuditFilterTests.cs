using System.Text.Json;
using Behind.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Converters;
using Behind.Core.WebApi.Auditing;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.MagicLinks;
using Behind.Core.WebApi.Settings;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.Auditing;

public sealed class SettingsAuditFilterTests : IDisposable
{
    private readonly string directory = Path.Combine(Environment.CurrentDirectory, ".settings-audit-" + Guid.NewGuid().ToString("N"));
    private readonly TestDbContextFactory factory = new();
    private readonly Guid actor;
    private readonly Guid behalf;
    private readonly IOptions<SecurityConfiguration> security =
        Options.Create(new SecurityConfiguration(false, None, None, None));

    public SettingsAuditFilterTests()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(PathOf("backend.json"), """{"Backend":{"Comments":{"News":true}}}""");
        File.WriteAllText(PathOf("security.json"), """{"Security":{"Jwt":{"Issuer":"before","SigningKey":"old-secret"}}}""");
        File.WriteAllText(PathOf("email.json"), """{"Email":{"Provider":"Logger"}}""");
        File.WriteAllText(PathOf("appsettings.json"), """{"Serilog":{"MinimumLevel":{"Default":"Information"}}}""");
        using var seed = factory.CreateContext();
        actor = DatabaseSeedHelper.SeedHumanUserAsync(seed, "actor@test.com").GetAwaiter().GetResult();
        behalf = DatabaseSeedHelper.SeedHumanUserAsync(seed, "behalf@test.com").GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        factory.Dispose();
        Directory.Delete(directory, true);
    }

    private string PathOf(string name) => Path.Combine(directory, name);
    private ConfigurationFileCatalog Catalog => ConfigurationFileCatalog.For(directory);
    private AuditActor Actor => new(Some(actor), Some(behalf));

    private async Task<object?> Invoke(string file, object request, Func<Task<IResult>> operation,
        AbstractCoreContext? database = null)
    {
        await using var owned = database is null ? factory.CreateAuditedContext(Actor) : null;
        var filter = new SettingsAuditFilter(Catalog, security, database ?? owned!,
            new FixedAuditActorProvider(Actor), TimeProvider.System);
        var http = new DefaultHttpContext();
        http.Request.RouteValues["file"] = file;
        var invocation = new DefaultEndpointFilterInvocationContext(http, request);
        return await filter.InvokeAsync(invocation, async _ => await operation());
    }

    private async Task<List<(AuditLogEntry Entry, Guid? User, Guid? Behalf)>> Rows()
    {
        await using var database = factory.CreateContext();
        var rows = await database.AuditLogEntries.AsNoTracking()
            .Where(entry => entry.EntityName == SettingsAuditFilter.EntityName)
            .Select(entry => new
            {
                Entry = entry,
                User = EF.Property<Guid?>(entry, "UserId"),
                Behalf = EF.Property<Guid?>(entry, "BehalfOfId")
            }).ToListAsync();
        return rows.Select(row => (row.Entry, row.User, row.Behalf)).ToList();
    }

    private static SettingsUpdateRequest Request(string path, string json) =>
        new(new Dictionary<string, JsonElement> { [path] = JsonDocument.Parse(json).RootElement.Clone() });

    [Fact]
    public async Task GenericUpdateRecordsOnlyChangedFieldAndImpersonation()
    {
        var request = Request("Security:Jwt:Issuer", "\"new-private-value\"");
        var result = await Invoke("security.json", request, () => SettingsEndpoints.Update(
            "security.json", request, Catalog, TestLocales.Embedded, security,
            NullLogger<SettingsEndpoints>.Instance, default));
        Assert.IsType<NoContent>(result);

        var row = Assert.Single(await Rows());
        Assert.Equal("security.json", row.Entry.EntityKey);
        Assert.Equal(actor, row.User);
        Assert.Equal(behalf, row.Behalf);
        var difference = Assert.Single(Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences);
        Assert.Equal("Security:Jwt:Issuer", difference.PropertyName);
        Assert.Null(difference.OldValue);
        Assert.Null(difference.NewValue);
        Assert.DoesNotContain("new-private-value", JsonSerializer.Serialize(difference), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectedAndUnchangedUpdatesProduceNoEntries()
    {
        var unchanged = Request("Backend:Comments:News", "true");
        var rejected = Request("Backend:ForwardedHeaders:Enabled", "true");
        Assert.IsType<NoContent>(await Invoke("backend.json", unchanged, () => SettingsEndpoints.Update(
            "backend.json", unchanged, Catalog, TestLocales.Embedded, security, NullLogger<SettingsEndpoints>.Instance, default)));
        Assert.IsType<BadRequest>(await Invoke("backend.json", rejected, () => SettingsEndpoints.Update(
            "backend.json", rejected, Catalog, TestLocales.Embedded, security, NullLogger<SettingsEndpoints>.Instance, default)));
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task MissingAppSettingsValuesAndUnknownActionsAreRejectedWithoutAuditing()
    {
        var update = new SettingsUpdateRequest(null!);
        Assert.IsType<BadRequest>(await Invoke("appsettings.json", update, () => SettingsEndpoints.Update(
            "appsettings.json", update, Catalog, TestLocales.Embedded, security,
            NullLogger<SettingsEndpoints>.Instance, default)));
        var action = new SettingsActionRequest("Backend:UnknownAction");
        Assert.IsType<BadRequest>(await Invoke("backend.json", action, () => SettingsEndpoints.Generate(
            "backend.json", action, Catalog, security, NullLogger<SettingsEndpoints>.Instance, default)));

        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task SpecializedEditorsAndGeneratedSettingsRecordNamesWithoutValues()
    {
        var forwarded = new ForwardedHeadersSettings(true, ["192.0.2.8"], 2);
        Assert.IsType<NoContent>(await Invoke("backend.json", forwarded, () => SettingsEndpoints.UpdateForwardedHeaders(
            forwarded, Catalog, security, NullLogger<SettingsEndpoints>.Instance, default)));

        var oidc = new OidcSettings
        {
            Providers = [new OidcProviderSettings { Id = "private-provider", DisplayName = "private-provider",
                Authority = "https://example.test", ClientId = "client-value", ClientSecret = "oidc-secret" }]
        };
        Assert.IsType<NoContent>(await Invoke("security.json", oidc, () => OidcSettingsEndpoints.Update(
            oidc, Catalog, security, NullLogger<OidcSettingsEndpoints>.Instance, new DefaultHttpContext(), default)));

        var generate = new SettingsActionRequest("Security:Jwt:SigningKey");
        Assert.IsType<JsonHttpResult<SettingsActionResponse>>(await Invoke("security.json", generate,
            () => SettingsEndpoints.Generate("security.json", generate, Catalog, security,
                NullLogger<SettingsEndpoints>.Instance, default)));

        var rows = await Rows();
        Assert.Equal(3, rows.Count);
        var all = JsonSerializer.Serialize(rows.SelectMany(row =>
            Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences));
        Assert.Contains("Security:Oidc:Providers:*:ClientSecret", all);
        Assert.Contains("Backend:ForwardedHeaders:KnownForwarders", all);
        Assert.Contains("Security:Jwt:SigningKey", all);
        Assert.DoesNotContain("oidc-secret", all);
        Assert.DoesNotContain("private-provider", all);
        Assert.DoesNotContain("192.0.2.8", all);
        Assert.DoesNotContain("client-value", all);
    }

    [Fact]
    public async Task OrdinalRoleMappingKeyChangesRecordTheGenericFieldWithoutValues()
    {
        await File.WriteAllTextAsync(PathOf("security.json"), """
            {"Security":{"Oidc":{"Providers":[{"Id":"company","RoleMappings":{"writers":["Editor"]}}]}}}
            """);
        var oidc = new OidcSettings
        {
            Providers =
            [
                new OidcProviderSettings
                {
                    Id = "company",
                    DisplayName = "Company",
                    Authority = "https://example.test",
                    ClientId = "client",
                    RoleMappings = new(StringComparer.Ordinal) { ["Writers"] = ["Editor"] }
                }
            ]
        };

        Assert.IsType<NoContent>(await Invoke("security.json", oidc, () =>
        {
            File.WriteAllText(PathOf("security.json"), """
                {"Security":{"Oidc":{"Providers":[{"Id":"company","RoleMappings":{"Writers":["Editor"]}}]}}}
                """);
            return Task.FromResult<IResult>(Results.NoContent());
        }));

        var row = Assert.Single(await Rows());
        var differences = Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences;
        var difference = Assert.Single(differences,
            item => item.PropertyName == "Security:Oidc:Providers:*:RoleMappings");
        Assert.Null(difference.OldValue);
        Assert.Null(difference.NewValue);
        Assert.DoesNotContain(differences, item => item.PropertyName.Contains("writers", StringComparison.OrdinalIgnoreCase)
            || item.PropertyName.Contains("Writers", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MatchedSegmentCasingIsVisibleOnlyWhenItIsAChildKey()
    {
        await File.WriteAllTextAsync(PathOf("security.json"), """
            {"Security":{"Oidc":{"Providers":[{"Id":"company","roleMappings":{"writers":["Editor"]}}]}}}
            """);
        var oidc = new OidcSettings
        {
            Providers =
            [
                new OidcProviderSettings
                {
                    Id = "company",
                    DisplayName = "Company",
                    Authority = "https://example.test",
                    ClientId = "client",
                    RoleMappings = new(StringComparer.Ordinal) { ["writers"] = ["Editor"] }
                }
            ]
        };

        Assert.IsType<NoContent>(await Invoke("security.json", oidc, () =>
        {
            File.WriteAllText(PathOf("security.json"), """
                {"Security":{"Oidc":{"Providers":[{"Id":"company","RoleMappings":{"writers":["Editor"]}}]}}}
                """);
            return Task.FromResult<IResult>(Results.NoContent());
        }));

        var row = Assert.Single(await Rows());
        var differences = Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences;
        Assert.Contains(differences, item => item.PropertyName == "Security:Oidc:Providers");
        Assert.DoesNotContain(differences, item =>
            item.PropertyName.Contains("roleMappings", StringComparison.OrdinalIgnoreCase)
            || item.PropertyName.Contains("RoleMappings", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AuditFailureIsExplicitAfterFileWasWritten()
    {
        await using var database = factory.CreateAuditedContext(Actor);
        await database.Database.ExecuteSqlRawAsync("DROP TABLE \"AuditLogEntries\"");
        var request = Request("Backend:Comments:News", "false");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Invoke("backend.json", request, () => SettingsEndpoints.Update("backend.json", request,
                Catalog, TestLocales.Embedded, security, NullLogger<SettingsEndpoints>.Instance, default), database));
        Assert.Contains("audit entry could not be saved", error.Message);
        Assert.Contains("false", File.ReadAllText(PathOf("backend.json")));
    }

    [Fact]
    public async Task EmailAndAppSettingsRecordOnlyTheirChangedFields()
    {
        var email = new EmailSettingsRequest("Smtp",
            new SmtpSettingsRequest("smtp.example.test", 587, true, null, "Basic", "private-user", "mail-password", null));
        Assert.IsType<NoContent>(await Invoke("email.json", email,
            () => SettingsEndpoints.UpdateEmail(email, Catalog, security, NullLogger<SettingsEndpoints>.Instance, default)));

        var telemetry = new OpenTelemetrySettingsRequest("service-private-name", false,
            new OpenTelemetryExporterSettingsRequest(false, null, null, []),
            new OpenTelemetryExporterSettingsRequest(false, null, null, []),
            new OpenTelemetryLoggingSettingsRequest(false, null, null, [], null, null, null));
        var app = new SettingsUpdateRequest(new Dictionary<string, JsonElement>(),
            new LoggingSettingsRequest("Warning", []), telemetry);
        Assert.IsType<NoContent>(await Invoke("appsettings.json", app, () => SettingsEndpoints.Update(
            "appsettings.json", app, Catalog, TestLocales.Embedded, security, NullLogger<SettingsEndpoints>.Instance, default)));

        var rows = await Rows();
        Assert.Equal(2, rows.Count);
        var all = JsonSerializer.Serialize(rows.SelectMany(row =>
            Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences));
        Assert.Contains("Email:Authentication:Password", all);
        Assert.Contains("Serilog:MinimumLevel:Default", all);
        Assert.Contains("OpenTelemetry:ServiceName", all);
        Assert.DoesNotContain("private-user", all);
        Assert.DoesNotContain("mail-password", all);
        Assert.DoesNotContain("service-private-name", all);
        Assert.DoesNotContain("smtp.example.test", all);
    }

    [Fact]
    public async Task RotationRecordsBothChangedMagicLinkFields()
    {
        const string oldSecret = "uuid://01a19375-e2a2-7b3e-a484-7cc04013c5f6";
        File.WriteAllText(PathOf("security.json"),
            JsonSerializer.Serialize(new { Security = new { MagicLink = new { ActualSecret = oldSecret } } }));
        Uuid.TryCreate("01a19375-e2a2-7b3e-a484-7cc04013c5f6", out var actual);
        var rotator = new MagicLinkSecretRotator(new MagicLinkSettingsStore(Some(new MagicLinkSettings(actual, None))),
            new JsonFileMagicLinkSettingsPersister(new FileInfo(PathOf("security.json"))),
            TimeProvider.System, NullLogger<MagicLinkSecretRotator>.Instance);
        var request = new SettingsActionRequest("Security:MagicLink:ActualSecret");
        Assert.IsType<JsonHttpResult<SettingsActionResponse>>(await Invoke("security.json", request,
            () => SettingsEndpoints.Rotate("security.json", request, Catalog, security, rotator,
                NullLogger<SettingsEndpoints>.Instance, default)));
        var row = Assert.Single(await Rows());
        var paths = Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences.Select(item => item.PropertyName);
        Assert.Equal(["Security:MagicLink:ActualSecret", "Security:MagicLink:OldSecret"], paths);
        Assert.DoesNotContain(oldSecret, JsonSerializer.Serialize(
            Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences));
    }

    [Fact]
    public async Task WebPushKeyUpdateAuditsBothFieldsWithoutTheirValues()
    {
        var request = new SettingsActionRequest(SettingsAction.VapidKeys.Path);
        Assert.IsType<NoContent>(await Invoke("backend.json", request, async () =>
        {
            await File.WriteAllTextAsync(PathOf("backend.json"), """
                {"Backend":{"Notifications":{"WebPush":{"PrivateKey":"private-test-value","PublicKey":"public-test-value"}}}}
                """);
            return Results.NoContent();
        }));
        var row = Assert.Single(await Rows());
        var differences = Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences;
        Assert.Equal(new[]
        {
            "Backend:Notifications:WebPush:PrivateKey",
            "Backend:Notifications:WebPush:PublicKey"
        }, differences.Select(item => item.PropertyName));
        Assert.DoesNotContain("test-value", JsonSerializer.Serialize(differences));
        Assert.All(differences, item =>
        {
            Assert.Null(item.OldValue);
            Assert.Null(item.NewValue);
        });
    }

    [Fact]
    public async Task UnknownFileAndReadOnlySettingsRunTheHandlerWithoutAuditing()
    {
        await using var database = factory.CreateAuditedContext(Actor);
        var readOnly = Options.Create(new SecurityConfiguration(true, None, None, None));
        var filter = new SettingsAuditFilter(Catalog, readOnly, database,
            new FixedAuditActorProvider(Actor), TimeProvider.System);
        var http = new DefaultHttpContext();
        http.Request.RouteValues["file"] = "backend.json";
        var invocation = new DefaultEndpointFilterInvocationContext(http, Request("Backend:Comments:News", "false"));
        var calls = 0;
        Assert.IsType<NoContent>(await filter.InvokeAsync(invocation, _ =>
        {
            calls++;
            return ValueTask.FromResult<object?>(Results.NoContent());
        }));
        http.Request.RouteValues["file"] = "missing.json";
        var writableFilter = new SettingsAuditFilter(Catalog, security, database,
            new FixedAuditActorProvider(Actor), TimeProvider.System);
        Assert.IsType<NoContent>(await writableFilter.InvokeAsync(invocation, _ =>
        {
            calls++;
            return ValueTask.FromResult<object?>(Results.NoContent());
        }));
        Assert.Equal(2, calls);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task AnExceptionAfterWritingStillRecordsTheChange()
    {
        var request = Request("Backend:Comments:News", "false");
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Invoke("backend.json", request, async () =>
        {
            await SettingsEndpoints.Update("backend.json", request, Catalog, TestLocales.Embedded,
                security, NullLogger<SettingsEndpoints>.Instance, default);
            throw new InvalidOperationException("post-write failure");
        }));
        Assert.Single(await Rows());
    }

    [Fact]
    public async Task FailureToInspectTheResultReportsPossibleUnloggedChange()
    {
        var request = Request("Backend:Comments:News", "false");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Invoke("backend.json", request, () =>
            {
                File.Delete(PathOf("backend.json"));
                return Task.FromResult<IResult>(Results.NoContent());
            }));
        Assert.Contains("may have changed", error.Message);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task ConcurrentSettingsWritesAreComparedAndAuditedInOrder()
    {
        var first = Request("Backend:Comments:News", "false");
        var second = Request("Backend:Comments:News", "true");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var one = Invoke("backend.json", first, async () =>
        {
            entered.SetResult();
            await release.Task;
            return await SettingsEndpoints.Update("backend.json", first, Catalog, TestLocales.Embedded,
                security, NullLogger<SettingsEndpoints>.Instance, default);
        });
        await entered.Task;
        var two = Invoke("backend.json", second, () => SettingsEndpoints.Update("backend.json", second,
            Catalog, TestLocales.Embedded, security, NullLogger<SettingsEndpoints>.Instance, default));
        release.SetResult();
        await Task.WhenAll(one, two);
        Assert.Equal(2, (await Rows()).Count);
        Assert.Contains("true", File.ReadAllText(PathOf("backend.json")));
    }

    [Fact]
    public async Task AuditActionsUseTheConfiguredColumnLength()
    {
        await using var shared = factory.CreateContext();
        await using var database = new LimitedAuditContext(new DbContextOptionsBuilder<LimitedAuditContext>()
            .UseSqlite(shared.Database.GetDbConnection()).Options);
        var paths = new[] { "Backend:Comments:News", "Backend:Downloads:MaxFileBytes", "Backend:Accounts:Password" };
        var request = new SettingsUpdateRequest(paths.ToDictionary(path => path, _ => JsonDocument.Parse("false").RootElement.Clone()));
        var result = await Invoke("backend.json", request, async () =>
        {
            await File.WriteAllTextAsync(PathOf("backend.json"),
                """{"Backend":{"Comments":{"News":false},"Downloads":{"MaxFileBytes":250},"Accounts":{"Password":false}}}""");
            return Results.NoContent();
        }, database);
        Assert.IsType<NoContent>(result);

        var rows = await Rows();
        Assert.True(rows.Count > 1);
        Assert.Equal(paths.Order(), rows.SelectMany(row =>
            Assert.IsType<AuditLogEntry.Updated>(row.Entry.Action).Differences.Select(item => item.PropertyName)).Order());
        Assert.All(rows, row => Assert.True(AuditLogEntryAuditActionJsonConverter.ToStorageValue(row.Entry.Action).Length <= 150));

        var tooLong = Request("Backend:" + new string('x', 160), "false");
        var called = false;
        var rejected = await Invoke("backend.json", tooLong, () =>
        {
            called = true;
            return Task.FromResult<IResult>(Results.NoContent());
        }, database);
        Assert.IsType<BadRequest>(rejected);
        Assert.False(called);
    }

    private sealed class LimitedAuditContext(DbContextOptions<LimitedAuditContext> options) : AbstractCoreContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<AuditLogEntry>().Property(entry => entry.Action).HasMaxLength(150);
        }
    }
}
