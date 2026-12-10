namespace SATAxis.Application.Operations;

public sealed record ApprovalResponsibilityOption(string Id, string Label, bool Multiple, string? IncompatibleReason);

public static class ApprovalResponsibilityCatalog
{
    public const string ByStructureType = "Structure.ByType";
    public static string Label(string sourceId) => Sources.Single(source => source.Id == sourceId).Label;
    public static IReadOnlyList<string> StructureTypes { get; } = ["Tribe", "Squad", "Chapter", "Guild"];

    private static readonly Source[] Sources =
    [
        new("Application.Functional", "Responsable funcional de la Aplicación", false, "BusinessApplication", "SecurityMatrix", "MatrixTemplate", "SoDRule"),
        new("Application.Technical", "Responsable técnico de la Aplicación", false, "BusinessApplication", "SecurityMatrix", "MatrixTemplate", "SoDRule"),
        new("Application.Functional.Proposed", "Responsable funcional propuesto de la Aplicación", false, "BusinessApplication/Create"),
        new("Application.Technical.Proposed", "Responsable técnico propuesto de la Aplicación", false, "BusinessApplication/Create"),
        new("Platform.Functional", "Responsable funcional de la Plataforma", false, "TechnicalPlatform", "TechnicalConnection", "Connector", "Account", "SecurityMatrix", "MatrixTemplate", "SoDRule", "TechnicalConnection/Create", "Connector/Create"),
        new("Platform.Technical", "Responsable técnico de la Plataforma", false, "TechnicalPlatform", "TechnicalConnection", "Connector", "Account", "SecurityMatrix", "MatrixTemplate", "SoDRule", "TechnicalConnection/Create", "Connector/Create"),
        new("Platform.Security", "Responsable de seguridad de la Plataforma", false, "TechnicalPlatform", "TechnicalConnection", "Connector", "Account", "SecurityMatrix", "MatrixTemplate", "SoDRule", "TechnicalConnection/Create", "Connector/Create"),
        new("Platform.Functional.Proposed", "Responsable funcional propuesto de la Plataforma", false, "TechnicalPlatform/Create"),
        new("Platform.Technical.Proposed", "Responsable técnico propuesto de la Plataforma", false, "TechnicalPlatform/Create"),
        new("Platform.Security.Proposed", "Responsable de seguridad propuesto de la Plataforma", false, "TechnicalPlatform/Create"),
        new("Connector.Technical", "Responsable técnico del Conector", false, "Connector"),
        new("Connector.Technical.Proposed", "Responsable técnico propuesto del Conector", false, "Connector/Create"),
        new("Position.Responsible", "Responsable actual de la Posición", false, "Position"),
        new("Position.LaborRoleAssignments", "Responsables de las Posiciones donde está asignado el Rol Laboral", true, "LaborRole/ChangeTechnicalComposition"),
        new("Position.Proposed", "Responsable propuesto de la Posición", false, "Position/Create"),
        new("Unit.Responsible", "Responsable de la Unidad", false, "OrganizationUnit"),
        new("Unit.Parent", "Responsable de la Unidad superior", false, "OrganizationUnit"),
        new("Unit.ParentOrigin", "Responsable de la Unidad superior de origen", false, "OrganizationUnit/Move"),
        new("Unit.ParentDestination", "Responsable de la Unidad superior de destino", false, "OrganizationUnit/Move", "OrganizationUnit/Create"),
        new("Unit.Proposed", "Responsable propuesto de la Unidad", false, "OrganizationUnit/Create"),
        new("Unit.PositionAssignments", "Responsables de las Unidades donde se usa la Posición", true, "Position"),
        new("Unit.Primary", "Responsable de la Unidad principal", false, "Person", "Account", "Access", "AccessDeviation", "AccessPolicyException", "SysUser", "Account/Create"),
        new("Position.Primary", "Responsable de la Posición principal", false, "Person", "Account", "Access", "AccessDeviation", "AccessPolicyException", "SysUser", "Account/Create"),
        new("Unit.NewAccountHolder", "Responsable de la Unidad principal del nuevo titular", false, "Account/UpdateOwnership"),
        new("Position.NewAccountHolder", "Responsable de la Posición principal del nuevo titular", false, "Account/UpdateOwnership"),
        new("Unit.Origin", "Responsable de la Unidad de origen", false, "Person/MoveOrganizationalPosition", "Person/UpdatePrimaryOrganizationalPosition"),
        new("Position.Origin", "Responsable de la Posición de origen", false, "Person/MoveOrganizationalPosition", "Person/UpdatePrimaryOrganizationalPosition"),
        new("Unit.Destination", "Responsable de la Unidad de destino", false, "Person/AssignOrganizationalPosition", "Person/MoveOrganizationalPosition", "Person/UpdatePrimaryOrganizationalPosition"),
        new("Position.Destination", "Responsable de la Posición de destino", false, "Person/AssignOrganizationalPosition", "Person/MoveOrganizationalPosition", "Person/UpdatePrimaryOrganizationalPosition"),
        new("Unit.LinkedAssignment", "Responsable de la Unidad de la asignación vinculada", false, "Person/RemoveAdditionalLaborRole"),
        new("Position.LinkedAssignment", "Responsable de la Posición de la asignación vinculada", false, "Person/RemoveAdditionalLaborRole"),
        new("Unit.TribeSponsor", "Responsable de la Unidad patrocinadora del Tribe", false, "AgileTribe"),
        new("Unit.MatrixScope", "Responsable de la Unidad del alcance de la Matriz", false, "SecurityMatrix"),
        new("Unit.Removed", "Responsable de la Unidad de la asignación retirada", false, "Person/RemoveOrganizationalAssignment"),
        new("Position.Removed", "Responsable de la Posición de la asignación retirada", false, "Person/RemoveOrganizationalAssignment"),
        new("Tribe.Owner", "Tribe Owner", false, "AgileTribe"),
        new("Tribe.SquadOwner", "Tribe Owner del Squad", false, "AgileSquad"),
        new("Squad.Technical", "Responsable técnico del Squad", false, "AgileSquad"),
        new("Squad.Functional", "Responsable funcional del Squad", false, "AgileSquad"),
        new("Squad.Product", "Product Owner del Squad", false, "AgileSquad"),
        new("Chapter.Lead", "Chapter Lead", false, "AgileChapter"),
        new("Guild.Lead", "Community Lead", false, "AgileGuild"),
        new("Matrix.Owner", "Responsable de la Matriz", false, "SecurityMatrix"),
        new("Campaign.Verifier", "Identidad verificadora de la Campaña", false, "CertificationCampaign", "AccessPolicyException"),
        new("Targets.ApplicationFunctional", "Responsables funcionales de las Aplicaciones afectadas", true, "Access", "AccessDeviation", "AccessPolicyException", "Person/SynchronizeAccess", "Account/SynchronizeAccess", "Account/Create", "Account/UpdateAttributes", "Account/Activate", "Account/Deactivate", "Account/Delete", "Account/UpdateConnectors", "TechnicalRole", "TechnicalPermission", "LaborRole/ChangeTechnicalComposition", "AgileRole/ChangeTechnicalComposition"),
        new("Targets.ApplicationTechnical", "Responsables técnicos de las Aplicaciones afectadas", true, "Access", "AccessDeviation", "AccessPolicyException", "Person/SynchronizeAccess", "Account/SynchronizeAccess", "Account/Create", "Account/UpdateAttributes", "Account/Activate", "Account/Deactivate", "Account/Delete", "Account/UpdateConnectors", "TechnicalRole", "TechnicalPermission", "LaborRole/ChangeTechnicalComposition", "AgileRole/ChangeTechnicalComposition"),
        new("Targets.ConnectorTechnical", "Responsables técnicos de los Conectores afectados", true, "Account/UpdateOwnership", "Access", "AccessDeviation", "AccessPolicyException", "Person/SynchronizeAccess", "Account/SynchronizeAccess", "Account/Create", "Account/UpdateAttributes", "Account/Activate", "Account/Deactivate", "Account/Delete", "Account/UpdateConnectors", "BusinessApplication/UpdateConnectors", "BusinessApplication/UpdateExternalIdentifier", "TechnicalRole", "TechnicalPermission", "LaborRole/ChangeTechnicalComposition", "AgileRole/ChangeTechnicalComposition"),
        new("Targets.PlatformTechnical", "Responsables técnicos de las Plataformas afectadas", true, "Access", "AccessDeviation", "AccessPolicyException", "Person/SynchronizeAccess", "Account/SynchronizeAccess", "Account/Create", "Account/UpdateConnectors", "BusinessApplication/UpdateConnectors", "BusinessApplication/UpdateExternalIdentifier", "TechnicalRole", "TechnicalPermission", "LaborRole/ChangeTechnicalComposition", "AgileRole/ChangeTechnicalComposition"),
        new("Targets.PlatformFunctional", "Responsables funcionales de las Plataformas afectadas", true, "Access", "AccessDeviation", "AccessPolicyException", "Person/SynchronizeAccess", "Account/SynchronizeAccess", "Account/Create", "Account/UpdateConnectors", "BusinessApplication/UpdateConnectors", "BusinessApplication/UpdateExternalIdentifier", "TechnicalRole", "TechnicalPermission", "LaborRole/ChangeTechnicalComposition", "AgileRole/ChangeTechnicalComposition"),
        new("Targets.PlatformSecurity", "Responsables de seguridad de las Plataformas afectadas", true, "Access", "AccessDeviation", "AccessPolicyException", "Person/SynchronizeAccess", "Account/SynchronizeAccess", "Account/Create", "Account/UpdateConnectors", "BusinessApplication/UpdateConnectors", "BusinessApplication/UpdateExternalIdentifier", "TechnicalRole", "TechnicalPermission", "LaborRole/ChangeTechnicalComposition", "AgileRole/ChangeTechnicalComposition")
    ];

