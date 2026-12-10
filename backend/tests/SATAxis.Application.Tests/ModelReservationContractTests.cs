using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ModelReservationContractTests
{
    [Theory]
    [InlineData(nameof(CertificationCampaign), "campaignName description")]
    [InlineData(nameof(MatrixTemplate), "name description fields")]
    [InlineData(nameof(ReportDefinition))]
    [InlineData(nameof(MatrixGroup))]
    [InlineData(nameof(SoDRule))]
    [InlineData(nameof(BusinessProcess))]
    [InlineData(nameof(OrganizationUnitType))]
    [InlineData(nameof(AgileTribe))]
    [InlineData(nameof(AgileChapter))]
    [InlineData(nameof(AgileGuild))]
    [InlineData(nameof(AgileRole))]
    [InlineData(nameof(Position))]
    [InlineData(nameof(LaborRole))]
    [InlineData(nameof(AgileSquad), "name objective")]
    [InlineData(nameof(Connector))]
    [InlineData(nameof(TechnicalConnection))]
    [InlineData(nameof(TechnicalPlatform))]
    [InlineData(nameof(TechnicalPermission))]
    [InlineData(nameof(TechnicalRole))]
    [InlineData(nameof(BusinessApplication))]
    public void EveryProfileChecksBothDirectionsAndPreservesTheOtherEdit(string entity, string fields = "name description")
    {
        var allowed = ModelFieldDelta.ProfileFields(entity)!;
        var names = fields.Split(' ');
        Assert.True(allowed.SetEquals(names));
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var field in names)
        foreach (var other in names)
        {
            var change = new UpdateIntent([field], [field]);
            var peer = new UpdateIntent([other], [other]);
            var payload = JsonSerializer.Serialize(new { fieldDeltaVersion = 1, templateParts = true, updateIntent = change });
            bool Independent(string data, UpdateIntent next) => entity == nameof(MatrixTemplate)
                ? ModelFieldDelta.IndependentTemplate(data, next) : ModelFieldDelta.Independent(data, next, allowed);
            Assert.Equal(field != other, Independent(payload, peer));
            Assert.False(Independent(JsonSerializer.Serialize(new { updateIntent = change }), peer));
            Assert.False(Independent(payload, new([other, "code"], [other, "code"])));
            var before = names.Append("code").ToDictionary(k => k, k => k);
            var desired = new Dictionary<string, string>(before) { [field] = "approved" };
            var actual = new Dictionary<string, string>(before) { [other] = "concurrent" };
            Dictionary<string, string> Apply() => ModelFieldDelta.MergeProfile(JsonSerializer.Serialize(before), desired,
                actual, change, web, entity, templateParts: true);
            if (field != other)
            {
                var merged = Apply();
                Assert.Equal("approved", merged[field]);
                Assert.Equal("concurrent", merged[other]);
                actual["code"] = "different";
            }
            Assert.Throws<ResourceVersionConflictException>(Apply);
        }
    }

    [Fact]
    public void EveryReferenceProjectionIsSymmetricAndPreservesUnknownOrMixedContracts()
    {
        (string Type, string Read, string Write)[] allowed =
        [
            (nameof(Company), "company-identity", "company-profile"),
            (nameof(BusinessApplication), "technical-profile", "application-description"),
            (nameof(BusinessApplication), "policy-target", "application-description"),
            (nameof(BusinessApplication), "matrix-target", "application-description"),
            (nameof(TechnicalPlatform), "policy-target", "catalog-description"),
            (nameof(TechnicalPlatform), "matrix-target", "catalog-description"),
            (nameof(TechnicalRole), "policy-target", "catalog-description"),
            (nameof(TechnicalPermission), "policy-target", "catalog-description"),
            (nameof(Connector), "policy-target", "catalog-description"),
            (nameof(Person), "matrix-target", "person-notes"),
            (nameof(Person), "matrix-target", "person-contact"),
            (nameof(Person), "account-holder", "person-notes"),
            (nameof(Person), "account-holder", "person-contact"),
            (nameof(Person), "center-membership", "person-contact"),
            (nameof(Person), "center-membership", "person-notes"),
            (nameof(Person), "platform-owner", "person-notes")
        ];
        var roots = ModelBusinessActionCatalog.All.Select(x => x.EntityType).Distinct();
        var reads = allowed.Select(x => x.Read).Distinct().Append("unknown").Append(null);
        var writes = allowed.Select(x => x.Write).Distinct().Append("mixed").Append(null);
        foreach (var type in roots)
        foreach (var r in reads)
        foreach (var w in writes)
        {
            var read = new ModelChangeAdmissionScope(type, 1, false, r);
            var write = new ModelChangeAdmissionScope(type, 1, true, w);
            var conflict = !allowed.Any(x => x.Type == type && x.Read == r && x.Write == w);
            Assert.Equal(conflict, ModelChangeAdmissionGuard.Conflicts(read, write));
            Assert.Equal(conflict, ModelChangeAdmissionGuard.Conflicts(write, read));
            Assert.True(ModelChangeAdmissionGuard.Conflicts(read with { Writes = true }, write));
            Assert.False(ModelChangeAdmissionGuard.Conflicts(read, write with { Writes = false }));
        }
        var collection = new ModelChangeAdmissionScope(ModelChangeAdmissionGuard.ApplicationContentsType, 1, false);
        var add = collection with { Writes = true };
        Assert.True(ModelChangeAdmissionGuard.Conflicts(collection, add));
        Assert.True(ModelChangeAdmissionGuard.Conflicts(add, collection));
        Assert.False(ModelChangeAdmissionGuard.Conflicts(add, add));
    }

    [Fact]
    public void SemanticVersionsIgnoreTheLastEditorOnlyForNewContracts()
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=unused;Integrated Security=True").Options);
        SATAxis.Domain.Common.PublicEntity[] rows =
            [new TechnicalRole(), new TechnicalPermission(), new Connector(), new BusinessApplication(), new TechnicalPlatform()];
        foreach (var row in rows)
        {
            var reference = ModelFieldDelta.ReferenceVersion(db, row);
            var legacy = ModelFieldDelta.ReferenceVersion(db, row, legacy: true);
            var context = ModelFieldDelta.ProfileContext(db, row);
            var original = ModelFieldDelta.ProfileContext(db, row, legacy: true);
            Assert.StartsWith("reference-v2:", reference);
            Assert.StartsWith("reference-v1:", legacy);
            Assert.True(ModelFieldDelta.MatchesProfileContext(db, row, original));
            row.UpdatedBySysUserId = 42;
            Assert.NotEqual(legacy, ModelFieldDelta.ReferenceVersion(db, row, legacy: true));
            Assert.False(ModelFieldDelta.MatchesProfileContext(db, row, original));
            db.Entry(row).Property("Description").CurrentValue = "Texto independiente";
            Assert.Equal(reference, ModelFieldDelta.ReferenceVersion(db, row));
            Assert.True(ModelFieldDelta.MatchesProfileContext(db, row, context));
            row.IsDeleted = true;
            Assert.NotEqual(reference, ModelFieldDelta.ReferenceVersion(db, row));
            Assert.False(ModelFieldDelta.MatchesProfileContext(db, row, context));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DescriptiveIntentCannotHideAnAdditionalWrite(bool mixed)
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=unused;Integrated Security=True").Options);
        List<ModelChangeAdmissionScope> scopes = [new(nameof(BusinessApplication), 1, true)];
        if (mixed) scopes.Add(new(nameof(TechnicalPermission), 7, true));
        var item = new ExecutionQueueItem
        {
            EntityType = nameof(BusinessApplication), EntityId = 1,
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
            PayloadJson = JsonSerializer.Serialize(new
            {
                updateIntent = new UpdateIntent(["description"], ["description"]),
                modelAdmission = new ModelChangeAdmissionEvidence(1, scopes)
            })
        };
        var destination = new ModelChangeAdmissionGuard.Destination
            { Task = new AccessRemediationTask { TechnicalPermissionId = 7, BusinessApplicationId = 2 } };
        Assert.Equal(mixed, await ModelChangeAdmissionGuard.IntersectsModelAsync(db, item, destination, default));
        destination.Task.BusinessApplicationId = 1;
        // Sin evidencia del Conector no se puede descartar el uso del dato.
        Assert.True(await ModelChangeAdmissionGuard.IntersectsModelAsync(db, item, destination, default));
    }
}
