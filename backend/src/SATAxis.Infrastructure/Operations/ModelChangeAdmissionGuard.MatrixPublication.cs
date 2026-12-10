using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Matrices;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    // El grupo y el propietario no forman parte de la clave usada al publicar.
    // También hay conflicto si la línea base todavía no tiene ninguna fila.
    private sealed record BaselineKey(string MatrixType, Guid? Platform, Guid? Application, Guid? Unit);

    private static SecurityMatrixPublicationSnapshot Publication(Proposal proposal)
    {
        try
        {
            var snapshot = Read<SecurityMatrixPublicationSnapshot>(proposal.AfterJson);
            if (snapshot.Definition is null || string.IsNullOrWhiteSpace(snapshot.Definition.MatrixType)
                || snapshot.VersionId == Guid.Empty) throw new JsonException();
            return snapshot;
        }
        catch (JsonException)
        {
            throw new ResourceVersionConflictException("La publicación no conserva su versión y alcance. Revise la tarea de Matriz.");
        }
    }

    private static BaselineKey PublicationKey(Proposal proposal)
    {
        var header = Publication(proposal).Definition!;
        return new(header.MatrixType.Trim().ToUpperInvariant(), header.TechnicalPlatformId,
            header.BusinessApplicationId, header.OrganizationUnitId);
    }

    // Las colas anteriores sólo secuenciaban la publicación por Id de Matriz.
    // Dos aprobaciones ya registradas pueden competir incluso sin EntitySequence.
    internal static async Task<ExecutionQueueItem?> EarlierPublicationAsync(SataxisDbContext db,
        ExecutionQueueItem item, CancellationToken ct)
    {
        if (item.EntityType != nameof(SecurityMatrix) || item.OperationType != ExecutionOperationTypes.PublishVersion)
            return null;
        var previous = await db.ExecutionQueueItems.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Id < item.Id && x.EntityType == nameof(SecurityMatrix)
                && x.OperationType == ExecutionOperationTypes.PublishVersion && Pending.Contains(x.Status))
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        BaselineKey? current = null;
        foreach (var prior in previous)
        {
            if (OperationalRecoveryMetadata.IsRecovered(prior.ResultJson, prior.PublicId)) continue;
            if (prior.EntityId is not > 0 || item.EntityId is not > 0 || prior.EntityId == item.EntityId) return prior;
            try
            {
                current ??= PublicationKey(ReadProposal(item));
                if (current == PublicationKey(ReadProposal(prior))) return prior;
            }
            catch (ResourceVersionConflictException)
            {
                // Una fotografía incompleta exige revisión, sin interrumpir el reclamo de otros trabajos.
                return prior;
            }
        }
        return null;
    }

    private static async Task AddPublicationScopesAsync(SataxisDbContext db, Proposal proposal, ScopeSet scopes,
        References references, CancellationToken ct)
    {
        var target = Publication(proposal);
        var header = target.Definition!;
        references.Read<SecurityMatrixVersion>(target.VersionId);
        references.Read<MatrixGroup>(header.MatrixGroupId);
        references.Read<TechnicalPlatform>(header.TechnicalPlatformId);
        references.Read<BusinessApplication>(header.BusinessApplicationId);
        references.Read<OrganizationUnit>(header.OrganizationUnitId);
        references.Read<Person>(header.OwnerPersonId);

        // ApplyPublishVersionAsync sólo cambia las otras filas si pierden la condición
        // de base o pasa a obsoleta su versión vigente. Un borrador ajeno queda libre.
        var affected = db.SecurityMatrices.AsNoTracking().Where(x => x.Id != proposal.EntityId
            && x.MatrixType == header.MatrixType
            && (x.IsBaseline || x.PublishedVersionId.HasValue && x.CurrentVersionId == x.PublishedVersionId
                && x.Status != SecurityMatrixStatuses.Obsolete));
        affected = header.TechnicalPlatformId is Guid platform
            ? affected.Where(x => db.TechnicalPlatforms.Any(p => p.Id == x.TechnicalPlatformId && p.PublicId == platform))
            : affected.Where(x => x.TechnicalPlatformId == null);
        affected = header.BusinessApplicationId is Guid application
            ? affected.Where(x => db.BusinessApplications.Any(a => a.Id == x.BusinessApplicationId && a.PublicId == application))
            : affected.Where(x => x.BusinessApplicationId == null);
        affected = header.OrganizationUnitId is Guid unit
            ? affected.Where(x => db.OrganizationUnits.Any(u => u.Id == x.OrganizationUnitId && u.PublicId == unit))
            : affected.Where(x => x.OrganizationUnitId == null);
        foreach (var id in await affected.Select(x => x.Id).ToArrayAsync(ct))
            scopes.Write(nameof(SecurityMatrix), id);
    }
}
