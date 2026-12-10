using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class NestedPartialUpdateContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ConnectorPatchPreservesOmittedConfigurationAndRejectsForeignNestedFields()
    {
        var before = new PutConnectorRequest
        {
            RowVersion = new byte[8], Code = "CON", Name = "Conector", Status = "Active",
            TechnicalConnectionId = Guid.NewGuid(), Description = "Detalle",
            Configuration = new() { Mode = "Production", ApplicationCode = "APP", AccessQuery = "consulta",
                ScopedAccessQuery = "acotada", AccountNamePolicyCaseSensitive = true }
        };
        var after = Apply(before, """{"configuration":{"MODE":"QA"}}""");
        Assert.Equal("QA", after.Configuration.Mode);
        Assert.Equal("APP", after.Configuration.ApplicationCode);
        Assert.Equal("consulta", after.Configuration.AccessQuery);
        Assert.Equal("acotada", after.Configuration.ScopedAccessQuery);
        Assert.True(after.Configuration.AccountNamePolicyCaseSensitive);
        Assert.Equal("Production", before.Configuration.Mode);
        var cleared = Apply(after, """{"configuration":{"applicationCode":"","accountNamePolicyCaseSensitive":false}}""");
        Assert.Empty(cleared.Configuration.ApplicationCode);
        Assert.False(cleared.Configuration.AccountNamePolicyCaseSensitive);
        Assert.Equal("consulta", cleared.Configuration.AccessQuery);
        Assert.Throws<JsonException>(() => Apply(before, """{"configuration":{"internalMarker":null}}"""));
        Assert.Throws<ValidationException>(() => Apply(before, """{"configuration":{"applicationCode":null}}"""));
    }

    [Fact]
    public void ConnectorNullCollectionAndEmptyCollectionHaveTheSameMeaning()
    {
        var before = new PutConnectorRequest
        {
            RowVersion = new byte[8], Code = "CON", Name = "Conector", Status = "Active",
            TechnicalConnectionId = Guid.NewGuid(), Description = "Detalle",
            Configuration = new() { Mode = "Production", ApplicationCode = "APP", AccessQuery = "consulta" }
        };
        var nullChange = Apply(before, """{"configuration":{"nativeOperations":null}}""");
        var emptyChange = Apply(before, """{"configuration":{"nativeOperations":[]}}""");
        Assert.NotNull(nullChange.Configuration.NativeOperations);
        Assert.Empty(nullChange.Configuration.NativeOperations!);
        Assert.Equal(emptyChange.Configuration.NativeOperations, nullChange.Configuration.NativeOperations);
        Assert.Null(Apply(before, """{"name":"Nuevo"}""").Configuration.NativeOperations);
    }

    [Fact]
    public void ConnectionPatchKeepsOptionsAndAllowsOnlyExplicitKnownOptionRemoval()
    {
        var before = new PutTechnicalConnectionRequest
        {
            RowVersion = new byte[8], Code = "AD", Name = "Directorio", Status = "Active", Type = "ActiveDirectoryLdap",
            TechnicalPlatformId = Guid.NewGuid(), Description = "Detalle",
            Configuration = JsonSerializer.SerializeToElement(new { ldapServer = "ldap.invalid", domainDns = "example.invalid", timeoutSeconds = 20, useSsl = true })
        };
        var after = Apply(before, """{"configuration":{"timeoutSeconds":30}}""");
        Assert.Equal("ldap.invalid", after.Configuration.GetProperty("ldapServer").GetString());
        Assert.True(after.Configuration.GetProperty("useSsl").GetBoolean());
        Assert.Equal(30, after.Configuration.GetProperty("timeoutSeconds").GetInt32());
        var clear = Apply(after, """{"configuration":{"domainDns":null}}""");
        var normalized = TechnicalConnectionUpdateConfiguration.Normalize(clear.Configuration, before.Type, clear.Type);
        Assert.False(normalized.TryGetProperty("domainDns", out _));
        Assert.Equal("ldap.invalid", normalized.GetProperty("ldapServer").GetString());
        Assert.Throws<ValidationException>(() => Apply(before, """{"configuration":{"internalMarker":null}}"""));
        Assert.Throws<ValidationException>(() => Apply(before, """{"configuration":{"password":null}}"""));
        var foreignRemoval = Apply(before, """{"configuration":{"sqlServer":null}}""");
        Assert.Throws<ValidationException>(() => TechnicalConnectionUpdateConfiguration.Normalize(foreignRemoval.Configuration, before.Type, foreignRemoval.Type));
    }

    [Fact]
    public void CertificationPatchCannotRemoveOmittedExclusionsOrTheOtherSelection()
    {
        var excluded = Guid.NewGuid();
        var before = Draft(new("OrganizationalToTechnical",
            new(true, [new("Person", [], [excluded])]), new(true, [])));
        var after = Apply(before, """{"scopeDefinition":{"organizationalSelection":{"all":true}}}""");
        var scope = CertificationScopeDefinitionParser.NormalizeAndValidate(after.ScopeDefinition);
        Assert.Equal(excluded, Assert.Single(Assert.Single(scope.OrganizationalSelection.Dimensions!).ExcludedIds!));
        Assert.True(scope.TechnicalSelection.All);
        Assert.Equal(before.ScopeDefinition.Orientation, scope.Orientation);
        var emptyObject = Apply(before, """{"scopeDefinition":{}}""");
        Assert.Empty(PartialUpdateContract<PutCertificationCampaignDraftRequest>.Describe(before, emptyObject, Json).ChangedProperties);
    }

    [Fact]
    public void ReplacedDimensionsRequireExplicitOptionalMembersAndCanBeClearedExplicitly()
    {
        var included = Guid.NewGuid();
        var before = Draft(new("OrganizationalToTechnical",
            new(false, [new("OrganizationUnit", [included], [Guid.NewGuid()], true)]), new(true, [])));
        Assert.Throws<JsonException>(() => Apply(before,
            """{"scopeDefinition":{"organizationalSelection":{"dimensions":[{"type":"OrganizationUnit","includedIds":["INCLUDED"]}]}}}""".Replace("INCLUDED", included.ToString())));
        var after = Apply(before,
            """{"scopeDefinition":{"organizationalSelection":{"dimensions":[{"type":"OrganizationUnit","includedIds":["INCLUDED"],"excludedIds":[],"includeDescendants":false}]}}}""".Replace("INCLUDED", included.ToString()));
        var dimension = Assert.Single(after.ScopeDefinition.OrganizationalSelection.Dimensions!);
        Assert.Empty(dimension.ExcludedIds!);
        Assert.False(dimension.IncludeDescendants);
        Assert.False(after.ScopeDefinition.OrganizationalSelection.All);
        Assert.True(after.ScopeDefinition.TechnicalSelection.All);
        var cleared = Apply(after, """{"scopeDefinition":{"organizationalSelection":{"all":true,"dimensions":[]}}}""");
        Assert.Empty(CertificationScopeDefinitionParser.NormalizeAndValidate(cleared.ScopeDefinition).OrganizationalSelection.Dimensions!);
    }

    private static PutCertificationCampaignDraftRequest Draft(CertificationScopeDefinition scope) => new()
    {
        RowVersion = new byte[8], CampaignName = "Campaña", OwnerPersonId = Guid.NewGuid(), ScopeDefinition = scope
    };

    private static T Apply<T>(T current, string changes) where T : PutRequest
    {
        var payload = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(current.RowVersion), changes = JsonDocument.Parse(changes).RootElement });
        return PartialUpdateContract<T>.Apply(current, PartialUpdateContract<T>.Read(payload, Json), Json);
    }
}
