using Xunit;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class PersonOrganizationalAssignmentLifecycleContractTests
{
    [Fact]
    public void ControllerExposesSemanticOperationsWithoutGenericCrud()
    {
        var source = BackendSourceGroupReader.ReadCrudControllerSources();
        var start = source.IndexOf("public sealed class PersonOrganizationalAssignmentsController", StringComparison.Ordinal);
        var end = source.IndexOf("[Route(\"api/personadditionallaborroleassignments\")]", start, StringComparison.Ordinal);
        var controller = source[start..end];

        Assert.Contains("IPersonOrganizationalAssignmentLifecycleService", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/move\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/close\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/makeprimary\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/cancel\")]", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("CrudController<PersonOrganizationalAssignment>", controller, StringComparison.Ordinal);
    }

    [Fact]
    public void ProfileDoesNotRewriteOrganizationalAssignmentPeriods()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "PersonProfileApplicationService.cs");

        Assert.DoesNotContain("primary.OrganizationUnitPositionId =", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.PersonOrganizationalAssignments.Add", source, StringComparison.Ordinal);
        Assert.Contains("se modifica mediante la operación de movimiento", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MakePrimarySplitsPeriodsWithoutRewritingHistoricalPrimaryFlags()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "PersonOrganizationalAssignmentLifecycleService.cs");

        Assert.Contains("target.ValidTo = request.EffectiveAt", source, StringComparison.Ordinal);
        Assert.Contains("currentPrimary.ValidTo = request.EffectiveAt", source, StringComparison.Ordinal);
        Assert.Contains("PersonOrganizationalAssignmentClosureReasons.PrimaryChange", source, StringComparison.Ordinal);
        Assert.Contains("CreateContinuation(target, request.EffectiveAt, isPrimary: true)", source, StringComparison.Ordinal);
        Assert.Contains("CreateContinuation(currentPrimary, request.EffectiveAt, isPrimary: false)", source, StringComparison.Ordinal);
        Assert.Contains("El cambio afectaría PersonAdditionalLaborRoleAssignment vigentes o futuras", source, StringComparison.Ordinal);
        Assert.DoesNotContain("target.IsPrimary = true", source, StringComparison.Ordinal);
        Assert.DoesNotContain("currentPrimary.IsPrimary = false", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MakePrimaryReturnsStructuredAssignmentPeriodBoundsWhenEffectiveAtIsInvalid()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "PersonOrganizationalAssignmentLifecycleService.cs");

        Assert.Contains("PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD", source, StringComparison.Ordinal);
        Assert.Contains("new PrimaryChangeOutsideAssignmentPeriodError", source, StringComparison.Ordinal);
        Assert.Contains("request.EffectiveAt", source, StringComparison.Ordinal);
        Assert.Contains("target.ValidFrom", source, StringComparison.Ordinal);
        Assert.Contains("target.ValidTo", source, StringComparison.Ordinal);

        var effectiveAt = DateTimeOffset.Parse("2026-09-20T13:27:00Z");
        var validFrom = DateTimeOffset.Parse("2026-09-20T13:27:35.939Z");
        var validTo = DateTimeOffset.Parse("2026-09-21T10:00:00Z");
        var details = new PrimaryChangeOutsideAssignmentPeriodError(
            "PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD",
            "effectiveAt",
            "La fecha elegida está fuera del período de la asignación.",
            effectiveAt,
            validFrom,
            validTo,
            "exclusive");

        var response = UseCaseResponse.BadRequest(details);

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.Same(details, response.Value);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonFrontendUsesEverySemanticLifecycleOperation()
    {
        var repository = Read(
            "frontend", "src", "features", "persons", "api", "identityGovernanceRepository.ts");
        var panel = Read(
            "frontend", "src", "features", "persons", "organization", "components", "PersonOrganizationalAssignmentsSection.tsx");

        Assert.Contains("/${assignmentId}/move", repository, StringComparison.Ordinal);
        Assert.Contains("/${assignmentId}/close", repository, StringComparison.Ordinal);
        Assert.Contains("/${assignmentId}/makeprimary", repository, StringComparison.Ordinal);
        Assert.Contains("/${assignmentId}/cancel", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("removeGovernedPositionAssignment", repository, StringComparison.Ordinal);
        Assert.Contains("normalizedStatus === 'Current'", panel, StringComparison.Ordinal);
        Assert.Contains("normalizedStatus === 'Scheduled'", panel, StringComparison.Ordinal);
        Assert.Contains("label: 'Mover'", panel, StringComparison.Ordinal);
        Assert.Contains("label: 'Hacer principal'", panel, StringComparison.Ordinal);
        Assert.Contains("label: 'Finalizar'", panel, StringComparison.Ordinal);
        Assert.Contains("label: 'Cancelar asignación'", panel, StringComparison.Ordinal);
        Assert.Contains("PersonAssignmentActionModal", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", panel, StringComparison.Ordinal);
    }

    [Fact]
    public void FutureCancellationCancelsPendingReconciliationAndExpirationIsDiscoveredByScheduler()
    {
        var lifecycle = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "PersonOrganizationalAssignmentLifecycleService.cs");
        var scheduler = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "ScheduledExecutionCoordinator.cs");
        var expiration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "PersonOrganizationalAssignmentExpirationService.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing",
            "AccessImpactQueueJobHandler.cs");

        var cancellation = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "AssignmentPlanTaskCancellation.cs");
        Assert.Contains("CancelPlanTransitionsAsync([assignment.Id], null, ct, entirePeriod: true)", lifecycle, StringComparison.Ordinal);
        Assert.Contains("AccessExclusionRules.DiscardAsync(_db, [assignment.Id]", lifecycle, StringComparison.Ordinal);
        Assert.Contains("task.Status = ExecutionQueueStatuses.Cancelled", cancellation, StringComparison.Ordinal);
        Assert.Contains("OperationVariant: PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation", lifecycle, StringComparison.Ordinal);
        Assert.Contains("context.Payload.GetString(\"operationVariant\"", worker, StringComparison.Ordinal);
        Assert.Contains("PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation", worker, StringComparison.Ordinal);
        Assert.Contains("_organizationalAssignmentExpiration.DiscoverDueAsync", scheduler, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.AccessModelReconciliation", expiration, StringComparison.Ordinal);
        Assert.Contains("SATAxis.FormalOrganizationLifecycle", expiration, StringComparison.Ordinal);
    }

    private static string Read(params string[] parts)
    {
        return File.ReadAllText(Path.Combine(new[] { FindRepositoryRoot() }.Concat(parts).ToArray()));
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
