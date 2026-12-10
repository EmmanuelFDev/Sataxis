using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task ModelNoticesDescribeTheResourceReasonAndAttributeChangesAndKeepHistoryAfterPhysicalDeletion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var requesterPerson = new Person { EmployeeNumber = "NOTIF-ACTOR", FirstName = "Ana", LastName = "Acosta" };
        db.Persons.Add(requesterPerson); await db.SaveChangesAsync();
        users[1].PersonId = requesterPerson.Id;
        var role = new AgileRole { Code = "ANALISTA", Name = "Analista funcional", Status = "Active" };
        db.AgileRoles.Add(role); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileRoleModelApplication, OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = nameof(AgileRole), EntityId = role.Id, Status = "Paused", RequestedBySysUserId = users[1].Id,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                reason = "Actualizar la función del equipo",
                reasonContext = new OperationReasonContext("HumanCaptured", "Human", users[1].PublicId,
                    "Human", users[1].PublicId, null, true),
                requiredApprovalCount = 1, approvalLevels = new[] { new { userId = users[0].PublicId } },
                password = "MARCADOR_PRIVADO_NO_PUBLICAR"
            }) };
        db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        var snapshot = new AccessChangeEntitySnapshot { ExecutionQueueItemId = queue.Id, EntityType = nameof(AgileRole), EntityId = role.Id,
            BeforeJson = "{\"Code\":\"ANALISTA\",\"Name\":\"Analista funcional\",\"InternalId\":123,\"password\":\"MARCADOR_PRIVADO_NO_PUBLICAR\"}",
            AfterJson = "{\"Code\":\"ANALISTA\",\"Name\":\"Analista de negocios\",\"InternalId\":123,\"password\":\"MARCADOR_PRIVADO_NO_PUBLICAR\"}" };
        db.AccessChangeEntitySnapshots.Add(snapshot); await db.SaveChangesAsync();
        var pending = await db.UserNotifications.Include(value => value.Occurrence).SingleAsync(value => value.Occurrence.Kind == "ApprovalPending");
        var detail = (await Center(db, users[0]).DetailAsync(pending.PublicId, default))!;
        Assert.Equal("Actualizar Rol Agile", detail.Context!.Operation);
        Assert.Equal("Analista funcional", detail.Context.Resource);
        Assert.Equal("Actualizar la función del equipo", detail.Context.RequestReason);
        Assert.Equal("Se solicitó aprobación para realizar este cambio.", detail.Context.EventSummary);
        Assert.Equal(users[1].PublicId, detail.Context.TaskActors?.Requester?.UserId);
        Assert.Equal(users[1].Username, detail.Context.TaskActors?.Requester?.Username);
        Assert.Equal(requesterPerson.FullName, detail.Context.TaskActors?.Requester?.PersonName);
        Assert.Equal(users[1].PublicId, detail.Context.TaskActors?.Initiator?.UserId);
        Assert.Equal(users[1].PublicId, detail.Context.TaskActors?.ReasonAuthor?.UserId);
        Assert.Empty(detail.BusinessReference);
        var change = Assert.Single(detail.Context.Changes); Assert.Equal("Nombre", change.Field);
        Assert.Equal("Analista funcional", change.Before); Assert.Equal("Analista de negocios", change.After);
        Assert.DoesNotContain("MARCADOR_PRIVADO_NO_PUBLICAR", System.Text.Json.JsonSerializer.Serialize(detail));
        queue.Status = "Completed"; queue.FinishedAt = DateTimeOffset.UtcNow; queue.ProgressMessage = "Finalizado correctamente";
        await db.SaveChangesAsync();
        var result = await db.UserNotifications.Include(value => value.Occurrence).SingleAsync(value => value.Occurrence.Kind == "ProcessResult");
        Assert.Equal("Operación completada: Actualizar Rol Agile - Analista funcional (ANALISTA)", result.Occurrence.Title);
        Assert.Equal("Model", result.Occurrence.SourceType);
        Assert.Contains("Analista funcional", result.Occurrence.Summary); Assert.Contains("Analista de negocios", result.Occurrence.Summary);
        Assert.Contains("Actualizar la función del equipo", result.Occurrence.Summary);
        Assert.False(Guid.TryParse(result.Occurrence.Reference, out _));
        var resultDetail = (await Center(db, users[1]).DetailAsync(result.PublicId, default))!;
        Assert.Equal("Finalizado correctamente", resultDetail.Context!.EventSummary);
        Assert.Equal(users[1].PublicId, resultDetail.Context.TaskActors?.Requester?.UserId);
        Assert.DoesNotContain("Actualizar la función del equipo", resultDetail.Context.EventSummary);
        Assert.DoesNotContain("Analista de negocios", resultDetail.Context.EventSummary);
        queue.Status = "Failed"; queue.FinishedAt = queue.FinishedAt.Value.AddMinutes(1); queue.ProgressMessage = "Fallo de un reintento posterior";
        await db.SaveChangesAsync();
        var originalResult = (await Center(db, users[1]).DetailAsync(result.PublicId, default))!;
        Assert.Equal("El proceso finalizó correctamente.", originalResult.Context!.EventSummary);
        db.AccessChangeEntitySnapshots.Remove(snapshot); db.ExecutionQueueItems.Remove(queue); await db.SaveChangesAsync();
        var historical = (await Center(db, users[1]).DetailAsync(result.PublicId, default))!;
        Assert.True(historical.Notification.ResourceDeleted);
        Assert.Contains("Analista de negocios", historical.ProcessDetails);
        Assert.Contains("Actualizar la función del equipo", historical.ProcessDetails);
    }

    [Fact]
    public async Task ExistingGenericNoticeGetsContextWithoutRewritingOrDeliveringItAgain()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var role = new AgileRole { Code = "ROL", Name = "Rol del equipo", Status = "Active" }; db.AgileRoles.Add(role); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileRoleModelApplication, OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = nameof(AgileRole), EntityId = role.Id, Status = "Completed", RequestedBySysUserId = user.Id, PayloadJson = "{\"reason\":\"cambio\"}" };
        db.ExecutionQueueItems.Add(item); await db.SaveChangesAsync();
        var old = Occurrence("legacy-context"); old.SourceId = item.PublicId; old.Title = "Proceso: finalizado"; old.Summary = "Finalizado correctamente"; old.Reference = item.PublicId.ToString("D");
        await new NotificationPublisher(db).PublishAsync(old, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.SingleAsync();
        var detail = (await Center(db, user).DetailAsync(receipt.PublicId, default))!;
        Assert.Equal("Actualización de rol Agile", detail.Notification.Title);
        Assert.Equal("cambio", detail.Context!.RequestReason); Assert.Contains("Rol del equipo", detail.BusinessReference);
        Assert.Equal("Proceso: finalizado", old.Title); Assert.False(receipt.IsRead);
        Assert.Equal(1, await db.UserNotifications.CountAsync());
    }

    [Theory]
    [InlineData("ProcessResult", "Eliminar Centro de Costo: finalizado", "Eliminación de centro de costo")]
    [InlineData("ProcessResult", "Actualizar Rol Agile: finalizado con error", "Actualización de rol Agile: finalizado con error")]
    [InlineData("ProcessResult", "Activar el set Default desde Configuración SATAxis", "Activar el set Default desde Configuración SATAxis")]
    [InlineData("ApprovalPending", "Tienes una solicitud pendiente de aprobación", "Solicitud de aprobación")]
    [InlineData("ApprovalPending", "Solicitud pendiente de aprobación", "Solicitud de aprobación")]
    [InlineData("ConnectorFailure", "Falló la sincronización del Conector", "Sincronización de datos del Conector: finalizada con errores")]
    [InlineData("ConnectorRecovery", "Fallo de sincronización solucionado", "Sincronización de datos del Conector: recuperada")]
    [InlineData("AccessVerificationResult", "Verificación del cambio finalizada", "Verificación de acceso registrada")]
    public void TitlesAreCanonicalizedByTheBackend(string kind, string storedTitle, string expected)
        => Assert.Equal(expected, NotificationContextQuery.CanonicalTitle(kind, storedTitle));

    [Fact]
    public async Task AccessNoticeIncludesTheOriginalJustificationAndObservations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var task = new AccessRemediationTask { TaskNumber = "ACCESO-MOTIVO", CreatedBySysUserId = user.Id, RemediationType = "ManualReview",
            RecommendedAction = "Revisar acceso a Nómina", Justification = "Cambio de función", Comment = "Coordinar con el responsable" };
        db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        var notice = Occurrence("access-context"); notice.SourceType = "Access"; notice.SourceId = task.PublicId;
        await new NotificationPublisher(db).PublishAsync(notice, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var detail = (await Center(db, user).DetailAsync(await db.UserNotifications.Select(value => value.PublicId).SingleAsync(), default))!;
        Assert.Equal("Cambio de función", detail.Context!.RequestReason);
        Assert.Equal("Coordinar con el responsable", detail.Context.Observations);
        Assert.Equal(user.PublicId, detail.Context.TaskActors?.Requester?.UserId);
        Assert.Equal(user.Username, detail.Context.TaskActors?.Requester?.Username);
        Assert.Contains("Nómina", detail.Context.Resource);
    }

    [Fact]
    public async Task ScheduledResultIncludesTheProcessNameAndCancellationReason()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var job = new ScheduledJob { Code = "REPORTE", Name = "Reporte diario de accesos", JobType = ExecutionQueueTypes.ReportGeneration };
        db.ScheduledJobs.Add(job); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ScheduledJob, EntityType = nameof(ScheduledJob), EntityId = job.Id,
            RequestedBySysUserId = user.Id, Status = "Cancelled", FinishedAt = DateTimeOffset.UtcNow, CancelReason = "Se ejecutará mañana" };
        db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        var notice = await db.UserNotifications.Include(value => value.Occurrence).SingleAsync();
        Assert.Contains("Reporte diario de accesos", notice.Occurrence.Summary);
        Assert.Contains("Se ejecutará mañana", notice.Occurrence.Summary);
        var detail = (await Center(db, user).DetailAsync(notice.PublicId, default))!;
        Assert.Contains("Se ejecutará mañana", detail.Context!.Observations);
        Assert.Equal("El proceso fue cancelado.", detail.Context.EventSummary);
    }

    [Fact]
    public async Task HistoricalAccessExecutionSummaryDoesNotBecomeTheLaterVerificationResult()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var task = new AccessRemediationTask { TaskNumber = "ACCESO-RESUMEN", CreatedBySysUserId = user.Id, RemediationType = "ManualReview",
            RecommendedAction = "Revisar acceso", Justification = "Cambio de función", Comment = "Coordinar con el responsable",
            Status = "Executed", ExecutedAt = DateTimeOffset.UtcNow, ResultSummary = "Ejecución aplicada." };
        db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = "access-summary-history", Kind = "AccessExecutionResult", OccurredAt = task.ExecutedAt.Value,
            Title = "Cambio de acceso ejecutado", Summary = "Ejecución aplicada.", Severity = "Information",
            SourceType = "Access", SourceId = task.PublicId, ResourceType = nameof(AccessRemediationTask), ResourceId = task.PublicId,
            PermissionModule = "access-change-tasks", Reference = task.TaskNumber
        }, [user.Id], "Solicitante", default);
        await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.Include(value => value.Occurrence).SingleAsync(value => value.Occurrence.Kind == "AccessExecutionResult");
        var execution = (await Center(db, user).DetailAsync(receipt.PublicId, default))!;
        Assert.Equal("Ejecución aplicada.", execution.Context!.EventSummary);
        task.Status = "Verified"; task.VerifiedAt = task.ExecutedAt.Value.AddMinutes(1); task.ResultSummary = "Verificación posterior confirmada.";
        await db.SaveChangesAsync();
        var historical = (await Center(db, user).DetailAsync(receipt.PublicId, default))!;
        Assert.Equal("Se registró el resultado de ejecutar el cambio.", historical.Context!.EventSummary);
        Assert.Contains("Ejecución aplicada.", historical.Notification.Summary);
        var verificationReceipt = await db.UserNotifications.Include(value => value.Occurrence).SingleAsync(value => value.Occurrence.Kind == "AccessVerificationResult");
        var verification = (await Center(db, user).DetailAsync(verificationReceipt.PublicId, default))!;
        Assert.Equal("Verificación posterior confirmada.", verification.Context!.EventSummary);
    }
}
