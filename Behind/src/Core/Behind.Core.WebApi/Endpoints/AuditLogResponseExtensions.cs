using System.Globalization;
using Behind.Common;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.Database.DataTransferObjects;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public static class AuditLogResponseExtensions
{
    private const string OwnerProperty = "Owner";
    private const string ParentProperty = "Parent";

    extension(User user)
    {
        public AuditLogActor ToActor(Option<Guid> id = default) =>
            user switch
            {
                HumanUser human => new AuditLogActor(
                    nameof(HumanUser),
                    id.Map(key => key.ToUserLabel(human.DisplayName)).GetOrElse(human.DisplayName),
                    human.Emails.Select(email => email.Value).ToList())
                    { Id = id.Match<Guid?>(() => null, key => key) },
                ServiceUser service => new AuditLogActor(
                    nameof(ServiceUser),
                    id.Map(key => key.ToUserLabel(service.Name)).GetOrElse(service.Name),
                    []) { Id = id.Match<Guid?>(() => null, key => key) },
                SystemUser => new AuditLogActor(nameof(SystemUser), "System", []),
                GuestUser => new AuditLogActor(nameof(GuestUser), "Guest", []),
                UnknownUser unknown => new AuditLogActor(nameof(UnknownUser), $"Unknown user {unknown.Id}", []),
                _ => new AuditLogActor(user.GetType().Name, user.GetType().Name, [])
            };
    }

    extension(AuditLogEntry.AuditAction action)
    {
        public IReadOnlyList<AuditLogChange> ToChanges() =>
            action switch
            {
                AuditLogEntry.Updated updated => updated.Differences
                    .Select(difference => new AuditLogChange(
                        difference.PropertyName,
                        difference.OldValue.ToDisplayValue().Match<string?>(() => null, value => value),
                        difference.NewValue.ToDisplayValue().Match<string?>(() => null, value => value)))
                    .ToList(),
                AuditLogEntry.ChangeOwnership ownership =>
                [
                    new AuditLogChange(OwnerProperty, ownership.OldOwnerId.ToString(), ownership.NewOwnerId.ToString())
                ],
                AuditLogEntry.Moved moved =>
                [
                    new AuditLogChange(ParentProperty, moved.OldParentId.ToString(), moved.NewParentId.ToString())
                ],
                _ => []
            };
    }

    extension(AuditLogChange change)
    {
        public AuditLogChange Labeled(AuditLabels labels) =>
            change with
            {
                OldValue = labels.Label(change.OldValue.ToOption()).Match<string?>(() => null, value => value),
                NewValue = labels.Label(change.NewValue.ToOption()).Match<string?>(() => null, value => value)
            };
    }

    extension(object? value)
    {
        private Option<string> ToDisplayValue() =>
            value is null ? None : Convert.ToString(value, CultureInfo.InvariantCulture).ToOption();
    }

    extension(AuditLogEntry entry)
    {
        public AuditLogItem ToItem(AuditLabels labels) =>
            new(
                entry.Timestamp,
                entry.EntityName,
                entry.EntityKey,
                labels.LabelKey(entry.EntityKey),
                entry.Action.GetType().Name,
                entry.Action.ToChanges().Select(change => change.Labeled(labels)).ToList(),
                entry.User.ToActor(entry.ActorId),
                entry.BehalfOf.Match<AuditLogActor?>(() => null, behalfOf => behalfOf.ToActor(entry.BehalfOfActorId)));
    }
}
