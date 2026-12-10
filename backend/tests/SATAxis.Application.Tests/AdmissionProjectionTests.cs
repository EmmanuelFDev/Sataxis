using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AdmissionProjectionTests
{
    [Theory]
    [InlineData(nameof(Person), "center-membership", "person-notes")]
    [InlineData(nameof(Person), "center-membership", "person-contact")]
    [InlineData(nameof(Person), "platform-owner", "person-notes")]
    [InlineData(nameof(Company), "company-identity", "company-profile")]
    [InlineData(nameof(BusinessApplication), "technical-profile", "application-description")]
    [InlineData(nameof(BusinessApplication), "policy-target", "application-description")]
    [InlineData(nameof(Connector), "policy-target", "catalog-description")]
    [InlineData(nameof(TechnicalPermission), "policy-target", "catalog-description")]
    [InlineData(nameof(TechnicalRole), "policy-target", "catalog-description")]
    [InlineData(nameof(TechnicalPlatform), "policy-target", "catalog-description")]
    public void ProjectionIsSymmetricAndPreservesLegacyAndMembershipWrites(string type, string read, string write)
    {
        var prior = new ModelChangeAdmissionScope(type, 20, false, read);
        var next = new ModelChangeAdmissionScope(type, 20, true, write);
        Assert.False(ModelChangeAdmissionGuard.Conflicts(prior, next));
        Assert.False(ModelChangeAdmissionGuard.Conflicts(next, prior));
        Assert.True(ModelChangeAdmissionGuard.Conflicts(prior with { Writes = true }, next));
        Assert.True(ModelChangeAdmissionGuard.Conflicts(prior with { Projection = null }, next));
        Assert.True(ModelChangeAdmissionGuard.Conflicts(prior, next with { Projection = null }));
    }

    private sealed record Profile(string Code, string Name, string Description, string Status);

    [Theory]
    [InlineData(nameof(BusinessProcess))]
    [InlineData(nameof(TechnicalPlatform))]
    [InlineData(nameof(MatrixTemplate))]
    [InlineData(nameof(SoDRule))]
    [InlineData(nameof(BusinessApplication))]
    [InlineData(nameof(TechnicalPermission))]
    [InlineData(nameof(TechnicalRole))]
    [InlineData(nameof(Connector))]
    [InlineData(nameof(TechnicalConnection))]
    [InlineData(nameof(Position))]
    [InlineData(nameof(AgileChapter))]
    public void DescriptionDeltaKeepsIndependentNameAndRejectsLifecycleChanges(string entity)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var original = new Profile("C", "Uno", "", "Active");
        var requested = original with { Description = "Cambio" };
        Profile Apply(Profile current) => ModelFieldDelta.MergeProfile(JsonSerializer.Serialize(original, options),
            requested, current, new(["description"], ["description"]), options, entity);
        Assert.Equal(requested with { Name = "Dos" }, Apply(original with { Name = "Dos" }));
        Assert.Throws<ResourceVersionConflictException>(() => Apply(original with { Status = "Inactive" }));
    }
}
