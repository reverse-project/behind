namespace Behind.Core.Database.DataTransferObjects;

public static class BuiltInEntityIds
{
    public static Guid SystemUserId => Guid.Parse("10000000-0000-0000-0000-000000000000");
    public static Guid SystemRoleId => Guid.Parse("10000000-0000-0000-0000-000000000000");
    public static Guid GuestUserId => Guid.Parse("20000000-0000-0000-0000-000000000000");
    public static Guid GuestRoleId => Guid.Parse("20000000-0000-0000-0000-000000000000");
}
