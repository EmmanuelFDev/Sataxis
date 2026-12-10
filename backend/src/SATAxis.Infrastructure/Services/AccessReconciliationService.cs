
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessReconciliationService : IAccessReconciliationService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;

    public AccessReconciliationService(
        SataxisDbContext db,
        IAuditWriter audit
    )
    {
        _db = db;
        _audit = audit;
    }

    public async Task<AccessReconciliationRunSummaryDto> RunAsync(
        RunAccessReconciliationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var matrixId = await PublicEntityIdResolver.ResolveIdAsync<SecurityMatrix>(_db, request.SecurityMatrixId, cancellationToken);
        var versionId = await PublicEntityIdResolver.ResolveIdAsync<SecurityMatrixVersion>(_db, request.SecurityMatrixVersionId, cancellationToken);
        var connectorRunId = await PublicEntityIdResolver.ResolveIdAsync<ConnectorRun>(_db, request.ConnectorRunId, cancellationToken);
        if (request.SecurityMatrixId.HasValue && !matrixId.HasValue)
        {
            throw new InvalidOperationException("No se encontró la Matriz de Seguridad solicitada.");
        }
        if (request.SecurityMatrixVersionId.HasValue && !versionId.HasValue)
        {
            throw new InvalidOperationException("No se encontró la versión de Matriz de Seguridad solicitada.");
        }
        if (request.ConnectorRunId.HasValue && !connectorRunId.HasValue)
        {
            throw new InvalidOperationException("No se encontró la ejecución de Conector solicitada.");
        }

        if (versionId.HasValue)
        {
            var versionMatrixId = await _db.SecurityMatrixVersions.AsNoTracking()
                .Where(x => x.Id == versionId.Value)
                .Select(x => (long?)x.SecurityMatrixId)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("No se encontró la Matriz de Seguridad de la versión solicitada.");
            if (matrixId.HasValue && matrixId.Value != versionMatrixId)
            {
                throw new InvalidOperationException("La versión indicada no pertenece a la Matriz de Seguridad solicitada.");
            }
            matrixId ??= versionMatrixId;
        }

        var run = new AccessReconciliationRun
        {
            RunNumber = OperationalNumberGenerator.CreateUnique("REC"),
            SecurityMatrixId = matrixId,
            SecurityMatrixVersionId = versionId,
            ConnectorRunId = connectorRunId,
            Status = "Running",
            Summary = "Conciliación de accesos iniciada."
        };

        _db.AccessReconciliationRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);
        try
        {
            var engine = new AccessReconciliationEngine(_db);
            await engine.ExecuteAsync(run, matrixId, versionId, connectorRunId, cancellationToken);
            await _audit.WriteAsync(
                "AccessReconciliationRun",
                nameof(AccessReconciliationRun),
                run.PublicId,
                newValues: new
                {
                    run.RunNumber,
                    run.SecurityMatrixVersionId,
                    run.ConnectorRunId,
                    run.TotalComparedAccesses,
                    run.MatchingAccesses,
                    run.NonMatchingAccesses,
                    run.DeviationCount
                },
                cancellationToken: cancellationToken);
            return Summary(run);
        }
        catch (Exception ex)
        {
            run.Status = "Failed";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.Summary = ex.Message.Length <= 900 ? ex.Message : ex.Message[..900];
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    public Task<IReadOnlyList<AccessReconciliationRun>> GetRunsAsync(
        CancellationToken cancellationToken = default
    )
    {
        return _db.AccessReconciliationRuns.AsNoTracking().OrderByDescending(x => x.StartedAt).ToListAsync(cancellationToken).ContinueWith(t => (IReadOnlyList<AccessReconciliationRun>)t.Result, cancellationToken);
    }

    public Task<AccessReconciliationRun?> GetRunAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return _db.AccessReconciliationRuns.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
    }

    public async Task<IReadOnlyList<AccessReconciliationResult>> GetResultsAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        var id = await PublicEntityIdResolver.ResolveIdAsync<AccessReconciliationRun>(_db, runId, cancellationToken);
        return id.HasValue ? await _db.AccessReconciliationResults.AsNoTracking().Where(x => x.AccessReconciliationRunId == id.Value).ToListAsync(cancellationToken) : Array.Empty<AccessReconciliationResult>();
    }

    public Task<IReadOnlyList<AccessReconciliationRunPublicResponse>> GetPublicRunsAsync(
        CancellationToken cancellationToken = default
    )
    {
        return ProjectPublicRuns(_db.AccessReconciliationRuns.AsNoTracking().OrderByDescending(run => run.StartedAt))
            .ToListAsync(cancellationToken)
            .ContinueWith(task => (IReadOnlyList<AccessReconciliationRunPublicResponse>)task.Result, cancellationToken);
    }

    public Task<AccessReconciliationRunPublicResponse?> GetPublicRunAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return ProjectPublicRuns(_db.AccessReconciliationRuns.AsNoTracking().Where(run => run.PublicId == id))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AccessReconciliationResultPublicResponse>> GetPublicResultsAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        var internalRunId = await PublicEntityIdResolver.ResolveIdAsync<AccessReconciliationRun>(_db, runId, cancellationToken);
        if (!internalRunId.HasValue)
        {
            return Array.Empty<AccessReconciliationResultPublicResponse>();
        }

        return await AvailableProductQueries.Apply(_db.AccessReconciliationResults.AsNoTracking())
            .Where(result => result.AccessReconciliationRunId == internalRunId.Value)
            .OrderBy(result => result.Id)
            .Select(result => new AccessReconciliationResultPublicResponse(
                runId,
                result.DetectedTechnicalAccessId.HasValue
                    ? _db.DetectedTechnicalAccesses.Where(entity => entity.Id == result.DetectedTechnicalAccessId.Value).Select(entity => entity.ExternalTechnicalAccessId).FirstOrDefault() ?? string.Empty
                    : string.Empty,
                result.PersonId.HasValue
                    ? _db.Persons.Where(entity => entity.Id == result.PersonId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                    : null,
                result.AccountId.HasValue
                    ? _db.Accounts.Where(entity => entity.Id == result.AccountId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                    : null,
                result.TechnicalPlatformId.HasValue
                    ? _db.TechnicalPlatforms.Where(entity => entity.Id == result.TechnicalPlatformId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                    : null,
                result.BusinessApplicationId.HasValue
                    ? _db.BusinessApplications.Where(entity => entity.Id == result.BusinessApplicationId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                    : null,
                result.TechnicalRoleId.HasValue
                    ? _db.TechnicalRoles.Where(entity => entity.Id == result.TechnicalRoleId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                    : null,
                result.TechnicalPermissionId.HasValue
                    ? _db.TechnicalPermissions.Where(entity => entity.Id == result.TechnicalPermissionId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                    : null,
                result.ResultType,
                result.Severity,
                result.Details,
                result.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<AccessReconciliationRunPublicResponse> ProjectPublicRuns(
        IQueryable<AccessReconciliationRun> query
    )
    {
        return AvailableProductQueries.Apply(query).Select(run => new AccessReconciliationRunPublicResponse(
            run.PublicId,
            run.SecurityMatrixId.HasValue
                ? _db.SecurityMatrices.Where(entity => entity.Id == run.SecurityMatrixId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            run.SecurityMatrixVersionId.HasValue
                ? _db.SecurityMatrixVersions.Where(entity => entity.Id == run.SecurityMatrixVersionId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            run.ConnectorRunId.HasValue
                ? _db.ConnectorRuns.Where(entity => entity.Id == run.ConnectorRunId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            run.RunNumber,
            run.Status,
            run.StartedAt,
            run.FinishedAt,
            run.TotalComparedAccesses,
            run.MatchingAccesses,
            run.NonMatchingAccesses,
            run.DeviationCount,
            run.Summary));
    }

    public Task<IReadOnlyList<AccessDeviation>> GetAccessDeviationsAsync(
        CancellationToken cancellationToken = default
    )
    {
        return _db.AccessDeviations.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken).ContinueWith(t => (IReadOnlyList<AccessDeviation>)t.Result, cancellationToken);
    }

    public Task<AccessDeviation?> GetAccessDeviationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return _db.AccessDeviations.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
    }

    public Task<AccessDeviation?> AssignAccessDeviationAsync(
        Guid id,
        AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeviationCommandAsync(id, AccessDeviationStatuses.InReview, request, assign: true, cancellationToken);
    }

    public Task<AccessDeviation?> MarkFalsePositiveAsync(
        Guid id,
        AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeviationCommandAsync(id, AccessDeviationStatuses.FalsePositive, request, assign: false, cancellationToken);
    }

    public Task<AccessDeviation?> AcceptRiskAsync(
        Guid id,
        AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeviationCommandAsync(id, AccessDeviationStatuses.AcceptedRisk, request, assign: false, cancellationToken);
    }

    private static AccessReconciliationRunSummaryDto Summary(
        AccessReconciliationRun run
    )
    {
        return new(
            run.PublicId,
            run.RunNumber,
            run.Status,
            run.TotalComparedAccesses,
            run.MatchingAccesses,
            run.NonMatchingAccesses,
            run.DeviationCount,
            CalculatePercentage(
                run.MatchingAccesses,
                Math.Max(
                    run.TotalComparedAccesses,
                    1
                )
            ),
            CalculatePercentage(
                run.DeviationCount,
                Math.Max(
                    run.TotalComparedAccesses,
                    1
                )
            )
        );
    }

    private static decimal CalculatePercentage(
        int value,
        int total
    )
    {
        return total <= 0
            ? 0
            : Math.Round(
                (decimal)value * 100m / total,
                2
            );
    }
}
