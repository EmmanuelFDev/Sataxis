using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    // Vista efímera de la intersección buscada. Nunca se persiste como evidencia.
    // Cada familia y cada tipo público se leen por conjunto, no por propuesta.
    private sealed class LegacyScopeReadContext(IReadOnlyList<ModelChangeAdmissionScope> requested)
    {
        private readonly Dictionary<(string Type, long Id), ScopeSet> _owners = [];
        private readonly Dictionary<long, ScopeSet> _connectionAccounts = [];
        private readonly Dictionary<long, long[]> _linkedUsers = [];
        private readonly Dictionary<string, ReferenceRow[]> _publicRows = [];
        private ConnectorConnectionReference[]? _connectorConnections;

        private ScopeSet Owner(string type, long id)
        {
            if (!_owners.TryGetValue((type, id), out var scope)) _owners[(type, id)] = scope = new();
            return scope;
        }
        internal void AddOwnership(ScopeSet scope, string type, long id)
        { if (_owners.TryGetValue((type, id), out var owner)) scope.Merge(owner.All); }
        internal void AddLinkedUsers(ScopeSet scope, long personId)
        { foreach (var id in _linkedUsers.GetValueOrDefault(personId) ?? []) scope.Write(nameof(SysUser), id); }
        internal void AddConnectionAccounts(ScopeSet scope, long id)
        { if (_connectionAccounts.TryGetValue(id, out var accounts)) scope.Merge(accounts.All); }

        internal async Task<ReferenceRow[]> PublicRowsAsync<T>(SataxisDbContext db, CancellationToken ct) where T : PublicEntity
        {
            var type = typeof(T).Name;
            if (_publicRows.TryGetValue(type, out var saved)) return saved;
            var ids = requested.Where(x => x.EntityType == type
                    || type == nameof(BusinessApplication) && x.EntityType == ApplicationContentsType
                    || type == nameof(TechnicalConnection) && (x.EntityType is ConnectionPlatformType or DirectorySelectionType))
                .Select(x => x.EntityId).Distinct().ToArray();
            return _publicRows[type] = ids.Length == 0 ? [] : await db.Set<T>().IgnoreQueryFilters().AsNoTracking()
                .Where(x => ids.Contains(x.Id)).Select(x => new ReferenceRow(x.Id, x.PublicId)).ToArrayAsync(ct);
        }

        internal async Task<ConnectorConnectionReference[]> ConnectorConnectionsAsync(SataxisDbContext db, CancellationToken ct)
        {
            if (_connectorConnections is not null) return _connectorConnections;
            var ids = requested.Where(x => x.EntityType is nameof(TechnicalConnection) or ConnectionPlatformType)
                .Select(x => x.EntityId).Distinct().ToArray();
            return _connectorConnections = ids.Length == 0 ? [] : await db.Connectors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => ids.Contains(x.TechnicalConnectionId))
                .Select(x => new ConnectorConnectionReference(x.PublicId, x.TechnicalConnectionId)).ToArrayAsync(ct);
        }

        internal static async Task<LegacyScopeReadContext> CreateAsync(SataxisDbContext db, Proposal[] proposals,
            IReadOnlyList<ModelChangeAdmissionScope> requested, CancellationToken ct)
        {
            var context = new LegacyScopeReadContext(requested);
            try { await context.LoadOwnershipAsync(db, proposals, requested, ct); }
            catch (JsonException) { throw new ResourceVersionConflictException("Una propuesta no conserva una definición de alcance válida. Revise su tarea."); }
            return context;
        }

        private async Task LoadOwnershipAsync(SataxisDbContext db, Proposal[] proposals,
            IReadOnlyList<ModelChangeAdmissionScope> requested, CancellationToken ct)
        {
            long[] Ids(string type) => proposals.Where(x => x.EntityType == type && x.EntityId > 0).Select(x => x.EntityId).Distinct().ToArray();
            bool Needs(string type) => requested.Any(x => x.EntityType == type);
            var pairIds = Ids(nameof(OrganizationUnitPosition)).ToHashSet();
            var organizational = Ids(nameof(PersonOrganizationalAssignment));
            var assignmentPairs = new List<(long Assignment, long Pair)>();
            if (organizational.Length > 0)
                foreach (var row in await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => organizational.Contains(x.Id)).Select(x => new { x.Id, x.PersonId, x.OrganizationUnitPositionId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(PersonOrganizationalAssignment), row.Id);
                    owner.Write(nameof(Person), row.PersonId); owner.Read(nameof(OrganizationUnitPosition), row.OrganizationUnitPositionId);
                    pairIds.Add(row.OrganizationUnitPositionId); assignmentPairs.Add((row.Id, row.OrganizationUnitPositionId));
                }
            foreach (var movement in proposals.Where(x => x.EntityType == nameof(PersonOrganizationalAssignment) && x.OperationType == ExecutionOperationTypes.Move))
                pairIds.Add(Read<MovementSelection>(movement.ModelDefinitionJson).TargetOrganizationUnitPositionId);
            var pairs = pairIds.Where(x => x > 0).ToArray();
            if (pairs.Length > 0)
                foreach (var row in await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().Where(x => pairs.Contains(x.Id))
                    .Select(x => new { x.Id, x.OrganizationUnitId, x.PositionId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(OrganizationUnitPosition), row.Id);
                    owner.Read(nameof(OrganizationUnit), row.OrganizationUnitId); owner.Read(nameof(Position), row.PositionId);
                }
            foreach (var (assignment, pair) in assignmentPairs)
                AddOwnership(Owner(nameof(PersonOrganizationalAssignment), assignment), nameof(OrganizationUnitPosition), pair);

            var additional = Ids(nameof(PersonAdditionalLaborRoleAssignment));
            if (additional.Length > 0)
                foreach (var row in await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AsNoTracking().Where(x => additional.Contains(x.Id))
                    .Select(x => new { x.Id, x.PersonId, x.LaborRoleId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(PersonAdditionalLaborRoleAssignment), row.Id);
                    owner.Write(nameof(Person), row.PersonId); owner.Read(nameof(LaborRole), row.LaborRoleId);
                }
            var accounts = Ids(nameof(Account));
            if (accounts.Length > 0)
                foreach (var row in await db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(x => accounts.Contains(x.Id))
                    .Select(x => new { x.Id, x.PersonId }).ToArrayAsync(ct))
                    if (row.PersonId.HasValue) Owner(nameof(Account), row.Id).Write(nameof(Person), row.PersonId.Value);

            var agileIds = Ids(nameof(PersonAgileRoleAssignment));
            if (agileIds.Length > 0)
            {
                var assignments = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking().Where(x => agileIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.PersonId, x.AgileRoleId, x.StructureType, StructureId = x.TribeId ?? x.SquadId ?? x.ChapterId ?? x.GuildId ?? 0 }).ToArrayAsync(ct);
                var roles = assignments.Select(x => x.AgileRoleId).Distinct().ToArray();
                var structures = assignments.Select(x => x.StructureId).Distinct().ToArray();
                var configurations = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => !x.IsDeleted && roles.Contains(x.AgileRoleId) && structures.Contains(x.StructureId))
                    .Select(x => new { x.Id, x.AgileRoleId, x.StructureType, x.StructureId }).ToArrayAsync(ct);
                foreach (var row in assignments)
                {
                    var owner = Owner(nameof(PersonAgileRoleAssignment), row.Id);
                    owner.Write(nameof(Person), row.PersonId); owner.Read(nameof(AgileRole), row.AgileRoleId);
                    owner.Read("Agile" + row.StructureType, row.StructureId);
                    foreach (var configuration in configurations.Where(x => x.AgileRoleId == row.AgileRoleId && x.StructureType == row.StructureType && x.StructureId == row.StructureId))
                        owner.Read(nameof(AgileStructureRoleConfiguration), configuration.Id);
                }
            }
            var configurationIds = Ids(nameof(AgileStructureRoleConfiguration));
            if (configurationIds.Length > 0)
                foreach (var row in await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking().Where(x => configurationIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.AgileRoleId, x.StructureType, x.StructureId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(AgileStructureRoleConfiguration), row.Id);
                    owner.Read(nameof(AgileRole), row.AgileRoleId); owner.Read("Agile" + row.StructureType, row.StructureId);
                }
            var general = Ids(nameof(PositionLaborRole));
            if (general.Length > 0)
                foreach (var row in await db.PositionLaborRoles.IgnoreQueryFilters().AsNoTracking().Where(x => general.Contains(x.Id))
                    .Select(x => new { x.Id, x.PositionId, x.LaborRoleId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(PositionLaborRole), row.Id);
                    owner.Write(nameof(Position), row.PositionId); owner.Read(nameof(LaborRole), row.LaborRoleId);
                }
            var contextual = Ids(nameof(OrganizationUnitPositionLaborRole));
            if (contextual.Length > 0)
                foreach (var row in await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AsNoTracking().Where(x => contextual.Contains(x.Id))
                    .Select(x => new { x.Id, x.OrganizationUnitPositionId, x.LaborRoleId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(OrganizationUnitPositionLaborRole), row.Id);
                    owner.Write(nameof(OrganizationUnitPosition), row.OrganizationUnitPositionId); owner.Read(nameof(LaborRole), row.LaborRoleId);
                }
            var links = Ids(nameof(BusinessApplicationConnector));
            if (links.Length > 0)
                foreach (var row in await db.BusinessApplicationConnectors.IgnoreQueryFilters().AsNoTracking().Where(x => links.Contains(x.Id))
                    .Select(x => new { x.Id, x.BusinessApplicationId, x.ConnectorId }).ToArrayAsync(ct))
                {
                    var owner = Owner(nameof(BusinessApplicationConnector), row.Id);
                    owner.Write(nameof(BusinessApplication), row.BusinessApplicationId); owner.Read(nameof(Connector), row.ConnectorId);
                }
            var identities = Ids(nameof(AccountTechnicalConnection));
            if (identities.Length > 0)
                foreach (var row in await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking().Where(x => identities.Contains(x.Id))
                    .Select(x => new { x.Id, x.AccountId }).ToArrayAsync(ct)) Owner(nameof(AccountTechnicalConnection), row.Id).Write(nameof(Account), row.AccountId);
            var templates = Ids(nameof(MatrixTemplate));
            if (templates.Length > 0)
                foreach (var row in await db.MatrixTemplateFields.IgnoreQueryFilters().AsNoTracking().Where(x => templates.Contains(x.MatrixTemplateId))
                    .Select(x => new { x.Id, x.MatrixTemplateId }).ToArrayAsync(ct)) Owner(nameof(MatrixTemplate), row.MatrixTemplateId).Write(nameof(MatrixTemplateField), row.Id);
            var matrices = proposals.Where(x => x.EntityType == nameof(SecurityMatrix) && x.ModelDefinitionJson is not null).Select(x => x.EntityId).Distinct().ToArray();
            if (matrices.Length > 0 && Needs(nameof(MatrixGroup)))
                foreach (var row in await db.SecurityMatrices.IgnoreQueryFilters().AsNoTracking().Where(x => matrices.Contains(x.Id))
                    .Select(x => new { x.Id, x.MatrixGroupId }).ToArrayAsync(ct)) Owner(nameof(SecurityMatrix), row.Id).Read(nameof(MatrixGroup), row.MatrixGroupId);

            var people = Ids(nameof(Person));
            if (people.Length > 0 && Needs(nameof(SysUser)))
            {
                var users = await db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && x.PersonId.HasValue && people.Contains(x.PersonId.Value))
                    .Select(x => new { x.Id, x.PersonId }).ToArrayAsync(ct);
                foreach (var group in users.GroupBy(x => x.PersonId!.Value)) _linkedUsers[group.Key] = group.Select(x => x.Id).ToArray();
            }
            var connections = proposals.Where(x => x.EntityType == nameof(TechnicalConnection)
                && x.OperationVariant == TechnicalConnectionConsoleApplicationService.ModelOperationVariant && x.OperationType != ExecutionOperationTypes.Create
                && Read<ConnectionSelection>(x.BeforeJson).TechnicalPlatformId != Read<ConnectionSelection>(x.AfterJson).TechnicalPlatformId)
                .Select(x => x.EntityId).Distinct().ToArray();
            if (connections.Length > 0 && (Needs(nameof(Account)) || Needs(nameof(Person))))
                foreach (var row in await (from binding in db.AccountTechnicalConnections.IgnoreQueryFilters()
                    join account in db.Accounts.IgnoreQueryFilters() on binding.AccountId equals account.Id
                    where !binding.IsDeleted && !account.IsDeleted && connections.Contains(binding.TechnicalConnectionId)
                    select new { binding.TechnicalConnectionId, account.Id, account.PersonId }).Distinct().ToArrayAsync(ct))
                {
                    if (!_connectionAccounts.TryGetValue(row.TechnicalConnectionId, out var scope)) _connectionAccounts[row.TechnicalConnectionId] = scope = new();
                    scope.Write(nameof(Account), row.Id); if (row.PersonId.HasValue) scope.Write(nameof(Person), row.PersonId.Value);
                }
            if (Needs(ApplicationContentsType))
            {
                var roles = proposals.Where(x => x.EntityType == nameof(TechnicalRole) && x.OperationType == ExecutionOperationTypes.Delete).Select(x => x.EntityId).ToArray();
                if (roles.Length > 0)
                    foreach (var row in await db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking().Where(x => roles.Contains(x.Id))
                        .Select(x => new { x.Id, x.BusinessApplicationId }).ToArrayAsync(ct))
                        if (row.BusinessApplicationId.HasValue) Owner(nameof(TechnicalRole), row.Id).Write(ApplicationContentsType, row.BusinessApplicationId.Value);
                var permissions = proposals.Where(x => x.EntityType == nameof(TechnicalPermission) && x.OperationType == ExecutionOperationTypes.Delete).Select(x => x.EntityId).ToArray();
                if (permissions.Length > 0)
                    foreach (var row in await db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking().Where(x => permissions.Contains(x.Id))
                        .Select(x => new { x.Id, x.BusinessApplicationId }).ToArrayAsync(ct))
                        Owner(nameof(TechnicalPermission), row.Id).Write(ApplicationContentsType, row.BusinessApplicationId);
            }
        }
    }
}
