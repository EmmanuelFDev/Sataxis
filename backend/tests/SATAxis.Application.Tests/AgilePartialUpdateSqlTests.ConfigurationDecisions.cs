using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> ConfigurationCommandDecisions()
    {
        foreach (var operation in new[] { "AssignRelation", "UpdateAttributes", "ChangeTechnicalComposition", "Activate", "Deactivate", "RemoveRelation" })
            foreach (var approve in new[] { false, true }) yield return [operation, approve];
    }

    [LiveSqlServerTheory, MemberData(nameof(ConfigurationCommandDecisions)), Trait("Category", "LiveConnector")]
    public async Task AgileConfigurationCommandNotifiesItsOwnApproverAndWaitsForTheExactDecision(string operation, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var (requester, approver) = await DecisionActorsAsync(db);
        var chapter = seeds.Single(x => x.Kind == "Chapter"); var role = seeds.Single(x => x.Kind == "Role");
        var from = DateTimeOffset.UtcNow.AddYears(-1); var until = DateTimeOffset.UtcNow.AddYears(2);
        AgileStructureRoleConfiguration? original = null;
        if (operation != ExecutionOperationTypes.AssignRelation)
        {
            original = new() { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id,
                Status = operation == "Activate" ? "Inactivo" : "Activo", ValidFrom = from, ValidTo = until };
            db.Add(original);
        }
        var technical = new TechnicalRole { Code = "CONTENEDOR", Name = "Contenedor lógico" };
        var authority = ModelBusinessActionScopes.Resolve(new(nameof(AgileStructureRoleConfiguration), operation));
        db.AddRange(technical, DecisionPolicy(authority.EntityType, authority.OperationType, approver)); await db.SaveChangesAsync();
        var service = DecisionService(db, requester);
        var request = new SaveAgileStructureRoleConfigurationRequest("Chapter", chapter.PublicId, role.PublicId, from,
            operation == "UpdateAttributes" ? until.AddDays(-1) : until,
            operation == "ChangeTechnicalComposition" ? [technical.PublicId] : [], [], "Decisión de configuración")
        { Status = operation == "Deactivate" ? "Inactivo" : "Activo", RowVersion = original is null ? null : Convert.ToBase64String(original.RowVersion) };
        if (operation == "RemoveRelation") await service.RemoveStructureRoleConfigurationAsync(original!.PublicId, "Retiro propio", rowVersion: request.RowVersion);
        else if (original is null) await service.AddStructureRoleConfigurationAsync(request);
        else await service.UpdateStructureRoleConfigurationAsync(original.PublicId, request);
        db.ChangeTracker.Clear(); var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(nameof(AgileStructureRoleConfiguration), task.EntityType); Assert.Equal(operation, task.OperationType);
        var row = await db.AgileStructureRoleConfigurations.SingleAsync(); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        var pending = await DecisionConfigurationStateAsync(fixture, row.Id);
        async Task Apply() => await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
            .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(row.Id, snapshot.AfterJson, task.Id);
        await DecideCommandAsync(db, task, approver, approve, Apply, async () =>
            Assert.Equal(pending, await DecisionConfigurationStateAsync(fixture, row.Id)));
        await using var verify = fixture.CreateContext(); var saved = await verify.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync();
        var evidence = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.Equal(approve, evidence.AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "ApplyAgileStructureRoleConfigurationChange"));
        if (!approve)
        {
            Assert.True(operation == "AssignRelation" ? saved.IsDeleted || saved.Status != "Activo" : !saved.IsDeleted);
            if (operation != "AssignRelation") Assert.Equal(operation == "Activate" ? "Inactivo" : "Activo", saved.Status);
            Assert.Empty(await verify.AgileStructureRoleTechnicalRoles.ToArrayAsync()); return;
        }
        Assert.Equal(operation == "RemoveRelation", saved.IsDeleted);
        if (operation != "RemoveRelation") Assert.Equal(operation == "Deactivate" ? "Inactivo" : "Activo", saved.Status);
        Assert.Equal(operation == "UpdateAttributes" ? until.AddDays(-1) : until, saved.ValidTo);
        Assert.Equal(operation == "ChangeTechnicalComposition" ? 1 : 0, await verify.AgileStructureRoleTechnicalRoles.CountAsync());
        var applied = await DecisionConfigurationStateAsync(fixture, row.Id); var auditCount = await verify.AuditLogs.CountAsync();
        await Apply(); Assert.Equal(applied, await DecisionConfigurationStateAsync(fixture, row.Id));
        Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
        Assert.Equal(evidence.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }

    private static async Task<string> DecisionConfigurationStateAsync(PartialUpdateSqlFixture fixture, long id)
    {
        await using var db = fixture.CreateContext(); var row = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync(x => x.Id == id);
        return JsonSerializer.Serialize(new { row.Status, row.IsDeleted, row.ValidFrom, row.ValidTo, Version = Convert.ToBase64String(row.RowVersion),
            Roles = await db.AgileStructureRoleTechnicalRoles.Where(x => x.AgileStructureRoleConfigurationId == id).Select(x => x.TechnicalRoleId).OrderBy(x => x).ToArrayAsync() });
    }
}
