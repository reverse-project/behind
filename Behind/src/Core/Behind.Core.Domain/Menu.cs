using System.Text.Json.Serialization;
namespace Behind.Core.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<MenuTarget>))]
public enum MenuTarget
{
    CurrentPage,
    NewTab,
    NewWindow
}

[JsonConverter(typeof(JsonStringEnumConverter<MenuItemKind>))]
public enum MenuItemKind
{
    Link,
    User
}

public sealed record Menu(string Name, string Title)
{
    public const string EntityType = nameof(Menu);
    public const int MaxNameLength = 100;
    public const int MaxTitleLength = 200;

}

public sealed record MenuItem(
    string Title,
    string Url,
    MenuTarget Target,
    MenuItemKind Kind,
    int Position)
{
    public const string EntityType = nameof(MenuItem);
    public const int MaxTitleLength = 200;
    public const int MaxUrlLength = 2_000;

}