    public static IReadOnlyList<ApprovalResponsibilityOption> Options(string entity, IReadOnlyList<string> operations, string? structureType = null)
    {
        if (operations.Count == 0) return [];
        var scopes = operations.Select(op => entity == "Access" ? new ModelChangePolicyScope(entity, op)
            : ModelBusinessActionCatalog.CanonicalScope(entity, op)).ToArray();
        var result = new List<ApprovalResponsibilityOption>();
        foreach (var source in Sources)
        {
            var unavailable = scopes.Where(scope => !Supports(source, scope, structureType)).ToArray();
            if (unavailable.Length == scopes.Length
                && (source.Id.EndsWith(".Proposed", StringComparison.Ordinal)
                    || source.Id.StartsWith("Targets.", StringComparison.Ordinal) && scopes.All(IsOrganizationalMove)
                    || !SourcesForEntity(source, scopes))) continue;
            result.Add(new(source.Id, source.Label, source.Multiple, unavailable.Length == 0 ? null
                : "No disponible para " + string.Join(", ", unavailable.Select(scope =>
                    ModelBusinessActionCatalog.Find(scope.EntityType, scope.OperationType)?.OperationLabel ?? scope.OperationType)) + "."));
        }
        if (structureType is null && scopes.All(IsStructureConfiguration))
            result.Add(new(ByStructureType, "Responsabilidad según el tipo de estructura", false, null));
        return result;
    }

