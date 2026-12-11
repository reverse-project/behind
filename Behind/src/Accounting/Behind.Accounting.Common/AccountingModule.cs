using Behind.Common.Modules;

namespace Behind.Accounting.Common;

public static class AccountingModule
{
    public const string Area = "Accounting";
    public const string Read = Area + "." + GrantActions.Read;
    public const string Write = Area + "." + GrantActions.Write;
    public const string Manage = Area + "." + GrantActions.Manage;

    public static ModuleDescriptor Descriptor { get; } = new("accounting", "Accounting")
    {
        GrantAreas =
        [
            new ModuleGrantArea(Area, ModuleAudience.Administration,
                [GrantActions.Read, GrantActions.Write, GrantActions.Manage])
        ]
    };
}
