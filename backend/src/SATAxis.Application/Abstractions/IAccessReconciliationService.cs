using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IAccessReconciliationService
{
    Task<AccessReconciliationRunSummaryDto> RunAsync(
        RunAccessReconciliationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessReconciliationRun>> GetRunsAsync(
        CancellationToken cancellationToken = default
    );
    Task<AccessReconciliationRun?> GetRunAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessReconciliationResult>> GetResultsAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessReconciliationRunPublicResponse>> GetPublicRunsAsync(
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<AccessReconciliationRunPublicResponse?> GetPublicRunAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<IReadOnlyList<AccessReconciliationResultPublicResponse>> GetPublicResultsAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<IReadOnlyList<AccessDeviation>> GetAccessDeviationsAsync(
        CancellationToken cancellationToken = default
    );
    Task<AccessDeviation?> GetAccessDeviationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<AccessDeviation?> AssignAccessDeviationAsync(
        Guid id,
        AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessDeviation?> MarkFalsePositiveAsync(
        Guid id,
        AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessDeviation?> AcceptRiskAsync(
        Guid id,
        AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default
    );

}
