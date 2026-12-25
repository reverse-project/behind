using Behind.Common.WebApi.OpenApi;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.OpenApi;

namespace Behind.Tests.CommonWebApi;

public sealed class BearerSecuritySchemeTransformerTests
{
    [Fact]
    public async Task Transform_WithoutBearerScheme_LeavesDocumentUnchanged()
    {
        var schemes = Substitute.For<IAuthenticationSchemeProvider>();
        schemes.GetAllSchemesAsync().Returns(Task.FromResult<IEnumerable<AuthenticationScheme>>([]));
        var document = new OpenApiDocument();

        await new BearerSecuritySchemeTransformer(schemes).TransformAsync(document, null!, CancellationToken.None);

        Assert.Null(document.Components);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Transform_WithBearerScheme_AddsSecurityAndPreservesExistingComponents(bool existingComponents)
    {
        var schemes = Substitute.For<IAuthenticationSchemeProvider>();
        schemes.GetAllSchemesAsync().Returns(Task.FromResult<IEnumerable<AuthenticationScheme>>(
            [new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler))]));
        var operation = new OpenApiOperation();
        var document = new OpenApiDocument
        {
            Components = existingComponents ? new OpenApiComponents
            {
                SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
                {
                    ["existing"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey }
                }
            } : null,
            Paths = new OpenApiPaths
            {
                ["/example"] = new OpenApiPathItem
                {
                    Operations = new() { [HttpMethod.Get] = operation }
                }
            }
        };

        await new BearerSecuritySchemeTransformer(schemes).TransformAsync(document, null!, CancellationToken.None);

        var securitySchemes = document.Components!.SecuritySchemes!;
        var bearer = Assert.IsType<OpenApiSecurityScheme>(securitySchemes[JwtBearerDefaults.AuthenticationScheme]);
        Assert.Equal(SecuritySchemeType.Http, bearer.Type);
        Assert.Equal("bearer", bearer.Scheme);
        Assert.Equal("JWT", bearer.BearerFormat);
        Assert.Equal(existingComponents, securitySchemes.ContainsKey("existing"));
        Assert.Single(Assert.Single(operation.Security!));
    }
}
