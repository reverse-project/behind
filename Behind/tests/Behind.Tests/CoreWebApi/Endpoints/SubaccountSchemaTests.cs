using System.Text.Json.Nodes;
using Behind.Common;
using Json.Schema;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class SubaccountSchemaTests
{
    [Theory]
    [InlineData("""{"displayName":"Alex","pin":"1234","proof":{"primaryPin":"9999"}}""", false)]
    [InlineData("""{"displayName":"Alex","primaryPin":"1234","proof":{"primaryPin":"9999"}}""", false)]
    [InlineData("""{"displayName":"Alex","pin":"1234","proof":{"currentPin":"9999","primaryPin":null}}""", true)]
    [InlineData("""{"displayName":"Alex","primaryPin":"1234","proof":{"currentPin":"9999"}}""", true)]
    [InlineData("""{"displayName":"Alex","pin":"1234","proof":{"password":"secret"}}""", true)]
    [InlineData("""{"displayName":"Alex","pin":"1234","proof":{"magicToken":"token"}}""", true)]
    [InlineData("""{"displayName":"Alex","pin":"1234","proof":{"currentPin":"9999","primaryPin":"1111"}}""", false)]
    [InlineData("""{"displayName":"Alex","proof":{"primaryPin":"9999"}}""", true)]
    public void Create_ValidatesPrimaryPinProof(string request, bool expected)
    {
        Assert.Equal(expected, ReadDefinition("create").Evaluate(JsonNode.Parse(request)).IsValid);
    }

    [Theory]
    [InlineData("create", """{"displayName":"Alex","proof":null}""", true)]
    [InlineData("create", """{"displayName":"Alex","pin":"0042","proof":null}""", false)]
    [InlineData("create", """{"displayName":"Alex","pin":"0042","proof":{"currentPin":"0017"}}""", true)]
    [InlineData("create", """{"displayName":"Alex","pin":"0042","proof":{"currentPin":"0017","primaryPin":null}}""", true)]
    [InlineData("create", """{"displayName":"Alex","pin":"0042","proof":{"currentPin":"0017","primaryPin":"0022"}}""", false)]
    [InlineData("update", """{"displayName":"Alex","proof":null}""", true)]
    [InlineData("update", """{"displayName":"Alex","clearPin":true,"proof":null}""", false)]
    [InlineData("update", """{"displayName":"Alex","clearPin":true,"proof":{"currentPin":"0017"}}""", true)]
    public void CreateAndUpdate_RequireProofForPinChanges(string definition, string request, bool expected)
    {
        Assert.Equal(expected, ReadDefinition(definition).Evaluate(JsonNode.Parse(request)).IsValid);
    }

    [Theory]
    [InlineData("""{"pin":"0042","proof":{"currentPin":null,"password":"secret"}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":null,"magicToken":"token"}}""", true)]
    [InlineData("""{"clearPin":true,"proof":{"currentPin":null,"password":"secret"}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":""}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017","password":null}}""", true)]
    [InlineData("""{"clearPin":true,"proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":null,"password":null}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"password":"secret","magicToken":"token"}}""", false)]
    public void SelfPinMutation_ValidatesCurrentPinAndFirstSetupProofs(string request, bool expected)
    {
        Assert.Equal(expected, ReadDefinition("selfPinMutation").Evaluate(JsonNode.Parse(request)).IsValid);
    }

    [Theory]
    [InlineData("""{"pin":"0042"}""", true)]
    [InlineData("""{"pin":"0042","clearPin":false,"proof":null}""", true)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"password":"secret"}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"magicToken":"token"}}""", true)]
    [InlineData("""{"clearPin":true,"proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"clearPin":true}""", false)]
    [InlineData("""{"clearPin":true,"pin":"0042","proof":{"currentPin":"0017"}}""", false)]
    [InlineData("""{"pin":"","proof":{"currentPin":"0017"}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017","password":"secret"}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"password":"secret","magicToken":"token"}}""", false)]
    public void SelfPinMutation_ValidatesFirstSetupAndCredentialRules(string request, bool expected)
    {
        Assert.Equal(expected, ReadDefinition("selfPinMutation").Evaluate(JsonNode.Parse(request)).IsValid);
    }

    [Fact]
    public void Switch_AllowsLongConfiguredPins()
    {
        var request = new JsonObject { ["pin"] = new string('1', 200) };
        Assert.True(ReadDefinition("switch").Evaluate(request).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"pin":null}""")]
    [InlineData("""{"pin":"0001"}""")]
    public void Switch_AllowsPrimaryRequestsWithoutDestinationPin(string request)
    {
        Assert.True(ReadDefinition("switch").Evaluate(JsonNode.Parse(request.Length == 0 ? "{}" : request)).IsValid);
    }

    [Fact]
    public void Family_RequiresAllLatestRequiredFields()
    {
        var schema = ReadDefinition("family");
        var requiredFields = new[]
        {
            "accounts",
            "isPrimary",
            "primaryUserId",
            "primaryHasPin",
            "canBrowseAndRelease",
            "linkUnlinkEnabled",
            "linkUnlinkRequiresDirectSignIn",
            "currentHasPin",
            "isLinked",
            "canRespondToInvitations",
            "switchAccounts",
            "canManageChildren"
        };

        Assert.True(schema.Evaluate(CreateValidFamily()).IsValid);

        foreach (var field in requiredFields)
        {
            var familyWithoutField = CreateValidFamily();
            familyWithoutField.AsObject().Remove(field);
            Assert.False(schema.Evaluate(familyWithoutField).IsValid, $"Expected {field} to be required.");

            var familyWithInvalidField = CreateValidFamily();
            familyWithInvalidField[field] = new JsonObject();
            Assert.False(schema.Evaluate(familyWithInvalidField).IsValid, $"Expected {field} to be validated.");
        }
    }

    [Fact]
    public void Family_SwitchTargetsHidePrivateData()
    {
        var family = CreateValidFamily();
        family["switchAccounts"] = new JsonArray(JsonNode.Parse("""
            {
              "displayName":"Target",
              "birthday":null,
              "email":null,
              "isChild":false,
              "userId":"286a5ce1-e229-4dc7-b33b-5f8379455d97",
              "hasPin":true
            }
            """));

        var schema = ReadDefinition("family");
        Assert.True(schema.Evaluate(family).IsValid);
        family["switchAccounts"]![0]!["email"] = "private@example.test";
        Assert.False(schema.Evaluate(family).IsValid);
        family["switchAccounts"]![0]!["email"] = null;
        family["switchAccounts"]![0]!["birthday"] = "1980-01-01";
        Assert.False(schema.Evaluate(family).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Family_AllowsBlankStoredNamesButRequestsRejectThem(string displayName)
    {
        var family = CreateValidFamily();
        family["accounts"] = new JsonArray(JsonNode.Parse($$"""
            {
              "displayName": {{System.Text.Json.JsonSerializer.Serialize(displayName)}},
              "isChild": false,
              "userId": "286a5ce1-e229-4dc7-b33b-5f8379455d97",
              "hasPin": false,
              "canRelease": true
            }
            """));
        var request = new JsonObject { ["displayName"] = displayName };

        Assert.True(ReadDefinition("family").Evaluate(family).IsValid);
        Assert.True(ReadDefinition("account").Evaluate(family["accounts"]![0]).IsValid);
        Assert.False(ReadDefinition("create").Evaluate(request).IsValid);
        Assert.False(ReadDefinition("update").Evaluate(request).IsValid);
    }

    [Theory]
    [InlineData("""{"displayName":"Family","clearPin":true,"pin":"1234","proof":{"currentPin":"0017"}}""", false)]
    [InlineData("""{"displayName":"Family","clearPin":true,"pin":"","proof":{"currentPin":"0017"}}""", false)]
    [InlineData("""{"displayName":"Family","clearPin":true,"pin":null,"proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"displayName":"Family","clearPin":true,"proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"displayName":"Family","clearPin":true,"proof":{"primaryPin":"1234"}}""", true)]
    [InlineData("""{"displayName":"Family","clearPin":false,"pin":"1234","proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"displayName":"Family","pin":"1234","proof":{"currentPin":"0017"}}""", true)]
    [InlineData("""{"displayName":"Family","pin":"1234"}""", false)]
    public void Update_ValidatesPinOperations(string request, bool expected)
    {
        Assert.Equal(expected, ReadDefinition("update").Evaluate(JsonNode.Parse(request)).IsValid);
    }

    [Theory]
    [InlineData("""{"pin":"5678","proof":{"primaryPin":"1234"}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017","password":null}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017","password":"secret"}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":null,"password":null}}""", false)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017","primaryPin":null}}""", true)]
    [InlineData("""{"pin":"0042","proof":{"currentPin":"0017","primaryPin":"0022"}}""", false)]
    public void PinMutation_ProofAcceptsExactlyOneNonNullCredential(string request, bool expected)
    {
        Assert.Equal(expected, ReadDefinition("pinMutation").Evaluate(JsonNode.Parse(request)).IsValid);
    }

    private static JsonObject CreateValidFamily() => JsonNode.Parse("""
        {
          "accounts": [],
          "isPrimary": false,
          "primaryUserId": "5418cd9a-dc39-4af9-9845-1891a543eda9",
          "primaryHasPin": false,
          "canBrowseAndRelease": true,
          "linkUnlinkEnabled": true,
          "linkUnlinkRequiresDirectSignIn": false,
          "currentHasPin": true,
          "isLinked": true,
          "canRespondToInvitations": false,
          "switchAccounts": [],
          "canManageChildren": false
        }
        """)!.AsObject();

    private static JsonSchema ReadDefinition(string name)
    {
        var assembly = typeof(FunctionalExtensions).Assembly;
        var resource = Assert.Single(assembly.GetManifestResourceNames(),
            item => item.EndsWith(".subaccounts-1.0.0.schema.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        var schema = JsonNode.Parse(stream)!;
        schema["$ref"] = $"#/$defs/{name}";
        return JsonSchemaTestHelper.FromText(schema.ToJsonString());
    }
}
