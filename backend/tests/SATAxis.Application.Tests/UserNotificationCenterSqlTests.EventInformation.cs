using System.Text.Json;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task MovementNoticeShowsTheIdentityFrozenDestinationAndRequestedDatesInEverySurface()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var type = new OrganizationUnitType { Code = "AREA", Name = "Área" };
        var position = new Position { Code = "ANALISTA", Name = "Analista" };
        var person = new Person { EmployeeNumber = "ANA", FirstName = "Ana", LastName = "Pérez" };
        db.AddRange(type, position, person); await db.SaveChangesAsync();
        var sales = new OrganizationUnit { Code = "VENTAS", Name = "Ventas", OrganizationUnitTypeId = type.Id };
        var audit = new OrganizationUnit { Code = "AUD", Name = "Auditoría", OrganizationUnitTypeId = type.Id };
        db.AddRange(sales, audit); await db.SaveChangesAsync();
        var origin = new OrganizationUnitPosition { OrganizationUnitId = sales.Id, PositionId = position.Id };
        var destination = new OrganizationUnitPosition { OrganizationUnitId = audit.Id, PositionId = position.Id };
        db.AddRange(origin, destination); await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = origin.Id,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) };
        db.Add(assignment); await db.SaveChangesAsync();
        var effective = DateTimeOffset.Parse("2026-11-01T12:00:00+00:00"); var returning = effective.AddDays(10);
        var before = JsonSerializer.Serialize(new { assignment.PersonId, assignment.OrganizationUnitPositionId, ValidFrom = "2025-01-01T00:00:00+00:00", ValidTo = (DateTimeOffset?)null });
        var after = before.Replace("+00:00", "\\u002B00:00").Replace("\"ValidTo\":null", $"\"ValidTo\":\"{effective:O}\"");
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.Move,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = "Paused", RequestedBySysUserId = users[1].Id,
            PayloadJson = JsonSerializer.Serialize(new { reason = "Traslado aprobado a futuro", requiredApprovalCount = 1,
                approvalLevels = new[] { new { userId = users[0].PublicId } }, beforeJson = before, afterJson = after,
                modelDefinitionJson = JsonSerializer.Serialize(new { TargetOrganizationUnitPositionId = destination.Id, EffectiveAt = effective, ReturnAt = returning }) }) };
        db.Add(queue); await db.SaveChangesAsync();
        var savedPayload = queue.PayloadJson;
        audit.Name = "Control Interno";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        Assert.Equal(savedPayload, queue.PayloadJson);
        var savedDestination = ChangeReferenceNames.Read(queue.ChangeReferenceNamesJson).Find<OrganizationUnitPosition>(destination.Id)!;
        Assert.Equal(destination.PublicId, savedDestination.PublicId);
        Assert.Equal("Auditoría / Analista", savedDestination.Name);
        var receipt = await db.UserNotifications.Include(x => x.Occurrence).SingleAsync(x => x.Occurrence.Kind == "ApprovalPending");
        var storedSummary = receipt.Occurrence.Summary;
        var center = Center(db, users[0]);
        var listEvent = Assert.Single((await center.ListAsync(new(), false, default)).Items).Event!;
        Assert.Equal("Ana Pérez", listEvent.Resource);
        Assert.Contains(listEvent.Facts, x => x.Label == "Destino" && x.Value == "Auditoría / Analista");
        Assert.Contains(listEvent.Facts, x => x.Label == "Fecha solicitada" && DateTimeOffset.Parse(x.Value) == effective && x.ValueType == "DateTime");
        Assert.Equal(person.PublicId, listEvent.PrimaryResource!.Id);
        Assert.Equal(JsonSerializer.Serialize(listEvent), JsonSerializer.Serialize(Assert.Single((await center.SummaryAsync(default)).Recent).Event));
        var detail = (await center.DetailAsync(receipt.PublicId, default))!;
        Assert.Equal(listEvent.Resource, detail.Context!.Resource);
        Assert.Contains(detail.Context.Changes, x => x.Field == "Unidad/Posición" && x.Before == "Ventas / Analista" && x.After == "Auditoría / Analista");
        Assert.Contains(detail.Resources!, x => x.Kind == "person" && x.Id == person.PublicId);
        Assert.Contains(detail.Resources!, x => x.Kind == "organizationUnit" && x.Id == audit.PublicId);
        var modelReview = new AccessChangeTaskApplicationService(db, new ModelReviewUser(users[0]));
        var taskReview = (await modelReview.GetByIdAsync(queue.PublicId))!;
        Assert.Equal("Identidad", taskReview.ChangeContext!.ResourceType);
        Assert.Equal("Ana Pérez", taskReview.ChangeContext.Resource);
        Assert.Equal(person.PublicId, taskReview.ChangeContext.PrimaryResource!.Id);
        var workerReview = (await new SATAxis.Infrastructure.Services.ExecutionQueueService(db, new ModelReviewUser(users[0]))
            .GetAsync(queue.PublicId))!;
        Assert.Equal("Identidad", workerReview.ChangeContext!.ResourceType);
        Assert.Equal(taskReview.ChangeContext.Resource, workerReview.ChangeContext.Resource);
        Assert.Equal(detail.Context.Changes.ToArray(), taskReview.ChangeContext.Changes.ToArray());
        Assert.Equal(detail.Context.Changes.ToArray(), workerReview.ChangeContext.Changes.ToArray());
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceType == "Model" && x.SourceId == queue.PublicId);
        var frozenContext = ApprovalReportSnapshotFactory.Read(workflow)!.Context;
        Assert.Equal(detail.Context.Changes.ToArray(), frozenContext.Changes.ToArray());
        Assert.Contains(taskReview.ChangeContext.Changes, x => x.Field == "Fecha efectiva del traslado"
            && x.ValueType == "DateTime" && DateTimeOffset.Parse(x.After) == effective);
        Assert.Contains(taskReview.ChangeContext.Changes, x => x.Field == "Retorno previsto"
            && x.ValueType == "DateTime" && DateTimeOffset.Parse(x.After) == returning);
        Assert.DoesNotContain(taskReview.ChangeContext.Changes, x => x.Field is "Vigencia hasta" or "Otros datos");
        Assert.Contains(taskReview.Resources, x => x.Kind == "person" && x.Id == person.PublicId);
        Assert.Contains(taskReview.Resources, x => x.Kind == "organizationUnit" && x.Id == audit.PublicId);
        Assert.Equal(WorkerDispatchStatuses.PendingApproval, taskReview.WorkerDispatch!.Status);
        Assert.Empty(taskReview.WorkerDispatch.BlockReason);
        Assert.DoesNotContain(detail.Context.Changes, x => x.Field == "Vigencia desde");
        Assert.Equal(storedSummary, receipt.Occurrence.Summary); Assert.False(receipt.IsRead);
        Assert.True(detail.Notification.CanApprove);
        var workflowJson = workflow.ReportSnapshotJson;
        await new ApprovalWorkflowService(db).DecideAsync("Model", queue.PublicId, new Actor(users[0]), true,
            "El destino y las fechas coinciden", default, workflow.PublicId, 1);
        await db.SaveChangesAsync();
        Assert.Equal(workflowJson, (await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.Id == workflow.Id)).ReportSnapshotJson);
        Assert.False((await center.DetailAsync(receipt.PublicId, default))!.Notification.CanApprove);
        var targetAssignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id, OrganizationUnitPositionId = destination.Id, ValidFrom = effective.AddHours(2), ValidTo = returning
        };
        var returnAssignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id, OrganizationUnitPositionId = origin.Id, ValidFrom = returning,
            ContinuationOfAssignmentId = assignment.Id
        };
        db.AddRange(targetAssignment, returnAssignment);
        await db.SaveChangesAsync();
        var movement = new PersonOrganizationalMovement
        {
            PersonId = person.Id, SourceAssignmentId = assignment.Id, TargetAssignmentId = targetAssignment.Id,
            ReturnAssignmentId = returnAssignment.Id, PreparationQueueItemId = queue.Id,
            RequestedStartAt = effective, RequestedReturnAt = returning
        };
        var auditEvent = new AuditLog
        {
            Category = "CambioDatos", Action = "Move", TargetEntityType = nameof(PersonOrganizationalAssignment),
            TargetEntityPublicId = assignment.PublicId,
            OldValuesJson = before,
            NewValuesJson = JsonSerializer.Serialize(new
            {
                movementId = movement.PublicId,
                target = new { targetAssignment.OrganizationUnitPositionId },
                returning = new { returnAssignment.ValidFrom },
                effectiveAt = effective
            })
        };
        db.Add(movement);
        await db.SaveChangesAsync();
        db.Add(auditEvent);
        await db.SaveChangesAsync();
        var auditChanges = await new AuditLogApplicationService(new EfApplicationDataSession(db)).ReadChangesAsync(auditEvent.Id);
        Assert.Equal(detail.Context.Changes.ToArray(), auditChanges!.Changes.ToArray());

        ExecutionQueueItem Child(PersonOrganizationalAssignment previous, PersonOrganizationalAssignment next, bool isReturn)
            => new()
            {
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Move,
                EntityType = nameof(PersonOrganizationalAssignment), EntityId = next.Id,
                ParentExecutionQueueItemId = queue.Id, Status = ExecutionQueueStatuses.Paused,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    movementId = movement.Id, previousAssignmentId = previous.Id, transitionAt = next.ValidFrom, isReturn
                })
            };
        var outgoing = Child(assignment, targetAssignment, false);
        var incoming = Child(targetAssignment, returnAssignment, true);
        var inconsistent = Child(returnAssignment, targetAssignment, false);
        db.AddRange(outgoing, incoming, inconsistent);
        await db.SaveChangesAsync();
        var worker = new SATAxis.Infrastructure.Services.ExecutionQueueService(db, new ModelReviewUser(users[0]));
        var outgoingContext = (await worker.GetAsync(outgoing.PublicId))!.ChangeContext!;
        Assert.Equal(detail.Context.Changes.Single(change => change.Field == "Unidad/Posición"),
            outgoingContext.Changes.Single(change => change.Field == "Unidad/Posición"));
        Assert.Contains(outgoingContext.Changes, change => change.Field == "Fecha de transición del traslado"
            && DateTimeOffset.Parse(change.After) == targetAssignment.ValidFrom);
        Assert.Equal(person.PublicId, outgoingContext.PrimaryResource!.Id);
        var incomingContext = (await worker.GetAsync(incoming.PublicId))!.ChangeContext!;
        Assert.Equal("Reconciliar accesos del retorno", incomingContext.Operation);
        Assert.Contains(incomingContext.Changes, change => change.Field == "Unidad/Posición"
            && change.Before == "Auditoría / Analista" && change.After == "Ventas / Analista");
        Assert.Contains(incomingContext.Changes, change => change.Field == "Fecha de transición del retorno"
            && DateTimeOffset.Parse(change.After) == returning);
        var invalidContext = (await worker.GetAsync(inconsistent.PublicId))!.ChangeContext!;
        Assert.Empty(invalidContext.Changes);
        Assert.Contains("vínculo verificable", invalidContext.RequestedEffect);

        audit = await db.OrganizationUnits.SingleAsync(x => x.Id == audit.Id);
        audit.IsDeleted = true;
        assignment = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == assignment.Id);
        assignment.OrganizationUnitPositionId = destination.Id;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal("Auditoría / Analista", (await center.DetailAsync(receipt.PublicId, default))!.Notification.Event!.Facts.Single(x => x.Label == "Destino").Value);
        Assert.Equal(frozenContext.Changes.ToArray(), (await modelReview.GetByIdAsync(queue.PublicId))!.ChangeContext!.Changes.ToArray());
        Assert.Equal(before, (await db.AuditLogs.AsNoTracking().SingleAsync(x => x.Id == auditEvent.Id)).OldValuesJson);
        var role = await db.SysRoles.SingleAsync(); role.Code = "SOLO_TRABAJOS";
        role.SysMenuPermissionsJson = "{\"permissions\":[{\"menuKey\":\"access-change-tasks\",\"view\":true}]}";
        await db.SaveChangesAsync();
        var restricted = (await center.DetailAsync(receipt.PublicId, default))!;
        Assert.Null(restricted.Notification.Event!.PrimaryResource); Assert.Empty(restricted.Resources!);
        Assert.Empty((await modelReview.GetByIdAsync(queue.PublicId))!.Resources);
        var restrictedTask = (await modelReview.GetByIdAsync(queue.PublicId))!;
        Assert.Null(restrictedTask.ChangeContext!.PrimaryResource);
        Assert.Equal("Identidad", restrictedTask.ChangeContext.ResourceType);
        Assert.Equal("Ana Pérez", restrictedTask.ChangeContext.Resource);
    }

    private sealed class ModelReviewUser(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [];
        public string IpAddress => "";
        public string UserAgent => "";
        public string CorrelationId => "";
        public string RequestPath => "";
        public string HttpMethod => "GET";
    }

    [Fact]
    public async Task AllSevenEventKindsHaveBriefRecipientAndOutcomeInformationWithoutConfusingApprovalExecutionAndVerification()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var person = new Person { EmployeeNumber = "ANA", FirstName = "Ana", LastName = "Pérez" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        var app = new BusinessApplication { Code = "NOM", Name = "Nómina" };
        var role = new TechnicalRole { Code = "LECTOR", Name = "Consulta de Nómina" };
        db.AddRange(person, platform, app, role); await db.SaveChangesAsync();
        var account = new Account { Username = "ana.nom", NormalizedUsername = "ANA.NOM", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        var connection = new TechnicalConnection { Code = "CONN", Name = "Conexión", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.AddRange(account, connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "NOM", Name = "Conector Nómina", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var access = new AccessRemediationTask { TaskNumber = "ACCESO-1", RemediationType = "GovernedRoleGrant", PersonId = person.Id,
            AccountId = account.Id, TechnicalRoleId = role.Id, BusinessApplicationId = app.Id, ConnectorId = connector.Id };
        var job = new ScheduledJob { Code = "JOB", Name = "Reporte diario" };
        db.AddRange(access, job); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ScheduledJob, EntityType = nameof(ScheduledJob), EntityId = job.Id };
        db.Add(queue); await db.SaveChangesAsync();
        foreach (var kind in new[] { "ApprovalPending", "ApprovalResolved", "ProcessResult", "ConnectorFailure", "ConnectorRecovery", "AccessExecutionResult", "AccessVerificationResult" })
        {
            var source = Occurrence("brief-" + kind); source.Kind = kind;
            source.Severity = kind is "ConnectorFailure" ? "Error" : kind is "ApprovalResolved" or "ConnectorRecovery" ? "Success" : "Information";
            source.SourceType = kind.StartsWith("Connector", StringComparison.Ordinal) ? "Connector" : kind == "ProcessResult" ? "Execution" : "Access";
            source.SourceId = source.SourceType == "Connector" ? connector.PublicId : source.SourceType == "Execution" ? queue.PublicId : access.PublicId;
            await new NotificationPublisher(db).PublishAsync(source, [user.Id], "Prueba", default);
        }
        await db.SaveChangesAsync();
        var center = Center(db, user); var page = await center.ListAsync(new(), false, default);
        Assert.Equal(7, page.Total);
        foreach (var notice in page.Items)
        {
            Assert.NotNull(notice.Event); Assert.NotEmpty(notice.Event.Operation); Assert.NotEmpty(notice.Event.Resource); Assert.NotEmpty(notice.Event.Outcome);
            Assert.True(notice.Event.Facts.Count <= 3);
            var detail = (await center.DetailAsync(notice.Id, default))!;
            Assert.Equal(notice.Event.Resource, detail.Context!.Resource);
            if (notice.SourceType == "Access")
            {
                Assert.Equal("Ana Pérez", notice.Event.Resource);
                Assert.Contains(notice.Event.Facts, x => x.Label == "Cuenta" && x.Value == "ana.nom");
                Assert.Contains(notice.Event.Facts, x => x.Label == "Acceso" && x.Value == "Consulta de Nómina");
                Assert.Contains(detail.Context.Event!.Facts, x => x.Label == "Acceso" && x.Value == "Consulta de Nómina");
                Assert.Contains(notice.Event.Facts, x => x.Label == "Destino" && x.Value.Contains("Nómina", StringComparison.Ordinal));
            }
        }
        Assert.Contains("ejecución por separado", page.Items.Single(x => x.Kind == "ApprovalResolved").Event!.Outcome);
        Assert.Contains("verificación por separado", page.Items.Single(x => x.Kind == "AccessExecutionResult").Event!.Outcome);
        Assert.Contains("Verificación", page.Items.Single(x => x.Kind == "AccessVerificationResult").Event!.Outcome);
        Assert.Equal(7, await db.NotificationOccurrences.CountAsync());
    }

    [Fact]
    public async Task HistoricalEventKeepsTheOriginalRunAndNeverUsesNewerCountsOrDeletedResourceLinks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var campaign = new CertificationCampaign { Code = "HIST", Name = "Campaña histórica" };
        db.Add(campaign); await db.SaveChangesAsync();
        var original = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "HIST-1" };
        var later = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "HIST-2" };
        db.AddRange(original, later); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaign), EntityId = campaign.Id,
            RequestedBySysUserId = user.Id, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow, ResultJson = JsonSerializer.Serialize(new { id = original.PublicId, totalItems = 4 }) };
        db.Add(queue); await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.Include(x => x.Occurrence).SingleAsync();
        var center = Center(db, user);
        Assert.Contains((await center.DetailAsync(receipt.PublicId, default))!.Notification.Event!.Facts, x => x.Label == "Elementos" && x.Value == "4");
        queue.Status = "Completed"; queue.FinishedAt = queue.FinishedAt.Value.AddMinutes(1);
        queue.ResultJson = JsonSerializer.Serialize(new { id = later.PublicId, totalItems = 50 }); await db.SaveChangesAsync();
        var historical = (await center.DetailAsync(receipt.PublicId, default))!;
        Assert.Contains(historical.Notification.Event!.Facts, x => x.Label == "Ejecución" && x.Value == "HIST-1");
        Assert.DoesNotContain(historical.Notification.Event.Facts, x => x.Value is "HIST-2" or "50");
        Assert.Equal("Finalizado con error", historical.Notification.Event.Outcome);
        campaign.IsDeleted = true; await db.SaveChangesAsync();
        // La baja de la Campaña conserva la consulta histórica de su ejecución original.
        var historicalLink = Assert.Single((await center.DetailAsync(receipt.PublicId, default))!.Resources!);
        Assert.Equal("certificationRun", historicalLink.Kind);
        Assert.Equal(original.PublicId, historicalLink.Id);
        Assert.Equal("Ejecución HIST-1", historicalLink.Label);
        // La baja de la ejecución sí retira su enlace; no se sustituye por HIST-2.
        original.IsDeleted = true; await db.SaveChangesAsync();
        Assert.Empty((await center.DetailAsync(receipt.PublicId, default))!.Resources!);
    }

    [Fact]
    public async Task TestDataResultsShowTheOperationAndSetAndNeverBorrowCountsFromAnotherAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var queue = new ExecutionQueueItem { JobType = SATAxis.Application.Configuration.TestDataQueueJobTypes.Load,
            EntityType = "TestDataScenario", RequestedBySysUserId = user.Id, Status = "Completed",
            FinishedAt = DateTimeOffset.UtcNow, PayloadJson = "{\"setIdentifier\":\"demo\"}",
            ResultJson = "{\"SetName\":\"Demo\",\"People\":194,\"BusinessApplications\":27,\"TechnicalPlatforms\":3}",
            ProgressMessage = "Finalizado correctamente" };
        using (new NotificationPublicationScope())
        {
            db.Add(queue);
            await db.SaveChangesAsync();
        }
        // Este caso acredita el lector histórico: el Worker actual ya usa un
        // proceso independiente y no recrea avisos genéricos de trabajos importados cerrados.
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = $"queue:{queue.PublicId:D}:{queue.FinishedAt!.Value.UtcTicks}", Kind = "ProcessResult",
            SourceType = "Execution", SourceId = queue.PublicId, ExecutionId = queue.PublicId,
            OccurredAt = queue.FinishedAt.Value, Title = "Resultado de Cargar datos de prueba: completado — Demo",
            Summary = "Demo. Finalizado correctamente", Severity = "Success", ResourceType = "TestDataScenario",
            PermissionModule = "access-change-tasks", Reference = "Demo"
        }, [user.Id], "Solicitante", default);
        await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.Include(x => x.Occurrence).SingleAsync();
        Assert.Equal("Resultado de Cargar datos de prueba: completado — Demo", receipt.Occurrence.Title);
        // Simula un aviso ya persistido con la etiqueta genérica.
        receipt.Occurrence.Title = "Proceso";
        await db.SaveChangesAsync();
        var center = Center(db, user);
        var notice = Assert.Single((await center.ListAsync(new(), false, default)).Items);
        var detail = (await center.DetailAsync(receipt.PublicId, default))!;
        Assert.Equal("Cargar datos de prueba", notice.Title);
        Assert.Equal(notice.Title, detail.Notification.Title);
        Assert.Equal("Demo", detail.Context!.Resource);
        Assert.Contains(notice.Event!.Facts, x => x.Label == "Identidades" && x.Value == "194");
        Assert.Contains(notice.Event.Facts, x => x.Label == "Aplicaciones" && x.Value == "27");
        queue.FinishedAt = queue.FinishedAt.Value.AddMinutes(1);
        queue.ResultJson = "{\"SetName\":\"Demo\",\"People\":200}";
        await db.SaveChangesAsync();
        var earlier = (await center.DetailAsync(receipt.PublicId, default))!;
        Assert.Equal("Cargar datos de prueba", earlier.Notification.Title);
        Assert.Empty(earlier.Notification.Event!.Facts);
    }

    [Theory]
    [InlineData("test-data.activate", "Activar datos de prueba")]
    [InlineData("test-data.deactivate", "Desactivar datos de prueba")]
    [InlineData("test-data.remove", "Retirar datos de prueba")]
    [InlineData(ExecutionQueueTypes.PermissionImport, "Importar permisos")]
    [InlineData(ExecutionQueueTypes.AccessModelPersonReconciliation, "Reconciliar acceso de la Identidad")]
    public void NonModelProcessResultsUseTheCanonicalJobLabel(string jobType, string label)
        => Assert.Equal(label, NotificationEventSummaryQuery.ExecutionOperation(new ExecutionQueueItem { JobType = jobType }));

    [Fact]
    public async Task EscapedStringsDoNotProduceFalseChangesAndSecretsRemainProtected()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        using var before = JsonDocument.Parse("{\"Name\":\"Área + Negocio\",\"ValidFrom\":\"2026-11-01T00:00:00+00:00\",\"password\":\"SECRETO-ANTES\"}");
        using var after = JsonDocument.Parse("{\"Name\":\"\\u00c1rea \\u002B Negocio\",\"ValidFrom\":\"2026-11-01T00:00:00\\u002B00:00\",\"password\":\"SECRETO-DESPUES\"}");
        var changes = await ModelChangeReviewProjection.ReadAsync(db, before.RootElement, after.RootElement, default);
        Assert.DoesNotContain(changes, x => x.Field is "Nombre" or "Vigencia desde");
        Assert.DoesNotContain("SECRETO", JsonSerializer.Serialize(changes));
    }

    [Fact]
    public async Task AccountOwnershipUsesThePublicPersonReferenceAndCatalogChangesShowTheirProposedName()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var person = new Person { EmployeeNumber = "ANA", FirstName = "Ana", LastName = "Pérez" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        db.AddRange(person, platform); await db.SaveChangesAsync();
        var account = new Account { Username = "ana.nom", NormalizedUsername = "ANA.NOM", TechnicalPlatformId = platform.Id };
        db.Add(account); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle, EntityType = nameof(Account), EntityId = account.Id,
            OperationType = ExecutionOperationTypes.UpdateAttributes, PayloadJson = JsonSerializer.Serialize(new {
                beforeJson = JsonSerializer.Serialize(new { Username = account.Username, PersonId = (Guid?)null }),
                afterJson = JsonSerializer.Serialize(new { Username = account.Username, PersonId = person.PublicId }) }) };
        db.Add(queue); await db.SaveChangesAsync();
        var source = Occurrence("ownership-public-id"); source.SourceType = "Model"; source.SourceId = queue.PublicId;
        await new NotificationPublisher(db).PublishAsync(source, [user.Id], "Prueba", default); await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.SingleAsync();
        var detail = (await Center(db, user).DetailAsync(receipt.PublicId, default))!;
        Assert.Contains(detail.Notification.Event!.Facts, x => x.Label == "Titular" && x.Value == "Ana Pérez");
        Assert.Contains(detail.Resources!, x => x.Kind == "person" && x.Id == person.PublicId);
        var role = new AgileRole { Code = "DEV", Name = "Desarrollador" }; db.Add(role); await db.SaveChangesAsync();
        queue.EntityType = nameof(AgileRole); queue.EntityId = role.Id; queue.JobType = ExecutionQueueTypes.AgileRoleModelApplication;
        queue.PayloadJson = JsonSerializer.Serialize(new { beforeJson = "{\"Name\":\"Desarrollador\"}", afterJson = "{\"Name\":\"Analista\"}" });
        await db.SaveChangesAsync();
        var eventInfo = (await Center(db, user).DetailAsync(receipt.PublicId, default))!.Notification.Event!;
        Assert.Equal("Desarrollador", eventInfo.Resource);
        Assert.Contains(eventInfo.Facts, x => x.Label == "Nombre propuesto" && x.Value == "Analista");
    }

    [Fact]
    public async Task OneHundredNoticesOfTheSameResourceDoNotCauseOneOriginQueryPerCard()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        SysUser user;
        await using (var seed = fixture.CreateContext())
        {
            user = (await UsersAsync(seed))[0];
            var role = new AgileRole { Code = "ROL", Name = "Rol del equipo" }; seed.Add(role); await seed.SaveChangesAsync();
            var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileRoleModelApplication,
                EntityType = nameof(AgileRole), EntityId = role.Id, OperationType = ExecutionOperationTypes.UpdateAttributes };
            seed.Add(queue); await seed.SaveChangesAsync();
            for (var index = 0; index < 100; index++)
            {
                var source = Occurrence("page-" + index); source.SourceType = "Model"; source.SourceId = queue.PublicId;
                await new NotificationPublisher(seed).PublishAsync(source, [user.Id], "Prueba", default);
            }
            await seed.SaveChangesAsync();
        }
        var counter = new EventReadCounter();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(counter).Options;
        await using (var single = new SataxisDbContext(options))
            Assert.Single((await Center(single, user).ListAsync(new() { PageSize = 1 }, false, default)).Items);
        var singleReads = counter.Count; counter.Count = 0;
        await using (var page = new SataxisDbContext(options))
        {
            var result = await Center(page, user).ListAsync(new() { PageSize = 100 }, false, default);
            Assert.Equal(100, result.Items.Count); Assert.All(result.Items, x => Assert.Equal("Rol del equipo", x.Event!.Resource));
        }
        Assert.True(counter.Count <= singleReads + 2, $"Una tarjeta: {singleReads} lecturas; cien tarjetas: {counter.Count}.");
    }

    private sealed class EventReadCounter : DbCommandInterceptor
    {
        internal int Count { get; set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task PendingCreationShowsTheProposedIdentityButOnlyLinksItsProfileAfterApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var person = new Person { EmployeeNumber = "RESERVA", FirstName = "Ana", LastName = "Reserva", CreationPending = true };
        db.Add(person); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person), EntityId = person.Id, OperationType = ExecutionOperationTypes.Create,
            PayloadJson = JsonSerializer.Serialize(new { beforeJson = "{}", afterJson = JsonSerializer.Serialize(new { person.FirstName, person.LastName }) }) };
        db.Add(queue); await db.SaveChangesAsync();
        var source = Occurrence("creation-reservation"); source.SourceType = "Model"; source.SourceId = queue.PublicId;
        await new NotificationPublisher(db).PublishAsync(source, [user.Id], "Prueba", default); await db.SaveChangesAsync();
        var id = await db.UserNotifications.Select(x => x.PublicId).SingleAsync(); var center = Center(db, user);
        var pending = (await center.DetailAsync(id, default))!;
        Assert.Equal("Ana Reserva", pending.Notification.Event!.Resource);
        Assert.Null(pending.Notification.Event.PrimaryResource); Assert.Empty(pending.Resources!);
        var reviewService = new AccessChangeTaskApplicationService(db, new ModelReviewUser(user));
        var pendingTask = (await reviewService.GetByIdAsync(queue.PublicId))!;
        Assert.Equal("Identidad", pendingTask.ChangeContext!.ResourceType);
        Assert.Equal("Ana Reserva", pendingTask.ChangeContext.Resource);
        Assert.Null(pendingTask.ChangeContext.PrimaryResource);
        person.CreationPending = false; await db.SaveChangesAsync();
        var applied = (await center.DetailAsync(id, default))!;
        Assert.Equal(person.PublicId, applied.Notification.Event!.PrimaryResource!.Id);
        Assert.Contains(applied.Resources!, x => x.Kind == "person" && x.Id == person.PublicId);
        Assert.Equal(person.PublicId, (await reviewService.GetByIdAsync(queue.PublicId))!.ChangeContext!.PrimaryResource!.Id);
        person.IsDeleted = true; await db.SaveChangesAsync();
        var deletedTask = (await reviewService.GetByIdAsync(queue.PublicId))!;
        Assert.Equal("Ana Reserva", deletedTask.ChangeContext!.Resource);
        Assert.Null(deletedTask.ChangeContext.PrimaryResource);
    }

    [Fact]
    public async Task ZeroRelationCountsAreOmittedFromNotificationEventFacts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var emptyPerson = new Person { EmployeeNumber = "VACIA", FirstName = "Prueba", LastName = "Sin Relaciones", CreationPending = true };
        var populatedPerson = new Person { EmployeeNumber = "CONREL", FirstName = "Prueba", LastName = "Con Relaciones", CreationPending = true };
        db.AddRange(emptyPerson, populatedPerson); await db.SaveChangesAsync();

        var emptyQueue = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person),
            EntityId = emptyPerson.Id,
            OperationType = ExecutionOperationTypes.Create,
            PayloadJson = JsonSerializer.Serialize(new
            {
                operationVariant = PersonDefinitionModelCommand.Creation,
                afterJson = JsonSerializer.Serialize(new
                {
                    person = new { emptyPerson.FirstName, emptyPerson.LastName },
                    organizationalAssignments = Array.Empty<object>(),
                    agileRoleAssignments = Array.Empty<object>(),
                    laborRoleIds = Array.Empty<long>()
                })
            })
        };
        var populatedQueue = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person),
            EntityId = populatedPerson.Id,
            OperationType = ExecutionOperationTypes.Create,
            PayloadJson = JsonSerializer.Serialize(new
            {
                operationVariant = PersonDefinitionModelCommand.Creation,
                afterJson = JsonSerializer.Serialize(new
                {
                    person = new { populatedPerson.FirstName, populatedPerson.LastName },
                    organizationalAssignments = new[] { new { organizationUnitPositionId = 1 } },
                    agileRoleAssignments = Array.Empty<object>(),
                    laborRoleIds = new[] { 10L, 11L }
                })
            })
        };
        db.AddRange(emptyQueue, populatedQueue); await db.SaveChangesAsync();

        var emptySource = Occurrence("person-creation-empty-relations");
        emptySource.SourceType = "Model";
        emptySource.SourceId = emptyQueue.PublicId;
        var populatedSource = Occurrence("person-creation-some-relations");
        populatedSource.SourceType = "Model";
        populatedSource.SourceId = populatedQueue.PublicId;
        var publisher = new NotificationPublisher(db);
        await publisher.PublishAsync(emptySource, [user.Id], "Prueba", default);
        await publisher.PublishAsync(populatedSource, [user.Id], "Prueba", default);
        await db.SaveChangesAsync();

        var center = Center(db, user);
        var items = (await center.ListAsync(new(), false, default)).Items;
        var emptyEvent = items.Single(x => x.Event?.Resource == "Prueba Sin Relaciones").Event!;
        Assert.Empty(emptyEvent.Facts);

        var populatedEvent = items.Single(x => x.Event?.Resource == "Prueba Con Relaciones").Event!;
        Assert.Equal(2, populatedEvent.Facts.Count);
        Assert.Contains(populatedEvent.Facts, x => x.Label == "Asignaciones organizativas" && x.Value == "1");
        Assert.Contains(populatedEvent.Facts, x => x.Label == "Roles adicionales" && x.Value == "2");
        Assert.DoesNotContain(populatedEvent.Facts, x => x.Label == "Asignaciones Agile");
    }
}
