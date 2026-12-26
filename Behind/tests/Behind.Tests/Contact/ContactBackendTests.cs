using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Raw;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Contact.Database;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Domain;
using Behind.Core.WebApi.EmailSender;
using Behind.Contact.Database.Commands;
using Behind.Contact.Database.Converters;
using Behind.Contact.Database.Postgres;
using Behind.Contact.Database.Sqlite;
using Behind.Contact.Domain;
using Behind.Contact.WebApi;
using Behind.Contact.WebApi.Endpoints;
using System.ComponentModel;
using Behind.Web.Database.Sqlite;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Contact;

public sealed class ContactBackendTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ModuleCatalog _catalog = ModuleCatalog.Create([ContactModule.Descriptor, Behind.Quotes.WebApi.QuotesModule.Descriptor, Behind.Sport.WebApi.SportModule.Descriptor, Behind.Forum.WebApi.ForumModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
    private readonly IModuleUsers _users = Substitute.For<IModuleUsers>();

    public ContactBackendTests()
    {
        _connection.Open();
        using var context = Context();
        context.Database.EnsureCreated();
    }

    [Fact]
    public void ContactJsonValues_HaveTypeDescriptorAndJsonConverters()
    {
        var fields = ContactFieldSchema.From([new ContactField("account", "Account", ContactFieldType.Text, true, 50)]);
        var converter = TypeDescriptor.GetConverter(typeof(ContactFieldSchema));
        var json = converter.ConvertToInvariantString(fields)!;

        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.StartsWith("[", json);
        Assert.Contains("\"type\":\"text\"", json);
        Assert.Equal(fields.Items.ToArray(), Assert.IsType<ContactFieldSchema>(converter.ConvertFromInvariantString(json!)).Items.ToArray());
        var standardJson = System.Text.Json.JsonSerializer.Serialize(fields);
        Assert.Equal(fields.Items.ToArray(), System.Text.Json.JsonSerializer.Deserialize<ContactFieldSchema>(standardJson)!.Items.ToArray());
        Assert.Contains("\"Type\":\"text\"", standardJson);

        var subjects = ContactSubjects.From(["Question"]);
        var subjectConverter = TypeDescriptor.GetConverter(typeof(ContactSubjects));
        Assert.Equal(subjects.Items.ToArray(), Assert.IsType<ContactSubjects>(
            subjectConverter.ConvertFromInvariantString(subjectConverter.ConvertToInvariantString(subjects)!)).Items.ToArray());

        var values = ContactFieldValues.From([new ContactValue("account", "Account", "Ada")]);
        var valuesConverter = TypeDescriptor.GetConverter(typeof(ContactFieldValues));
        Assert.Equal(values.Items.ToArray(), Assert.IsType<ContactFieldValues>(
            valuesConverter.ConvertFromInvariantString(valuesConverter.ConvertToInvariantString(values)!)).Items.ToArray());

        var fieldTypeConverter = TypeDescriptor.GetConverter(typeof(ContactFieldType));
        Assert.Equal("text", fieldTypeConverter.ConvertToInvariantString(ContactFieldType.Text));
        Assert.Equal(ContactFieldType.Text, fieldTypeConverter.ConvertFromInvariantString("text"));
        Assert.Equal("choices", TypeDescriptor.GetConverter(typeof(ContactSubjectMode))
            .ConvertToInvariantString(ContactSubjectMode.Choices));
        Assert.Equal("sent", TypeDescriptor.GetConverter(typeof(ContactDeliveryStatus))
            .ConvertToInvariantString(ContactDeliveryStatus.Sent));
        Assert.Equal("\"freeText\"", System.Text.Json.JsonSerializer.Serialize(ContactSubjectMode.FreeText));
        Assert.Equal(ContactSubjectMode.Choices,
            System.Text.Json.JsonSerializer.Deserialize<ContactSubjectMode>("\"choices\""));
        Assert.Equal("\"notRequested\"", System.Text.Json.JsonSerializer.Serialize(ContactDeliveryStatus.NotRequested));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldType>("\"unknown\""));
    }

    private WebContextSqlite Context() => new(new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(_connection).AddInterceptors(new AuditSaveChangesInterceptor(() => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options, _catalog);
    private static SaveContactForm Form() => new(null, "Help", "Ask us", "admin@example.org", "choices", ["Question"], [new("account", "Account", ContactFieldType.Text, true, 50)]);
    private static SubmitContactRequest Submission() => new("<Visitor>", "person@example.org", "Question", "<script>alert(1)</script>", new() { ["account"] = "<account>" });
    private static ContactForm Draft(SaveContactForm x) => new(
        x.Name,
        x.Description,
        x.Recipient ?? "",
        x.SubjectMode,
        ContactSubjects.From(x.Subjects),
        ContactFieldSchema.From(x.Fields));
    private static ContactRequest Request(string formName, string recipient, string name, string email, string subject, string message, string status) =>
        new(formName, recipient, name, email, subject, message, ContactFieldValues.Empty, status);

    [Fact]
    public async Task NotificationAccessRequiresAnExistingContactRequestKey()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            Guid.NewGuid(), Request("Help", "admin@example.org", "Visitor", "v@example.org", "Question", "Hi", "sent")));
        var access = new ContactNotificationAccess(context);
        var user = Guid.NewGuid();
        ModuleNotification Notification(string key) => new("contact", key, "title", "#/contact", None, None);

        Assert.True(await access.CanReadForUser(user, Notification($"contact-request:{saved.Id.Key}"), default));
        Assert.True(await access.CanRead(new DefaultHttpContext(), user, Notification($"contact-request:{saved.Id.Key}"), default));
        Assert.False(await access.CanReadForUser(user, Notification($"contact-request:{Guid.NewGuid()}"), default));
        Assert.False(await access.CanReadForUser(user, Notification("contact-request:not-a-guid"), default));
        Assert.False(await access.CanReadForUser(user, Notification($"other:{saved.Id.Key}"), default));
        Assert.False(await access.CanReadForUser(user, Notification("contact-request"), default));
    }

    [Fact]
    public void FlattenedModels_AreCachedSeparatelyForInstalledModules()
    {
        var withoutContact = ModuleCatalog.Create(
            _catalog.Modules.Where(module => module.Key != "contact").ToArray()).GetOrElse(ModuleCatalog.Empty);
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(_connection).Options;
        using var absent = new WebContextSqlite(options, withoutContact);
        using var installed = new WebContextSqlite(options, _catalog);

        Assert.Null(absent.Model.FindEntityType(typeof(ContactForm)));
        Assert.Null(absent.Model.FindEntityType(typeof(ContactRequest)));
        Assert.NotNull(installed.Model.FindEntityType(typeof(ContactForm)));
        Assert.NotNull(installed.Model.FindEntityType(typeof(ContactRequest)));
        Assert.NotSame(absent.Model, installed.Model);
    }

    [Fact]
    public async Task FormUpdates_RejectStaleVersionsAndPropagateStorageErrors()
    {
        await using var context = Context();
        var commands = new ContactFormCommands(context);
        var created = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(Draft(Form())));
        var updated = Assert.IsType<VersionedSaveResult.Saved>(await commands.UpdateExpected(
            created.Id.Key, created.Id.Version, Draft(Form() with { Name = "Updated" }), CancellationToken.None));

        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.UpdateExpected(
            created.Id.Key, created.Id.Version, Draft(Form()), CancellationToken.None));

        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER ContactStorageFailure BEFORE INSERT ON ContactForms BEGIN SELECT RAISE(ABORT, 'storage unavailable'); END;");

        await Assert.ThrowsAsync<DbUpdateException>(() => commands.UpdateExpected(
            updated.Id.Key, updated.Id.Version, Draft(Form()), CancellationToken.None));
    }

    [Fact]
    public async Task FormUpdateAndRequestReadValidateInputAndMissingRecords()
    {
        await using var context = Context();
        var forms = new ContactFormCommands(context);
        var requests = new ContactRequestCommands(context, Substitute.For<IModuleNotifications>());
        var http = new DefaultHttpContext();
        var id = Guid.NewGuid();
        foreach (var form in new[] { Form() with { Name = "" }, Form(), Form() with { Version = 0 } })
        {
            Assert.Equal(400, ((IStatusCodeHttpResult)await ContactEndpoints.UpdateForm(id, form, http, context, forms)).StatusCode);
        }
        Assert.Equal(404, ((IStatusCodeHttpResult)await ContactEndpoints.UpdateForm(
            id, Form() with { Version = 1 }, http, context, forms)).StatusCode);
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await forms.Create(Draft(Form())));
        Assert.Equal(409, ((IStatusCodeHttpResult)await ContactEndpoints.UpdateForm(
            saved.Id.Key, Form() with { Version = 2 }, http, context, forms)).StatusCode);
        Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(await ContactEndpoints.UpdateForm(
            saved.Id.Key, Form() with { Version = 1 }, http, context, forms));
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(http).Returns(None);
        Assert.Equal(401, ((IStatusCodeHttpResult)await ContactEndpoints.Read(id, new(true), http, context, requests, identity)).StatusCode);
        identity.UserId(http).Returns(Some(Guid.NewGuid()));
        Assert.Equal(404, ((IStatusCodeHttpResult)await ContactEndpoints.Read(id, new(true), http, context, requests, identity)).StatusCode);
        Assert.Equal(404, ((IStatusCodeHttpResult)await ContactEndpoints.Retry(
            id, context, requests, Substitute.For<IModuleEmailSender>(), NullLoggerFactory.Instance)).StatusCode);
    }

    [Fact]
    public async Task MissingFormsAndRequestsDoNotCreateOrModifyRecords()
    {
        await using var context = Context();
        var forms = new ContactFormCommands(context);
        var requests = new ContactRequestCommands(context, Substitute.For<IModuleNotifications>());
        var sender = new RecordingSender(() => throw new InvalidOperationException("Email must not be sent"));
        var http = new DefaultHttpContext();
        var missing = Guid.NewGuid();

        Assert.IsType<BadRequest>(await ContactEndpoints.CreateForm(Form() with { Name = "" }, http, forms));
        Assert.IsType<NotFound>(await ContactEndpoints.Submit(
            missing, Submission(), http, context, requests, sender, NullLoggerFactory.Instance));
        foreach (var operation in new[] { 0, 1, 2 })
        {
            Assert.IsType<NotFound>(await ContactEndpoints.DeleteRequest(missing, context, requests, operation));
        }
        Assert.Empty(await context.ContactForms.ToListAsync());
        Assert.Empty(await context.ContactRequests.ToListAsync());
        Assert.Equal("", sender.Recipient);
    }

    [Fact]
    public async Task FailedRetryKeepsRequestRetryableAndReadStatusCanBeCleared()
    {
        await using var context = Context();
        var requests = new ContactRequestCommands(context, Substitute.For<IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await requests.Create(
            Guid.NewGuid(), Request("Help", "admin@example.org", "Visitor", "v@example.org", "Question", "Hi", "failed")));
        var sender = new RecordingSender(() => throw new InvalidOperationException("smtp unavailable"));
        Assert.Equal(503, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await ContactEndpoints.Retry(
            saved.Id.Key, context, requests, sender, NullLoggerFactory.Instance)).StatusCode);
        Assert.Equal(ContactDeliveryStatus.Failed,
            Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToListAsync()).DeliveryStatus);

        var identity = new Identity(Guid.NewGuid());
        var http = new DefaultHttpContext();
        Assert.IsType<NoContent>(await ContactEndpoints.Read(saved.Id.Key, new(true), http, context, requests, identity));
        Assert.IsType<NoContent>(await ContactEndpoints.Read(saved.Id.Key, new(false), http, context, requests, identity));
        Assert.Null(await context.ContactRequests.LatestOf(context.ContactRequests)
            .Select(request => EF.Property<Guid?>(request, "ReadBy")).SingleAsync());
    }

    [Fact]
    public async Task ModuleMutations_RespectCallerOwnedTransaction()
    {
        await using var context = Context();
        await VerifyCallerOwnedTransaction(context, context, context);
    }

    internal static async Task VerifyCallerOwnedTransaction(
        DbContext database, IContactContext contact, Behind.Quotes.Database.IQuotesContext quotes)
    {
        var forms = new ContactFormCommands(contact);
        var requests = new ContactRequestCommands(contact, Substitute.For<IModuleNotifications>());
        var quoteCommands = new Behind.Quotes.Database.Commands.QuoteCommands(quotes);
        var form = Assert.IsType<VersionedSaveResult.Saved>(await forms.Create(Draft(Form())));
        var request = Assert.IsType<VersionedSaveResult.Saved>(await requests.Create(
            form.Id.Key, Request("Help", "", "Visitor", "v@example.org", "Question", "Hi", "notRequested")));
        var quote = Assert.IsType<Behind.Quotes.Database.QuoteSaveResult.Saved>(
            await quoteCommands.Create(new("original", "author")));

        await using (var transaction = await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            Assert.IsType<VersionedSaveResult.Saved>(await forms.UpdateExpected(
                form.Id.Key, form.Id.Version, Draft(Form() with { Name = "Updated" }), CancellationToken.None));
            Assert.IsType<Behind.Quotes.Database.QuoteSaveResult.Saved>(
                await quoteCommands.Update(quote.Id.Key, new("updated", "author")));
            Assert.True(await quoteCommands.Delete(quote.Id.Key));
            Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.Read(
                request.Id.Key, new(true), new DefaultHttpContext(), contact, requests, new Identity(Guid.NewGuid()))).StatusCode);
            Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.DeleteRequest(
                request.Id.Key, contact, requests, 0)).StatusCode);
            Assert.Same(transaction, database.Database.CurrentTransaction);
            await transaction.RollbackAsync();
        }

        database.ChangeTracker.Clear();
        Assert.Equal(1, await contact.ContactForms.LatestVersionAsync(form.Id.Key));
        Assert.Equal(1, await quotes.Quotes.LatestVersionAsync(quote.Id.Key));
        var originalReadBy = await contact.ContactRequests.LatestOf(contact.ContactRequests)
            .Select(request => EF.Property<Guid?>(request, "ReadBy")).SingleAsync();
        Assert.Null(originalReadBy);
    }

    [Fact]
    public void Descriptor_RegistersAdministrationAndWidget()
    {
        Assert.True(ModuleCatalog.Create([ContactModule.Descriptor]).IsValid);
        Assert.Equal(ModuleAudience.Administration, Assert.Single(ContactModule.Descriptor.GrantAreas).Audience);
        Assert.Equal("contact.form", Assert.Single(ContactModule.Descriptor.Widgets).Key);
    }

    [Fact]
    public void Routes_ProtectManagementAndRateLimitPublicSubmission()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddContactDatabase();
        builder.Services.AddSingleton(Substitute.For<IModuleNotifications>());
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(Substitute.For<IModuleEmailSender>());
        builder.Services.AddSingleton(Substitute.For<IModuleIdentity>());
        builder.Services.AddSingleton(Substitute.For<IModuleCreationOrder>());
        builder.Services.AddSingleton(_users);
        var app = builder.Build();
        app.MapContactEndpoints();
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToList();
        Assert.All(routes.Where(route => route.RoutePattern.RawText!.StartsWith("/contact/manage/", StringComparison.Ordinal)),
            route => Assert.NotEmpty(route.Metadata.GetOrderedMetadata<IAuthorizeData>()));
        var submission = Assert.Single(routes, route => route.RoutePattern.RawText == "/contact/forms/{id:guid}/requests");
        Assert.Equal(ContactWebApiExtensions.SubmissionPolicy, submission.Metadata.GetMetadata<EnableRateLimitingAttribute>()!.PolicyName);
    }

    [Fact]
    public async Task PublicForm_HidesRecipientAndHonorsLocaleFilter()
    {
        await using var context = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(Draft(Form())));
        var response = await ContactEndpoints.Form(form.Id.Key, new DefaultHttpContext(), context);
        var visible = Assert.IsType<ContactFormResponse>(((IValueHttpResult)response).Value);
        Assert.Equal("Help", visible.Name);
        Assert.DoesNotContain("recipient", System.Text.Json.JsonSerializer.Serialize(visible), StringComparison.OrdinalIgnoreCase);
        context.IncludeAllContentLocales = false;
        context.HiddenLocaleContentKeys = [$"ContactForm:{form.Id.Key.ToString().ToLowerInvariant()}"];
        var hidden = await ContactEndpoints.Form(form.Id.Key, new DefaultHttpContext(), context);
        Assert.Equal(404, ((IStatusCodeHttpResult)hidden).StatusCode);
    }

    [Fact]
    public void Validation_EnforcesFormConstraintsAndSubmittedFields()
    {
        var form = Form();
        Assert.True(ContactValidation.Valid(form));
        Assert.True(ContactValidation.Valid(form with { Recipient = "" }));
        Assert.True(ContactValidation.Valid(form with { Recipient = null }));
        Assert.False(ContactValidation.Valid(form with { Recipient = " " }));
        Assert.False(ContactValidation.Valid(form with { Recipient = "not-email" }));
        Assert.False(ContactValidation.Valid(form with { Fields = [new("x", "X", ContactFieldType.Text, false, 0)] }));
        Assert.False(ContactValidation.Valid(form with { Fields = [new("x", "X", ContactFieldType.Text, false, 1), new("x", "Again", ContactFieldType.Text, false, 1)] }));
        Assert.True(ContactValidation.Valid(Submission(), Draft(form), out var values));
        Assert.Equal("Account", Assert.Single(values).Label);
        Assert.False(ContactValidation.Valid(Submission() with { Subject = "Other" }, Draft(form), out _));
        Assert.False(ContactValidation.Valid(Submission() with { Fields = new() { ["other"] = "x" } }, Draft(form), out _));
        Assert.False(ContactValidation.Valid(Submission() with { Fields = [] }, Draft(form), out _));
    }

    [Fact]
    public void BooleanSchema_SupportsLinkedLabelsAndPreservesTextLabelLimits()
    {
        var field = new ContactField("terms", new string('a', 2000), ContactFieldType.Boolean, true, 5);
        Assert.True(ContactValidation.Valid(Form() with { Fields = [field] }));
        Assert.False(ContactValidation.Valid(Form() with { Fields = [field with { Label = new string('a', 2001) }] }));
        Assert.False(ContactValidation.Valid(Form() with { Fields = [field with { Type = ContactFieldType.Text }] }));
        Assert.False(ContactValidation.Valid(Form() with { Fields = [field with { Label = " " }] }));
    }

    [Theory]
    [InlineData(true, "true", true, "true")]
    [InlineData(true, "false", false, null)]
    [InlineData(true, null, false, null)]
    [InlineData(false, "true", true, "true")]
    [InlineData(false, "false", true, "false")]
    [InlineData(false, null, true, "false")]
    [InlineData(false, "", false, null)]
    [InlineData(false, "yes", false, null)]
    [InlineData(false, "on", false, null)]
    [InlineData(false, "1", false, null)]
    [InlineData(false, "TRUE", false, null)]
    [InlineData(false, " true ", false, null)]
    public void BooleanSubmission_RequiresExplicitConsentAndCanonicalValues(bool required, string? value, bool valid, string? expected)
    {
        const string label = "Accept [url=https://example.org/terms]terms[/url]";
        var form = Draft(Form() with { Fields = [new("terms", label, ContactFieldType.Boolean, required, 1)] });
        var submission = Submission() with { Fields = [] };
        if (value is not null)
        {
            submission.Fields.Add("terms", value);
        }

        Assert.Equal(valid, ContactValidation.Valid(submission, form, out var values));
        if (valid)
        {
            Assert.Equal(new ContactValue("terms", label, expected!), Assert.Single(values));
        }
        else
        {
            Assert.Empty(values);
        }
    }

    [Fact]
    public async Task BooleanConsent_IsValidatedBeforeSavingAndRetainedInInboxAndEmail()
    {
        const string label = "Accept [url=https://example.org/terms]terms[/url]";
        await using var context = Context();
        var schema = Form() with { Fields = [new("terms", label, ContactFieldType.Boolean, true, 5), new("newsletter", "Newsletter", ContactFieldType.Boolean, false, 5)] };
        var created = await ContactEndpoints.CreateForm(schema, new DefaultHttpContext(), new ContactFormCommands(context));
        var form = Assert.IsType<VersionedSavedResponse>(((IValueHttpResult)created).Value);
        var sender = new RecordingSender(() => { });
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var submission = Submission() with { Fields = new() { ["terms"] = "false" } };

        var rejected = await ContactEndpoints.Submit(form.Id, submission, new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);
        Assert.Equal(400, ((IStatusCodeHttpResult)rejected).StatusCode);
        Assert.Empty(await context.ContactRequests.ToListAsync());
        Assert.Equal("", sender.Recipient);

        submission.Fields["terms"] = "true";
        var accepted = await ContactEndpoints.Submit(form.Id, submission, new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);
        Assert.Equal(201, ((IStatusCodeHttpResult)accepted).StatusCode);
        var saved = Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToListAsync());
        Assert.Equal([new ContactValue("terms", label, "true"), new ContactValue("newsletter", "Newsletter", "false")], ContactValidation.Values(saved.Fields));
        Assert.Contains("true", sender.Body);
        Assert.Contains("false", sender.Body);
        Assert.Contains(label, sender.Body);
    }

    [Fact]
    public async Task InboxOnlySubmission_IsSavedWithoutSendingAndCannotBeRetried()
    {
        await using var context = Context();
        var forms = new ContactFormCommands(context);
        var created = await ContactEndpoints.CreateForm(Form() with { Recipient = null }, new DefaultHttpContext(), forms);
        Assert.IsType<VersionedSavedResponse>(((IValueHttpResult)created).Value);
        var form = Assert.Single(await context.ContactForms.LatestOf(context.ContactForms).ToKeyedAsync());
        Assert.Equal("", form.Entity.Recipient);
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var sender = new RecordingSender(() => throw new InvalidOperationException("Email must not be sent"));

        var receipt = await ContactEndpoints.Submit(form.Key, Submission(), new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);

        Assert.Equal(201, ((IStatusCodeHttpResult)receipt).StatusCode);
        Assert.Equal("notRequested", Assert.IsType<ContactReceipt>(((IValueHttpResult)receipt).Value).DeliveryStatus);
        var saved = Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToKeyedAsync());
        Assert.Equal(ContactDeliveryStatus.NotRequested, saved.Entity.DeliveryStatus);
        Assert.Equal("", saved.Entity.Recipient);
        Assert.Equal(Submission().Message, saved.Entity.Message);
        Assert.Equal("", sender.Recipient);
        Assert.IsType<VersionedSaveResult.Saved>(await forms.UpdateExpected(form.Key, form.Version, Draft(Form()), CancellationToken.None));
        Assert.Equal(409, ((IStatusCodeHttpResult)await ContactEndpoints.Retry(saved.Key, context, commands, sender, NullLoggerFactory.Instance)).StatusCode);
        Assert.Equal(ContactDeliveryStatus.NotRequested, Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToListAsync()).DeliveryStatus);
    }

    [Fact]
    public async Task Submission_PersistsBeforeDeliverySnapshotsAndEncodes()
    {
        await using var context = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(Draft(Form())));
        Assert.Equal("choices", await context.Database.SqlQueryRaw<string>("SELECT SubjectMode AS Value FROM ContactForms").SingleAsync());
        var sender = new RecordingSender(() => Assert.True(context.ContactRequests.Any()));
        var result = await ContactEndpoints.Submit(form.Id.Key, Submission(), new DefaultHttpContext(), context, new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>()), sender, NullLoggerFactory.Instance);
        Assert.Equal(201, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("sent", Assert.IsType<ContactReceipt>(((IValueHttpResult)result).Value).DeliveryStatus);
        var row = Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToListAsync());
        Assert.Equal(ContactDeliveryStatus.Sent, row.DeliveryStatus);
        Assert.Equal("sent", await context.Database.SqlQueryRaw<string>("SELECT DeliveryStatus AS Value FROM ContactRequests ORDER BY Version DESC LIMIT 1").SingleAsync());
        Assert.Equal("admin@example.org", sender.Recipient);
        Assert.Contains("&lt;script&gt;", sender.Body);
        Assert.Contains("&lt;account&gt;", sender.Body);
        Assert.DoesNotContain("<script>", sender.Body);
        Assert.Contains(row.Fields.Items, field => field.Label == "Account");
    }

    [Fact]
    public async Task LoggerDelivery_RecordsSubmissionAsSent()
    {
        await using var context = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(Draft(Form())));
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var sender = new ModuleEmailSender(new LoggerEmailSender(NullLogger<LoggerEmailSender>.Instance, FakeHostEnvironment.Development));

        var receipt = await ContactEndpoints.Submit(form.Id.Key, Submission(), new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);

        Assert.Equal("sent", Assert.IsType<ContactReceipt>(((IValueHttpResult)receipt).Value).DeliveryStatus);
        var saved = Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToKeyedAsync());
        Assert.Equal(ContactDeliveryStatus.Sent, saved.Entity.DeliveryStatus);
        Assert.Equal(409, ((IStatusCodeHttpResult)await ContactEndpoints.Retry(saved.Key, context, commands, sender, NullLoggerFactory.Instance)).StatusCode);
    }

    [Fact]
    public async Task FailureIsRetainedAndRetryUsesSnapshot()
    {
        await using var context = Context();
        var forms = new ContactFormCommands(context);
        var form = Assert.IsType<VersionedSaveResult.Saved>(await forms.Create(Draft(Form())));
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var sender = new RecordingSender(() => throw new InvalidOperationException("smtp unavailable"));
        var receipt = await ContactEndpoints.Submit(form.Id.Key, Submission(), new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);
        Assert.Equal(201, ((IStatusCodeHttpResult)receipt).StatusCode);
        Assert.Equal("failed", Assert.IsType<ContactReceipt>(((IValueHttpResult)receipt).Value).DeliveryStatus);
        Assert.StartsWith("/contact/manage/requests/", ((Microsoft.AspNetCore.Http.HttpResults.Created<ContactReceipt>)receipt).Location);
        var first = Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToKeyedAsync());
        Assert.Equal(ContactDeliveryStatus.Failed, first.Entity.DeliveryStatus);
        Assert.IsType<VersionedSaveResult.Saved>(await forms.UpdateExpected(form.Id.Key, form.Id.Version, Draft(Form() with { Recipient = "new@example.org" }), CancellationToken.None));
        sender.Action = () => { };
        var result = await ContactEndpoints.Retry(first.Key, context, commands, sender, NullLoggerFactory.Instance);
        Assert.Equal(204, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("admin@example.org", sender.Recipient);
        Assert.Equal(ContactDeliveryStatus.Sent, Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToListAsync()).DeliveryStatus);
    }

    [Fact]
    public async Task ProviderHttpFailure_IsRetainedForRetry()
    {
        await using var context = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(Draft(Form())));
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var sender = new RecordingSender(() => throw new HttpRequestException("Provider unavailable"));

        var receipt = await ContactEndpoints.Submit(form.Id.Key, Submission(), new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);

        Assert.Equal("failed", Assert.IsType<ContactReceipt>(((IValueHttpResult)receipt).Value).DeliveryStatus);
        Assert.Equal(ContactDeliveryStatus.Failed, Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToListAsync()).DeliveryStatus);
    }

    [Fact]
    public async Task SubmissionTimeout_ReturnsUncertainReceiptAndDoesNotRetry()
    {
        await using var context = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(Draft(Form())));
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var sender = new RecordingSender(() => throw new TimeoutException());
        var receipt = await ContactEndpoints.Submit(form.Id.Key, Submission(), new DefaultHttpContext(), context, commands, sender, NullLoggerFactory.Instance);
        Assert.Equal("sending", Assert.IsType<ContactReceipt>(((IValueHttpResult)receipt).Value).DeliveryStatus);
        Assert.True(sender.CancellationToken.CanBeCanceled);
        var current = Assert.Single(await context.ContactRequests.LatestOf(context.ContactRequests).ToKeyedAsync());
        Assert.Equal(ContactDeliveryStatus.Sending, current.Entity.DeliveryStatus);
        Assert.Equal(409, ((IStatusCodeHttpResult)await ContactEndpoints.Retry(current.Key, context, commands, sender, NullLoggerFactory.Instance)).StatusCode);
    }

    [Fact]
    public async Task ReadDeletionAndAuditLabelsUseVersionedRecords()
    {
        await using var context = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(Draft(Form())));
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(form.Id.Key, Request("Help", "admin@example.org", "Visitor", "v@example.org", "Question", "Hi", "failed")));
        var admin = Guid.NewGuid();
        var result = await ContactEndpoints.Read(saved.Id.Key, new(true), new DefaultHttpContext(), context, commands, new Identity(admin));
        Assert.Equal(204, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal(admin, await context.ContactRequests.LatestOf(context.ContactRequests)
            .Select(request => EF.Property<Guid?>(request, "ReadBy")).SingleAsync());
        var labels = await new ContactAuditLabelSource(context).LabelsAsync([form.Id.Key, saved.Id.Key]);
        Assert.Equal(2, labels.Count);
        Assert.All(labels, label => Assert.Equal("Help", label.Label));
        Assert.True(await commands.Delete(saved.Id.Key));
        Assert.True(await commands.Restore(saved.Id.Key));
        Assert.True(await commands.Delete(saved.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(saved.Id.Key));
    }

    [Fact]
    public async Task InboxSearchPaginationAndUnreadFilter_UseLatestVersionsAndDeletionState()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var form = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var first = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            form, Request("Billing", "", "Alice", "alice@example.org", "Invoice", "payment details", "notRequested")));
        var second = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            form, Request("Support", "", "Bob", "bob@example.org", "Help", "Need advice", "notRequested")));
        var third = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            form, Request("Support", "", "Carol", "carol@example.org", "Help", "Other message", "notRequested")));
        await ContactEndpoints.Read(second.Id.Key, new(true), new DefaultHttpContext(), context, commands, new Identity(admin));
        Assert.True(await commands.Delete(third.Id.Key));
        var http = new DefaultHttpContext();
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Success());
        var order = new ModuleCreationOrder(context);

        async Task<PageResponse<ContactRequestResponse>> List(int? page = null, int? pageSize = null, string? search = null, bool unreadOnly = false, bool deleted = false)
        {
            var result = await ContactEndpoints.ManageRequests(http, context, auth, order, _users, deleted, page, pageSize, search, unreadOnly);
            return Assert.IsType<PageResponse<ContactRequestResponse>>(((IValueHttpResult)result).Value);
        }

        var expected = await order.NewestFirst(((IContactContext)context).InDeletionState(context.ContactRequests, DeletionState.Active).LatestOf(context.ContactRequests)).ToKeyedAsync();
        var page1 = await List(page: 1, pageSize: 1);
        var page2 = await List(page: 2, pageSize: 1);
        Assert.Equal(2, page1.Total);
        Assert.Equal(2, page1.PageCount);
        Assert.Equal(expected.Select(x => x.Key), page1.Items.Concat(page2.Items).Select(x => x.Id));
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        Assert.Equal(first.Id.Key, Assert.Single((await List(unreadOnly: true)).Items).Id);
        Assert.Empty((await List(search: "BOB", unreadOnly: true)).Items);
        Assert.Equal(second.Id.Key, Assert.Single((await List(search: "  BOB@EXAMPLE.ORG  ")).Items).Id);
        Assert.Equal(first.Id.Key, Assert.Single((await List(search: "PAYMENT")).Items).Id);
        Assert.Equal(first.Id.Key, Assert.Single((await List(search: "billing")).Items).Id);
        Assert.Equal(first.Id.Key, Assert.Single((await List(search: "invoice")).Items).Id);
        Assert.Equal(first.Id.Key, Assert.Single((await List(search: "alice")).Items).Id);
        Assert.Equal(2, (await List(search: " ")).Total);
        Assert.Equal(third.Id.Key, Assert.Single((await List(search: "CAROL", unreadOnly: true, deleted: true)).Items).Id);
        Assert.Empty((await List(search: "CAROL")).Items);
        Assert.Equal(100, (await List(pageSize: 1000)).PageSize);
        Assert.Equal(1, (await List(page: -1, pageSize: 0)).Page);
        Assert.Empty((await List(page: 5, pageSize: 1)).Items);

        var denied = Substitute.For<IAuthorizationService>();
        denied.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Failed());
        Assert.Equal(403, ((IStatusCodeHttpResult)await ContactEndpoints.ManageRequests(http, context, denied, order, _users, deleted: true)).StatusCode);
        Assert.Equal(400, ((IStatusCodeHttpResult)await ContactEndpoints.ManageRequests(http, context, auth, order, _users, page: int.MaxValue, pageSize: 100)).StatusCode);
    }

    [Fact]
    public async Task InboxReaderLabels_ResolveDistinctProfilesAndPreserveReadState()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var known = Guid.NewGuid();
        var missing = Guid.NewGuid();
        var form = Guid.NewGuid();
        async Task<Guid> Create(string name, Guid? reader)
        {
            var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
                form, Request("Help", "", name, "user@example.org", "Question", "Message", "notRequested"), reader));
            return saved.Id.Key;
        }

        var first = await Create("First", known);
        await Create("Second", known);
        var deletedId = await Create("Deleted", missing);
        await Create("Unread", null);
        var missingId = await Create("Missing", missing);
        Assert.True(await commands.Delete(deletedId));
        var label = known.ToUserLabel("Administrator");
        _users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<IModuleUsers.Profile>>([new(known, label, None)]));
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Success());
        var order = new ModuleCreationOrder(context);

        var response = await ContactEndpoints.ManageRequests(http, context, auth, order, _users);
        var page = Assert.IsType<PageResponse<ContactRequestResponse>>(((IValueHttpResult)response).Value);
        Assert.Equal(label, Assert.Single(page.Items, item => item.Id == first).ReadByName);
        Assert.Equal(missing.ToUserLabel(None), Assert.Single(page.Items, item => item.Id == missingId).ReadByName);
        Assert.Null(Assert.Single(page.Items, item => item.Name == "Unread").ReadByName);
        await _users.Received(1).Find(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(known) && ids.Contains(missing)), cancellation.Token);

        var detail = await ContactEndpoints.ManageRequest(first, http, context, auth, order, _users);
        var item = Assert.IsType<ContactRequestResponse>(((IValueHttpResult)detail).Value);
        Assert.Equal(known, item.ReadBy);
        Assert.Equal(label, item.ReadByName);
        var deleted = await ContactEndpoints.ManageRequest(deletedId, http, context, auth, order, _users, true);
        Assert.Equal(missing.ToUserLabel(None), Assert.IsType<ContactRequestResponse>(((IValueHttpResult)deleted).Value).ReadByName);

        _users.ClearReceivedCalls();
        await ContactEndpoints.ManageRequests(http, context, auth, order, _users, unreadOnly: true);
        await _users.DidNotReceive().Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
        var denied = Substitute.For<IAuthorizationService>();
        denied.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Failed());
        Assert.Equal(403, ((IStatusCodeHttpResult)await ContactEndpoints.ManageRequest(deletedId, http, context, denied, order, _users, true)).StatusCode);
        await _users.DidNotReceive().Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InboxEndpoint_BindsSearchAndPagingFromHttpQuery()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var form = Guid.NewGuid();
        var reader = Guid.NewGuid();
        var readerLabel = reader.ToUserLabel("Administrator");
        _users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<IModuleUsers.Profile>>([new(reader, readerLabel, None)]));
        await commands.Create(form, Request("Help", "", "Ada", "ada@example.org", "Question", "Test message", "notRequested"));
        await commands.Create(form, Request("Help", "", "Bob", "bob@example.org", "Question", "Test message", "notRequested"), reader);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IContactContext>(context);
        builder.Services.AddSingleton<IAuthorizationService>(Substitute.For<IAuthorizationService>());
        builder.Services.AddSingleton<IModuleCreationOrder>(new ModuleCreationOrder(context));
        builder.Services.AddSingleton(_users);
        await using var app = builder.Build();
        app.MapGet("/contact/manage/requests", ContactEndpoints.ManageRequests);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        var result = await client.GetFromJsonAsync<PageResponse<ContactRequestResponse>>(
            "/contact/manage/requests?page=1&pageSize=1&search=question&unreadOnly=true");

        Assert.NotNull(result);
        Assert.Equal(1, result.Total);
        Assert.Equal(1, result.PageSize);
        var item = Assert.Single(result.Items);
        Assert.Equal("Ada", item.Name);
        Assert.NotNull(item.CreatedAt);
        Assert.Null(item.ReadByName);
        var readPage = await client.GetFromJsonAsync<PageResponse<ContactRequestResponse>>("/contact/manage/requests?search=Bob");
        Assert.NotNull(readPage);
        var readItem = Assert.Single(readPage.Items);
        Assert.Equal(reader, readItem.ReadBy);
        Assert.Equal(readerLabel, readItem.ReadByName);
        await app.StopAsync();
    }

    [Fact]
    public async Task InboxCreationTime_ComesFromFirstVersionAuditForListAndDetails()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            Guid.NewGuid(), Request("Help", "", "Ada", "ada@example.org", "Question", "Message", "notRequested")));
        var audit = await context.AuditLogEntries.AsNoTracking().Where(entry =>
            entry.EntityName == nameof(ContactRequest) && entry.EntityKey == $"{saved.Id.Key}:1"
            && entry.Action == new AuditLogEntry.Created()).SingleAsync();
        var order = new ModuleCreationOrder(context);
        var missing = Guid.NewGuid();
        var times = await order.CreatedAtAsync<ContactRequest>([saved.Id.Key, saved.Id.Key, missing]);
        Assert.Equal(Some(audit.Timestamp), times[saved.Id.Key]);
        Assert.Equal(None, times[missing]);
        Assert.Empty(await order.CreatedAtAsync<ContactRequest>([]));
        var http = new DefaultHttpContext();
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Success());
        await ContactEndpoints.Read(saved.Id.Key, new(true), http, context, commands, new Identity(Guid.NewGuid()));

        var listResult = await ContactEndpoints.ManageRequests(http, context, auth, order, _users);
        var list = Assert.IsType<PageResponse<ContactRequestResponse>>(((IValueHttpResult)listResult).Value);
        Assert.Equal(audit.Timestamp, Assert.Single(list.Items).CreatedAt);
        var detail = await ContactEndpoints.ManageRequest(saved.Id.Key, http, context, auth, order, _users);
        Assert.Equal(audit.Timestamp, Assert.IsType<ContactRequestResponse>(((IValueHttpResult)detail).Value).CreatedAt);
        Assert.True(await commands.Delete(saved.Id.Key));
        var deleted = await ContactEndpoints.ManageRequest(saved.Id.Key, http, context, auth, order, _users, true);
        Assert.Equal(audit.Timestamp, Assert.IsType<ContactRequestResponse>(((IValueHttpResult)deleted).Value).CreatedAt);
        var deletedList = await ContactEndpoints.ManageRequests(http, context, auth, order, _users, deleted: true);
        Assert.Equal(audit.Timestamp, Assert.Single(Assert.IsType<PageResponse<ContactRequestResponse>>(((IValueHttpResult)deletedList).Value).Items).CreatedAt);
        var auditKey = $"{saved.Id.Key}:1";
        await context.Database.ExecuteSqlAsync($"DELETE FROM \"AuditLogEntries\" WHERE \"EntityName\" = {nameof(ContactRequest)} AND \"EntityKey\" = {auditKey}");
        deleted = await ContactEndpoints.ManageRequest(saved.Id.Key, http, context, auth, order, _users, true);
        Assert.Null(Assert.IsType<ContactRequestResponse>(((IValueHttpResult)deleted).Value).CreatedAt);
        deletedList = await ContactEndpoints.ManageRequests(http, context, auth, order, _users, deleted: true);
        Assert.Null(Assert.Single(Assert.IsType<PageResponse<ContactRequestResponse>>(((IValueHttpResult)deletedList).Value).Items).CreatedAt);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => order.CreatedAtAsync<ContactRequest>([saved.Id.Key], cancellation.Token));
    }

    [Fact]
    public async Task DeletedDetails_RequireDeveloperPermissionAndCanBeRestored()
    {
        await using var context = Context();
        var forms = new ContactFormCommands(context);
        var form = Assert.IsType<VersionedSaveResult.Saved>(await forms.Create(Draft(Form())));
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(form.Id.Key, Request("Help", "admin@example.org", "Visitor", "v@example.org", "Question", "Hi", "sending")));
        Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.DeleteRequest(saved.Id.Key, context, commands, 0)).StatusCode);
        Assert.True(await forms.Delete(form.Id.Key));
        var http = new DefaultHttpContext();
        var authorized = Substitute.For<IAuthorizationService>();
        authorized.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Success());
        var denied = Substitute.For<IAuthorizationService>();
        denied.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant).Returns(AuthorizationResult.Failed());
        Assert.Equal(404, ((IStatusCodeHttpResult)await ContactEndpoints.Form(form.Id.Key, http, context)).StatusCode);
        var order = new ModuleCreationOrder(context);
        Assert.Equal(403, ((IStatusCodeHttpResult)await ContactEndpoints.ManageRequest(saved.Id.Key, http, context, denied, order, _users, true)).StatusCode);
        var request = await ContactEndpoints.ManageRequest(saved.Id.Key, http, context, authorized, order, _users, true);
        Assert.True(Assert.IsType<ContactRequestResponse>(((IValueHttpResult)request).Value).IsDeleted);
        var formResult = await ContactEndpoints.ManageForm(form.Id.Key, http, context, authorized, true);
        Assert.True(Assert.IsType<ManagedContactForm>(((IValueHttpResult)formResult).Value).IsDeleted);
        Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.DeleteRequest(saved.Id.Key, context, commands, 1)).StatusCode);
        Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.DeleteRequest(saved.Id.Key, context, commands, 0)).StatusCode);
        Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.DeleteRequest(saved.Id.Key, context, commands, 2)).StatusCode);
        Assert.True(await forms.Restore(form.Id.Key));
    }

    [Fact]
    public async Task Retry_RejectsInProgressAndSentWithoutSendingAgain()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(Guid.NewGuid(), Request("Help", "admin@example.org", "Visitor", "v@example.org", "Question", "Hi", "sending")));
        var sender = new RecordingSender(() => throw new Exception("must not send"));
        Assert.Equal(409, ((IStatusCodeHttpResult)await ContactEndpoints.Retry(saved.Id.Key, context, commands, sender, NullLoggerFactory.Instance)).StatusCode);
        Assert.Equal("", sender.Recipient);
    }

    [Fact]
    public async Task ConcurrentRetryAndRead_KeepSingleDeliveryAndReadState()
    {
        await using var first = Context();
        await using var second = Context();
        var commands = new ContactRequestCommands(first, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(Guid.NewGuid(), Request("Help", "admin@example.org", "Visitor", "v@example.org", "Question", "Hi", "failed")));
        var sender = new BlockingSender();
        var delivery = ContactEndpoints.Retry(saved.Id.Key, first, commands, sender, NullLoggerFactory.Instance);
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var otherCommands = new ContactRequestCommands(second, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        var duplicate = await ContactEndpoints.Retry(saved.Id.Key, second, otherCommands, sender, NullLoggerFactory.Instance);
        Assert.Equal(409, ((IStatusCodeHttpResult)duplicate).StatusCode);
        var admin = Guid.NewGuid();
        var read = await ContactEndpoints.Read(saved.Id.Key, new(true), new DefaultHttpContext(), second, otherCommands, new Identity(admin));
        Assert.Equal(204, ((IStatusCodeHttpResult)read).StatusCode);
        sender.Release.SetResult();
        Assert.Equal(204, ((IStatusCodeHttpResult)await delivery).StatusCode);
        var current = Assert.Single(await second.ContactRequests.LatestOf(second.ContactRequests).ToKeyedAsync());
        Assert.Equal(admin, await second.ContactRequests.LatestOf(second.ContactRequests).OfKey(current.Key)
            .Select(request => EF.Property<Guid?>(request, "ReadBy")).SingleAsync());
        Assert.Equal(ContactDeliveryStatus.Sent, current.Entity.DeliveryStatus);
        Assert.Equal(1, sender.Count);
    }

    [Fact]
    public async Task DeletingDuringDelivery_DoesNotRecreateRequest()
    {
        await using var first = Context();
        await using var second = Context();
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(first).Create(Draft(Form())));
        var sender = new BlockingSender();
        var submission = ContactEndpoints.Submit(form.Id.Key, Submission(), new DefaultHttpContext(), first, new ContactRequestCommands(first, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>()), sender, NullLoggerFactory.Instance);
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var current = Assert.Single(await second.ContactRequests.LatestOf(second.ContactRequests).ToKeyedAsync());
        Assert.Equal(204, ((IStatusCodeHttpResult)await ContactEndpoints.DeleteRequest(current.Key, second, new ContactRequestCommands(second, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>()), 0)).StatusCode);
        sender.Release.SetResult();
        var receipt = await submission;
        Assert.Equal("sending", Assert.IsType<ContactReceipt>(((IValueHttpResult)receipt).Value).DeliveryStatus);
        Assert.Empty(await ((IContactContext)second).InDeletionState(second.ContactRequests, DeletionState.Active).ToListAsync());
    }

    [Fact]
    public async Task DatabaseErrorsAreNotReportedAsMissingOrConflict()
    {
        await using var context = Context();
        var commands = new ContactRequestCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
        await _connection.CloseAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => ContactEndpoints.Read(Guid.NewGuid(), new(true), new DefaultHttpContext(), context, commands, new Identity(Guid.NewGuid())));
    }

    [Fact]
    public void CorruptSchemasAreRejectedAndHeadersValidated()
    {
        Assert.Throws<FormatException>(() => ContactStringEnum.Parse<ContactFieldType>("unknown"));
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Schema(Draft(Form()) with
        {
            Fields = new ContactFieldSchema(default)
        }));
        Assert.False(ContactValidation.Valid(Form() with { SubjectMode = "unknown" }));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            TypeDescriptor.GetConverter(typeof(ContactSubjects)).ConvertFromInvariantString("{"));
        Assert.False(ContactValidation.Valid(Form() with { Subjects = ["Bad\r\nBcc: evil"] }));
        Assert.False(ContactValidation.Valid(Form() with { Recipient = "Name <a@example.org>" }));
        Assert.False(ContactValidation.Valid(Submission() with { Name = "bad\rname" }, Draft(Form()), out _));
    }

    [Fact]
    public void ContactJsonAndStringEnumConvertersRejectMalformedAndUnknownValues()
    {
        var factory = new ContactJsonArrayConverterFactory();
        Assert.True(factory.CanConvert(typeof(ContactSubjects)));
        Assert.True(factory.CanConvert(typeof(ContactFieldSchema)));
        Assert.True(factory.CanConvert(typeof(ContactFieldValues)));
        Assert.False(factory.CanConvert(typeof(string)));
        Assert.NotNull(factory.CreateConverter(typeof(ContactSubjects), new System.Text.Json.JsonSerializerOptions()));

        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactSubjects>("{}"));
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<ContactFieldSchema>("null"));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldType>("42"));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactDeliveryStatus>("\"unknown\""));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactSubjectMode>("\"unexpected\""));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContactStringEnum.ToToken((ContactSubjectMode)999));
        Assert.Throws<InvalidOperationException>(() =>
            factory.CreateConverter(typeof(string), new System.Text.Json.JsonSerializerOptions()));

        var converter = Assert.IsType<ContactStringEnumTypeConverter<ContactFieldType>>(
            TypeDescriptor.GetConverter(typeof(ContactFieldType)));
        Assert.True(converter.CanConvertFrom(null, typeof(string)));
        Assert.True(converter.CanConvertTo(null, typeof(string)));
        Assert.False(converter.CanConvertFrom(null, typeof(int)));
        Assert.False(converter.CanConvertTo(null, typeof(int)));
        Assert.Equal("textarea", converter.ConvertToInvariantString(ContactFieldType.Textarea));
        Assert.Equal(ContactFieldType.Email, converter.ConvertFromInvariantString("email"));
        Assert.Throws<FormatException>(() => converter.ConvertFromInvariantString("unknown"));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, null, 42));
        Assert.Throws<NotSupportedException>(() =>
            converter.ConvertTo(null, null, ContactFieldType.Text, typeof(int)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            converter.ConvertToInvariantString((ContactFieldType)999));
    }

    [Fact]
    public void ContactJsonValuesRejectInvalidArrayItemsAndNullTypeConverterValues()
    {
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactSubjects>("["));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldValues>("{}"));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactSubjects>("[1]"));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldSchema>("""[{"type":"unknown"}]"""));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldValues>("""[{"value":123}]"""));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            TypeDescriptor.GetConverter(typeof(ContactFieldValues)).ConvertFromInvariantString("null"));

        var converter = TypeDescriptor.GetConverter(typeof(ContactFieldValues));
        Assert.False(converter.CanConvertFrom(typeof(Guid)));
        Assert.False(converter.CanConvertTo(typeof(Guid)));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, null, 42));
        Assert.Throws<NotSupportedException>(() =>
            converter.ConvertTo(null, null, ContactFieldValues.Empty, typeof(int)));
        Assert.Throws<NotSupportedException>(() =>
            converter.ConvertTo(null, null, ContactFieldValues.Empty, typeof(Guid)));
        var factory = new ContactJsonArrayConverterFactory();
        Assert.False(factory.CanConvert(typeof(string)));
        Assert.Throws<InvalidOperationException>(() => factory.CreateConverter(typeof(string), new()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContactValidationRejectsInvalidCollectionsAndFieldLimits(bool freeText)
    {
        var form = Form() with
        {
            SubjectMode = freeText ? "freeText" : "choices",
            Subjects = freeText ? ["Unexpected"] : []
        };
        Assert.False(ContactValidation.Valid(form));
        Assert.False(ContactValidation.Valid(Form() with { Description = new string('d', 2001) }));

        Assert.False(ContactValidation.Valid(Form() with
        {
            Fields = [new("bad key", "Name", ContactFieldType.Text, false, 50)]
        }));
        Assert.False(ContactValidation.Valid(Form() with
        {
            Fields = [new("key", " ", ContactFieldType.Text, false, 50)]
        }));
        Assert.False(ContactValidation.Valid(Form() with
        {
            Fields = [new("key", "Name", ContactFieldType.Text, false, 2001)]
        }));
        Assert.False(ContactValidation.Valid(Form() with
        {
            Subjects = Enumerable.Range(0, 31).Select(i => $"Subject {i}").ToArray()
        }));
    }

    [Fact]
    public void ContactValidationCoversSubmissionHeadersRequiredFieldsAndEmailFields()
    {
        var fields = new[]
        {
            new ContactField("required", "Required", ContactFieldType.Text, true, 4),
            new ContactField("email", "Email", ContactFieldType.Email, false, 320)
        };
        var form = Draft(Form() with { Fields = fields, Subjects = ["Question"] });

        var validSubmission = Submission() with
        {
            Fields = new() { ["required"] = "okay", ["email"] = "person@example.org" }
        };
        Assert.True(ContactValidation.Valid(validSubmission, form, out _));
        Assert.True(ContactValidation.Valid(Submission() with { Fields = new() { ["required"] = "okay" } }, form, out var missingOptional));
        Assert.Equal("", Assert.Single(missingOptional, value => value.Key == "email").Value);

        var invalidSubmissions = new[]
        {
            validSubmission with { Fields = null! },
            validSubmission with { Name = new string('n', 201) },
            validSubmission with { Email = "Display Name <person@example.org>" },
            validSubmission with { Subject = " " },
            validSubmission with { Message = "" },
            validSubmission with { Message = new string('m', 10_001) },
            validSubmission with { Fields = new() { ["required"] = " ", ["email"] = "person@example.org" } },
            validSubmission with { Fields = new() { ["required"] = "longer", ["email"] = "person@example.org" } },
            validSubmission with { Fields = new() { ["required"] = "okay", ["email"] = "not-an-email" } }
        };

        foreach (var submission in invalidSubmissions)
        {
            Assert.False(ContactValidation.Valid(submission, form, out var values));
            Assert.Empty(values);
        }
    }

    [Fact]
    public void ContactValidationRejectsNullInvalidAndDuplicateSchemaEntries()
    {
        Assert.False(ContactValidation.Valid(Form() with { Name = " " }));
        Assert.False(ContactValidation.Valid(Form() with { Name = new string('n', 201) }));
        Assert.False(ContactValidation.Valid(Form() with { Subjects = ["Question", "Question"] }));
        Assert.False(ContactValidation.Valid(Form() with { Fields = [null!] }));
        Assert.False(ContactValidation.Valid(Form() with { Fields = [new("9key", "Label", ContactFieldType.Text, false, 1)] }));
        Assert.False(ContactValidation.Valid(Form() with { Fields = [new("key", "Label", (ContactFieldType)999, false, 1)] }));

        var draft = Draft(Form());
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Schema(draft with
        {
            Subjects = new ContactSubjects(default)
        }));
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Schema(draft with
        {
            Fields = new ContactFieldSchema(default)
        }));
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Schema(draft with
        {
            Fields = ContactFieldSchema.From([new ContactField("bad key", "Label", ContactFieldType.Text, false, 5)])
        }));
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Values(new ContactFieldValues(default)));
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Values(
            ContactFieldValues.From([null!])));
        Assert.Throws<InvalidOperationException>(() => ContactValidation.Values(
            ContactFieldValues.From([new ContactValue("key", "Label", null!)])));
    }

    [Fact]
    public void ContactStringEnumsRoundTripEveryTokenAndRejectNonCanonicalTokens()
    {
        Assert.Equal(
            ["freeText", "choices"],
            Enum.GetValues<ContactSubjectMode>().Select(ContactStringEnum.ToToken).ToArray());
        Assert.Equal(
            ["text", "textarea", "email", "boolean"],
            Enum.GetValues<ContactFieldType>().Select(ContactStringEnum.ToToken).ToArray());
        Assert.Equal(
            ["notRequested", "sending", "sent", "failed"],
            Enum.GetValues<ContactDeliveryStatus>().Select(ContactStringEnum.ToToken).ToArray());
        Assert.False(ContactStringEnum.TryParse<ContactFieldType>(None, out _));
        Assert.False(ContactStringEnum.TryParse<ContactFieldType>("Text".ToOption(), out _));
        Assert.Throws<FormatException>(() => ContactStringEnum.Parse<ContactFieldType>("Text"));
        Assert.Equal(ContactDeliveryStatus.Failed,
            System.Text.Json.JsonSerializer.Deserialize<ContactDeliveryStatus>("\"failed\""));
        Assert.Equal("\"boolean\"", System.Text.Json.JsonSerializer.Serialize(ContactFieldType.Boolean));
    }

    [Fact]
    public void ContactStringEnumUsesMemberNameWhenNoTokenIsSpecified()
    {
        Assert.Equal("Ready", ContactStringEnum.ToToken(UnannotatedStatus.Ready));
        Assert.Equal(UnannotatedStatus.Ready, ContactStringEnum.Parse<UnannotatedStatus>("Ready"));
        Assert.Throws<FormatException>(() => ContactStringEnum.Parse<UnannotatedStatus>("ready"));
    }

    private enum UnannotatedStatus { Ready }

    [Theory]
    [InlineData("[true]")]
    [InlineData("[{}]")]
    [InlineData("[\"ok\", 1]")]
    [InlineData("\"subject\"")]
    public void SubjectArraysRejectMalformedShapes(string json)
    {
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactSubjects>(json));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            TypeDescriptor.GetConverter(typeof(ContactSubjects)).ConvertFromInvariantString(json));
    }

    [Theory]
    [InlineData("""[{"key":42}]""")]
    [InlineData("""[{"required":"true"}]""")]
    [InlineData("""[{"type":"Text"}]""")]
    [InlineData("""[{"maxLength":false}]""")]
    [InlineData("[[]]")]
    public void FieldSchemaArraysRejectMalformedItems(string json) =>
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldSchema>(json));

    [Theory]
    [InlineData("""[{"key":true}]""")]
    [InlineData("""[{"label":[]}]""")]
    [InlineData("""[{"value":{}}]""")]
    [InlineData("[false]")]
    public void FieldValueArraysRejectMalformedItems(string json) =>
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<ContactFieldValues>(json));

    [Fact]
    public void ContactArrayDatabaseConvertersRoundTripAndRejectCorruptValues()
    {
        var subjects = new ContactJsonValueConverter<ContactSubjects, string>();
        var fields = new ContactJsonValueConverter<ContactFieldSchema, ContactField>();
        var values = new ContactJsonValueConverter<ContactFieldValues, ContactValue>();
        var subjectValue = ContactSubjects.From(["Question", "Other"]);
        var fieldValue = ContactFieldSchema.From([new("email", "Email", ContactFieldType.Email, true, 320)]);
        var submittedValue = ContactFieldValues.From([new("email", "Email", "a@example.org")]);

        Assert.Equal(subjectValue.Items.ToArray(), Assert.IsType<ContactSubjects>(subjects.ConvertFromProvider(subjects.ConvertToProvider(subjectValue))).Items.ToArray());
        Assert.Equal(fieldValue.Items.ToArray(), Assert.IsType<ContactFieldSchema>(fields.ConvertFromProvider(fields.ConvertToProvider(fieldValue))).Items.ToArray());
        Assert.Equal(submittedValue.Items.ToArray(), Assert.IsType<ContactFieldValues>(values.ConvertFromProvider(values.ConvertToProvider(submittedValue))).Items.ToArray());
        Assert.Throws<System.Text.Json.JsonException>(() => subjects.ConvertFromProvider("[1]"));
        Assert.Throws<System.Text.Json.JsonException>(() => fields.ConvertFromProvider("""[{"type":"bogus"}]"""));
        Assert.Throws<System.Text.Json.JsonException>(() => values.ConvertFromProvider("""[{"value":false}]"""));
    }

    [Fact]
    public void EnumConvertersRoundTripEveryValueAndRejectInvalidInput()
    {
        CheckEnumConverters<ContactSubjectMode>();
        CheckEnumConverters<ContactFieldType>();
        CheckEnumConverters<ContactDeliveryStatus>();
    }

    private static void CheckEnumConverters<TEnum>() where TEnum : struct, Enum
    {
        var database = new ContactStringEnumValueConverter<TEnum>();
        var descriptor = TypeDescriptor.GetConverter(typeof(TEnum));
        foreach (var value in Enum.GetValues<TEnum>())
        {
            var token = ContactStringEnum.ToToken(value);
            Assert.Equal(value, ContactStringEnum.Parse<TEnum>(token));
            Assert.Equal(value, descriptor.ConvertFromInvariantString(token));
            Assert.Equal(value, database.ConvertFromProvider(database.ConvertToProvider(value)));
            var json = System.Text.Json.JsonSerializer.Serialize(value);
            Assert.Equal(value, System.Text.Json.JsonSerializer.Deserialize<TEnum>(json));
        }

        Assert.Throws<FormatException>(() => database.ConvertFromProvider("INVALID"));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<TEnum>("null"));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<TEnum>("true"));
    }

    [Fact]
    public void RawEditor_MasksSensitiveColumns()
    {
        using var context = Context();
        var table = Assert.Single(context.RawTables, x => x.Name == "ContactRequests");
        Assert.All(new[] { "Name", "Email", "Subject", "Message", "Recipient", "FieldsJson" }, name => Assert.True(Assert.Single(table.Columns, column => column.Name == name).IsSensitive));
    }

    [Fact]
    public async Task Migrations_ApplySqliteAndGeneratePostgresScript()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var sqlite = new ContactContextSqlite(new DbContextOptionsBuilder<ContactContextSqlite>().UseSqlite(connection).Options);
        await sqlite.Database.MigrateAsync();
        Assert.Empty(await sqlite.Database.GetPendingMigrationsAsync());
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('ContactForms', 'ContactRequests')";
        Assert.Equal(2L, (long)(await command.ExecuteScalarAsync())!);
        await using var postgres = new ContactContextPostgresFactory().CreateDbContext([]);
        var script = postgres.GetService<IMigrator>().GenerateScript();
        Assert.Contains("ContactForms", script);
        Assert.Contains("ContactRequests", script);
    }

    public void Dispose() => _connection.Dispose();

    private sealed class RecordingSender(Action action) : IModuleEmailSender
    {
        public Action Action { get; set; } = action;
        public string Recipient { get; private set; } = "";
        public string Body { get; private set; } = "";
        public CancellationToken CancellationToken { get; private set; }
        public Task SendEmailAsync(string email, string subject, string htmlMessage, CancellationToken cancellationToken)
        {
            Recipient = email;
            Body = htmlMessage;
            CancellationToken = cancellationToken;
            Action();
            return Task.CompletedTask;
        }
    }

    private sealed class Identity(Guid id) : IModuleIdentity
    {
        public Task<Option<Guid>> UserId(HttpContext httpContext) => Task.FromResult(Some(id));
    }

    private sealed class BlockingSender : IModuleEmailSender
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Count { get; private set; }

        public async Task SendEmailAsync(string email, string subject, string htmlMessage, CancellationToken cancellationToken)
        {
            Count++;
            Started.SetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }
}
