using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Consulta histórica por una referencia creada por el servidor; nunca ejecuta comandos del recurso.</summary>
internal static class NotificationResourceState
{
    // Una reserva de alta puede aprobarse, pero todavía no admite navegación a su ficha.
    internal static bool CanNavigate(SataxisDbContext db, PublicEntity? resource)
    {
        if (resource is null || resource.IsDeleted) return false;
        const string creationPending = nameof(Person.CreationPending);
        return db.Model.FindEntityType(resource.GetType())?.FindProperty(creationPending) is null
            || !db.Entry(resource).Property<bool>(creationPending).CurrentValue;
    }

    internal static async Task<PublicEntity?> FindAsync(SataxisDbContext db, string resourceType, long? internalId, CancellationToken ct)
        => await FindEntityAsync(db, resourceType, internalId, ct) as PublicEntity;

    internal static Task<PublicEntity?> FindPublicAsync(SataxisDbContext db, string type, Guid id, CancellationToken ct) => type switch
    {
        nameof(ActionGovernancePolicy) => ByPublicIdAsync<ActionGovernancePolicy>(db, id, ct),
        nameof(AccessGovernancePolicy) => ByPublicIdAsync<AccessGovernancePolicy>(db, id, ct),
        nameof(AccessDeviation) => ByPublicIdAsync<AccessDeviation>(db, id, ct),
        nameof(Person) => ByPublicIdAsync<Person>(db, id, ct),
        nameof(Account) => ByPublicIdAsync<Account>(db, id, ct),
        nameof(AgileRole) => ByPublicIdAsync<AgileRole>(db, id, ct),
        nameof(AgileTribe) => ByPublicIdAsync<AgileTribe>(db, id, ct),
        nameof(AgileSquad) => ByPublicIdAsync<AgileSquad>(db, id, ct),
        nameof(AgileChapter) => ByPublicIdAsync<AgileChapter>(db, id, ct),
        nameof(AgileGuild) => ByPublicIdAsync<AgileGuild>(db, id, ct),
        nameof(AgileStructureRoleConfiguration) => ByPublicIdAsync<AgileStructureRoleConfiguration>(db, id, ct),
        nameof(TechnicalRole) => ByPublicIdAsync<TechnicalRole>(db, id, ct),
        nameof(TechnicalPermission) => ByPublicIdAsync<TechnicalPermission>(db, id, ct),
        nameof(TechnicalPlatform) => ByPublicIdAsync<TechnicalPlatform>(db, id, ct),
        nameof(TechnicalConnection) => ByPublicIdAsync<TechnicalConnection>(db, id, ct),
        nameof(Connector) => ByPublicIdAsync<Connector>(db, id, ct),
        nameof(BusinessApplication) => ByPublicIdAsync<BusinessApplication>(db, id, ct),
        nameof(Position) => ByPublicIdAsync<Position>(db, id, ct),
        nameof(LaborRole) => ByPublicIdAsync<LaborRole>(db, id, ct),
        nameof(CostCenter) => ByPublicIdAsync<CostCenter>(db, id, ct),
        nameof(BusinessProcess) => ByPublicIdAsync<BusinessProcess>(db, id, ct),
        nameof(Company) => ByPublicIdAsync<Company>(db, id, ct),
        nameof(OrganizationUnit) => ByPublicIdAsync<OrganizationUnit>(db, id, ct),
        nameof(OrganizationUnitType) => ByPublicIdAsync<OrganizationUnitType>(db, id, ct),
        nameof(SysUser) => ByPublicIdAsync<SysUser>(db, id, ct),
        nameof(SysGroup) => ByPublicIdAsync<SysGroup>(db, id, ct),
        nameof(SysRole) => ByPublicIdAsync<SysRole>(db, id, ct),
        nameof(ReportDefinition) => ByPublicIdAsync<ReportDefinition>(db, id, ct),
        nameof(ScheduledJob) => ByPublicIdAsync<ScheduledJob>(db, id, ct),
        nameof(CertificationCampaign) => ByPublicIdAsync<CertificationCampaign>(db, id, ct),
        nameof(SecurityMatrix) => ByPublicIdAsync<SecurityMatrix>(db, id, ct),
        nameof(MatrixGroup) => ByPublicIdAsync<MatrixGroup>(db, id, ct),
        nameof(MatrixTemplate) => ByPublicIdAsync<MatrixTemplate>(db, id, ct),
        nameof(SoDRule) => ByPublicIdAsync<SoDRule>(db, id, ct),
        nameof(AccessPolicyException) => ByPublicIdAsync<AccessPolicyException>(db, id, ct),
        _ => Task.FromResult<PublicEntity?>(null)
    };

