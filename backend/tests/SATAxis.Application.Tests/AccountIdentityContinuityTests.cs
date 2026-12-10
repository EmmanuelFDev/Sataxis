using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccountIdentityContinuityTests
{
    [Theory]
    [InlineData("otro-repositorio", "tabla", "1", "SqlTableKey", false)]
    [InlineData("repositorio", "otra-tabla", "1", "SqlTableKey", false)]
    [InlineData("repositorio", "tabla", "2", "SqlTableKey", false)]
    [InlineData("repositorio", "tabla", "1", "ExternalId", false)]
    [InlineData("", "tabla", "1", "SqlTableKey", false)]
    [InlineData("repositorio", "tabla", "1", "SqlTableKey", true)]
    public void LocalIdentifierRequiresTheSameRepositoryAndSource(string repository, string source, string id, string type, bool expected)
    {
        var relation = Relation();
        var evidence = JsonSerializer.Serialize(new { repositoryIdentity = repository, sourceIdentity = source });
        Assert.Equal(expected, AccountIdentityContinuity.CanRevalidate(relation, id, type, evidence));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"repositoryIdentity\":1}")]
    [InlineData("evidencia inválida")]
    public void MissingOrInvalidProofCannotRebindAnExistingIdentity(string evidence)
    {
        var relation = Relation(); relation.ResolutionEvidenceJson = evidence;
        Assert.False(AccountIdentityContinuity.CanRevalidate(relation, "1", "SqlTableKey", Relation().ResolutionEvidenceJson));
        Assert.Null(AccountIdentityContinuity.VerificationProof(evidence, "SqlTableKey"));
    }

    [Fact]
    public void SidAloneDoesNotConfirmTheSameDirectoryObject()
    {
        var guid = Guid.NewGuid();
        var relation = new AccountTechnicalConnection { ExternalAccountId = "S-1-5-21-100-200-300-400",
            ExternalAccountIdType = "SID", ResolutionStatus = "Verified", ResolutionEvidenceJson = JsonSerializer.Serialize(new { objectGuid = guid }) };
        Assert.True(AccountIdentityContinuity.CanRevalidate(relation, relation.ExternalAccountId, "SID", relation.ResolutionEvidenceJson));
        Assert.False(AccountIdentityContinuity.CanRevalidate(relation, relation.ExternalAccountId, "SID", "{}"));
        Assert.False(AccountIdentityContinuity.CanRevalidate(relation, relation.ExternalAccountId, "SID", JsonSerializer.Serialize(new { objectGuid = Guid.NewGuid() })));
    }

    [Fact]
    public void FirstResolutionDoesNotCreateAFictitiousMaintenanceHistory()
    {
        var relation = new AccountTechnicalConnection();
        var evidence = AccountIdentityContinuity.PreserveEvidence(relation, "{\"verificada\":true}", "actual");
        Assert.Null(JsonNode.Parse(evidence)!["maintenanceHistory"]);
    }

    [Fact]
    public void KnownDirectoryProofIsCanonicalWithoutDiscardingItsPhysicalObjectIdentity()
    {
        var guid = Guid.NewGuid();
        var evidence = JsonSerializer.Serialize(new { executor = "Captura anterior",
            continuity = new { objectGuid = guid.ToString("B").ToUpperInvariant() } });
        var proof = AccountIdentityContinuity.VerificationProof(evidence, "SID");
        Assert.Equal(JsonSerializer.Serialize(new { objectGuid = guid.ToString("D") }), proof);
        var relation = new AccountTechnicalConnection { ExternalAccountId = "S-1-5-21-100", ExternalAccountIdType = "SID",
            ResolutionStatus = "Verified", ResolutionEvidenceJson = evidence };
        Assert.True(AccountIdentityContinuity.CanRevalidate(relation, relation.ExternalAccountId, "SID", proof!));
        Assert.Null(AccountIdentityContinuity.VerificationProof("{\"objectGuid\":\"sin-prueba\"}", "SID"));
    }

    [Fact]
    public void SubsequentObservationsRetainMaintenanceHistoryWithoutDuplicatingIt()
    {
        var relation = Relation(); relation.ExternalScope = "anterior";
        var oldEvidence = relation.ResolutionEvidenceJson;
        relation.ResolutionEvidenceJson = AccountIdentityContinuity.PreserveEvidence(relation, "{\"nueva\":true}", "actual");
        relation.ExternalScope = "actual";
        relation.ResolutionEvidenceJson = AccountIdentityContinuity.PreserveEvidence(relation, "{\"posterior\":true}", "actual");
        var history = JsonNode.Parse(relation.ResolutionEvidenceJson)!["maintenanceHistory"]!.AsArray();
        var entry = Assert.Single(history)!;
        Assert.Equal("anterior", entry["externalScope"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(oldEvidence), entry["evidence"]));
    }

    private static AccountTechnicalConnection Relation() => new() { ExternalAccountId = "1", ExternalAccountIdType = "SqlTableKey",
        ResolutionStatus = "Verified", ResolutionEvidenceJson = "{\"continuity\":{\"repositoryIdentity\":\"repositorio\",\"sourceIdentity\":\"tabla\"}}" };

    [Theory]
    [InlineData("001", "USUARIO", true)]
    [InlineData("002", "USUARIO", false)]
    [InlineData("001", "OTRO", false)]
    [InlineData("", "USUARIO", false)]
    public void SapMaintenancePreservesOnlyTheSameNaturalKey(string client, string name, bool expected)
    {
        var relation = new AccountTechnicalConnection { ExternalAccountId = "001:USUARIO", ExternalAccountIdType = "SapClientUserName",
            ResolutionStatus = "NaturalKeyVerified", ResolutionEvidenceJson = "{\"client\":\"001\",\"accountName\":\"USUARIO\"}" };
        var current = JsonSerializer.Serialize(new { client, accountName = name, observedAt = DateTimeOffset.UtcNow });
        Assert.Equal(expected, AccountIdentityContinuity.CanRevalidate(relation, "001:USUARIO", "SapClientUserName", current));
        if (expected)
        {
            Assert.Equal(AccountIdentityContinuity.ObjectProofRevision(relation.ResolutionEvidenceJson, "SapClientUserName"),
                AccountIdentityContinuity.ObjectProofRevision(current, "SapClientUserName"));
            using var proof = JsonDocument.Parse(AccountIdentityContinuity.VerificationProof(current, "SapClientUserName")!);
            Assert.Equal("001", proof.RootElement.GetProperty("client").GetString());
        }
        Assert.Equal("NaturalKeyVerified", relation.ResolutionStatus);
    }

    [Fact]
    public void CustomScriptMaintenanceRequiresExplicitRepositoryAndSourceProof()
    {
        var relation = Relation();
        relation.ExternalAccountIdType = "ExternalId";
        Assert.True(AccountIdentityContinuity.CanRevalidate(relation, "1", "ExternalId", relation.ResolutionEvidenceJson));
        Assert.False(AccountIdentityContinuity.CanRevalidate(relation, "1", "ExternalId", "{}"));
        Assert.False(AccountIdentityContinuity.CanRevalidate(relation, "1", "ExternalId", "{\"repositoryIdentity\":\"otro\",\"sourceIdentity\":\"tabla\"}"));
    }
}
