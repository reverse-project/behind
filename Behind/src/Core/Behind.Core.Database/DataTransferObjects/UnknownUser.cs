using Behind.Core.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record UnknownUser(Guid Id) : User(None);
