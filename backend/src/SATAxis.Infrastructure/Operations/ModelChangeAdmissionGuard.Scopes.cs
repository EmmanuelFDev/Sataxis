using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    private static T Read<T>(string? json) => JsonSerializer.Deserialize<T>(
        string.IsNullOrWhiteSpace(json) || json == "null" ? "{}" : json, Json)
        ?? throw new JsonException("La propuesta no conserva su definición de alcance.");

    private static async Task<IReadOnlyList<ModelChangeAdmissionScope>> ScopesAsync(SataxisDbContext db, Proposal proposal, CancellationToken ct,
        LegacyScopeReadContext? legacy = null)
    {
        var scope = new ScopeSet();
        var references = new References();
        var technicalProfileOnly = proposal.EntityType == nameof(BusinessApplication)
            && proposal.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
            && proposal.OperationVariant == BusinessApplicationManagementService.ModelVariant
            && proposal.ModelDefinitionJson is { } metadata
            && BusinessApplicationManagementService.ReadsApplicationForLocalTechnicalEdit(metadata);
        if (proposal.OperationType is "RunManually" or "SynchronizeAccess" || technicalProfileOnly)
            scope.Read(proposal.EntityType, proposal.EntityId);
        else scope.Write(proposal.EntityType, proposal.EntityId);
        var templateLabels = legacy is null && proposal.SupportsDelta && proposal.EntityType == nameof(MatrixTemplate)
            && proposal.OperationType == ExecutionOperationTypes.UpdateAttributes && proposal.OperationVariant == "CatalogDefinition"
            && ModelFieldDelta.TemplateLabelsOnly(proposal.UpdateIntent);
        // Notas de Cuenta no reemplaza la selección, los accesos ni la ficha del titular.
        // Conservar la lectura del titular para su baja, traslado o cambio de identidad.
        if (legacy is null && IsAccountNote(proposal))
        {
            var holder = await db.Accounts.IgnoreQueryFilters().Where(x => x.Id == proposal.EntityId)
                .Select(x => x.PersonId).SingleOrDefaultAsync(ct);
            if (holder.HasValue) scope.Read(nameof(Person), holder.Value);
        }
        else if (!templateLabels)
            await AddOwnershipAsync(db, scope, proposal.EntityType, proposal.EntityId, ct, legacy);
        if (proposal.OperationType == ExecutionOperationTypes.Delete
            && (proposal.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)) && legacy is null)
        {
            var application = proposal.EntityType == nameof(TechnicalRole)
                ? await db.TechnicalRoles.IgnoreQueryFilters().Where(x => x.Id == proposal.EntityId).Select(x => x.BusinessApplicationId).SingleOrDefaultAsync(ct)
                : await db.TechnicalPermissions.IgnoreQueryFilters().Where(x => x.Id == proposal.EntityId).Select(x => x.BusinessApplicationId).SingleOrDefaultAsync(ct);
            if (application.HasValue) scope.Write(ApplicationContentsType, application.Value);
        }
        if (proposal.EntityType is nameof(Person) or nameof(PersonOrganizationalAssignment)
            or nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment) or nameof(Account))
            foreach (var personId in proposal.PersonIds ?? []) scope.Write(nameof(Person), personId);
        if (proposal.EntityType == nameof(Person) && proposal.UpdateIntent?.ChangedProperties.Any(
            x => x is "firstName" or "lastName" or "email") == true)
        {
            if (legacy is not null) legacy.AddLinkedUsers(scope, proposal.EntityId);
            else foreach (var user in await db.SysUsers.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.PersonId == proposal.EntityId)
                .Select(x => x.Id).ToArrayAsync(ct)) scope.Write(nameof(SysUser), user);
        }
        if (proposal.LinkedUserCommandJson is { } commandJson)
        {
            var command = Read<PersonLinkedUserLifecycle>(commandJson);
            if (command.MutatesUser) references.Write<SysUser>([command.UserId]);
        }
        if (proposal.EntityType == nameof(Person) && proposal.UpdateIntent?.ChangedProperties.Any(x => x is "companyId" or "costCenterId") == true)
        {
            var profile = Read<PersonProfileSelection>(proposal.AfterJson);
            if (profile.CompanyId.HasValue) scope.Read(nameof(Company), profile.CompanyId.Value);
            if (profile.CostCenterId.HasValue) scope.Read(nameof(CostCenter), profile.CostCenterId.Value);
        }

        var definition = !string.IsNullOrWhiteSpace(proposal.ModelDefinitionJson);
        var editor = proposal.OperationVariant == "AdmissionDefinition";
        switch (proposal.EntityType)
        {
            case nameof(BusinessProcess):
            case nameof(OrganizationUnitType):
                if (definition || editor) references.Read<Company>(Read<CompanySelection>(proposal.AfterJson).CompanyId);
                break;
            case nameof(CostCenter):
                if (definition || editor)
                {
                    var before = Read<CostCenterSelection>(proposal.BeforeJson);
                    var after = Read<CostCenterSelection>(proposal.AfterJson);
                    references.Read<Company>(after.CompanyId);
                    references.Read<Person>(before.PersonIds.Concat(after.PersonIds));
                    references.Write<Person>(before.PersonIds.Except(after.PersonIds).Concat(after.PersonIds.Except(before.PersonIds)));
                }
                break;
            case nameof(OrganizationUnit):
                if (proposal.OperationVariant is "OrganizationUnitModel" or "AdmissionDefinition" or OrganizationTreeAdministrationService.LocalProfileVariant)
                {
                    var after = Read<UnitSelection>(proposal.AfterJson);
                    references.Read<Company>(after.CompanyId);
                    references.Read<OrganizationUnitType>(after.OrganizationUnitTypeId);
                    references.Read<OrganizationUnit>(after.ParentId);
                    references.Read<Person>(after.ResponsiblePersonId);
                    references.Read<Position>(after.Positions.Select(x => x.PositionId));
                    references.Read<LaborRole>(after.Positions.SelectMany(x => x.LaborRoleIds));
                    var dependencies = Read<UnitDependencies>(proposal.ModelDefinitionJson);
                    scope.ReadRows(nameof(OrganizationUnitPosition), dependencies.Pairs);
                    scope.ReadRows(nameof(OrganizationUnitPositionLaborRole), dependencies.Links);
                    scope.ReadRows(nameof(PositionLaborRole), dependencies.GeneralRoles);
                    scope.ReadRows(nameof(Position), dependencies.Positions);
                    scope.ReadRows(nameof(LaborRole), dependencies.LaborRoles);
                    scope.ReadRows(nameof(OrganizationUnitType), dependencies.Types);
                    scope.ReadRows(nameof(Company), dependencies.Companies);
                    scope.ReadRows(nameof(Person), dependencies.Persons);
                    scope.ReadRows(nameof(OrganizationUnit), dependencies.Tree);
                    scope.ReadRows(nameof(TechnicalRole), dependencies.TechnicalRoles);
                    scope.ReadRows(nameof(TechnicalPermission), dependencies.Permissions);
                    scope.ReadRows(nameof(TechnicalAccessResource), dependencies.Resources);
                }
                break;
            case nameof(Position):
                if (definition || editor || proposal.OperationVariant == LocalDescriptiveModelChange.Variant)
                {
                    var after = Read<PositionSelection>(proposal.AfterJson);
                    references.Read<Person>(after.ResponsiblePersonId);
                    references.Read<LaborRole>(after.LaborRoleIds);
                }
                break;
            case nameof(PositionLaborRole):
                var formalLink = Read<FormalRoleLinkSelection>(proposal.AfterJson);
                scope.Write(nameof(Position), formalLink.PositionId);
                scope.Read(nameof(LaborRole), formalLink.LaborRoleId);
                break;
            case nameof(OrganizationUnitPosition):
                if (definition)
                {
                    var context = Read<ContextualRolesSelection>(proposal.ModelDefinitionJson);
                    references.Read<OrganizationUnit>(context.UnitId);
                    references.Read<Position>(context.PositionId);
                    references.Read<LaborRole>(context.Roles.Select(x => x.PublicId));
                }
                break;
            case nameof(LaborRole):
                var role = Read<LaborRoleSelection>(proposal.AfterJson);
                references.Read<TechnicalRole>(role.TechnicalRoleIds);
                references.Read<TechnicalPermission>(role.TechnicalPermissionIds);
                break;
            case nameof(AgileStructureRoleConfiguration):
                var configuration = Read<AgileConfigurationSelection>(proposal.AfterJson);
                scope.Read(nameof(AgileRole), configuration.AgileRoleId);
                var structure = configuration.StructureType switch
                {
                    "Tribe" => nameof(AgileTribe), "Squad" => nameof(AgileSquad),
                    "Chapter" => nameof(AgileChapter), "Guild" => nameof(AgileGuild), _ => null
                };
                if (structure is not null) scope.Read(structure, configuration.StructureId);
                foreach (var id in configuration.TechnicalRoleIds) scope.Read(nameof(TechnicalRole), id);
                foreach (var id in configuration.TechnicalPermissionIds) scope.Read(nameof(TechnicalPermission), id);
                break;
            case nameof(AgileTribe):
            case nameof(AgileSquad):
            case nameof(AgileChapter):
            case nameof(AgileGuild):
                if (proposal.OperationVariant == LocalDescriptiveModelChange.Variant)
                {
                    references.Read<Person>(Read<AgileLocalOwnerSelection>(proposal.AfterJson).OwnerPersonId);
                    break;
                }
                if (proposal.OperationVariant == AgileEnterpriseService.LocalStructureProfileVariant)
                {
                    var profile = Read<SATAxis.Application.Agile.SaveAgileStructureRequest>(proposal.AfterJson);
                    references.Read<Person>(profile.OwnerPersonId);
                    references.Read<Person>(profile.ProductOwnerPersonId);
                    references.Read<Person>(profile.TechnicalLeadPersonId);
                    references.Read<Person>(profile.FunctionalOwnerPersonId);
                    references.Read<OrganizationUnit>(profile.SponsorOrganizationUnitId);
                    references.Read<AgileTribe>(profile.TribeId);
                    references.Read<BusinessProcess>(profile.BusinessProcessIds);
                    break;
                }
                var agile = Read<AgileStructureSelection>(proposal.AfterJson);
                foreach (var id in agile.BusinessProcessIds) scope.Read(nameof(BusinessProcess), id);
                foreach (var id in new[] { agile.OwnerPersonId, agile.ProductOwnerPersonId, agile.TechnicalLeadPersonId, agile.FunctionalOwnerPersonId })
                    if (id.HasValue) scope.Read(nameof(Person), id.Value);
                if (agile.TribeId.HasValue) scope.Read(nameof(AgileTribe), agile.TribeId.Value);
                if (agile.SponsorOrganizationUnitId.HasValue) scope.Read(nameof(OrganizationUnit), agile.SponsorOrganizationUnitId.Value);
                break;
            case nameof(TechnicalPlatform):
                if (definition || editor)
                {
                    var owners = Read<OwnersSelection>(proposal.AfterJson);
                    references.Read<Person>(owners.TechnicalOwnerPersonId);
                    references.Read<Person>(owners.FunctionalOwnerPersonId);
                    references.Read<Person>(owners.SecurityOwnerPersonId);
                }
                break;
            case nameof(Connector):
                if (definition)
                {
                    var context = Read<ConnectorContext>(proposal.ModelDefinitionJson);
                    references.Read<TechnicalConnection>(context.ConnectionId);
                    references.Read<Person>(context.OwnerId);
                }
                else if (proposal.OperationVariant == LocalDescriptiveModelChange.Variant)
                    references.Read<Person>(Read<OwnersSelection>(proposal.AfterJson).TechnicalOwnerPersonId);
                break;
            case nameof(TechnicalConnection):
                if (definition)
                {
                    references.Read<TechnicalPlatform>(Read<ConnectionContext>(proposal.ModelDefinitionJson).PlatformId);
                    // Sólo cambiar la selección de esta Conexión altera DirectorySelected.
                    scope.Read(DirectorySelectionType, proposal.EntityId);
                    if (proposal.OperationVariant == TechnicalConnectionConsoleApplicationService.ModelOperationVariant
                        && proposal.OperationType != ExecutionOperationTypes.Create
                        && Read<ConnectionSelection>(proposal.BeforeJson).TechnicalPlatformId != Read<ConnectionSelection>(proposal.AfterJson).TechnicalPlatformId)
                    {
                        scope.Write(ConnectionPlatformType, proposal.EntityId);
                        await AddConnectionAccountsAsync(db, scope, proposal.EntityId, ct, legacy);
                    }
                }
                break;
            case nameof(BusinessApplication):
                if (proposal.OperationVariant == BusinessApplicationManagementService.LocalProfileVariant)
                {
                    var profile = Read<ModelDefinitions.BusinessApplicationProfileDefinition>(proposal.AfterJson);
                    references.Read<Person>(profile.FunctionalOwnerPersonId);
                    references.Read<Person>(profile.TechnicalOwnerPersonId);
                    references.Read<BusinessProcess>(profile.BusinessProcessIds ?? []);
                }
                else if (definition && proposal.OperationVariant == BusinessApplicationManagementService.ModelVariant)
                {
                    foreach (var reference in BusinessApplicationManagementService.ReadAdmissionReferences(
                        proposal.AfterJson!, proposal.ModelDefinitionJson!, freeze: proposal.JobType.Length > 0))
                        references.Add(reference);
                    if (proposal.JobType.Length > 0) scope.Read(ApplicationContentsType, proposal.EntityId);
                    if (proposal.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle)
                    {
                        var (existing, written) = BusinessApplicationManagementService.ReadLocalConnectorAdmission(proposal.AfterJson!);
                        references.Read<Connector>(existing);
                        var links = await db.BusinessApplicationConnectors.AsNoTracking()
                            .Where(x => x.BusinessApplicationId == proposal.EntityId && existing.Contains(x.Connector.PublicId))
                            .Select(x => new { x.Id, ConnectorId = x.Connector.PublicId }).ToArrayAsync(ct);
                        foreach (var link in links)
                        {
                            if (written.Contains(link.ConnectorId)) scope.Write(nameof(BusinessApplicationConnector), link.Id);
                            else scope.Read(nameof(BusinessApplicationConnector), link.Id);
                        }
                    }
                }
                break;
            case nameof(TechnicalRole):
            case nameof(TechnicalPermission):
                if (proposal.OperationVariant == TechnicalAccessModelService.LocalOperationsVariant)
                {
                    var authority = Read<TechnicalAccessModelService.OperationAuthority>(proposal.ModelDefinitionJson);
                    references.Read<BusinessApplication>(authority.BusinessApplicationId);
                    references.Read<Connector>(authority.ConnectorId);
                    references.Read<TechnicalAccessResource>(authority.TechnicalAccessResourceId);
                    scope.Read(nameof(TechnicalConnection), authority.InternalConnectionId);
                    // El aplicador compara LinkVersion. Los extremos por sí solos
                    // no identifican la relación que está autorizada a ejecutar.
                    var binding = await db.BusinessApplicationConnectors.AsNoTracking()
                        .Where(x => !x.IsDeleted && x.BusinessApplication.PublicId == authority.BusinessApplicationId
                            && x.Connector.PublicId == authority.ConnectorId)
                        .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
                    if (binding is not long linkId)
                        throw new ResourceVersionConflictException("El vínculo entre la Aplicación y el Conector dejó de estar disponible.");
                    scope.Read(nameof(BusinessApplicationConnector), linkId);
                }
                else if (proposal.OperationVariant is "TechnicalModelProposal" or "AdmissionDefinition")
                {
                    var access = Read<TechnicalSelection>(proposal.OperationVariant == "TechnicalModelProposal"
                        ? proposal.ModelDefinitionJson : proposal.AfterJson);
                    references.Read<TechnicalAccessResource>(access.TechnicalAccessResourceId);
                    if (access.TechnicalAccessResourceId.HasValue && proposal.UpdateIntent?.ChangedProperties.Any(
                        field => field == "resource" || field.StartsWith("resource.", StringComparison.Ordinal)) == true)
                        references.Write<TechnicalAccessResource>([access.TechnicalAccessResourceId.Value]);
                    references.Read<TechnicalPermission>(access.TechnicalPermissionIds ?? []);
                    references.Read<TechnicalRole>((access.RoleRelations ?? []).Select(x => x.ContributingTechnicalRoleId));
                    if (proposal.OperationType == "Create" && access.BusinessApplicationId.HasValue)
                    {
                        var application = legacy is null
                            ? await db.BusinessApplications.IgnoreQueryFilters().Where(x => x.PublicId == access.BusinessApplicationId)
                                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct)
                            : (await legacy.PublicRowsAsync<BusinessApplication>(db, ct))
                                .Where(x => x.PublicId == access.BusinessApplicationId).Select(x => (long?)x.Id).SingleOrDefault();
                        if (application.HasValue) scope.Write(ApplicationContentsType, application.Value);
                    }
                }
                break;
            case nameof(SysUser):
            case nameof(SysGroup):
            case nameof(SysRole):
                if (proposal.OperationVariant is "SecurityDefinition" or "AdmissionDefinition")
                {
                    var before = Read<SecuritySelection>(proposal.BeforeJson);
                    var after = Read<SecuritySelection>(proposal.AfterJson);
                    references.Read<SysUser>(before.SysUserIds.Concat(after.SysUserIds));
                    references.Read<SysGroup>(before.SysGroupIds.Concat(after.SysGroupIds));
                    references.Read<SysRole>(before.SysRoleIds.Concat(after.SysRoleIds));
                    references.Read<Person>(after.PersonId);
                    references.Write<SysUser>(Difference(before.SysUserIds, after.SysUserIds));
                    references.Write<SysGroup>(Difference(before.SysGroupIds, after.SysGroupIds));
                    references.Write<SysRole>(Difference(before.SysRoleIds, after.SysRoleIds));
                }
                break;
            case nameof(AccessGovernancePolicy):
                if (definition || editor)
                {
                    var targets = Read<AccessPolicySelection>(proposal.AfterJson);
                    references.Read<TechnicalPlatform>(targets.TechnicalPlatformId);
                    references.Read<BusinessApplication>(targets.BusinessApplicationId);
                    references.Read<Connector>(targets.ConnectorId);
                    references.Read<TechnicalRole>(targets.TechnicalRoleId);
                    references.Read<TechnicalPermission>(targets.TechnicalPermissionId);
                }
                break;
            case nameof(SoDRule):
                if (definition)
                {
                    var sod = Read<TechnicalDependencies>(proposal.ModelDefinitionJson);
                    references.Read<TechnicalRole>(sod.Roles.Select(x => x.PublicId));
                    references.Read<TechnicalPermission>(sod.Permissions.Select(x => x.PublicId));
                    references.Read<BusinessApplication>(sod.Applications.Select(x => x.PublicId));
                    references.Read<TechnicalPlatform>(sod.Platforms.Select(x => x.PublicId));
                }
                break;
            case nameof(MatrixTemplate):
            case nameof(SecurityMatrix):
                if (proposal.EntityType == nameof(SecurityMatrix) && proposal.OperationType == ExecutionOperationTypes.PublishVersion)
                    await AddPublicationScopesAsync(db, proposal, scope, references, ct);
                else if (definition)
                {
                    var matrix = Read<MatrixDependencies>(proposal.ModelDefinitionJson);
                    if (proposal.EntityType == nameof(MatrixTemplate))
                    {
                        scope.ReadRows(nameof(MatrixTemplateField), matrix.Fields);
                        references.Read<TechnicalPlatform>(matrix.Platforms.Select(x => x.PublicId));
                        references.Read<BusinessApplication>(matrix.Applications.Select(x => x.PublicId));
                    }
                    else
                    {
                        references.Read<SecurityMatrixVersion>(matrix.Versions.Select(x => x.PublicId));
                        var after = Read<MatrixSelection>(proposal.AfterJson);
                        references.Read<TechnicalPlatform>(after.TechnicalPlatformId);
                        references.Read<BusinessApplication>(after.BusinessApplicationId);
                        references.Read<OrganizationUnit>(after.OrganizationUnitId);
                        references.Read<Person>(after.OwnerPersonId);
                        if (legacy is null)
                        {
                            var group = await db.SecurityMatrices.AsNoTracking().Where(x => x.Id == proposal.EntityId)
                                .Select(x => (long?)x.MatrixGroupId).SingleOrDefaultAsync(ct);
                            if (group.HasValue) scope.Read(nameof(MatrixGroup), group.Value);
                        }
                    }
                }
                break;
            case nameof(ScheduledJob):
                if (proposal.OperationVariant == "CatalogDefinition")
                {
                    var job = Read<JobDependencies>(proposal.ModelDefinitionJson);
                    references.Read<SysUser>(job.Recipients.Select(x => x.PublicId));
                    references.Read<Connector>(job.Connectors.Select(x => x.PublicId));
                    references.Read<ReportDefinition>(job.Reports.Select(x => x.PublicId));
                }
                break;
        }
        if (proposal.EntityType == nameof(Person) && proposal.OperationVariant == "AccountCreationPlan")
        {
            var plan = Read<AccountPlanSelection>(proposal.AfterJson);
            references.Read<Account>(plan.MainAccountId);
            foreach (var account in plan.ReusedAccounts) scope.Read(nameof(Account), account.AccountInternalId);
            foreach (var target in plan.Targets)
            {
                scope.Read(nameof(BusinessApplicationConnector), target.RelationshipId);
                references.Read<BusinessApplication>(target.ApplicationId);
                if (target.ConnectorRowVersion is not null) references.Read<Connector>(target.ConnectorId);
            }
            var connectorIds = plan.Targets.Select(x => x.ConnectorId).Distinct().ToArray();
            var connections = legacy is null
                ? await db.Connectors.IgnoreQueryFilters().Where(x => connectorIds.Contains(x.PublicId))
                    .Select(x => new ConnectorConnectionReference(x.PublicId, x.TechnicalConnectionId)).ToArrayAsync(ct)
                : (await legacy.ConnectorConnectionsAsync(db, ct)).Where(x => connectorIds.Contains(x.PublicId)).ToArray();
            foreach (var connection in connections)
            {
                scope.Read(ConnectionPlatformType, connection.TechnicalConnectionId);
                if (plan.Targets.Any(x => x.ConnectorId == connection.PublicId && x.ConnectionRowVersion is not null))
                    scope.Read(nameof(TechnicalConnection), connection.TechnicalConnectionId);
            }
        }
        if (proposal.EntityType == nameof(Account) && proposal.OperationVariant == "AccountModelProposal")
        {
            var account = Read<AccountSelection>(proposal.AfterJson);
            scope.Write(nameof(Person), account.PersonInternalId);
            references.Read<Account>(account.CurrentMainAccountId);
            foreach (var target in account.Recipients)
            {
                // El vínculo normal conserva su propia fila. Sólo la preparación
                // congela además las versiones completas de sus destinos.
                scope.Read(nameof(ApplicationConnectorAccountRecipient), target.Id);
                if (target.PreparationVersions is not null)
                {
                    scope.Read(nameof(BusinessApplicationConnector), target.RelationshipId);
                    references.Read<BusinessApplication>(target.ApplicationId);
                    references.Read<Connector>(target.ConnectorId);
                }
            }
            var preparedConnectors = account.Recipients.Where(x => x.PreparationVersions is not null).Select(x => x.ConnectorId).Distinct().ToArray();
            var connections = legacy is null
                ? await db.Connectors.IgnoreQueryFilters().Where(x => preparedConnectors.Contains(x.PublicId))
                    .Select(x => new ConnectorConnectionReference(x.PublicId, x.TechnicalConnectionId)).ToArrayAsync(ct)
                : (await legacy.ConnectorConnectionsAsync(db, ct)).Where(x => preparedConnectors.Contains(x.PublicId)).ToArray();
            foreach (var connection in connections) scope.Read(nameof(TechnicalConnection), connection.TechnicalConnectionId);
        }
        if (proposal.EntityType == nameof(PersonOrganizationalAssignment) && proposal.OperationType == "Move")
        {
            var target = Read<MovementSelection>(proposal.ModelDefinitionJson).TargetOrganizationUnitPositionId;
            scope.Read(nameof(OrganizationUnitPosition), target);
            await AddOwnershipAsync(db, scope, nameof(OrganizationUnitPosition), target, ct, legacy);
        }
        if (proposal.EntityType == nameof(Account) && proposal.OperationVariant == "DiscoveredAccountOwnership")
        {
            var discovered = Read<DiscoveredSelection>(proposal.AfterJson);
            scope.Write(nameof(Person), discovered.TargetPersonInternalId);
            scope.Write(nameof(AccountTechnicalConnection), discovered.ConnectionId);
        }
        if (proposal.ModelDefinitionJson is { } creationJson && proposal.OperationVariant == PersonDefinitionModelCommand.Creation)
        {
            var creation = Read<PersonCreationDependencies>(creationJson);
            scope.ReadRows(nameof(Company), creation.Company);
            scope.ReadRows(nameof(CostCenter), creation.CostCenter);
            scope.ReadRows(nameof(AgileRole), creation.AgileRoles);
            scope.ReadRows(nameof(AgileTribe), creation.Tribes);
            scope.ReadRows(nameof(AgileSquad), creation.Squads);
            scope.ReadRows(nameof(AgileChapter), creation.Chapters);
            scope.ReadRows(nameof(AgileGuild), creation.Guilds);
            scope.ReadRows(nameof(AgileStructureRoleConfiguration), creation.Configurations);
            ReadAssignmentParents(scope, Read<PersonParents>(creation.Assignments));
        }
        if (proposal.ModelDefinitionJson is { } evidenceJson && proposal.OperationVariant is
            PersonDefinitionModelCommand.OrganizationalAssignment or PersonDefinitionModelCommand.PrimaryAssignment or PersonDefinitionModelCommand.AdditionalRole)
        {
            var json = proposal.OperationVariant == PersonDefinitionModelCommand.PrimaryAssignment
                ? evidenceJson : Read<PersonAssignmentDefinitionEvidence>(evidenceJson).Dependencies;
            var dependencies = Read<PersonDependencies>(json);
            scope.ReadRows(nameof(PersonOrganizationalAssignment), dependencies.Organizational);
            scope.ReadRows(nameof(PersonAdditionalLaborRoleAssignment), dependencies.Additional);
            scope.ReadRows(nameof(PersonAgileRoleAssignment), dependencies.Agile);
            ReadAssignmentParents(scope, Read<PersonParents>(dependencies.Parents));
        }
        await references.ResolveAsync(db, scope, ct, legacy);
        return ProjectScopes(proposal, scope.All);
    }

    private static IEnumerable<Guid> Difference(Guid[] before, Guid[] after) => before.Except(after).Concat(after.Except(before));

    private static void ReadAssignmentParents(ScopeSet scope, PersonParents parents)
    {
        scope.ReadRows(nameof(OrganizationUnitPosition), parents.Pairs);
        scope.ReadRows(nameof(OrganizationUnit), parents.Units);
        scope.ReadRows(nameof(Position), parents.Positions);
        scope.ReadRows(nameof(LaborRole), parents.LaborRoles);
        scope.ReadRows(nameof(PositionLaborRole), parents.PositionRoles);
        foreach (var link in parents.ContextualRoles) scope.Read(nameof(OrganizationUnitPosition), link.OrganizationUnitPositionId);
    }

    private static async Task AddOwnershipAsync(SataxisDbContext db, ScopeSet scopes, string type, long id, CancellationToken ct,
        LegacyScopeReadContext? legacy = null)
    {
        if (legacy is not null) { legacy.AddOwnership(scopes, type, id); return; }
        long? person = type switch
        {
            nameof(PersonOrganizationalAssignment) => await db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => (long?)x.PersonId).SingleOrDefaultAsync(ct),
            nameof(PersonAdditionalLaborRoleAssignment) => await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => (long?)x.PersonId).SingleOrDefaultAsync(ct),
            nameof(PersonAgileRoleAssignment) => await db.PersonAgileRoleAssignments.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => (long?)x.PersonId).SingleOrDefaultAsync(ct),
            nameof(Account) => await db.Accounts.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.PersonId).SingleOrDefaultAsync(ct),
            _ => null
        };
        if (person.HasValue) scopes.Write(nameof(Person), person.Value);
        if (type == nameof(PersonOrganizationalAssignment))
        {
            var pairId = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => (long?)x.OrganizationUnitPositionId).SingleOrDefaultAsync(ct);
            if (pairId.HasValue)
            {
                scopes.Read(nameof(OrganizationUnitPosition), pairId.Value);
                await AddOwnershipAsync(db, scopes, nameof(OrganizationUnitPosition), pairId.Value, ct);
            }
        }
        if (type == nameof(PersonAdditionalLaborRoleAssignment))
        {
            var role = await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => (long?)x.LaborRoleId).SingleOrDefaultAsync(ct);
            if (role.HasValue) scopes.Read(nameof(LaborRole), role.Value);
        }
        if (type == nameof(PersonAgileRoleAssignment))
        {
            var assignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => new { x.StructureType, x.TribeId, x.SquadId, x.ChapterId, x.GuildId, x.AgileRoleId }).SingleOrDefaultAsync(ct);
            if (assignment is not null)
            {
                scopes.Read(nameof(AgileRole), assignment.AgileRoleId);
                var structureId = assignment.StructureType switch
                {
                    "Tribe" => assignment.TribeId, "Squad" => assignment.SquadId,
                    "Chapter" => assignment.ChapterId, "Guild" => assignment.GuildId, _ => null
                };
                if (structureId.HasValue)
                {
                    scopes.Read("Agile" + assignment.StructureType, structureId.Value);
                    foreach (var configuration in await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
                        .Where(x => !x.IsDeleted && x.AgileRoleId == assignment.AgileRoleId
                            && x.StructureType == assignment.StructureType && x.StructureId == structureId.Value)
                        .Select(x => x.Id).ToArrayAsync(ct)) scopes.Read(nameof(AgileStructureRoleConfiguration), configuration);
                }
            }
        }
        if (type == nameof(AgileStructureRoleConfiguration))
        {
            var parent = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => new { x.AgileRoleId, x.StructureType, x.StructureId }).SingleOrDefaultAsync(ct);
            if (parent is not null)
            {
                scopes.Read(nameof(AgileRole), parent.AgileRoleId);
                scopes.Read("Agile" + parent.StructureType, parent.StructureId);
            }
        }
        if (type == nameof(PositionLaborRole))
        {
            var parent = await db.PositionLaborRoles.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => new { x.PositionId, x.LaborRoleId }).SingleOrDefaultAsync(ct);
            if (parent is not null) { scopes.Write(nameof(Position), parent.PositionId); scopes.Read(nameof(LaborRole), parent.LaborRoleId); }
        }
        if (type == nameof(OrganizationUnitPosition))
        {
            var parent = await db.OrganizationUnitPositions.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => new { x.OrganizationUnitId, x.PositionId }).SingleOrDefaultAsync(ct);
            if (parent is not null) { scopes.Read(nameof(OrganizationUnit), parent.OrganizationUnitId); scopes.Read(nameof(Position), parent.PositionId); }
        }
        if (type == nameof(OrganizationUnitPositionLaborRole))
        {
            var link = await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => new { x.OrganizationUnitPositionId, x.LaborRoleId }).SingleOrDefaultAsync(ct);
            if (link is not null) { scopes.Write(nameof(OrganizationUnitPosition), link.OrganizationUnitPositionId); scopes.Read(nameof(LaborRole), link.LaborRoleId); }
        }
        if (type == nameof(BusinessApplicationConnector))
        {
            var link = await db.BusinessApplicationConnectors.IgnoreQueryFilters().Where(x => x.Id == id)
                .Select(x => new { x.BusinessApplicationId, x.ConnectorId }).SingleOrDefaultAsync(ct);
            if (link is not null) { scopes.Write(nameof(BusinessApplication), link.BusinessApplicationId); scopes.Read(nameof(Connector), link.ConnectorId); }
        }
        if (type == nameof(AccountTechnicalConnection))
        {
            var account = await db.AccountTechnicalConnections.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => (long?)x.AccountId).SingleOrDefaultAsync(ct);
            if (account.HasValue) scopes.Write(nameof(Account), account.Value);
        }
        if (type == nameof(MatrixTemplate))
            foreach (var field in await db.MatrixTemplateFields.IgnoreQueryFilters().Where(x => x.MatrixTemplateId == id).Select(x => x.Id).ToArrayAsync(ct))
                scopes.Write(nameof(MatrixTemplateField), field);
    }

    private static async Task AddConnectionAccountsAsync(SataxisDbContext db, ScopeSet scopes, long connectionId, CancellationToken ct,
        LegacyScopeReadContext? legacy = null)
    {
        if (legacy is not null) { legacy.AddConnectionAccounts(scopes, connectionId); return; }
        var accounts = await (from binding in db.AccountTechnicalConnections.IgnoreQueryFilters()
            join account in db.Accounts.IgnoreQueryFilters() on binding.AccountId equals account.Id
            where !binding.IsDeleted && !account.IsDeleted && binding.TechnicalConnectionId == connectionId
            select new { account.Id, account.PersonId }).Distinct().ToArrayAsync(ct);
        foreach (var account in accounts)
        {
            scopes.Write(nameof(Account), account.Id);
            if (account.PersonId.HasValue) scopes.Write(nameof(Person), account.PersonId.Value);
        }
    }

    private sealed partial class ScopeSet
    {
        internal void ReadRows(string type, IEnumerable<InternalReference> rows) { foreach (var row in rows) Read(type, row.Id); }
    }
    private sealed record InternalReference(long Id = 0);
    private sealed record PublicReference(Guid PublicId = default);
    private sealed record CompanySelection { public Guid? CompanyId { get; init; } }
    private sealed record PersonProfileSelection { public long? CompanyId { get; init; } public long? CostCenterId { get; init; } }
    private sealed record CostCenterSelection { public Guid? CompanyId { get; init; } public Guid[] PersonIds { get; init; } = []; }
    private sealed record UnitSelection
    {
        public Guid? CompanyId { get; init; } public Guid? OrganizationUnitTypeId { get; init; }
        public Guid? ParentId { get; init; } public Guid? ResponsiblePersonId { get; init; }
        public UnitPositionSelection[] Positions { get; init; } = [];
    }
    private sealed record UnitPositionSelection(Guid PositionId, Guid[] LaborRoleIds);
    private sealed record PositionSelection { public Guid? ResponsiblePersonId { get; init; } public Guid[] LaborRoleIds { get; init; } = []; }
    private sealed record FormalRoleLinkSelection { public long PositionId { get; init; } public long LaborRoleId { get; init; } }
    private sealed record ContextualRolesSelection { public Guid? UnitId { get; init; } public Guid? PositionId { get; init; } public PublicReference[] Roles { get; init; } = []; }
    private sealed record LaborRoleSelection { public Guid[] TechnicalRoleIds { get; init; } = []; public Guid[] TechnicalPermissionIds { get; init; } = []; }
    private sealed record AgileConfigurationSelection
    {
        public long AgileRoleId { get; init; } public string StructureType { get; init; } = ""; public long StructureId { get; init; }
        public long[] TechnicalRoleIds { get; init; } = []; public long[] TechnicalPermissionIds { get; init; } = [];
    }
    private sealed record AgileStructureSelection
    {
        public long[] BusinessProcessIds { get; init; } = []; public long? TribeId { get; init; }
        public long? OwnerPersonId { get; init; } public long? ProductOwnerPersonId { get; init; }
        public long? TechnicalLeadPersonId { get; init; } public long? FunctionalOwnerPersonId { get; init; }
        public long? SponsorOrganizationUnitId { get; init; }
    }
    private sealed record OwnersSelection { public Guid? TechnicalOwnerPersonId { get; init; } public Guid? FunctionalOwnerPersonId { get; init; } public Guid? SecurityOwnerPersonId { get; init; } }
    private sealed record AgileLocalOwnerSelection(Guid? OwnerPersonId);
    private sealed record ConnectorContext { public Guid? ConnectionId { get; init; } public Guid? OwnerId { get; init; } }
    private sealed record ConnectionContext { public Guid? PlatformId { get; init; } }
    private sealed record ConnectionSelection { public Guid? TechnicalPlatformId { get; init; } }
    private sealed record ConnectorConnectionReference(Guid PublicId, long TechnicalConnectionId);
    private sealed record TechnicalSelection
    {
        public Guid? BusinessApplicationId { get; init; } public Guid? ConnectorId { get; init; } public Guid? TechnicalAccessResourceId { get; init; }
        public Guid[]? TechnicalPermissionIds { get; init; } = []; public RoleReference[]? RoleRelations { get; init; } = [];
    }
    private sealed record RoleReference(Guid ContributingTechnicalRoleId);
    private sealed record SecuritySelection { public Guid? PersonId { get; init; } public Guid[] SysUserIds { get; init; } = []; public Guid[] SysGroupIds { get; init; } = []; public Guid[] SysRoleIds { get; init; } = []; }
    private sealed record AccessPolicySelection
    {
        public Guid? TechnicalPlatformId { get; init; } public Guid? BusinessApplicationId { get; init; } public Guid? ConnectorId { get; init; }
        public Guid? TechnicalRoleId { get; init; } public Guid? TechnicalPermissionId { get; init; }
    }
    private sealed record TechnicalDependencies
    {
        public PublicReference[] Roles { get; init; } = []; public PublicReference[] Permissions { get; init; } = [];
        public PublicReference[] Applications { get; init; } = []; public PublicReference[] Platforms { get; init; } = [];
    }
    private sealed record MatrixDependencies
    {
        public PublicReference[] Platforms { get; init; } = []; public PublicReference[] Applications { get; init; } = [];
        public InternalReference[] Fields { get; init; } = []; public PublicReference[] Versions { get; init; } = [];
    }
    private sealed record MatrixSelection { public Guid? TechnicalPlatformId { get; init; } public Guid? BusinessApplicationId { get; init; } public Guid? OrganizationUnitId { get; init; } public Guid? OwnerPersonId { get; init; } }
    private sealed record JobDependencies { public PublicReference[] Recipients { get; init; } = []; public PublicReference[] Connectors { get; init; } = []; public PublicReference[] Reports { get; init; } = []; }
    private sealed record AccountPlanSelection { public Guid? MainAccountId { get; init; } public ReusedAccount[] ReusedAccounts { get; init; } = []; public AccountTarget[] Targets { get; init; } = []; }
    private sealed record ReusedAccount(long AccountInternalId);
    private sealed record AccountTarget(long RelationshipId, Guid ApplicationId, Guid ConnectorId, long PlatformInternalId,
        string? ConnectorRowVersion = null, string? ConnectionRowVersion = null);
    private sealed record AccountSelection
    {
        public long PersonInternalId { get; init; } public long TechnicalPlatformId { get; init; }
        public Guid? CurrentMainAccountId { get; init; } public AccountRecipientSelection[] Recipients { get; init; } = [];
    }
    private sealed record AccountRecipientSelection(long Id, long RelationshipId, Guid ApplicationId, Guid ConnectorId,
        RecipientPreparationScope? PreparationVersions = null);
    private sealed record RecipientPreparationScope(string Relationship, string Application, string Connector, string Connection);
    private sealed record MovementSelection { public long TargetOrganizationUnitPositionId { get; init; } }
    private sealed record DiscoveredSelection { public long TargetPersonInternalId { get; init; } public long ConnectionId { get; init; } }
    private sealed record PersonCreationDependencies
    {
        public InternalReference[] Company { get; init; } = []; public InternalReference[] CostCenter { get; init; } = [];
        public string? Assignments { get; init; }
        public InternalReference[] AgileRoles { get; init; } = []; public InternalReference[] Tribes { get; init; } = [];
        public InternalReference[] Squads { get; init; } = []; public InternalReference[] Chapters { get; init; } = [];
        public InternalReference[] Guilds { get; init; } = []; public InternalReference[] Configurations { get; init; } = [];
    }
    private sealed record PersonDependencies { public string? Parents { get; init; } public InternalReference[] Organizational { get; init; } = []; public InternalReference[] Additional { get; init; } = []; public InternalReference[] Agile { get; init; } = []; }
    private sealed record PersonParents
    {
        public InternalReference[] Pairs { get; init; } = []; public InternalReference[] Units { get; init; } = []; public InternalReference[] Positions { get; init; } = [];
        public InternalReference[] LaborRoles { get; init; } = []; public InternalReference[] PositionRoles { get; init; } = []; public ContextualRoleReference[] ContextualRoles { get; init; } = [];
    }
    private sealed record ContextualRoleReference(long OrganizationUnitPositionId);
    private sealed record UnitDependencies
    {
        public InternalReference[] Pairs { get; init; } = []; public InternalReference[] Links { get; init; } = []; public InternalReference[] GeneralRoles { get; init; } = [];
        public InternalReference[] Positions { get; init; } = []; public InternalReference[] LaborRoles { get; init; } = []; public InternalReference[] Types { get; init; } = [];
        public InternalReference[] Companies { get; init; } = []; public InternalReference[] Persons { get; init; } = []; public InternalReference[] Tree { get; init; } = [];
        public InternalReference[] TechnicalRoles { get; init; } = []; public InternalReference[] Permissions { get; init; } = []; public InternalReference[] Resources { get; init; } = [];
    }
}
