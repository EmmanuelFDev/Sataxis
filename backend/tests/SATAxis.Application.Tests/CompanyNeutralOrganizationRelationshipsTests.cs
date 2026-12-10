using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class CompanyNeutralOrganizationRelationshipsTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LegacyTreeCreateUsesFormalModelGovernanceAndOperationReason()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await db.Companies.SingleAsync(x => x.PublicId == DefaultCompanyDefinition.PublicId);
        var type = new OrganizationUnitType { Code = "TYPE", Name = "Tipo", Status = "Active" };
        db.Add(type);
        db.Add(new ActionGovernancePolicy { Code = "LEGACY-CREATE", Name = "Alta con motivo",
            EntityType = nameof(OrganizationUnit), OperationType = ExecutionOperationTypes.Create,
            ExecutionMode = ActionExecutionModes.Immediate, OperationReasonMode = "Required",
            Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();

        var administration = CreateGovernedTree(db);
        var legacy = new OrganizationTreeApplicationService(db, administration);
        var command = new OrganizationNodeCommand { Type = "unit", Code = "UNIT", Name = "Unidad",
            Status = "Active", OrganizationUnitTypeId = type.PublicId };

        await Assert.ThrowsAsync<ValidationException>(() => legacy.CreateNodeAsync(command));
        Assert.IsType<BadRequestObjectResult>(await new OrganizationTreeController(legacy)
            .CreateNode(command, CancellationToken.None));
        Assert.Empty(await db.OrganizationUnits.ToListAsync());

        command.OperationReason = "Alta solicitada por Organización";
        var created = await legacy.CreateNodeAsync(command);
        Assert.Equal(UseCaseHttpStatus.Created, created.Status);
        await ApplyUnitProposalAsync(db, administration);
        var unit = await db.OrganizationUnits.SingleAsync();
        Assert.Equal(company.Id, unit.CompanyId);

        db.Add(new ActionGovernancePolicy { Code = "LEGACY-UPDATE", Name = "Edición con motivo",
            EntityType = nameof(OrganizationUnit), OperationType = ExecutionOperationTypes.UpdateAttributes,
            ExecutionMode = ActionExecutionModes.Immediate, OperationReasonMode = "Required",
            Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var update = new OrganizationNodeCommand { Type = "unit", Id = unit.PublicId, Code = unit.Code,
            Name = "Unidad editada", Status = unit.Status, OrganizationUnitTypeId = type.PublicId,
            CompanyId = company.PublicId, RowVersion = unit.RowVersion.ToArray() };
        await Assert.ThrowsAsync<ValidationException>(() => legacy.UpdateNodeAsync(update));
        Assert.Equal("Unidad", (await db.OrganizationUnits.SingleAsync()).Name);

        var put = new PutOrganizationTreeNodeRequest { Type = "unit", Id = unit.PublicId,
            Code = unit.Code, Name = update.Name!, Description = unit.Description, Status = unit.Status,
            OrganizationUnitTypeId = type.PublicId, CompanyId = company.PublicId,
            ParentId = null, ResponsiblePersonId = null, RowVersion = update.RowVersion,
            OperationReason = "Edición solicitada por Organización" };
        var response = await new OrganizationTreeController(legacy).UpdateNode(put, CancellationToken.None);
        Assert.Equal(202, Assert.IsType<ObjectResult>(response).StatusCode);
        await ApplyUnitProposalAsync(db, administration);
        Assert.Equal("Unidad editada", (await db.OrganizationUnits.SingleAsync()).Name);

        db.Add(new ActionGovernancePolicy { Code = "LEGACY-DELETE", Name = "Baja con motivo",
            EntityType = nameof(OrganizationUnit), OperationType = ExecutionOperationTypes.Delete,
            ExecutionMode = ActionExecutionModes.Immediate, OperationReasonMode = "Required",
            Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        var legacyWithLifecycle = new OrganizationTreeApplicationService(db,
            new OrganizationTreeAdministrationService(db, lifecycle, null!, PartialUpdateSqlFixture.Audit(db)));
        await Assert.ThrowsAsync<ValidationException>(() => legacyWithLifecycle.DeleteNodeAsync("area", unit.PublicId));
        Assert.False((await db.OrganizationUnits.SingleAsync()).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task UnitPatchPreservesOmittedCompanyAndClearsExplicitNull()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "EMP", Name = "Empresa" };
        var type = new OrganizationUnitType { Code = "TYPE", Name = "Tipo general", Status = "Active" };
        db.AddRange(company, type);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "UNI", Name = "Unidad", Status = "Active",
            OrganizationUnitTypeId = type.Id, CompanyId = company.Id, RowVersion = new byte[8] };
        db.OrganizationUnits.Add(unit);
        db.Add(new ActionGovernancePolicy { Code = "PATCH-UNIT", Name = "Edición inmediata", EntityType = nameof(OrganizationUnit),
            OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var service = CreateGovernedTree(db);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        async Task ApplyAsync(string changes)
        {
            var current = (await service.GetUpdateAsync(unit.PublicId))!;
            var body = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(current.RowVersion),
                changes = JsonDocument.Parse(changes).RootElement });
            var patch = PartialUpdateContract<PutOrganizationUnitRequest>.Read(body, json);
            var merged = PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, patch, json);
            Assert.Equal(UseCaseHttpStatus.Accepted, (await service.UpdateAsync("unit", unit.PublicId, merged.ToCommand())).Status);
            await ApplyUnitProposalAsync(db, service);
        }

        await ApplyAsync("{\"name\":\"Unidad editada\"}");
        db.ChangeTracker.Clear();
        Assert.Equal(company.Id, (await db.OrganizationUnits.SingleAsync()).CompanyId);
        await ApplyAsync("{\"companyId\":null}");
        db.ChangeTracker.Clear();
        Assert.Null((await db.OrganizationUnits.SingleAsync()).CompanyId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task BothOrganizationWritersAssignDefaultCompanyOnCreateAndPreserveItOnUpdate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var otherCompany = new Company { Code = "EMP-OTHER", Name = "Otra Empresa" };
        var company = await db.Companies.SingleAsync(x => x.PublicId == DefaultCompanyDefinition.PublicId);
        db.Companies.Add(otherCompany);
        await db.SaveChangesAsync();
        var unitType = new OrganizationUnitType
        {
            Code = "TYPE-LEGACY",
            Name = "Tipo histórico",
            CompanyId = company.Id,
            Status = "Active"
        };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();
        var parent = new OrganizationUnit
        {
            Code = "UNIT-PARENT",
            Name = "Unidad superior histórica",
            CompanyId = company.Id,
            OrganizationUnitTypeId = unitType.Id,
            Status = "Active"
        };
        db.OrganizationUnits.Add(parent);
        await db.SaveChangesAsync();

        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Move })
            db.Add(new ActionGovernancePolicy { Code = "COMPANY" + operation, Name = "Edición inmediata", EntityType = nameof(OrganizationUnit),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var administration = CreateGovernedTree(db);
        var administrationResponse = await administration.CreateAsync(new OrganizationTreeNodeCommand(
            "UNIT-ADMIN",
            "Unidad administrativa",
            string.Empty,
            "Active",
            unitType.PublicId,
            parent.PublicId,
            null,
            null));
        Assert.Equal(UseCaseHttpStatus.Created, administrationResponse.Status);
        await ApplyUnitProposalAsync(db, administration);

        var application = new OrganizationTreeApplicationService(db, administration);
        var applicationResponse = await application.CreateNodeAsync(new OrganizationNodeCommand
        {
            Type = "organizationUnit",
            Code = "UNIT-APP",
            Name = "Unidad de aplicación",
            Status = "Active",
            OrganizationUnitTypeId = unitType.PublicId,
            ParentId = parent.PublicId,
            CompanyId = null
        });
        Assert.Equal(UseCaseHttpStatus.Created, applicationResponse.Status);
        await ApplyUnitProposalAsync(db, administration);

        var saved = await db.OrganizationUnits
            .Where(unit => unit.Code == "UNIT-ADMIN" || unit.Code == "UNIT-APP")
            .OrderBy(unit => unit.Code)
            .ToListAsync();
        Assert.Equal(2, saved.Count);
        foreach (var unit in saved)
        {
            unit.RowVersion = BitConverter.GetBytes(unit.Id);
        }
        await db.SaveChangesAsync();
        Assert.All(saved, unit =>
        {
            Assert.Equal(company.Id, unit.CompanyId);
            Assert.Equal(unitType.Id, unit.OrganizationUnitTypeId);
            Assert.Equal(parent.Id, unit.ParentOrganizationUnitId);
        });

        var administrationUnit = saved.Single(unit => unit.Code == "UNIT-ADMIN");
        var administrationUpdate = await administration.UpdateAsync(
            "unit",
            administrationUnit.PublicId,
            new OrganizationTreeNodeCommand(
                administrationUnit.Code,
                "Unidad administrativa editada",
                string.Empty,
                "Active",
                unitType.PublicId,
                parent.PublicId,
                company.PublicId,
                null,
                administrationUnit.RowVersion));
        Assert.Equal(UseCaseHttpStatus.Accepted, administrationUpdate.Status);
        await ApplyUnitProposalAsync(db, administration);

        var applicationUnit = saved.Single(unit => unit.Code == "UNIT-APP");
        var applicationUpdate = await application.UpdateNodeAsync(new OrganizationNodeCommand
        {
            Id = applicationUnit.PublicId,
            Type = "organizationUnit",
            Code = applicationUnit.Code,
            Name = "Unidad de aplicación editada",
            Status = "Active",
            OrganizationUnitTypeId = unitType.PublicId,
            ParentId = parent.PublicId,
            CompanyId = company.PublicId,
            RowVersion = applicationUnit.RowVersion
        });
        Assert.Equal(UseCaseHttpStatus.Accepted, applicationUpdate.Status);
        await ApplyUnitProposalAsync(db, administration);

        db.ChangeTracker.Clear();
        var updated = await db.OrganizationUnits
            .Where(unit => unit.Code == "UNIT-ADMIN" || unit.Code == "UNIT-APP")
            .ToListAsync();
        Assert.All(updated, unit => Assert.Equal(company.Id, unit.CompanyId));
    }

    private static OrganizationTreeAdministrationService CreateGovernedTree(SataxisDbContext db)
    {
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit);
        return new(db, new FormalOrganizationLifecycleService(db, audit, new RelationshipPublicBoundaryService(db), tasks), tasks, audit);
    }

    private static async Task ApplyUnitProposalAsync(SataxisDbContext db, OrganizationTreeAdministrationService tree)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(OrganizationUnit)
            && x.JobType == ExecutionQueueTypes.AccessModelReconciliation && x.FinishedAt == null);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await tree.ApplyModelByInternalTaskIdAsync(task.Id);
        var completed = await new SATAxis.Infrastructure.Services.ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(true));
        Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task OrganizationUnitCreationFailsWhenDefaultCompanyDoesNotExist()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"DefaultCompanyMissing-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new SataxisDbContext(options);
        var unitType = new OrganizationUnitType { Code = "TYPE", Name = "Tipo", Status = "Active" };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();

        var administration = new OrganizationTreeAdministrationService(db, null!, null!);
        var response = await administration.CreateAsync(new OrganizationTreeNodeCommand(
            "UNIT",
            "Unidad",
            string.Empty,
            "Active",
            unitType.PublicId,
            null,
            null,
            null));

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.Contains("No existe la Empresa predeterminada", response.Value?.ToString(), StringComparison.Ordinal);

        var application = new OrganizationTreeApplicationService(db, administration);
        var applicationResponse = await application.CreateNodeAsync(new OrganizationNodeCommand
        {
            Type = "organizationUnit",
            Code = "UNIT-APP",
            Name = "Unidad de aplicación",
            Status = "Active",
            OrganizationUnitTypeId = unitType.PublicId
        });
        Assert.Equal(UseCaseHttpStatus.BadRequest, applicationResponse.Status);
        Assert.Contains("No existe la Empresa predeterminada", applicationResponse.Value?.ToString(), StringComparison.Ordinal);
        Assert.Empty(await db.OrganizationUnits.ToListAsync());
    }

    [Fact]
    public async Task OrganizationUnitCreationRejectsAnyExplicitNonDefaultCompany()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"DefaultCompanyMismatch-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new SataxisDbContext(options);
        var defaultCompany = new Company
        {
            PublicId = DefaultCompanyDefinition.PublicId,
            Code = DefaultCompanyDefinition.Code,
            Name = DefaultCompanyDefinition.Name
        };
        var otherCompany = new Company { Code = "OTHER", Name = "Otra Empresa" };
        var unitType = new OrganizationUnitType { Code = "TYPE", Name = "Tipo", Status = "Active" };
        db.AddRange(defaultCompany, otherCompany, unitType);
        await db.SaveChangesAsync();

        var administration = new OrganizationTreeAdministrationService(db, null!, null!);
        var response = await administration.CreateAsync(new OrganizationTreeNodeCommand(
            "UNIT",
            "Unidad",
            string.Empty,
            "Active",
            unitType.PublicId,
            null,
            otherCompany.PublicId,
            null));

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.Contains("deben usar la Empresa predeterminada", response.Value?.ToString(), StringComparison.Ordinal);

        var application = new OrganizationTreeApplicationService(db, administration);
        var applicationResponse = await application.CreateNodeAsync(new OrganizationNodeCommand
        {
            Type = "organizationUnit",
            Code = "UNIT-APP",
            Name = "Unidad de aplicación",
            Status = "Active",
            OrganizationUnitTypeId = unitType.PublicId,
            CompanyId = otherCompany.PublicId
        });
        Assert.Equal(UseCaseHttpStatus.BadRequest, applicationResponse.Status);
        Assert.Contains("deben usar la Empresa predeterminada", applicationResponse.Value?.ToString(), StringComparison.Ordinal);
        Assert.Empty(await db.OrganizationUnits.ToListAsync());
    }
}