    private static async Task<PublicEntity?> ByPublicIdAsync<T>(SataxisDbContext db, Guid id, CancellationToken ct) where T : PublicEntity
        => await db.Set<T>().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);

    private static async Task<BaseEntity?> FindEntityAsync(SataxisDbContext db, string resourceType, long? internalId, CancellationToken ct)
    {
        if (!internalId.HasValue || internalId <= 0) return null;
        if (resourceType == nameof(ReportRun))
        {
            ct.ThrowIfCancellationRequested();
            // FindAsync cargaría también Content y PdfSnapshotJson, incluso al consultar sólo la disponibilidad.
            var tracked = db.ChangeTracker.Entries<ReportRun>().FirstOrDefault(entry => entry.Entity.Id == internalId.Value);
            return tracked?.Entity ?? await ReportRunMetadataQuery.Select(db.ReportRuns.AsNoTracking())
                .SingleOrDefaultAsync(report => report.Id == internalId.Value, ct);
        }
        // La reserva no es utilizable, pero sigue siendo el recurso de su aprobación.
        if (resourceType == nameof(SATAxis.Domain.Entities.Person))
            return await db.Persons.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == internalId.Value, ct);
        if (resourceType == nameof(SATAxis.Domain.Entities.Company))
            return await db.Companies.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == internalId.Value, ct);
        if (resourceType == nameof(SATAxis.Domain.Entities.Connector))
            return await db.Connectors.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == internalId.Value, ct);
        if (resourceType == nameof(SATAxis.Domain.Entities.TechnicalConnection))
            return await db.TechnicalConnections.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == internalId.Value, ct);
        var type = db.Model.GetEntityTypes().Select(x => x.ClrType)
            .SingleOrDefault(x => x.Name == resourceType && typeof(BaseEntity).IsAssignableFrom(x));
        return type is null ? null : await db.FindAsync(type, [internalId.Value], ct) as BaseEntity;
    }

    internal static async Task<bool> ExistsAsync(SataxisDbContext db, string type, long? internalId, Guid? publicId, CancellationToken ct)
    {
        if (!internalId.HasValue) return true;
        // Algunas relaciones gobernadas tienen identidad interna, sin PublicId propio.
        var resource = await FindEntityAsync(db, type, internalId, ct);
        if (resource is null)
        {
            // La aprobación referencia una reserva aunque el catálogo ordinario todavía la oculte.
            return await (type switch
            {
                nameof(CertificationCampaign) => ReservedResourceExistsAsync<CertificationCampaign>(db, internalId.Value, publicId, ct),
                nameof(SecurityMatrix) => ReservedResourceExistsAsync<SecurityMatrix>(db, internalId.Value, publicId, ct),
                nameof(MatrixGroup) => ReservedResourceExistsAsync<MatrixGroup>(db, internalId.Value, publicId, ct),
                nameof(MatrixTemplate) => ReservedResourceExistsAsync<MatrixTemplate>(db, internalId.Value, publicId, ct),
                nameof(SoDRule) => ReservedResourceExistsAsync<SoDRule>(db, internalId.Value, publicId, ct),
                nameof(SysUser) => ReservedResourceExistsAsync<SysUser>(db, internalId.Value, publicId, ct),
                nameof(SysGroup) => ReservedResourceExistsAsync<SysGroup>(db, internalId.Value, publicId, ct),
                nameof(SysRole) => ReservedResourceExistsAsync<SysRole>(db, internalId.Value, publicId, ct),
                _ => Task.FromResult(false)
            });
        }
        if (resource.IsDeleted
            || publicId.HasValue && (resource is not PublicEntity publicResource || publicId != publicResource.PublicId)) return false;
        var entry = db.Entry(resource);
        if (entry.State is EntityState.Added or EntityState.Modified) return true;
        if (entry.State == EntityState.Deleted) return false;
        if (resource is ReportRun)
        {
            // GetDatabaseValuesAsync volvería a leer el archivo y la fotografía completos.
            return await db.ReportRuns.AsNoTracking().AnyAsync(report => report.Id == resource.Id && !report.IsDeleted
                && (!publicId.HasValue || report.PublicId == publicId.Value), ct);
        }
        var values = await entry.GetDatabaseValuesAsync(ct);
        return values is not null && !values.GetValue<bool>(nameof(PublicEntity.IsDeleted))
            && (!publicId.HasValue || values.GetValue<Guid>(nameof(PublicEntity.PublicId)) == publicId);
    }

    private static Task<bool> ReservedResourceExistsAsync<T>(SataxisDbContext db, long id, Guid? publicId,
        CancellationToken ct) where T : PublicEntity
        => db.Set<T>().IgnoreQueryFilters().AnyAsync(resource => resource.Id == id && !resource.IsDeleted
            && EF.Property<bool>(resource, nameof(Person.CreationPending))
            && (!publicId.HasValue || resource.PublicId == publicId.Value), ct);
}
