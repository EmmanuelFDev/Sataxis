using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    // Sólo para fotografías anteriores sin evidencia de admisión, o dañadas.
    // Declara los tipos que cada contrato puede conservar; no infiere relaciones
    // desde nombres de propiedades ni transforma una fila ajena en bloqueo global.
    private static bool PotentiallyRelevant(string root, IReadOnlyList<ModelChangeAdmissionScope> requested)
    {
        if (requested.Any(x => x.EntityType == root)) return true;
        string[] references = root switch
        {
            nameof(BusinessProcess) or nameof(OrganizationUnitType) => [nameof(Company)],
            nameof(CostCenter) => [nameof(Company), nameof(Person)],
            nameof(OrganizationUnit) => [nameof(Company), nameof(OrganizationUnitType), nameof(Person), nameof(Position),
                nameof(LaborRole), nameof(OrganizationUnitPosition), nameof(OrganizationUnitPositionLaborRole), nameof(PositionLaborRole),
                nameof(TechnicalRole), nameof(TechnicalPermission), nameof(TechnicalAccessResource)],
            nameof(Position) => [nameof(Person), nameof(LaborRole)],
            nameof(PositionLaborRole) => [nameof(Position), nameof(LaborRole)],
            nameof(OrganizationUnitPosition) => [nameof(OrganizationUnit), nameof(Position), nameof(LaborRole)],
            nameof(OrganizationUnitPositionLaborRole) => [nameof(OrganizationUnitPosition), nameof(LaborRole)],
            nameof(LaborRole) => [nameof(TechnicalRole), nameof(TechnicalPermission)],
            nameof(Person) => [nameof(Company), nameof(CostCenter), nameof(SysUser), nameof(Account), nameof(BusinessApplicationConnector),
                nameof(TechnicalPlatform), nameof(BusinessApplication), nameof(Connector), nameof(TechnicalConnection), ConnectionPlatformType,
                nameof(PersonOrganizationalAssignment), nameof(PersonAdditionalLaborRoleAssignment), nameof(PersonAgileRoleAssignment),
                nameof(OrganizationUnitPosition), nameof(OrganizationUnit), nameof(Position), nameof(LaborRole), nameof(PositionLaborRole),
                nameof(AgileRole), nameof(AgileTribe), nameof(AgileSquad), nameof(AgileChapter), nameof(AgileGuild), nameof(AgileStructureRoleConfiguration)],
            nameof(PersonOrganizationalAssignment) or nameof(PersonAdditionalLaborRoleAssignment) =>
                [nameof(Person), nameof(PersonOrganizationalAssignment), nameof(PersonAdditionalLaborRoleAssignment), nameof(PersonAgileRoleAssignment),
                    nameof(OrganizationUnitPosition), nameof(OrganizationUnit), nameof(Position), nameof(LaborRole), nameof(PositionLaborRole)],
            nameof(PersonAgileRoleAssignment) => [nameof(Person), nameof(AgileRole), nameof(AgileTribe), nameof(AgileSquad),
                nameof(AgileChapter), nameof(AgileGuild), nameof(AgileStructureRoleConfiguration)],
            nameof(AgileStructureRoleConfiguration) => [nameof(AgileRole), nameof(AgileTribe), nameof(AgileSquad), nameof(AgileChapter),
                nameof(AgileGuild), nameof(TechnicalRole), nameof(TechnicalPermission)],
            nameof(AgileTribe) or nameof(AgileSquad) or nameof(AgileChapter) or nameof(AgileGuild) =>
                [nameof(Person), nameof(BusinessProcess), nameof(AgileTribe), nameof(OrganizationUnit)],
            nameof(TechnicalPlatform) => [nameof(Person)],
            nameof(Connector) => [nameof(TechnicalConnection), nameof(Person)],
            nameof(TechnicalConnection) => [nameof(TechnicalPlatform), nameof(Account), nameof(Person), DirectorySelectionType, ConnectionPlatformType],
            nameof(BusinessApplication) => [nameof(Person), nameof(BusinessProcess), nameof(Connector), nameof(TechnicalConnection),
                nameof(TechnicalPlatform), nameof(TechnicalRole), nameof(TechnicalPermission), nameof(TechnicalAccessResource), ApplicationContentsType],
            nameof(BusinessApplicationConnector) => [nameof(BusinessApplication), nameof(Connector)],
            nameof(TechnicalRole) or nameof(TechnicalPermission) =>
                [nameof(TechnicalAccessResource), nameof(TechnicalRole), nameof(TechnicalPermission), ApplicationContentsType],
            nameof(Account) => [nameof(Person), nameof(Account), nameof(AccountTechnicalConnection), nameof(TechnicalPlatform),
                nameof(BusinessApplicationConnector), nameof(BusinessApplication), nameof(Connector), nameof(TechnicalConnection), nameof(ApplicationConnectorAccountRecipient)],
            nameof(AccountTechnicalConnection) => [nameof(Account)],
            nameof(SysUser) => [nameof(Person), nameof(SysGroup), nameof(SysRole)],
            nameof(SysGroup) => [nameof(SysUser), nameof(SysRole)],
            nameof(SysRole) => [nameof(SysUser), nameof(SysGroup)],
            nameof(AccessGovernancePolicy) => [nameof(TechnicalPlatform), nameof(BusinessApplication), nameof(Connector), nameof(TechnicalRole), nameof(TechnicalPermission)],
            nameof(SoDRule) => [nameof(TechnicalPlatform), nameof(BusinessApplication), nameof(TechnicalRole), nameof(TechnicalPermission)],
            nameof(MatrixTemplate) => [nameof(MatrixTemplateField), nameof(TechnicalPlatform), nameof(BusinessApplication)],
            nameof(SecurityMatrix) => [nameof(SecurityMatrixVersion), nameof(MatrixGroup), nameof(TechnicalPlatform), nameof(BusinessApplication), nameof(OrganizationUnit), nameof(Person)],
            nameof(ScheduledJob) => [nameof(SysUser), nameof(Connector), nameof(ReportDefinition)],
            _ => []
        };
        return requested.Any(x => references.Contains(x.EntityType));
    }
}
