using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationAppliesDatesCompositionAndStatusAsOneProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var technicalRole = new TechnicalRole { Code = "JOINT", Name = "Contenedor lógico" };
        var configuration = new AgileStructureRoleConfiguration
        {
            StructureType = "Chapter", ChapterId = seeds.Single(x => x.Kind == "Chapter").Id,
            AgileRoleId = seeds.Single(x => x.Kind == "Role").Id, Status = "Activo"
        };
        db.AddRange(technicalRole, configuration);
        await db.SaveChangesAsync();
        db.AgileStructureRoleTechnicalRoles.Add(new AgileStructureRoleTechnicalRole
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRole.Id
        });
        await db.SaveChangesAsync();
        var version = Convert.ToBase64String(configuration.RowVersion);
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var body = new JsonObject
        {
            ["rowVersion"] = version,
            ["operationReason"] = "Cambio conjunto",
            ["changes"] = new JsonObject { ["status"] = "Inactivo", ["validTo"] = "2035-12-31T00:00:00Z",
                ["technicalRoleIds"] = new JsonArray() }
        };
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch,
            $"/api/agile/structureroleconfigurations/{configuration.PublicId}", body.ToJsonString()));
        db.ChangeTracker.Clear();
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(new[] { ExecutionOperationTypes.ChangeTechnicalComposition, ExecutionOperationTypes.DeactivateStructureRole,
                ExecutionOperationTypes.UpdateStructureRoleValidity },
            ModelChangeApprovalRequirements.Read(task.PayloadJson).Select(x => x.OperationType).Order());
        var pending = await db.AgileStructureRoleConfigurations.SingleAsync();
        Assert.Equal("Activo", pending.Status);
        Assert.Null(pending.ValidTo);
        Assert.Single(await db.AgileStructureRoleTechnicalRoles.ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configuration.Id, after, task.Id);
        db.ChangeTracker.Clear();
        var applied = await db.AgileStructureRoleConfigurations.SingleAsync();
        Assert.Equal("Inactivo", applied.Status);
        Assert.Equal(new DateTimeOffset(2035, 12, 31, 0, 0, 0, TimeSpan.Zero), applied.ValidTo);
        Assert.Empty(await db.AgileStructureRoleTechnicalRoles.ToArrayAsync());
        var appliedAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyAgileStructureRoleConfigurationChange");
        Assert.Equal("Cambio conjunto", appliedAudit.Justification);
        using (var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
        var appliedVersion = Convert.ToBase64String(applied.RowVersion);
        await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configuration.Id, after, task.Id);
        Assert.Equal(appliedVersion, Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync()).RowVersion));
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(true));
        var notice194 = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", notice194.Kind);
        Assert.Equal(task.PublicId, notice194.SourceId);
        Assert.Equal(nameof(AgileStructureRoleConfiguration), notice194.ResourceType);
        Assert.DoesNotContain("Cambio conjunto", notice194.Summary);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InactiveConfigurationDistinguishesAttributeAndCompositionPolicies()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        Guid id;
        long internalId;
        await using (var db = fixture.CreateContext())
        {
            var technicalRole = new TechnicalRole { Code = "TECH", Name = "Contenedor lógico" };
            var configuration = new AgileStructureRoleConfiguration
            {
                StructureType = "Chapter", ChapterId = seeds.Single(x => x.Kind == "Chapter").Id,
                AgileRoleId = seeds.Single(x => x.Kind == "Role").Id, Status = "Inactivo"
            };
            db.AddRange(technicalRole, configuration);
            await db.SaveChangesAsync();
            db.AgileStructureRoleTechnicalRoles.Add(new AgileStructureRoleTechnicalRole
            {
                AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRole.Id
            });
            await db.SaveChangesAsync();
            id = configuration.PublicId;
            internalId = configuration.Id;
        }
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        string initialVersion;
        await using (var db = fixture.CreateContext())
            initialVersion = Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync()).RowVersion);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(initialVersion, Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync()).RowVersion));
            Assert.Single(await db.AgileStructureRoleTechnicalRoles.ToListAsync());
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        }
        foreach (var attributes in new[] { true, false })
        {
            string version;
            await using (var db = fixture.CreateContext())
                version = Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync()).RowVersion);
            var changes = attributes
                ? new JsonObject { ["validTo"] = "2035-12-31T00:00:00Z" }
                : new JsonObject { ["technicalRoleIds"] = new JsonArray() };
            var request = new JsonObject { ["rowVersion"] = version, ["changes"] = changes };
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch,
                $"/api/agile/structureroleconfigurations/{id}", request.ToJsonString()));
            await using var apply = fixture.CreateContext();
            var task = await apply.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
            Assert.Equal(attributes ? ExecutionOperationTypes.UpdateAttributes : ExecutionOperationTypes.ChangeTechnicalComposition,
                task.OperationType);
            Assert.Single(await apply.AgileStructureRoleTechnicalRoles.ToListAsync());
            var configuration = await apply.AgileStructureRoleConfigurations.SingleAsync();
            Assert.Equal("Inactivo", configuration.Status);
            if (attributes) Assert.Null(configuration.ValidTo);
            task.Status = ExecutionQueueStatuses.Running;
            await apply.SaveChangesAsync();
            var after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
            await new AccessImpactService(apply, PartialUpdateSqlFixture.Audit(apply), null!, null!)
                .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(internalId, after, task.Id);
            task.Status = ExecutionQueueStatuses.Completed;
            await apply.SaveChangesAsync();
            apply.ChangeTracker.Clear();
            Assert.Equal(new DateTimeOffset(2035, 12, 31, 0, 0, 0, TimeSpan.Zero),
                (await apply.AgileStructureRoleConfigurations.SingleAsync()).ValidTo);
            if (!attributes) Assert.Empty(await apply.AgileStructureRoleTechnicalRoles.ToListAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationStatusPatchPreservesTheAggregateAndAppliesOnlyThroughWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var role = seeds.Single(seed => seed.Kind == "Role");
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));

        foreach (var kind in new[] { "Chapter", "Guild" })
        {
            var structure = seeds.Single(seed => seed.Kind == kind);
            var initialStatus = kind == "Chapter" ? "Activo" : "Inactivo";
            var requestedStatus = kind == "Chapter" ? "Inactivo" : "Activo";
            Guid publicId;
            string version;
            long internalId;
            await using (var db = fixture.CreateContext())
            {
                var configuration = new AgileStructureRoleConfiguration
                {
                    AgileRoleId = role.Id, StructureType = kind,
                    ChapterId = kind == "Chapter" ? structure.Id : null,
                    GuildId = kind == "Guild" ? structure.Id : null,
                    Status = initialStatus, ValidFrom = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), ValidTo = new(2035, 12, 31, 0, 0, 0, TimeSpan.Zero)
                };
                db.AgileStructureRoleConfigurations.Add(configuration);
                await db.SaveChangesAsync();
                publicId = configuration.PublicId;
                internalId = configuration.Id;
                version = Convert.ToBase64String(configuration.RowVersion);
            }
            var route = $"/api/agile/structureroleconfigurations/{publicId}";
            var body = new JsonObject
            {
                ["rowVersion"] = version,
                ["operationReason"] = "Cambio de estado desde el listado",
                ["changes"] = new JsonObject { ["status"] = requestedStatus }
            };
            fixture.SetRole(SysRoleCodes.Auditor);
            Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Patch, route, body.ToJsonString()));
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
            Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch,
                $"/api/agile/structureroleconfigurations/{Guid.NewGuid()}", body.ToJsonString()));
            var stale = body.DeepClone().AsObject();
            stale["rowVersion"] = "AAAAAAAAAAA=";
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, stale.ToJsonString()));
            var invalid = body.DeepClone().AsObject();
            invalid["changes"]!["status"] = "Temporal";
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, invalid.ToJsonString()));
            invalid = body.DeepClone().AsObject();
            invalid["changes"]!["isDeleted"] = false;
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, invalid.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, body.ToJsonString()));
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, body.ToJsonString()));

            long taskId;
            string after;
            await using (var db = fixture.CreateContext())
            {
                var configuration = await db.AgileStructureRoleConfigurations.SingleAsync(item => item.Id == internalId);
                Assert.Equal(initialStatus, configuration.Status);
                taskId = configuration.ExecutionQueueItemId!.Value;
                var task = await db.ExecutionQueueItems.SingleAsync(item => item.Id == taskId);
                Assert.Equal(kind == "Chapter" ? ExecutionOperationTypes.Deactivate : ExecutionOperationTypes.Activate, task.OperationType);
                after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
                var snapshot = JsonNode.Parse(after)!;
                Assert.Equal(requestedStatus, snapshot["Status"]!.GetValue<string>());
                Assert.Empty(snapshot["TechnicalRoleIds"]!.AsArray());
                Assert.Empty(snapshot["TechnicalPermissionIds"]!.AsArray());
                task.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(internalId, after, taskId);
            await using (var db = fixture.CreateContext())
            {
                var configuration = await db.AgileStructureRoleConfigurations.AsNoTracking().SingleAsync(item => item.Id == internalId);
                Assert.Equal(requestedStatus, configuration.Status);
                Assert.Equal(structure.Id, configuration.StructureId);
                Assert.Equal(role.Id, configuration.AgileRoleId);
                Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), configuration.ValidFrom);
                Assert.Equal(new DateTimeOffset(2035, 12, 31, 0, 0, 0, TimeSpan.Zero), configuration.ValidTo);
                Assert.False(configuration.IsDeleted);
            }
        }
    }
}
