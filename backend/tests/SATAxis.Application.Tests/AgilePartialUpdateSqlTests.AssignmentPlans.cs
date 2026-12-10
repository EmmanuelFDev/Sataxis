using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SquadAssignmentReadShowsEffectiveValidityWithoutRewritingDeclaredDates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var squad = await db.AgileSquads.SingleAsync();
        var tribe = await db.AgileTribes.SingleAsync();
        var role = await db.AgileRoles.SingleAsync();
        var person = await db.Persons.SingleAsync(x => x.EmployeeNumber == "P2");
        var day = new DateTimeOffset(2026, 11, 12, 0, 0, 0, TimeSpan.FromHours(-3));
        squad.StartDate = day.AddHours(14);
        squad.EndDate = day.AddHours(17);
        tribe.StartDate = day.AddHours(14).AddMinutes(30);
        tribe.EndDate = day.AddHours(18);
        role.ValidFrom = day.AddHours(15);
        role.ValidTo = day.AddHours(19);
        var configuration = new AgileStructureRoleConfiguration
        {
            StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id,
            ValidFrom = day.AddHours(13), ValidTo = day.AddHours(16)
        };
        db.Add(configuration);
        await db.SaveChangesAsync();
        var permission = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1)).Single();
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id
        });
        await db.SaveChangesAsync();
        var service = Service(db);
        var created = await service.CreatePersonAgileRoleAssignmentAsync(new(person.PublicId, "Squad", squad.PublicId,
            role.PublicId, "Permanente", day.AddHours(13), null, "Probar la vigencia declarada y efectiva"));
        Assert.Equal(new AgileValidityPeriod(day.AddHours(15), day.AddHours(16)), created.EffectiveValidity);
        var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == created.InternalId);
        assignment.Status = "Activo";
        await db.SaveChangesAsync();
        async Task<PersonAgileRoleAssignmentItem> ReadAsync()
            => Assert.Single((await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Squad", squad.PublicId, null, 1, 30)).Items);

        var listed = await ReadAsync();
        Assert.Equal(assignment.StartDate, listed.ValidFrom);
        Assert.Null(listed.ValidTo);
        var effective = Assert.IsType<AgileValidityPeriod>(listed.EffectiveValidity);
        Assert.Equal(day.AddHours(15), effective.ValidFrom);
        Assert.Equal(day.AddHours(16), effective.ValidTo);
        Assert.True(effective.HasOverlap);

        var calculation = new EffectiveAccessCalculationService(db);
        var before = await calculation.CalculateAsync(person.Id, day.AddHours(15).AddTicks(-1));
        var atStart = await calculation.CalculateAsync(person.Id, day.AddHours(15).ToUniversalTime());
        var atEnd = await calculation.CalculateAsync(person.Id, day.AddHours(16));
        Assert.DoesNotContain(before!.Permissions, x => x.AccessId == permission.Id && x.Expected);
        var expected = Assert.Single(atStart!.Permissions, x => x.AccessId == permission.Id && x.Expected);
        Assert.Equal(effective.ValidTo, Assert.Single(expected.ExpectedOrigins).ValidTo);
        Assert.DoesNotContain(atEnd!.Permissions, x => x.AccessId == permission.Id && x.Expected);

        assignment.AssignmentMode = "Temporal";
        assignment.StartDate = day.AddHours(15).AddMinutes(30);
        assignment.EndDate = day.AddHours(18);
        await db.SaveChangesAsync();
        listed = await ReadAsync();
        Assert.Equal(assignment.StartDate, listed.ValidFrom);
        Assert.Equal(assignment.EndDate, listed.ValidTo);
        Assert.Equal(new AgileValidityPeriod(assignment.StartDate, day.AddHours(16)), listed.EffectiveValidity);

        var squadModel = (await service.GetStructureAsync("Squad", squad.PublicId))!;
        await service.SaveStructureAsync("Squad", squad.PublicId, AgileStructureUpdateContract.FromModel(squadModel) with
        {
            ValidFrom = tribe.StartDate,
            ValidTo = assignment.StartDate,
            Reason = "Corregir la vigencia del Squad"
        });
        var squadUpdate = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AgileSquad) && x.EntityId == squad.Id);
        squadUpdate.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == squadUpdate.Id)).AfterJson;
        var queue = new ExecutionQueueService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db),
            PartialUpdateSqlFixture.Audit(db), queue);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), calculation, null!, recipients);
        await impact.ApplyAgileStructureChangeByInternalIdAsync("Squad", squad.Id, after, squadUpdate.Id);
        listed = await ReadAsync();
        Assert.Equal(assignment.StartDate, listed.ValidFrom);
        Assert.Equal(assignment.EndDate, listed.ValidTo);
        Assert.False(Assert.IsType<AgileValidityPeriod>(listed.EffectiveValidity).HasOverlap);
        var atSharedBoundary = await calculation.CalculateAsync(person.Id, assignment.StartDate!.Value);
        Assert.DoesNotContain(atSharedBoundary!.Permissions, x => x.AccessId == permission.Id && x.Expected);

        configuration.Status = "Inactivo";
        await db.SaveChangesAsync();
        Assert.Null((await ReadAsync()).EffectiveValidity);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileExactInstantsRoundTripWithoutEarlyAccessAndSupportClosureAndFutureCancellation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var chapter = seeds.Single(x => x.Kind == "Chapter");
        var from = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(-3));
        var to = from.AddHours(4).AddSeconds(37);
        Guid assignmentId;
        long permissionId;
        await using (var db = fixture.CreateContext())
        {
            var person = new Person { EmployeeNumber = "AGILE-TEMP", FirstName = "Persona", LastName = "Temporal" };
            var role = await db.AgileRoles.SingleAsync();
            role.ValidFrom = null; role.ValidTo = null;
            // El fixture de edición comparte estructuras fechadas; este caso aísla el plan de la asignación.
            var tribe = await db.AgileTribes.SingleAsync();
            tribe.StartDate = null; tribe.EndDate = null;
            var squad = await db.AgileSquads.SingleAsync();
            squad.StartDate = null; squad.EndDate = null;
            var configuration = new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id };
            db.AddRange(person, configuration);
            await db.SaveChangesAsync();
            var permission = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1)).Single();
            permissionId = permission.Id;
            db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id });
            await db.SaveChangesAsync();
            var item = await Service(db).CreatePersonAgileRoleAssignmentAsync(new(person.PublicId, "Chapter", chapter.PublicId,
                role.PublicId, "Temporal", from, to, "Asignación futura con segundos y zona"));
            assignmentId = item.Id;
            Assert.Equal(from, item.ValidFrom); Assert.Equal(to, item.ValidTo);
            Assert.Equal("Pendiente de ejecución", item.Status);
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            var listed = Assert.Single((await Service(db).SearchPersonAgileRoleAssignmentsAsync(person.PublicId, null, null, null, 1, 30)).Items);
            Assert.Equal(from, listed.ValidFrom); Assert.Equal(to, listed.ValidTo);
            // Simular una asignación ya aprobada en el modelo, sin ejecutar conectores: la vigencia sigue gobernando el acceso esperado.
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.PublicId == assignmentId);
            assignment.Status = "Activo";
            (await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == assignment.Id && x.EntityType == nameof(PersonAgileRoleAssignment))).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.PublicId == assignmentId);
            Assert.Equal(from, assignment.StartDate); Assert.Equal(to, assignment.EndDate);
            var calculation = new EffectiveAccessCalculationService(db);
            Assert.DoesNotContain((await calculation.CalculateAsync(assignment.PersonId, from.AddTicks(-1)))!.Permissions, x => x.AccessId == permissionId && x.Expected);
            Assert.Contains((await calculation.CalculateAsync(assignment.PersonId, from))!.Permissions, x => x.AccessId == permissionId && x.Expected);
            Assert.DoesNotContain((await calculation.CalculateAsync(assignment.PersonId, to))!.Permissions, x => x.AccessId == permissionId && x.Expected);
            await ApplyAgilePlanAsync(db, assignment, AgileAssignmentPlanOperations.Close, from.AddHours(1));
            Assert.Equal(from.AddHours(1), assignment.EndDate);
        }
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.PublicId == assignmentId);
            await ApplyAgilePlanAsync(db, assignment, AgileAssignmentPlanOperations.CancelClosure);
            Assert.Equal(to, assignment.EndDate);
            var type = $"AgileExpiration:PersonAgileRoleAssignment:{to.UtcDateTime.Ticks}";
            var history = await db.ExecutionQueueItems.Where(x => x.EntityType == type && x.EntityId == assignment.Id).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, history.Length);
            Assert.Equal(ExecutionQueueStatuses.Cancelled, history[0].Status);
            Assert.Equal(ExecutionQueueStatuses.Scheduled, history[1].Status);
            var payload = history[0].PayloadJson; var oldVersion = history[0].RowVersion.ToArray();
            using var restoredPayload = System.Text.Json.JsonDocument.Parse(history[1].PayloadJson);
            var authorization = restoredPayload.RootElement.GetProperty("authorizingTaskPublicId").GetGuid();
            Assert.Equal((await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(PersonAgileRoleAssignment)
                && x.EntityId == assignment.Id && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle)
                .OrderByDescending(x => x.Id).FirstAsync()).PublicId, authorization);
            Assert.Equal(0, restoredPayload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
            var expiration = new AgileExpirationService(db);
            await expiration.DiscoverDueAsync(DateTimeOffset.UtcNow);
            await expiration.DiscoverDueAsync(DateTimeOffset.UtcNow);
            Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == type && x.EntityId == assignment.Id));
            await new ExecutionQueueService(db).CancelByInternalIdAsync(history[1].Id, "Cancelación operativa de prueba");
            await expiration.DiscoverDueAsync(DateTimeOffset.UtcNow);
            await expiration.DiscoverDueAsync(DateTimeOffset.UtcNow);
            db.ChangeTracker.Clear();
            Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == type && x.EntityId == assignment.Id));
            var preserved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == history[0].Id);
            Assert.Equal(payload, preserved.PayloadJson); Assert.Equal(oldVersion, preserved.RowVersion);
        }
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.PublicId == assignmentId);
            await ApplyAgilePlanAsync(db, assignment, AgileAssignmentPlanOperations.CancelFuture);
        }
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.PublicId == assignmentId);
            Assert.Equal("Cancelado", assignment.Status);
            Assert.Equal(from, assignment.StartDate); Assert.Equal(to, assignment.EndDate);
            Assert.DoesNotContain((await new EffectiveAccessCalculationService(db).CalculateAsync(assignment.PersonId, from))!.Permissions, x => x.AccessId == permissionId && x.Expected);
        }
    }

    private async Task ApplyAgilePlanAsync(SataxisDbContext db, PersonAgileRoleAssignment assignment, string operation, DateTimeOffset? end = null)
    {
        var service = Service(db);
        await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
        // Cancelar el inicio futuro también es válido si el calendario ya fue cancelado por el operador.
        if (operation != AgileAssignmentPlanOperations.CancelFuture)
            Assert.True(await db.ExecutionQueueItems.AnyAsync(x => x.EntityId == assignment.Id
                && x.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:")
                && x.Status != ExecutionQueueStatuses.Cancelled));
        var response = await service.PlanAssignmentAsync(assignment.PublicId, operation,
            new(Convert.ToBase64String(assignment.RowVersion), "Prueba de planificación Agile", end));
        Assert.True(response.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(response.Value));
        var queue = await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(PersonAgileRoleAssignment)
            && x.EntityId == assignment.Id && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle).OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser())
            .ApplyNowAsync(new([queue.PublicId]))).Status);
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync("prueba-plan-agile", TimeSpan.FromMinutes(5));
        Assert.True(claimed is not null, string.Join("; ", await db.ExecutionQueueItems.AsNoTracking()
            .Select(x => x.EntityType + ": " + x.Status + " / " + x.WaitingReasonCode + " / " + x.ProgressMessage).ToArrayAsync()));
        Assert.Equal(queue.Id, claimed.Id);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            response = await service.ApplyAssignmentPlanAsync(assignment.Id, queue.Id, ct);
            Assert.True(response.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(response.Value));
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyAssignmentPlanAsync(assignment.Id, queue.Id, ct)).Status);
            // Otra conexión a esta misma base temporal: reserva/progreso antes del commit del plan y su calendario.
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetDbConnection().ConnectionString, sql => sql.CommandTimeout(5)).Options;
            await using var progressDb = new SataxisDbContext(options);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var progress = new ExecutionQueueService(progressDb);
            await progress.HeartbeatByInternalIdAsync(queue.Id, "prueba-plan-agile", TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await progress.UpdateOwnedProgressByInternalIdAsync(queue.Id, "prueba-plan-agile", TimeSpan.FromMinutes(5),
                new(61, 0, 1, "Plan Agile aplicado todavía sin commit", "plan"), timeout.Token));
            return true;
        }, isolationLevel: System.Data.IsolationLevel.Serializable);
        _registrationOutput.WriteLine($"Aplicación {operation}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
        // El heartbeat independiente ya cambió la versión de la reserva.
        await db.Entry(queue).ReloadAsync();
        Assert.Equal(61, queue.ProgressPercent);
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(queue.Id, "prueba-plan-agile", new(true));
    }
}
