using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class PersonPendingOperationsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DerivedAccountPlanCollapsesOnlyWhenItsOriginIsVisible(bool originVisible)
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        var origin = originVisible
            ? Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id, ExecutionOperationTypes.Move)
            : Pending(nameof(TechnicalPlatform), data.Account.TechnicalPlatformId, ExecutionOperationTypes.UpdateAttributes);
        origin.Status = ExecutionQueueStatuses.Completed;
        var notes = Pending(nameof(Person), data.Person.Id, ExecutionOperationTypes.UpdateAttributes);
        db.AddRange(origin, notes); await db.SaveChangesAsync();
        var intermediate = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person), EntityId = data.Person.Id,
            ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Completed
        };
        db.Add(intermediate); await db.SaveChangesAsync();
        var plan = Pending(nameof(Person), data.Person.Id, ExecutionOperationTypes.UpdateConnectors);
        plan.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        plan.ParentExecutionQueueItemId = intermediate.Id;
        plan.PredecessorExecutionQueueItemId = notes.Id;
        plan.WaitingForExecutionQueueItemId = notes.Id;
        plan.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.PredecessorPending;
        plan.PayloadJson = JsonSerializer.Serialize(new
        {
            operationVariant = "AccountCreationPlan", governanceEntityType = nameof(Account),
            operationTypes = new[] { ExecutionOperationTypes.UpdateConnectors },
            afterJson = JsonSerializer.Serialize(new { PersonInternalId = data.Person.Id })
        });
        db.Add(plan); await db.SaveChangesAsync();

        var response = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.Equal(new[] { notes.PublicId, originVisible ? origin.PublicId : plan.PublicId }.Order(),
            response.PendingOperations.Select(operation => operation.TaskId).Order());
        if (originVisible)
            Assert.Equal(1, response.PendingOperations.Single(operation => operation.TaskId == origin.PublicId).ChildSummary.Active);
        Assert.Equal(notes.Id, plan.PredecessorExecutionQueueItemId);
        Assert.Equal(notes.Id, plan.WaitingForExecutionQueueItemId);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.PredecessorPending, plan.WaitingReasonCode);
        await AssertStateQueriesMatchAsync(db, response);
    }

    [Fact]
    public async Task WorkspaceAccountRowsKeepRelatedTasksWithoutTurningThemIntoAccountBlocks()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        var first = Pending(nameof(AccountTechnicalConnection), data.Connection.Id, ExecutionOperationTypes.Reconcile);
        var second = Pending(nameof(AccountTechnicalConnection), data.Connection.Id, ExecutionOperationTypes.Reconcile);
        db.AddRange(first, second); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var response = await new PersonWorkspaceQueryService(db, null!).GetAccountsAsync(data.Person.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var rows = JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var account = Assert.Single(rows.EnumerateArray(), row => row.GetProperty("id").GetGuid() == data.Account.PublicId);
        Assert.Equal(0, account.GetProperty("governedOperations").GetArrayLength());
        var operations = account.GetProperty("pendingOperations").EnumerateArray().ToArray();
        Assert.Equal(new[] { first.PublicId, second.PublicId }.Order(), operations.Select(item => item.GetProperty("taskId").GetGuid()).Order());
        Assert.All(operations, item => Assert.True(item.GetProperty("canManageFromContext").GetBoolean()));
        var native = Assert.Single(await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<Account>(db, nameof(Account), [data.Account.PublicId]));
        Assert.Empty(native.GovernedOperations);
        Assert.Equal(native.PendingOperations.Select(item => item.TaskId).Order(), operations.Select(item => item.GetProperty("taskId").GetGuid()).Order());
    }

    [Fact]
    public async Task IncludesPrivateRelationshipsAndKeepsTheirTasksOutOfPersonBlockingState()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        await VerifyRelationshipsAsync(db, data);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task SqlProjectionIncludesPendingMovementAndBothProposedAccountOwners()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        await VerifyRelationshipsAsync(db, data);
        await VerifyOwnershipAsync(db, data);
        await VerifyIndependentAccessAsync(db, data);
        await VerifyRiskRequestsAsync(db, data);
    }

    [Fact]
    public async Task RiskRecordsDoNotBecomePendingTasksWithoutAnActualRequest()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        await VerifyRiskRequestsAsync(db, data);
    }

    [Fact]
    public async Task IndependentAccessTasksKeepTheirIdentityAndDoNotDuplicateVisibleOrigins()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        await VerifyIndependentAccessAsync(db, data);
    }

    [Fact]
    public async Task OwnershipProposalIsVisibleAtBothEndsWithoutChangingEffectiveOwnership()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        await VerifyOwnershipAsync(db, data);
    }

    [Fact]
    public async Task RetiredAndFutureAssignmentsKeepTheirExistingPendingRequestsVisible()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        data.Assignment.IsPrimary = false;
        data.Assignment.IsDeleted = true;
        data.Position.IsDeleted = true;
        data.AdditionalRole.ValidFrom = DateTimeOffset.UtcNow.AddMonths(1);
        var assignmentTask = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id, ExecutionOperationTypes.Delete);
        var roleTask = Pending(nameof(PersonAdditionalLaborRoleAssignment), data.AdditionalRole.Id, ExecutionOperationTypes.Delete);
        db.AddRange(assignmentTask, roleTask);
        await db.SaveChangesAsync();
        var response = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.Equal(2, response.PendingOperations.Count);
        Assert.Contains(response.PendingOperations, task => task.TaskId == assignmentTask.PublicId && task.ElementLabel == "Posición Analista (Unidad Unidad)");
        Assert.Contains(response.PendingOperations, task => task.TaskId == roleTask.PublicId && task.ElementLabel == "Rol laboral adicional Rol adicional");
        await AssertStateQueriesMatchAsync(db, response);
    }

    [Fact]
    public async Task PrimaryPositionChangeExplainsItsSourceAndDestination()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        var sourcePair = await db.OrganizationUnitPositions.SingleAsync(pair => pair.Id == data.Assignment.OrganizationUnitPositionId);
        var targetPosition = new Position { Code = "CASHIER", Name = "Cajero", Status = "Active" };
        db.Add(targetPosition); await db.SaveChangesAsync();
        var targetPair = new OrganizationUnitPosition
            { OrganizationUnitId = sourcePair.OrganizationUnitId, PositionId = targetPosition.Id };
        db.Add(targetPair); await db.SaveChangesAsync();
        var target = new PersonOrganizationalAssignment
        {
            PersonId = data.Person.Id,
            OrganizationUnitPositionId = targetPair.Id,
            IsPrimary = false,
            ValidFrom = data.Assignment.ValidFrom
        };
        db.Add(target); await db.SaveChangesAsync();

        var effectiveAt = DateTimeOffset.UtcNow.AddMinutes(5);
        var sourcePeriod = new OrganizationalAssignmentPeriod(data.Assignment.PublicId, sourcePair.PublicId, true,
            data.Assignment.ValidFrom, null, null, null);
        var targetPeriod = new OrganizationalAssignmentPeriod(target.PublicId, targetPair.PublicId, false,
            target.ValidFrom, null, null, null);
        var before = new OrganizationalAssignmentPrimaryDefinition(target.PublicId,
            new OrganizationalAssignmentPrimaryChangeDefinition(effectiveAt), [sourcePeriod, targetPeriod]);
        var after = before with { Periods = [sourcePeriod with { IsPrimary = false }, targetPeriod with { IsPrimary = true }] };
        var task = Pending(nameof(PersonOrganizationalAssignment), target.Id, ExecutionOperationTypes.UpdateAttributes);
        task.PayloadJson = JsonSerializer.Serialize(new { operationVariant = PersonDefinitionModelCommand.PrimaryAssignment });
        db.Add(task); await db.SaveChangesAsync();
        db.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = task.Id,
            EntityType = nameof(PersonOrganizationalAssignment),
            EntityId = target.Id,
            BeforeJson = JsonSerializer.Serialize(before, PersonDefinitionModelCommand.Json),
            AfterJson = JsonSerializer.Serialize(after, PersonDefinitionModelCommand.Json)
        });
        await db.SaveChangesAsync();

        var response = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        var operation = Assert.Single(response.PendingOperations, item => item.TaskId == task.PublicId);
        Assert.Equal("Cajero", operation.CompactElementLabel);
        Assert.Equal("Analista → Cajero", operation.TransitionLabel);
        Assert.Equal("Cambio de posición: Analista (Unidad Unidad) → Cajero (Unidad Unidad)", operation.ElementLabel);
    }

    [Fact]
    public async Task StateQueriesKeepOwnAndRelatedRequestsSeparateAndClearOnlyFinishedWork()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        var own = Pending(nameof(Person), data.Person.Id, ExecutionOperationTypes.UpdateAttributes);
        var related = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id, ExecutionOperationTypes.Move);
        db.AddRange(own, related);
        await db.SaveChangesAsync();

        var boundary = new PersonPublicBoundaryService(db);
        var together = await boundary.ToResponseAsync(data.Person);
        Assert.Equal(own.PublicId, Assert.Single(together.GovernedOperations).TaskId);
        Assert.Equal(2, together.PendingOperations.Count);
        await AssertStateQueriesMatchAsync(db, together);

        own.Status = ExecutionQueueStatuses.Rejected;
        await db.SaveChangesAsync();
        var remaining = await boundary.ToResponseAsync(data.Person);
        Assert.Empty(remaining.GovernedOperations);
        Assert.Equal(related.PublicId, Assert.Single(remaining.PendingOperations).TaskId);
        await AssertStateQueriesMatchAsync(db, remaining);
        var allStates = await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<Person>(db, nameof(Person));
        Assert.Equal(related.PublicId, Assert.Single(Assert.Single(allStates).PendingOperations).TaskId);

        related.Status = ExecutionQueueStatuses.Rejected;
        await db.SaveChangesAsync();
        var completed = await boundary.ToResponseAsync(data.Person);
        Assert.Empty(completed.PendingOperations);
        await AssertStateQueriesMatchAsync(db, completed);
        Assert.Empty(await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<Person>(db, nameof(Person)));
        var explicitlyRequested = Assert.Single(
            await GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<Person>(
                db,
                nameof(Person),
                [data.Person.PublicId]));
        Assert.Equal(data.Person.PublicId, explicitlyRequested.EntityId);
        Assert.Empty(explicitlyRequested.GovernedOperations);
        Assert.Empty(explicitlyRequested.PendingOperations);
    }

    [Fact]
    public async Task FailedPersonReconciliationKeepsFollowUpAfterRecoveryAndClosureClearsIt()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        var reconciliation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            EntityType = nameof(Person),
            EntityId = data.Person.Id,
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "No se pudo determinar una única Cuenta receptora."
        };
        var unrelatedOperationalTask = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.ReportGeneration,
            OperationType = ExecutionOperationTypes.Reconcile,
            EntityType = nameof(Person),
            EntityId = data.Person.Id,
            Status = ExecutionQueueStatuses.Failed
        };
        db.AddRange(reconciliation, unrelatedOperationalTask);
        await db.SaveChangesAsync();

        Assert.True(await GovernedCatalogCommand.PendingAsync(db, nameof(Person), data.Person.Id, CancellationToken.None));
        var blocked = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        var operation = Assert.Single(blocked.PendingOperations, item => item.TaskId == reconciliation.PublicId);
        Assert.DoesNotContain(blocked.PendingOperations, item => item.TaskId == unrelatedOperationalTask.PublicId);
        Assert.Equal("WorkerTask", operation.TaskKind);
        Assert.True(operation.CanManageFromContext);
        Assert.Equal("Accesos de la Identidad", operation.ElementTypeLabel);
        Assert.Equal("Accesos de la Identidad", operation.ElementLabel);
        Assert.Equal("Reconciliación de accesos", operation.OperationLabel);
        Assert.Equal("Reconciliar accesos", operation.ActionLabel);
        Assert.Equal("RequiresAttention", operation.PresentationState);
        Assert.Contains("bloquea nuevos cambios", operation.Summary);
        await AssertStateQueriesMatchAsync(db, blocked);

        unrelatedOperationalTask.Status = ExecutionQueueStatuses.Cancelled;
        reconciliation.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
        reconciliation.ResultJson = OperationalRecoveryMetadata.Record(reconciliation.ResultJson,
            new OperationalRecoveryInfo(OperationalRecoveryMetadata.CurrentVersion, reconciliation.PublicId,
                Guid.NewGuid(), DateTimeOffset.UtcNow, "Continuar con la incidencia abierta",
                ExecutionQueueStatuses.Failed, true));
        await db.SaveChangesAsync();

        Assert.False(await GovernedCatalogCommand.PendingAsync(db, nameof(Person), data.Person.Id, CancellationToken.None));
        var recovered = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        var openFollowUp = Assert.Single(recovered.PendingOperations, item => item.TaskId == reconciliation.PublicId);
        Assert.False(openFollowUp.BlocksEntityOperations);
        Assert.Equal("RequiresAttention", openFollowUp.PresentationState);
        Assert.Equal(ExecutionQueueStatuses.Failed, reconciliation.Status);
        Assert.Contains("No se pudo determinar", reconciliation.ErrorMessage);
        await AssertStateQueriesMatchAsync(db, recovered);

        var scope = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [reconciliation.Id], false, default)).Single();
        reconciliation.ResultJson = AdministrativeClosureMetadata.Record(reconciliation.ResultJson,
            new(1, reconciliation.PublicId, Guid.NewGuid(), DateTimeOffset.UtcNow, "Cerrar el fallo revisado",
                scope.AdministrativeClosureScopeVersion, 1));
        await db.SaveChangesAsync();
        var closed = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.DoesNotContain(closed.PendingOperations, item => item.TaskId == reconciliation.PublicId);
        await AssertStateQueriesMatchAsync(db, closed);
    }

    [Fact]
    public async Task CountsRequestsByParentageAndKeepsGrandchildrenUntilTheyFinish()
    {
        await using var db = MemoryDatabase();
        var data = await SeedAsync(db);
        var personTask = Pending(nameof(Person), data.Person.Id, ExecutionOperationTypes.UpdateAttributes);
        personTask.Status = ExecutionQueueStatuses.Completed;
        db.Add(personTask);
        await db.SaveChangesAsync();
        var accountChild = Pending(nameof(Account), data.Account.Id, ExecutionOperationTypes.Activate);
        accountChild.ParentExecutionQueueItemId = personTask.Id;
        db.Add(accountChild);
        await db.SaveChangesAsync();

        var first = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.Equal(personTask.PublicId, Assert.Single(first.PendingOperations).TaskId);
        Assert.Equal(personTask.PublicId, Assert.Single(first.GovernedOperations).TaskId);
        await AssertStateQueriesMatchAsync(db, first);

        personTask.Status = ExecutionQueueStatuses.Completed;
        accountChild.Status = ExecutionQueueStatuses.Completed;
        var directAccountTask = Pending(nameof(Account), data.Account.Id, ExecutionOperationTypes.Deactivate);
        directAccountTask.Status = ExecutionQueueStatuses.Completed;
        db.Add(directAccountTask);
        await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { ParentExecutionQueueItemId = directAccountTask.Id,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person), EntityId = data.Person.Id,
            Status = ExecutionQueueStatuses.Completed };
        db.Add(child);
        await db.SaveChangesAsync();
        var grandchild = new ExecutionQueueItem { ParentExecutionQueueItemId = child.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = "Acceso", Status = ExecutionQueueStatuses.Running };
        db.Add(grandchild);
        await db.SaveChangesAsync();

        var active = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.Empty(active.GovernedOperations);
        var visible = Assert.Single(active.PendingOperations);
        Assert.Equal(directAccountTask.PublicId, visible.TaskId);
        Assert.Equal(1, visible.ChildSummary.Active);
        await AssertStateQueriesMatchAsync(db, active);

        grandchild.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.Empty((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations);
    }

    private static async Task VerifyRelationshipsAsync(SataxisDbContext db, Data data)
    {
        var tasks = new[] {
            Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id, ExecutionOperationTypes.Move),
            Pending(nameof(PersonAdditionalLaborRoleAssignment), data.AdditionalRole.Id, ExecutionOperationTypes.Delete),
            Pending(nameof(PersonAgileRoleAssignment), data.AgileAssignment.Id, ExecutionOperationTypes.Delete),
            Pending(nameof(Account), data.Account.Id, ExecutionOperationTypes.Deactivate),
            Pending(nameof(AccountTechnicalConnection), data.Connection.Id, ExecutionOperationTypes.Reconcile),
            Pending(nameof(Account), data.Account.Id, ExecutionOperationTypes.UpdateConnectors)
        };
        // Igual correlación no convierte dos solicitudes independientes en una sola.
        foreach (var task in tasks) task.CorrelationId = "correlación-compartida";
        var sharedCatalogTask = Pending(nameof(Position), data.Position.Id, ExecutionOperationTypes.UpdateAttributes);
        var unrelatedTask = Pending(nameof(Person), data.Other.Id, ExecutionOperationTypes.Deactivate);
        db.AddRange(tasks.Concat([sharedCatalogTask, unrelatedTask]));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var response = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.Empty(response.GovernedOperations);
        await AssertStateQueriesMatchAsync(db, response);
        Assert.Equal(tasks.Select(task => task.PublicId).Order(), response.PendingOperations.Select(task => task.TaskId).Order());
        Assert.All(response.PendingOperations, task => Assert.True(task.CanManageFromContext));
        Assert.All(response.PendingOperations, task => Assert.False(string.IsNullOrWhiteSpace(task.ElementLabel)));
        Assert.All(response.PendingOperations, task => Assert.False(string.IsNullOrWhiteSpace(task.ElementTypeLabel)));
        var movement = Assert.Single(response.PendingOperations, task => task.TaskId == tasks[0].PublicId);
        Assert.Equal(data.Assignment.PublicId, movement.EntityId);
        Assert.Equal(nameof(PersonOrganizationalAssignment), movement.EntityType);
        Assert.Equal("PendingApproval", movement.PresentationState);
        Assert.Equal("Posición", movement.ElementTypeLabel);
        Assert.Equal("Posición Analista (Unidad Unidad)", movement.ElementLabel);
        var account = Assert.Single(response.PendingOperations, task => task.TaskId == tasks[3].PublicId);
        Assert.Equal("Cuenta", account.ElementTypeLabel);
        Assert.Equal("Cuenta ana · Plataforma", account.ElementLabel);
        Assert.Equal("ana", account.CompactElementLabel);
        Assert.DoesNotContain(response.PendingOperations, task => task.TaskId == sharedCatalogTask.PublicId || task.TaskId == unrelatedTask.PublicId);

        // La propuesta de traslado existe antes de materializar PersonOrganizationalMovement.
        Assert.False(await db.PersonOrganizationalMovements.AnyAsync());
        Assert.Equal(data.Account.PersonId, (await db.Accounts.AsNoTracking().SingleAsync()).PersonId);
        Assert.DoesNotContain((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Other)).PendingOperations,
            task => tasks.Any(original => original.PublicId == task.TaskId));
    }

    private static async Task VerifyOwnershipAsync(SataxisDbContext db, Data data)
    {
        var proposal = Pending(nameof(Account), data.Account.Id, ExecutionOperationTypes.UpdateAttributes);
        proposal.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        proposal.PayloadJson = JsonSerializer.Serialize(new { operationVariant = "AccountOwnershipChange", personIds = new[] { data.Person.Id, data.Other.Id } });
        db.Add(proposal);
        await db.SaveChangesAsync();
        var responses = await new PersonPublicBoundaryService(db).ToResponsesAsync([data.Person, data.Other]);
        foreach (var response in responses)
        {
            Assert.Contains(response.PendingOperations, task => task.TaskId == proposal.PublicId && task.EntityId == data.Account.PublicId);
            var ownership = Assert.Single(response.PendingOperations, task => task.TaskId == proposal.PublicId);
            Assert.Equal("Cuenta", ownership.ElementTypeLabel);
            Assert.Equal("Cuenta ana · Plataforma", ownership.ElementLabel);
            Assert.Equal("ana", ownership.CompactElementLabel);
            Assert.DoesNotContain(response.GovernedOperations, task => task.TaskId == proposal.PublicId);
            await AssertStateQueriesMatchAsync(db, response);
        }
        Assert.Equal(proposal.PublicId, Assert.Single(responses.Single(response => response.Id == data.Other.PublicId)
            .PendingOperations.Where(task => task.EntityType == nameof(Account))).TaskId);
        Assert.Equal(data.Person.Id, (await db.Accounts.AsNoTracking().SingleAsync()).PersonId);
        proposal = await db.ExecutionQueueItems.SingleAsync(task => task.PublicId == proposal.PublicId);
        proposal.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var completed = await new PersonPublicBoundaryService(db).ToResponsesAsync([data.Person, data.Other]);
        Assert.All(completed, response => Assert.DoesNotContain(response.PendingOperations, task => task.TaskId == proposal.PublicId));
        foreach (var response in completed) await AssertStateQueriesMatchAsync(db, response);
    }

    private static ExecutionQueueItem Pending(string type, long id, string operation) => new() {
        EntityType = type, EntityId = id, OperationType = operation,
        JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, Status = ExecutionQueueStatuses.Paused,
        ResultJson = "{\"approved\":false,\"requiredApprovalCount\":1,\"approvalCount\":0}"
    };

    private static async Task VerifyIndependentAccessAsync(SataxisDbContext db, Data data)
    {
        var root = Pending(nameof(Account), data.Account.Id, ExecutionOperationTypes.UpdateConnectors);
        db.Add(root);
        await db.SaveChangesAsync();
        var independent = new AccessRemediationTask { TaskNumber = "ACCESO-INDEPENDIENTE", PersonId = data.Person.Id,
            AccountId = data.Account.Id, RemediationType = "Grant", RecommendedAction = "Grant", Status = AccessRemediationStatuses.Failed,
            ErrorMessage = "La última consulta de identidad externa falló técnicamente; no demuestra que la Cuenta no exista.",
            ResultSummary = JsonSerializer.Serialize(new { failureCode = AccessRemediationFailureCodes.IdentityQueryFailed }) };
        var derived = new AccessRemediationTask { TaskNumber = "ACCESO-DERIVADO", PersonId = data.Person.Id,
            AccountId = data.Account.Id, RemediationType = "Revoke", RecommendedAction = "Revoke", Status = AccessRemediationStatuses.PendingApproval };
        var historical = new AccessRemediationTask { TaskNumber = "ACCESO-HISTÓRICO", PersonId = data.Person.Id,
            AccountId = data.Account.Id, RemediationType = "Grant", RecommendedAction = "Grant", Status = AccessRemediationStatuses.Verified };
        db.AddRange(independent, derived, historical);
        await db.SaveChangesAsync();
        db.Add(new AccessRemediationTaskOrigin { ExecutionQueueItemId = root.Id, AccessRemediationTaskId = derived.Id });
        await db.SaveChangesAsync();

        var response = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        var access = Assert.Single(response.PendingOperations, task => task.TaskId == independent.PublicId);
        Assert.Equal(nameof(AccessRemediationTask), access.TaskKind);
        Assert.Equal("Acceso", access.ElementTypeLabel);
        Assert.Contains("Cuenta ana · Plataforma", access.ElementLabel);
        Assert.Equal("ana", access.CompactElementLabel);
        Assert.Equal("No se pudo verificar la Cuenta ana porque falló la consulta de identidad externa.", access.CompactSummary);
        Assert.Equal(independent.PublicId, access.EntityId);
        Assert.Equal("RequiresAttention", access.PresentationState);
        Assert.DoesNotContain(response.GovernedOperations, task => task.TaskId == independent.PublicId);
        Assert.DoesNotContain(response.PendingOperations, task => task.TaskId == derived.PublicId || task.TaskId == historical.PublicId);
        await AssertStateQueriesMatchAsync(db, response);

        independent.Status = AccessRemediationStatuses.Verified;
        independent.VerifiedAt = DateTimeOffset.UtcNow;
        root.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var completed = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.DoesNotContain(completed.PendingOperations, task => task.TaskId == independent.PublicId);
        Assert.Contains(completed.PendingOperations, task => task.TaskId == derived.PublicId && task.TaskKind == nameof(AccessRemediationTask));
        await AssertStateQueriesMatchAsync(db, completed);
    }

    private static async Task VerifyRiskRequestsAsync(SataxisDbContext db, Data data)
    {
        var deviation = new AccessDeviation { DeviationNumber = "DEV-IDENTIDAD", PersonId = data.Person.Id,
            AccountId = data.Account.Id, Status = "Open", Description = "Desvío de prueba" };
        var otherDeviation = new AccessDeviation { DeviationNumber = "DEV-OTRA", PersonId = data.Other.Id,
            Status = "Open", Description = "Desvío de otra Identidad" };
        db.AddRange(deviation, otherDeviation);
        await db.SaveChangesAsync();
        var exception = new AccessPolicyException { AccessDeviationId = deviation.Id, Status = "Active",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(7), Justification = "Excepción vigente de prueba" };
        db.Add(exception);
        await db.SaveChangesAsync();
        var withoutRequest = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.DoesNotContain(withoutRequest.PendingOperations,
            operation => operation.EntityType is nameof(AccessDeviation) or nameof(AccessPolicyException));

        var deviationTask = Pending(nameof(AccessDeviation), deviation.Id, ExecutionOperationTypes.Grant);
        var exceptionTask = Pending(nameof(AccessPolicyException), exception.Id, ExecutionOperationTypes.UpdateAttributes);
        var otherTask = Pending(nameof(AccessDeviation), otherDeviation.Id, ExecutionOperationTypes.Grant);
        foreach (var task in new[] { deviationTask, exceptionTask, otherTask }) task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        db.AddRange(deviationTask, exceptionTask, otherTask);
        await db.SaveChangesAsync();
        var response = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.DoesNotContain(response.PendingOperations, task => task.TaskId == deviationTask.PublicId);
        Assert.Equal(deviationTask.PublicId, Assert.Single(Assert.Single(await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<AccessDeviation>(db, nameof(AccessDeviation), [deviation.PublicId])).GovernedOperations).TaskId);
        Assert.DoesNotContain(response.PendingOperations, task => task.TaskId == exceptionTask.PublicId);
        Assert.Contains(Assert.Single(await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<AccessPolicyException>(db, nameof(AccessPolicyException), [exception.PublicId])).PendingOperations, task => task.TaskId == exceptionTask.PublicId);
        Assert.DoesNotContain(response.PendingOperations, task => task.TaskId == otherTask.PublicId);
        await AssertStateQueriesMatchAsync(db, response);
    }

    private static async Task AssertStateQueriesMatchAsync(SataxisDbContext db, PersonResponse response)
    {
        var expected = new GovernedEntityStateDto(response.Id, response.IsDeleted, response.GovernedOperations)
        {
            PendingOperations = response.PendingOperations
        };
        var resolver = new GovernedEntityStateResolver<Person>(db, nameof(Person), nameof(Person));
        var actual = await resolver.GetAsync(response.Id);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));

        var batch = await resolver.GetManyAsync([response.Id, response.Id, Guid.Empty, Guid.NewGuid()]);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(Assert.Single(batch)));
    }

    private static SataxisDbContext MemoryDatabase() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("PersonPendingOperations_" + Guid.NewGuid().ToString("N")).Options);

    private sealed record Data(Person Person, Person Other, Position Position, PersonOrganizationalAssignment Assignment,
        PersonAdditionalLaborRoleAssignment AdditionalRole, PersonAgileRoleAssignment AgileAssignment, Account Account,
        AccountTechnicalConnection Connection, ApplicationConnectorAccountRecipient Recipient);

    private static async Task<Data> SeedAsync(SataxisDbContext db)
    {
        var person = new Person { EmployeeNumber = "100", FirstName = "Ana", LastName = "Prueba", Email = "ana@example.test", EmploymentStatus = "Active" };
        var other = new Person { EmployeeNumber = "200", FirstName = "Juan", LastName = "Prueba", Email = "juan@example.test", EmploymentStatus = "Active" };
        var company = new Company { Code = "COMPANY", Name = "Empresa", LegalName = "Empresa" };
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        var position = new Position { Code = "POSITION", Name = "Analista", Status = "Active" };
        var role = new LaborRole { Code = "ROLE", Name = "Rol adicional", Status = "Active" };
        var agileRole = new AgileRole { Code = "AGILE", Name = "Desarrollo", Status = "Activo" };
        var tribe = new AgileTribe { Code = "TRIBE", Name = "Tribe", Status = "Activo" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación", Status = "Active" };
        db.AddRange(person, other, company, platform, position, role, agileRole, tribe, application);
        await db.SaveChangesAsync();
        var unitType = new OrganizationUnitType { CompanyId = company.Id, Code = "TYPE", Name = "Tipo", Status = "Active" };
        var squad = new AgileSquad { TribeId = tribe.Id, Code = "SQUAD", Name = "Squad", Status = "Activo" };
        var technicalConnection = new TechnicalConnection { TechnicalPlatformId = platform.Id, Code = "CONNECTION", Name = "Conexión", Status = "Active" };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "ana", NormalizedUsername = "ANA", Status = "Active" };
        db.AddRange(unitType, squad, technicalConnection, account);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { CompanyId = company.Id, OrganizationUnitTypeId = unitType.Id, Code = "UNIT", Name = "Unidad", Status = "Active" };
        var connector = new Connector { TechnicalConnectionId = technicalConnection.Id, Code = "CONNECTOR", Name = "Conector", Status = "Active" };
        db.AddRange(unit, connector);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        var connection = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = technicalConnection.Id,
            ExternalAccountId = "ana", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        db.AddRange(pair, connection, applicationConnector);
        await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) };
        var additionalRole = new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = role.Id, Status = "Active" };
        var agileAssignment = new PersonAgileRoleAssignment { PersonId = person.Id, AgileRoleId = agileRole.Id, SquadId = squad.Id,
            SquadName = squad.Name, StructureType = "Squad", Status = "Activo" };
        var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = applicationConnector.Id,
            AccountTechnicalConnectionId = connection.Id, Status = "Active" };
        db.AddRange(assignment, additionalRole, agileAssignment, recipient);
        await db.SaveChangesAsync();
        return new(person, other, position, assignment, additionalRole, agileAssignment, account, connection, recipient);
    }
}
