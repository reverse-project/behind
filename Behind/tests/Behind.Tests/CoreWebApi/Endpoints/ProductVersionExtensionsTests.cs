using System.Reflection;
using System.Reflection.Emit;
using Behind.Core.WebApi.Endpoints;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class ProductVersionExtensionsTests
{
    [Fact]
    public void ProductVersion_RemovesBuildMetadataFromInformationalVersion()
    {
        Assembly assembly = CreateAssembly(
            new Version(1, 2, 3, 4),
            informationalVersion: "1.2.3-preview.1+build.42");

        Assert.Equal("1.2.3-preview.1", assembly.ProductVersion);
    }

    [Fact]
    public void ProductVersion_UsesAssemblyVersionWhenInformationalVersionIsMissing()
    {
        Assembly assembly = CreateAssembly(new Version(4, 5, 6), informationalVersion: null);

        Assert.Equal("4.5.6.0", assembly.ProductVersion);
    }

    private static Assembly CreateAssembly(Version? version, string? informationalVersion)
    {
        var name = new AssemblyName($"ProductVersionTests{Guid.NewGuid():N}")
        {
            Version = version
        };
        var assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);

        if (informationalVersion is not null)
        {
            var constructor = typeof(AssemblyInformationalVersionAttribute)
                .GetConstructor([typeof(string)])!;
            assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, [informationalVersion]));
        }

        return assembly;
    }
}