    private static bool SourcesForEntity(Source source, IReadOnlyList<ModelChangePolicyScope> scopes) => scopes.Any(scope =>
        source.Scopes.Any(item => item == scope.EntityType || item.StartsWith(scope.EntityType + "/", StringComparison.Ordinal)));

    private static bool Supports(Source source, ModelChangePolicyScope scope, string? structureType)
    {
        if (source.Scopes.Contains(scope.EntityType + "/" + scope.OperationType)) return true;
        if (structureType is not null && IsStructureConfiguration(scope) && source.Scopes.Contains("Agile" + structureType)) return true;
        if (scope.EntityType == "Person" && scope.OperationType.Contains("Agile", StringComparison.Ordinal)
            && StructureTypes.Any(type => scope.OperationType.EndsWith(type, StringComparison.Ordinal) && source.Scopes.Contains("Agile" + type))) return true;
        if (scope.OperationType == "Create")
            return source.Id.StartsWith("Targets.", StringComparison.Ordinal) && source.Scopes.Contains(scope.EntityType)
                && scope.EntityType is "TechnicalRole" or "TechnicalPermission";
        if (scope.EntityType == "OrganizationUnit" && scope.OperationType == "Move" && source.Id == "Unit.Parent") return false;
        return source.Scopes.Contains(scope.EntityType);
    }

    private static bool IsStructureConfiguration(ModelChangePolicyScope scope) => scope.EntityType == "AgileRole" && scope.OperationType is
        "AssignStructureRole" or "ActivateStructureRole" or "DeactivateStructureRole" or "ChangeTechnicalComposition" or "UpdateStructureRoleValidity" or "RemoveStructureRole";

    private static bool IsOrganizationalMove(ModelChangePolicyScope scope) => scope.EntityType == "Person"
        && scope.OperationType is "MoveOrganizationalPosition" or "UpdatePrimaryOrganizationalPosition";

    private sealed record Source(string Id, string Label, bool Multiple, params string[] Scopes);
}
