using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersonAccessExclusionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AgileContextsRemainIndependentAndFutureCancellationPreservesPriorRules()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "AGILE-SCOPE", FirstName = "Persona", EmploymentStatus = "Active" };
        var role = new AgileRole { Code = "AGILE-SCOPE", Name = "Rol Agile", Status = "Activo" };
        var technicalRole = new TechnicalRole { Code = "AGILE-SCOPE", Name = "Acceso esperado", Status = "Active" };
        var tribe = new AgileTribe { Code = "SCOPE-T", Name = "Tribe asignada", EndDate = now.AddDays(5) };
        var parent = new AgileTribe { Code = "SCOPE-P", Name = "Tribe padre", EndDate = now.AddDays(7) };
        var chapter = new AgileChapter { Code = "SCOPE-C", Name = "Chapter asignado" };
        var guild = new AgileGuild { Code = "SCOPE-G", Name = "Guild asignado" };
        setup.AddRange(person, role, technicalRole, tribe, parent, chapter, guild);
        await setup.SaveChangesAsync();
        var squad = new AgileSquad { Code = "SCOPE-S", Name = "Squad asignado", TribeId = parent.Id, EndDate = now.AddDays(9) };
        setup.Add(squad); await setup.SaveChangesAsync();
        var configurations = new[]
        {
            new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id },
            new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id },
            new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id },
            new AgileStructureRoleConfiguration { StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id }
        };
        var assignments = new[]
        {
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id },
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id },
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id },
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id }
        };
        foreach (var assignment in assignments) { assignment.StartDate = now.AddDays(-1); assignment.EndDate = now.AddDays(30); }
        setup.AddRange(configurations); setup.AddRange(assignments); await setup.SaveChangesAsync();
        setup.AddRange(configurations.Select(configuration => new AgileStructureRoleTechnicalRole
            { AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRole.Id }));
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); await db.Database.OpenConnectionAsync();
        var audit = new Audit();
        var service = new PersonAccessExclusionService(db, audit);
        var selector = new AccessExclusionTarget("TechnicalRole", technicalRole.PublicId);
        var request = new PersonAccessExclusionRequest(person.PublicId, "Squad", assignments[1].PublicId);
        var preview = await service.PreviewAsync(request, default);
        Assert.Contains(preview.Options, x => x.Id == selector.Id && x.OtherSources.Length > 0);
        var save = request with { Selection = new([selector], "Exclusión de prueba", preview.Version) };
        await using var second = fixture.CreateContext();
        var secondAudit = new Audit();
        var concurrent = new PersonAccessExclusionService(second, secondAudit);
        Assert.Equal(preview.Version, (await concurrent.PreviewAsync(request, default)).Version);
        async Task<bool> TrySaveAsync(PersonAccessExclusionService editor)
        {
            try { await editor.SaveAsync(save, default); return true; }
            catch (SATAxis.Application.Common.ResourceVersionConflictException) { return false; }
        }
        var results = await Task.WhenAll(TrySaveAsync(service), TrySaveAsync(concurrent));
        Assert.Single(results, saved => saved);
        Assert.Equal(1, audit.Count + secondAudit.Count);
        Assert.Equal(1, await setup.PersonAccessExclusions.CountAsync(r => !r.IsDeleted && r.PersonId == person.Id));
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => service.SaveAsync(save, default));
        var access = new EffectiveAccessCalculationService(db);
        var result = await access.CalculateAsync(person.Id, now);
        Assert.Equal(3, Assert.Single(result!.Roles).ExpectedOrigins.Count);
        Assert.DoesNotContain(Assert.Single(result.Roles).ExpectedOrigins, o => o.StructureType == "Squad");
        Assert.Equal("Aplicada", Assert.Single(await service.ListAsync(person.PublicId, default)).State);
        var later = assignments[2];
        var beginsAt = now.AddDays(1);
        later.StartDate = beginsAt;
        await setup.SaveChangesAsync();
        var future = new PersonAccessExclusionRequest(person.PublicId, "Chapter", later.PublicId);
        var scheduled = await service.PreviewAsync(future, default);
        Assert.True(scheduled.Scheduled);
        await service.SaveAsync(future with { Selection = new([selector], "Sólo este tramo", scheduled.Version) }, default);
        var prepared = Assert.Single(await service.ListAsync(person.PublicId, default), x => x.State == "Programada");
        Assert.Equal(later.StartDate, prepared.StartsAt);
        Assert.Equal(later.PublicId, prepared.AssignmentId);
        Assert.Single(await AccessExclusionRules.AtAsync(db, person.Id, now, default));
        Assert.Single(await AccessExclusionRules.AtAsync(db, person.Id, beginsAt.AddTicks(-1), default));
        Assert.Equal(2, (await AccessExclusionRules.AtAsync(db, person.Id, beginsAt, default)).Count);
        Assert.DoesNotContain(Assert.Single((await access.CalculateAsync(person.Id, beginsAt))!.Roles).ExpectedOrigins,
            o => o.StructureType == "Chapter");
        await AccessExclusionRules.DiscardAsync(db, [later.Id], true, default);
        Assert.Single(await AccessExclusionRules.AtAsync(db, person.Id, now.AddDays(2), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PreviewAsync(request with
            { Selection = new([new("LaborRole", role.PublicId)], "Inválido") }, default));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task FormalRuleCoversBothContributionsAndRespectsAdditionalSourceAndReentry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "P199", FirstName = "Persona", EmploymentStatus = "Active" };
        var type = new OrganizationUnitType { Code = "S", Name = "Sucursal" };
        var position = new Position { Code = "X", Name = "Puesto X" };
        var labor = new LaborRole { Code = "RL", Name = "Rol laboral" };
        var role = new TechnicalRole { Code = "RT", Name = "Rol técnico", Status = "Active" };
        db.AddRange(person, type, position, labor, role);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { OrganizationUnitTypeId = type.Id, Name = "Sucursal", Code = "A" };
        db.Add(unit); await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { PositionId = position.Id, OrganizationUnitId = unit.Id };
        db.Add(pair); await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment { PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = now.AddDays(-1) };
        db.AddRange(assignment, new PositionLaborRole { PositionId = position.Id, LaborRoleId = labor.Id },
            new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = labor.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = role.Id },
            new PersonAdditionalLaborRoleAssignment { LaborRoleId = labor.Id, PersonId = person.Id });
        await db.SaveChangesAsync();
        var service = new PersonAccessExclusionService(db, new Audit());
        var request = new PersonAccessExclusionRequest(person.PublicId, "Position", assignment.PublicId);
        var preview = await service.PreviewAsync(request, default);
        Assert.Equal(2, Assert.Single(preview.Options, x => x.Id == labor.PublicId).Sources.Length);
        var selection = new AccessExclusionSelection([new("LaborRole", labor.PublicId)], "Segregación de funciones", preview.Version);
        await service.SaveAsync(request with { Selection = selection }, default);
        var calc = new EffectiveAccessCalculationService(db);
        var origin = Assert.Single(Assert.Single((await calc.CalculateAsync(person.Id, now))!.Roles).ExpectedOrigins);
        Assert.True(origin.PersonAdditionalLaborRoleAssignmentId.HasValue);
        assignment.ValidTo = now;
        await db.SaveChangesAsync();
        var future = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id,
            ValidFrom = now.AddDays(1), IsPrimary = true };
        db.Add(future); await db.SaveChangesAsync();
        var next = request with { AssignmentId = future.PublicId };
        var review = await service.PreviewAsync(next, default);
        Assert.True(Assert.Single(review.Options, x => x.Id == labor.PublicId).Selected);
        await service.SaveAsync(next with { Selection = new([], "Retiro futuro", review.Version) }, default);
        Assert.Single(await AccessExclusionRules.AtAsync(db, person.Id, now, default));
        Assert.Empty(await AccessExclusionRules.AtAsync(db, person.Id, now.AddDays(2), default));
        await AccessExclusionRules.DiscardAsync(db, [future.Id], false, default);
        Assert.Single(await AccessExclusionRules.AtAsync(db, person.Id, now.AddDays(2), default));
        var row = Assert.Single(await service.ListAsync(person.PublicId, default));
        Assert.Equal("Sin aporte actual", row.State);
        var dormant = request with { RuleId = row.Id, AssignmentId = null };
        var edit = await service.PreviewAsync(dormant, default);
        Assert.Null(await service.SaveAsync(dormant with { Selection = new([], "Retiro explícito", edit.Version) }, default));
        Assert.Empty(await service.ListAsync(person.PublicId, default));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task NestedPermissionsCheckPhysicalRoleAndRegisterOneIncidentUntilCompositionIsCorrected()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "SCOPE-ACCESS", FirstName = "Persona", LastName = "Acotada", EmploymentStatus = "Active" };
        var platform = new TechnicalPlatform { Code = "SCOPE-PLATFORM", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "SCOPE-APP", Name = "Aplicación de prueba", Status = "Active" };
        setup.AddRange(person, platform, application,
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await setup.SaveChangesAsync();

        var connection = new TechnicalConnection { Code = "SCOPE-CONNECTION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
        var resource = new TechnicalAccessResource { Code = "SCOPE-RESOURCE", TechnicalConnectionId = connection.Id};
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "scope-account" };
        setup.AddRange(connection, account);
        await setup.SaveChangesAsync();
        resource.TechnicalConnectionId = connection.Id;
        setup.TechnicalAccessResources.Add(resource);
        await setup.SaveChangesAsync();
        var connector = new Connector { Code = "SCOPE-CONNECTOR", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        setup.Connectors.Add(connector);
        await setup.SaveChangesAsync();

        var parent = new TechnicalRole { Code = "SCOPE-PARENT", Name = "Rol padre" };
        var left = new TechnicalRole { Code = "SCOPE-LEFT", Name = "Rama izquierda" };
        var right = new TechnicalRole { Code = "SCOPE-RIGHT", Name = "Rama derecha" };
        var child = new TechnicalRole { Code = "SCOPE-CHILD", Name = "Rol compartido" };
        var physicalRole = new TechnicalRole { Code = "SCOPE-PHYSICAL", Name = "Rol físico", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        var permission = new TechnicalPermission { Code = "SCOPE-PERMISSION", Name = "Permiso heredado", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };

        var capability = new TechnicalPermission { Code = "SCOPE-CAPABILITY", Name = "Capacidad del rol físico", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        var directPermission = new TechnicalPermission { Code = "SCOPE-DIRECT", Name = "Permiso directo esperado", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };

        setup.AddRange(parent, left, right, child, physicalRole, permission, capability, directPermission);
        await setup.SaveChangesAsync();
        var agile = new AgileRole { Name = "Operador", Code = "OP", Status = "Activo" };
        var group = new AgileGuild { Code = "G", Name = "Gremio" };
        setup.AddRange(agile, group); await setup.SaveChangesAsync();
        var config = new AgileStructureRoleConfiguration { StructureType = "Guild", GuildId = group.Id, AgileRoleId = agile.Id };
        var assignment = new PersonAgileRoleAssignment { StructureType = "Guild", GuildId = group.Id,
            PersonId = person.Id, AgileRoleId = agile.Id, StartDate = DateTimeOffset.UtcNow.AddDays(-1) };
        setup.AddRange(config, assignment); await setup.SaveChangesAsync();
        setup.AddRange(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = config.Id, TechnicalRoleId = parent.Id },
            new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = config.Id, TechnicalRoleId = physicalRole.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = left.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = right.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = left.Id, ContributingTechnicalRoleId = child.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = right.Id, ContributingTechnicalRoleId = child.Id },
            new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = permission.Id },
            new TechnicalRolePermission { TechnicalRoleId = physicalRole.Id, TechnicalPermissionId = capability.Id });
        await setup.SaveChangesAsync();
        var calculator = new EffectiveAccessCalculationService(setup);
        var certifier = new CertificationWorkbenchExpectedAccessResolver(new EfApplicationDataSession(setup), calculator);
        var now = DateTimeOffset.UtcNow;
        var report = new ReportService(setup);
        var reportBefore = await report.QueryAsync(new("ACCESS_BY_PERSON", PageSize: 100));
        var certificationBefore = await certifier.ResolveLinksForPeopleAsync([person.Id], default);
        Assert.Contains(reportBefore.Items, row => row["permisos_esperados"].Contains(permission.Name, StringComparison.Ordinal));
        Assert.Contains(certificationBefore, x => x.TechnicalPermissionId == permission.Id);

        var branch = ExclusionKey.Of(assignment).New();
        branch.TechnicalRoleId = left.Id;
        var remaining = await new EffectiveAccessCalculationService(setup) { ProposedExclusions = [branch] }
            .CalculateAsync(person.Id, now);
        Assert.DoesNotContain(remaining!.Roles, x => x.AccessId == left.Id && x.Expected);
        Assert.Contains(remaining.Permissions, x => x.AccessId == permission.Id && x.Expected);

        var service = new PersonAccessExclusionService(setup, new Audit());
        var edit = new PersonAccessExclusionRequest(person.PublicId, "Guild", assignment.PublicId);
        var preview = await service.PreviewAsync(edit, default);
        var bad = edit with { Selection = new([new("TechnicalPermission", capability.PublicId)], "Prueba", preview.Version) };
        Assert.Contains(physicalRole.Name, (await service.PreviewAsync(bad, default)).Warning);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => service.SaveAsync(bad, default));
        Assert.Empty(await setup.PersonAccessExclusions.ToArrayAsync());
        var inherited = edit with { Selection = new([new("TechnicalPermission", permission.PublicId)], "Prueba", preview.Version) };
        Assert.Equal(1, (await service.PreviewAsync(inherited, default)).Revokes);
        var taskId = await service.SaveAsync(inherited, default);
        Assert.NotNull(taskId);
        var activeFilter = new AccessExclusionFilter(IncludeOperations: true);
        var active = Assert.Single((await service.PageAsync(person.PublicId, activeFilter, default)).ActiveOperations);
        Assert.Equal(assignment.PublicId, active.AssignmentId);
        Assert.Equal(taskId, active.Operation.TaskId);
        Assert.False(active.Operation.CanManageFromContext);
        var task = await setup.ExecutionQueueItems.SingleAsync(q => q.PublicId == taskId);
        task.Status = ExecutionQueueStatuses.Completed;
        task.FinishedAt = DateTimeOffset.UtcNow;
        await setup.SaveChangesAsync();
        Assert.Empty((await service.PageAsync(person.PublicId, activeFilter, default)).ActiveOperations);
        var before = await calculator.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(before!.Permissions, x => x.AccessId == permission.Id && x.Expected);
        var reportAfter = await report.QueryAsync(new("ACCESS_BY_PERSON", PageSize: 100));
        var certificationAfter = await certifier.ResolveLinksForPeopleAsync([person.Id], default);
        Assert.DoesNotContain(reportAfter.Items, row => row["permisos_esperados"].Contains(permission.Name, StringComparison.Ordinal));
        Assert.DoesNotContain(certificationAfter, x => x.TechnicalPermissionId == permission.Id);
        Assert.Contains(reportAfter.Items, row => row["roles_esperados"].Contains(physicalRole.Name, StringComparison.Ordinal));
        Assert.Contains(certificationAfter, x => x.TechnicalRoleId == physicalRole.Id);
        var conflicting = new TechnicalRolePermission { TechnicalRoleId = physicalRole.Id, TechnicalPermissionId = permission.Id };
        setup.Add(conflicting); await setup.SaveChangesAsync();
        var incompatible = await calculator.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        for (int i = 0; i < 2; i++)
        {
            Assert.Single(await ExclusionIncident.RefreshAsync(setup, person.Id, incompatible!, default));
            await setup.SaveChangesAsync();
        }
        Assert.Equal(AccessDeviationStatuses.Open, (await setup.AccessDeviations.SingleAsync()).Status);
        Assert.Single(await setup.PersonAccessExclusions.ToArrayAsync());
        await setup.TechnicalRolePermissions.Where(x => x.Id == conflicting.Id).ExecuteDeleteAsync();
        var corrected = await calculator.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        Assert.Empty(await ExclusionIncident.RefreshAsync(setup, person.Id, corrected!, default));
        await setup.SaveChangesAsync();
        Assert.Equal(AccessDeviationStatuses.Closed, (await setup.AccessDeviations.SingleAsync()).Status);
        var removal = await service.PreviewAsync(edit, default);
        var restoreTask = await service.SaveAsync(edit with { Selection = new([], "Restituir acceso de prueba", removal.Version) }, default);
        Assert.NotNull(restoreTask);
        var final = await service.PageAsync(person.PublicId, activeFilter, default);
        Assert.Equal(0, final.Count);
        Assert.Equal(restoreTask, Assert.Single(final.ActiveOperations).Operation.TaskId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task HistoryReturnsFrozenLabelsAndTaskOnlyForTheRequestedPersonAndAssignment()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "HIST-199", FirstName = "Historial", EmploymentStatus = "Active" };
        var other = new Person { EmployeeNumber = "OTRA-199", FirstName = "Otra", EmploymentStatus = "Active" };
        var assignment = Guid.NewGuid();
        var rule = Guid.NewGuid();
        var task = Guid.NewGuid();
        db.AddRange(person, other);
        await db.SaveChangesAsync();
        db.AuditLogs.Add(new AuditLog
        {
            TargetEntityPublicId = person.PublicId, TargetEntityType = nameof(PersonAccessExclusion),
            Action = "Update", Result = "Success", Justification = "Prueba de aislamiento",
            NewValuesJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                context = new { Origin = "Position", AssignmentId = assignment, Rules = new[] { rule },
                    Added = new[] { "Nombre al guardar" }, task, Revokes = 1 }
            })
        });
        await db.SaveChangesAsync();
        var service = new PersonAccessExclusionService(db, new Audit());
        var entry = Assert.Single(await service.HistoryAsync(person.PublicId, assignment, null, default));
        Assert.Equal("Nombre al guardar", Assert.Single(entry.Added));
        Assert.Equal(task, entry.TaskId);
        Assert.Equal(1, Assert.Single(await service.HistoryAsync(person.PublicId, null, rule, default)).Revokes);
        Assert.Empty(await service.HistoryAsync(other.PublicId, assignment, null, default));
        Assert.Empty(await service.HistoryAsync(person.PublicId, Guid.NewGuid(), null, default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.HistoryAsync(person.PublicId, assignment, rule, default));

        await fixture.StartAsync(services => new PersonAccessExclusionsController(
            new PersonAccessExclusionService(services.GetRequiredService<SataxisDbContext>(), new Audit())));
        const string endpoint = "/api/personaccessexclusions";
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync($"{endpoint}?personId={person.PublicId}")).StatusCode);
        fixture.SetRole(SysRoleCodes.ReadOnlyUser);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync($"{endpoint}?personId={person.PublicId}")).StatusCode);
        var history = await fixture.Client.GetAsync($"{endpoint}/history?personId={person.PublicId}&assignmentId={assignment}");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        Assert.Contains("Nombre al guardar", await history.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client.GetAsync($"{endpoint}/{rule}?personId={other.PublicId}")).StatusCode);
        var request = System.Text.Json.JsonSerializer.Serialize(new PersonAccessExclusionRequest(person.PublicId, "Position", assignment,
            Selection: new([], "Intento sin permiso", "v1")));
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, endpoint + "/preview", request));
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, endpoint, request));
        Assert.Empty(await db.PersonAccessExclusions.Where(x => x.PersonId == person.Id).ToArrayAsync());
    }

    private sealed class Audit : IAuditWriter
    {
        public int Count { get; private set; }
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null, string? severity = null,
            string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            Assert.False(string.IsNullOrWhiteSpace(justification));
            Count++;
            return Task.CompletedTask;
        }
    }
}
