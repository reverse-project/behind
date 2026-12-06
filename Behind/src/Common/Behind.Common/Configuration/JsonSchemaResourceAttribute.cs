namespace Behind.Common.Configuration;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
public sealed class JsonSchemaResourceAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
