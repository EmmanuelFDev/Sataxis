using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    // Cada contrato declara sus referencias. Se resuelven por conjunto y tipo,
    // nunca por reflexión, etiquetas ni nombres de propiedades inferidos.
    private sealed class References
    {
        private readonly Dictionary<string, Dictionary<Guid, bool>> _ids = [];
        private LegacyScopeReadContext? _legacy;
        internal void Read<T>(Guid? id) where T : PublicEntity { if (id is Guid value) Read(typeof(T).Name, value); }
        internal void Read<T>(IEnumerable<Guid> ids) where T : PublicEntity { foreach (var id in ids) Read<T>(id); }
        internal void Write<T>(IEnumerable<Guid> ids) where T : PublicEntity { foreach (var id in ids) Add(typeof(T).Name, id, true); }
        internal void Read(string type, Guid id) => Add(type, id, false);
        internal void Add(ModelChangeAdmissionReference reference) => Add(reference.EntityType, reference.PublicId, reference.Writes);
        private void Add(string type, Guid id, bool write)
        {
            if (id == Guid.Empty) return;
            if (!_ids.TryGetValue(type, out var values)) _ids[type] = values = [];
            values[id] = values.GetValueOrDefault(id) || write;
        }
        internal async Task ResolveAsync(SataxisDbContext db, ScopeSet scopes, CancellationToken ct, LegacyScopeReadContext? legacy = null)
        {
            _legacy = legacy;
            foreach (var (type, values) in _ids)
            {
                switch (type)
                {
                    case nameof(Person): await ResolveAsync<Person>(db, scopes, values, ct); break;
                    case nameof(Company): await ResolveAsync<Company>(db, scopes, values, ct); break;
                    case nameof(BusinessProcess): await ResolveAsync<BusinessProcess>(db, scopes, values, ct); break;
                    case nameof(CostCenter): await ResolveAsync<CostCenter>(db, scopes, values, ct); break;
                    case nameof(OrganizationUnitType): await ResolveAsync<OrganizationUnitType>(db, scopes, values, ct); break;
                    case nameof(OrganizationUnit): await ResolveAsync<OrganizationUnit>(db, scopes, values, ct); break;
                    case nameof(Position): await ResolveAsync<Position>(db, scopes, values, ct); break;
                    case nameof(LaborRole): await ResolveAsync<LaborRole>(db, scopes, values, ct); break;
                    case nameof(OrganizationUnitPosition): await ResolveAsync<OrganizationUnitPosition>(db, scopes, values, ct); break;
                    case nameof(PositionLaborRole): await ResolveAsync<PositionLaborRole>(db, scopes, values, ct); break;
                    case nameof(PersonOrganizationalAssignment): await ResolveAsync<PersonOrganizationalAssignment>(db, scopes, values, ct); break;
                    case nameof(PersonAdditionalLaborRoleAssignment): await ResolveAsync<PersonAdditionalLaborRoleAssignment>(db, scopes, values, ct); break;
                    case nameof(PersonAgileRoleAssignment): await ResolveAsync<PersonAgileRoleAssignment>(db, scopes, values, ct); break;
                    case nameof(AgileTribe): await ResolveAsync<AgileTribe>(db, scopes, values, ct); break;
                    case nameof(AgileSquad): await ResolveAsync<AgileSquad>(db, scopes, values, ct); break;
                    case nameof(AgileChapter): await ResolveAsync<AgileChapter>(db, scopes, values, ct); break;
                    case nameof(AgileGuild): await ResolveAsync<AgileGuild>(db, scopes, values, ct); break;
                    case nameof(AgileRole): await ResolveAsync<AgileRole>(db, scopes, values, ct); break;
                    case nameof(AgileStructureRoleConfiguration): await ResolveAsync<AgileStructureRoleConfiguration>(db, scopes, values, ct); break;
                    case nameof(TechnicalPlatform): await ResolveAsync<TechnicalPlatform>(db, scopes, values, ct); break;
                    case nameof(TechnicalConnection): await ResolveAsync<TechnicalConnection>(db, scopes, values, ct); break;
                    case nameof(Connector): await ResolveAsync<Connector>(db, scopes, values, ct); break;
                    case nameof(BusinessApplication): await ResolveAsync<BusinessApplication>(db, scopes, values, ct); break;
                    case nameof(TechnicalRole): await ResolveAsync<TechnicalRole>(db, scopes, values, ct); break;
                    case nameof(TechnicalPermission): await ResolveAsync<TechnicalPermission>(db, scopes, values, ct); break;
                    case nameof(TechnicalAccessResource): await ResolveAsync<TechnicalAccessResource>(db, scopes, values, ct); break;
                    case nameof(Account): await ResolveAsync<Account>(db, scopes, values, ct); break;
                    case nameof(SysUser): await ResolveAsync<SysUser>(db, scopes, values, ct); break;
                    case nameof(SysGroup): await ResolveAsync<SysGroup>(db, scopes, values, ct); break;
                    case nameof(SysRole): await ResolveAsync<SysRole>(db, scopes, values, ct); break;
                    case nameof(MatrixGroup): await ResolveAsync<MatrixGroup>(db, scopes, values, ct); break;
                    case nameof(MatrixTemplate): await ResolveAsync<MatrixTemplate>(db, scopes, values, ct); break;
                    case nameof(SecurityMatrix): await ResolveAsync<SecurityMatrix>(db, scopes, values, ct); break;
                    case nameof(SecurityMatrixVersion): await ResolveAsync<SecurityMatrixVersion>(db, scopes, values, ct); break;
                    case nameof(ReportDefinition): await ResolveAsync<ReportDefinition>(db, scopes, values, ct); break;
                    default: throw new SATAxis.Application.Common.ResourceVersionConflictException("La propuesta contiene un tipo de dependencia no admitido para registrar el cambio.");
                }
            }
        }
        private async Task ResolveAsync<T>(SataxisDbContext db, ScopeSet scopes, Dictionary<Guid, bool> values, CancellationToken ct) where T : PublicEntity
        {
            var ids = values.Keys.ToArray();
            var rows = _legacy is null
                ? await db.Set<T>().AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId))
                    .Select(x => new ReferenceRow(x.Id, x.PublicId)).ToArrayAsync(ct)
                : (await _legacy.PublicRowsAsync<T>(db, ct)).Where(x => values.ContainsKey(x.PublicId)).ToArray();
            if (_legacy is null && rows.Length != ids.Length) throw new SATAxis.Application.Common.ResourceVersionConflictException(
                "Una referencia de la propuesta ya no está disponible. Revise sus datos antes de guardar.");
            foreach (var row in rows)
                if (values[row.PublicId]) scopes.Write(typeof(T).Name, row.Id); else scopes.Read(typeof(T).Name, row.Id);
        }
    }
    private sealed record ReferenceRow(long Id, Guid PublicId);
}
