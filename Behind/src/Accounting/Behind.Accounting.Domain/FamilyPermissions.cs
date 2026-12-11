namespace Behind.Accounting.Domain;

[Flags]
public enum FamilyPermissions
{
    None = 0,
    ViewExpenses = 1 << 0,
    CreateExpenses = 1 << 1,
    EditOwnExpenses = 1 << 2,
    EditAnyExpenses = 1 << 3,
    ManageCategories = 1 << 4
}
