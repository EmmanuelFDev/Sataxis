using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessReconciliationRuntimeContractTests
{
    [Fact]
    public void RemediationNumbersAreUniqueUnderConcurrency()
    {
        var numbers = Enumerable.Range(0, 2_000)
            .AsParallel()
            .Select(_ => OperationalNumberGenerator.CreateUnique("REM"))
            .ToArray();

        Assert.Equal(numbers.Length, numbers.Distinct(StringComparer.Ordinal).Count());
        Assert.All(numbers, number => Assert.StartsWith("REM-", number, StringComparison.Ordinal));
    }

    [Fact]
    public void DeterministicRemediationNumbersAreStablePerIdempotencyKey()
    {
        var first = OperationalNumberGenerator.CreateDeterministic("REM", "job-9:person-21:grant-role-3");
        var retry = OperationalNumberGenerator.CreateDeterministic("REM", "job-9:person-21:grant-role-3");
        var anotherOperation = OperationalNumberGenerator.CreateDeterministic("REM", "job-9:person-21:revoke-role-3");

        Assert.Equal(first, retry);
        Assert.NotEqual(first, anotherOperation);
    }

    [Fact]
    public void ReconciliationRetryUsesStableIdentityAndDoesNotCountTasks()
    {
        var worker = Read("backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var certification = Read("backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs");

        Assert.Contains("$\"{context.Item.PublicId:N}:{personId}\"", worker, StringComparison.Ordinal);
        Assert.Contains("InternalParentExecutionQueueItemId: context.Item.Id", worker, StringComparison.Ordinal);
        Assert.Contains("IdempotencyKey: operation.IdempotencyKey", worker, StringComparison.Ordinal);
        Assert.Contains("InternalOriginExecutionQueueItemId: originExecutionQueueItemId", worker, StringComparison.Ordinal);
        Assert.Contains(
            "OperationalNumberGenerator.CreateDeterministic(\"REM\", operationKey)",
            service,
            StringComparison.Ordinal);
        Assert.Contains("task.Status.Equals(AccessRemediationStatuses.Verified", service, StringComparison.Ordinal);
        Assert.DoesNotContain("AccessRemediationTasks.IgnoreQueryFilters().CountAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("AccessRemediationTasks.IgnoreQueryFilters().CountAsync", certification, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeLoadsProtectedTechnicalConnectionParameterAndKeepsStableQueryOrdering()
    {
        var accessImpact = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var laborRoleModel = Read("backend", "src", "SATAxis.Infrastructure", "Services", "LaborRoleModelService.cs");

        Assert.Contains("_db.TechnicalConnectionParameters", accessImpact, StringComparison.Ordinal);
        Assert.Contains("_secrets.Unprotect(row.Value)", accessImpact, StringComparison.Ordinal);
        Assert.Contains("sqlConnectTimeoutSeconds", accessImpact, StringComparison.Ordinal);
        Assert.DoesNotContain(".OrderBy(x => x.Id)\n            .Select(x => x.TechnicalRoleId)\n            .Distinct()", laborRoleModel, StringComparison.Ordinal);
        Assert.Contains("technicalRoleRequirements.Select(x => x.TechnicalRoleId).Distinct().OrderBy(x => x).ToArray()", laborRoleModel, StringComparison.Ordinal);
        Assert.Contains("technicalPermissionRequirements.Select(x => x.TechnicalPermissionId).Distinct().OrderBy(x => x).ToArray()", laborRoleModel, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpiredPermissionRemainsObservedUntilVerifiedRevocation()
    {
        var calculation = Read("backend", "src", "SATAxis.Infrastructure", "Services", "EffectiveAccessCalculationService.cs");
        var synchronization = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "ApplicationConnectorAccountRecipientAccessService.cs");
        var execution = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");

        Assert.Contains("ObservedPermissionAssignment", calculation, StringComparison.Ordinal);
        Assert.Contains("assignment.ObservedState == TechnicalAccessAssignmentStates.Present", calculation, StringComparison.Ordinal);
        Assert.Contains("x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification", calculation, StringComparison.Ordinal);
        Assert.Contains("(!x.ValidUntil.HasValue || x.ValidUntil > effectiveAt)", calculation, StringComparison.Ordinal);
        Assert.Contains("assignment.ObservedState == TechnicalAccessAssignmentStates.Present", synchronization, StringComparison.Ordinal);
        Assert.Contains("var observedPermissionIds = observedPermissionAssignments.Select(x => x.TechnicalPermissionId).Distinct().ToHashSet();", synchronization, StringComparison.Ordinal);
        Assert.Contains("RecordVerifiedPermissionStateAsync", execution, StringComparison.Ordinal);
        Assert.Contains("EvaluatePermissionRevocationAsync", execution, StringComparison.Ordinal);
        Assert.Contains("IsPermissionExpectedForAccountAsync", execution, StringComparison.Ordinal);
        Assert.Contains("La revocación fue cancelada porque el Permiso Técnico todavía tiene una fuente vigente", execution, StringComparison.Ordinal);
        Assert.DoesNotContain("IsPolicySource", calculation, StringComparison.Ordinal);
    }

    [Fact]
    public void PermissionExpirationUsesGovernedReconciliation()
    {
        var expiration = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccountTechnicalPermissionAssignmentExpirationService.cs");
        var assignmentState = Read("backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessAssignmentStateService.cs");
        var scheduler = Read("backend", "src", "SATAxis.Infrastructure", "Services", "ScheduledExecutionCoordinator.cs");
        var dependencyInjection = Read("backend", "src", "SATAxis.Infrastructure", "DependencyInjection.cs");

        Assert.Contains("ExpireDueJustificationsAsync", expiration, StringComparison.Ordinal);
        Assert.Contains("source.ValidUntil <= now", assignmentState, StringComparison.Ordinal);
        Assert.Contains("source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification", assignmentState, StringComparison.Ordinal);
        Assert.Contains("SynchronizePolicyAccountsByInternalIdAsync", expiration, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecutionQueueItems.Add", expiration, StringComparison.Ordinal);
        Assert.DoesNotContain("UpdateActualPermissionAssignmentAsync", expiration, StringComparison.Ordinal);
        Assert.Contains("_technicalPermissionExpiration.DiscoverDueAsync", scheduler, StringComparison.Ordinal);
        Assert.Contains("AddScoped<AccountTechnicalPermissionAssignmentExpirationService>()", dependencyInjection, StringComparison.Ordinal);
    }

    [Fact]
    public void QueueRegistrationDoesNotReplayEntitiesWithGeneratedIdentitiesInsideSqlRetry()
    {
        var registration = Read("backend", "src", "SATAxis.Infrastructure", "Persistence", "ExecutionQueueModelRegistration.cs");
        const string nonReplayableTransaction =
            "}, cancellationToken, IsolationLevel.Serializable, retryOperation: false);";

        Assert.Equal(2, registration.Split(nonReplayableTransaction, StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain(
            "}, cancellationToken, IsolationLevel.Serializable);",
            registration,
            StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonAndWorkerShowRealPermissionOperationStatus()
    {
        var workspace = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "ApplicationConnectorAccountRecipientAccessService.cs");
        var accountDrawer = Read("frontend", "src", "features", "accounts", "components", "AccountDetailDrawer.tsx");
        var accountView = Read("frontend", "src", "features", "accounts", "components", "AccountDetailView.tsx");
        var accountGroups = Read("frontend", "src", "features", "accounts", "components", "AccountAssociationGroups.tsx");
        var accountApplication = Read("frontend", "src", "features", "accounts", "components", "AccountApplicationAccordionItem.tsx");
        var personStatus = Read("frontend", "src", "features", "persons", "accounts", "domain", "personAccountRecipientTypes.ts");
        var workerTable = Read("frontend", "src", "features", "worker-operations", "components", "queue", "workerQueueColumns.tsx");
        var workerDrawer = Read("frontend", "src", "features", "worker-operations", "components", "detail", "WorkerOperationResultTab.tsx");

        Assert.Contains("ApplicationConnectorAccountRecipientRemediationTaskItem", workspace, StringComparison.Ordinal);
        Assert.Contains("assignment.ObservedState == TechnicalAccessAssignmentStates.Present", workspace, StringComparison.Ordinal);
        Assert.Contains("<AccountDetailView", accountDrawer, StringComparison.Ordinal);
        Assert.Contains("<AccountAssociationGroups", accountView, StringComparison.Ordinal);
        Assert.Contains("<AccountApplicationAccordionItem", accountGroups, StringComparison.Ordinal);
        Assert.Contains("Operaciones gobernadas", accountApplication, StringComparison.Ordinal);
        Assert.Contains("formatRemediationStatus(task.status)", accountApplication, StringComparison.Ordinal);
        Assert.Contains("VerificationPending: 'Pendiente de verificación'", personStatus, StringComparison.Ordinal);
        Assert.Contains("translateStatus(result.status)", workerTable, StringComparison.Ordinal);
        Assert.Contains("PolicyReconciliationResult value={item.resultJson}", workerDrawer, StringComparison.Ordinal);
    }

    private static string Read(params string[] parts)
    {
        return File.ReadAllText(Path.Combine(new[] { FindRepositoryRoot() }.Concat(parts).ToArray())).ReplaceLineEndings("\n");
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
