using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessOperationAuthorizationTests
{
    [Theory]
    [InlineData("script")]
    [InlineData("query")]
    [InlineData("verification")]
    [InlineData("rollback")]
    [InlineData("timeout")]
    [InlineData("retries")]
    [InlineData("mode")]
    [InlineData("source")]
    public void TechnicalCorrectionsKeepTheApprovedIntent(string change)
    {
        var original = Command();
        var corrected = change switch
        {
            "script" => original with { GrantCommandTemplate = "comando corregido" },
            "query" => original with { QueryCommandTemplate = "consulta corregida" },
            "verification" => original with { VerificationCommandTemplate = "verificación corregida" },
            "rollback" => original with { RollbackCommandTemplate = "reversión corregida" },
            "timeout" => original with { TimeoutSeconds = 120 },
            "retries" => original with { MaxRetries = 2, IdempotencyMode = "Executor" },
            "mode" => original with { ExecutionMode = "Automatic" },
            _ => original with { AccessDefinitionFingerprint = "origen técnico actualizado" }
        };
        var before = AccessImpactService.BuildEffectiveOperationSnapshot(original, "Grant", original, original, original, true);
        var after = AccessImpactService.BuildEffectiveOperationSnapshot(corrected, "Grant", corrected, corrected, corrected, true);
        Assert.NotEqual(before.Hash, after.Hash);
        Assert.True(AccessOperationAuthorization.HasSameIntent(before.Json, after.Json));
        Assert.True(AccessOperationAuthorization.HasSameIntent(Resolved(before.Json), Resolved(after.Json)));
    }

    [Theory]
    [InlineData("operation")]
    [InlineData("access")]
    [InlineData("kind")]
    [InlineData("connector")]
    [InlineData("definition")]
    [InlineData("roleScope")]
    public void ChangedAccessOrScopeDoesNotReuseApproval(string change)
    {
        var original = Command();
        var corrected = change switch
        {
            "access" => original with { TargetId = 2 },
            "kind" => original with { TargetKind = "TechnicalRole" },
            "connector" => original with { ConnectorId = 2 },
            "definition" => original with { AuthorizationFingerprint = "otro acceso" },
            _ => original
        };
        var before = AccessImpactService.BuildEffectiveOperationSnapshot(original, "Grant");
        var after = AccessImpactService.BuildEffectiveOperationSnapshot(corrected, change == "operation" ? "Revoke" : "Grant");
        Assert.False(AccessOperationAuthorization.HasSameIntent(Resolved(before.Json), Resolved(after.Json, change == "roleScope" ? "otro alcance" : "alcance")));
    }

    [Fact]
    public void ConnectionAndScriptMaintenanceKeepDefinitionButChangedRightDoesNot()
    {
        var connector = new Connector { TechnicalConnectionId = 1 };
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector,
            new TechnicalConnection { Type = TechnicalConnectionTypes.PowerShell });
        var permission = new TechnicalPermission { TechnicalAccessResourceId = 7, Action = "PlatformPermission", AccessRight = "Read" };
        var original = AccessOperationAuthorization.DefinitionFingerprint(connector, permission, null);
        connector.AccountSourceRevision = Guid.NewGuid();
        connector.TechnicalConnection.AccountSourceRevision = Guid.NewGuid();
        connector.TechnicalConnection.ConfigurationJson = "{\"server\":\"dirección corregida\"}";
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { lookupByNameCommandTemplate = "script corregido" });
        Assert.Equal(original, AccessOperationAuthorization.DefinitionFingerprint(connector, permission, null));
        permission.AccessRight = "Write";
        Assert.NotEqual(original, AccessOperationAuthorization.DefinitionFingerprint(connector, permission, null));
        permission.AccessRight = "Read";
        connector.TechnicalConnectionId = 2;
        Assert.NotEqual(original, AccessOperationAuthorization.DefinitionFingerprint(connector, permission, null));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("sin plan")]
    [InlineData("[]")]
    [InlineData("{\"AuthorizationFingerprint\":\"x\"}")]
    public void MissingOrInvalidAuthorizationDoesNotPretendContinuity(string json)
        => Assert.False(AccessOperationAuthorization.HasSameIntent(json, json));

    [Fact]
    public void RoleScopeIgnoresDiagnosticWarningsButPreservesEveryPhysicalTarget()
    {
        var original = new TechnicalRoleResolution("Grant", "huella con avisos", [1],
            [new("TechnicalPermission", 7, [])], [], []);
        var sameScope = original with { ResolutionFingerprint = "otro diagnóstico", Warnings = ["Se corrigió una configuración"] };
        Assert.Equal(AccessOperationAuthorization.RoleScopeFingerprint(original), AccessOperationAuthorization.RoleScopeFingerprint(sameScope));
        var otherTarget = original with { Targets = [new("TechnicalPermission", 7, []), new("TechnicalPermission", 8, [])] };
        Assert.NotEqual(AccessOperationAuthorization.RoleScopeFingerprint(original), AccessOperationAuthorization.RoleScopeFingerprint(otherTarget));
    }

    private static string Resolved(string json, string scope = "alcance") => JsonSerializer.Serialize(new
    {
        EffectiveOperation = JsonNode.Parse(json),
        RoleResolution = new { ResolutionFingerprint = scope, AuthorizationFingerprint = scope }
    });

    private static AccessImpactService.TechnicalAccessRuntimeCommand Command() => new(1, "Prueba", "TechnicalPermission", 1, 1,
        "consulta", "asignación", "retiro", "verificación", "reversión", "Unavailable", 60, 0, "None")
        { AuthorizationFingerprint = "intención aprobada", AccessDefinitionFingerprint = "definición técnica" };
}
