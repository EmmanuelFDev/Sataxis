using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DirectModelChangeInventoryTests
{
    // Inventario independiente de la regla de ejecución. Una acción nueva exige revisar
    // sus productores y sus efectos, incluso si comparte política con otra acción.
    // La sintaxis operación=entidad/acción identifica las autoridades compartidas.
    private static readonly (string Entity, string Actions)[] Inventory =
    [
        ("ActionGovernancePolicy", "Create UpdateAttributes Activate Deactivate Delete"),
        ("AccessGovernancePolicy", "Create UpdateAttributes Activate Deactivate Delete"),
        ("BusinessApplication", "Activate Create Deactivate Delete UpdateAttributes UpdateConnectors UpdateExternalIdentifier"),
        ("CertificationCampaign", "CancelSchedule Create RunManually Delete UpdateAttributes PauseSchedule Schedule ResumeSchedule"),
        ("CostCenter", "Activate Create Deactivate Delete UpdateAttributes"),
        ("AgileChapter", "Activate ActivateStructureRole=AgileRole/ActivateStructureRole AssignStructureRole=AgileRole/AssignStructureRole ExtendAgileAssignment=Person/ExtendAgileAssignmentInChapter AssignIdentity=Person/AssignAgileRoleInChapter Create Deactivate DeactivateStructureRole=AgileRole/DeactivateStructureRole Delete UpdateAttributes ChangeTechnicalComposition=AgileRole/ChangeTechnicalComposition UpdateStructureRoleValidity=AgileRole/UpdateStructureRoleValidity RemoveStructureRole=AgileRole/RemoveStructureRole RemoveIdentityAssignment=Person/RemoveAgileAssignmentInChapter"),
        ("Connector", "Activate Create Deactivate Delete UpdateAttributes"),
        ("TechnicalConnection", "Activate RotateCredentials Create Deactivate Delete UpdateAttributes"),
        ("Account", "Activate Create Deactivate Delete UpdateAttributes UpdateConnectors UpdateMainAccount UpdateOwnership SynchronizeAccess"),
        ("AccessDeviation", "Grant Revoke AcceptRisk MarkFalsePositive"),
        ("Person", "SynchronizeAccess Activate AddAdditionalLaborRole ExtendAgileAssignmentInChapter ExtendAgileAssignmentInGuild ExtendAgileAssignmentInSquad ExtendAgileAssignmentInTribe AssignAgileRoleInChapter AssignAgileRoleInGuild AssignAgileRoleInSquad AssignAgileRoleInTribe AssignOrganizationalPosition CancelOrganizationalSchedule Create Deactivate Delete UpdateAttributes UpdatePrimaryOrganizationalPosition RemoveAdditionalLaborRole RemoveAgileAssignmentInChapter RemoveAgileAssignmentInGuild RemoveAgileAssignmentInSquad RemoveAgileAssignmentInTribe RemoveOrganizationalAssignment MoveOrganizationalPosition"),
        ("ScheduledJob", "RunManually Activate Create Deactivate Delete UpdateAttributes"),
        ("ReportDefinition", "Activate Create Deactivate Delete UpdateAttributes"),
        ("Company", "Create UpdateAttributes"),
        ("AccessPolicyException", "Grant UpdateAttributes ExtendValidity Revoke"),
        ("SysGroup", "Activate Create Deactivate Delete UpdateAttributes UpdateSystemRoles UpdateSystemAssignments=SysUser/UpdateSystemAssignments"),
        ("MatrixGroup", "Create Delete UpdateAttributes"),
        ("AgileGuild", "Activate ActivateStructureRole=AgileRole/ActivateStructureRole AssignStructureRole=AgileRole/AssignStructureRole ExtendAgileAssignment=Person/ExtendAgileAssignmentInGuild AssignIdentity=Person/AssignAgileRoleInGuild Create Deactivate DeactivateStructureRole=AgileRole/DeactivateStructureRole Delete UpdateAttributes ChangeTechnicalComposition=AgileRole/ChangeTechnicalComposition UpdateStructureRoleValidity=AgileRole/UpdateStructureRoleValidity RemoveStructureRole=AgileRole/RemoveStructureRole RemoveIdentityAssignment=Person/RemoveAgileAssignmentInGuild"),
        ("SecurityMatrix", "Create Delete UpdateAttributes PublishVersion"),
        ("TechnicalPermission", "Activate Create Deactivate Delete UpdateAttributes"),
        ("MatrixTemplate", "Create Delete UpdateAttributes"),
        ("TechnicalPlatform", "Activate Create Deactivate Delete UpdateAttributes"),
        ("Position", "Activate AddLaborRole Create Deactivate Delete UpdateAttributes RemoveLaborRole"),
        ("BusinessProcess", "Activate Create Deactivate Delete UpdateAttributes"),
        ("SoDRule", "Activate Create Deactivate Delete UpdateAttributes"),
        ("AgileRole", "Activate ActivateStructureRole AssignStructureRole ExtendAgileAssignmentInChapter=Person/ExtendAgileAssignmentInChapter ExtendAgileAssignmentInGuild=Person/ExtendAgileAssignmentInGuild ExtendAgileAssignmentInSquad=Person/ExtendAgileAssignmentInSquad ExtendAgileAssignmentInTribe=Person/ExtendAgileAssignmentInTribe AssignAgileRoleInChapter=Person/AssignAgileRoleInChapter AssignAgileRoleInGuild=Person/AssignAgileRoleInGuild AssignAgileRoleInSquad=Person/AssignAgileRoleInSquad AssignAgileRoleInTribe=Person/AssignAgileRoleInTribe Create Deactivate DeactivateStructureRole Delete UpdateAttributes ChangeTechnicalComposition UpdateStructureRoleValidity RemoveStructureRole RemoveAgileAssignmentInChapter=Person/RemoveAgileAssignmentInChapter RemoveAgileAssignmentInGuild=Person/RemoveAgileAssignmentInGuild RemoveAgileAssignmentInSquad=Person/RemoveAgileAssignmentInSquad RemoveAgileAssignmentInTribe=Person/RemoveAgileAssignmentInTribe"),
        ("SysRole", "Activate Create Deactivate Delete UpdateAttributes UpdateSystemPermissions UpdateSystemAssignments=SysUser/UpdateSystemAssignments UpdateSystemGroups=SysGroup/UpdateSystemRoles"),
        ("LaborRole", "Activate Create Deactivate Delete UpdateAttributes ChangeTechnicalComposition"),
        ("TechnicalRole", "Activate Create Deactivate Delete UpdateAttributes ChangeTechnicalComposition"),
        ("AgileSquad", "Activate ActivateStructureRole=AgileRole/ActivateStructureRole AssignStructureRole=AgileRole/AssignStructureRole ExtendAgileAssignment=Person/ExtendAgileAssignmentInSquad AssignIdentity=Person/AssignAgileRoleInSquad Create Deactivate DeactivateStructureRole=AgileRole/DeactivateStructureRole Delete UpdateAttributes ChangeTechnicalComposition=AgileRole/ChangeTechnicalComposition UpdateStructureRoleValidity=AgileRole/UpdateStructureRoleValidity RemoveStructureRole=AgileRole/RemoveStructureRole RemoveIdentityAssignment=Person/RemoveAgileAssignmentInSquad"),
        ("OrganizationUnitType", "Activate Create Deactivate Delete UpdateAttributes"),
        ("AgileTribe", "Activate ActivateStructureRole=AgileRole/ActivateStructureRole AssignStructureRole=AgileRole/AssignStructureRole ExtendAgileAssignment=Person/ExtendAgileAssignmentInTribe AssignIdentity=Person/AssignAgileRoleInTribe Create Deactivate DeactivateStructureRole=AgileRole/DeactivateStructureRole Delete UpdateAttributes ChangeTechnicalComposition=AgileRole/ChangeTechnicalComposition UpdateStructureRoleValidity=AgileRole/UpdateStructureRoleValidity RemoveStructureRole=AgileRole/RemoveStructureRole RemoveIdentityAssignment=Person/RemoveAgileAssignmentInTribe"),
        ("OrganizationUnit", "Activate AddPosition AddContextualLaborRole Create Deactivate Delete UpdateAttributes Move RemovePosition RemoveContextualLaborRole"),
        ("SysUser", "Activate Create Deactivate Delete UpdateAttributes UpdateSystemAssignments"),
    ];

    [Fact]
    public void EveryEntryAndAliasKeepsItsOwnBusinessActionAndCanonicalAuthority()
    {
        var expected = new Dictionary<ModelChangePolicyScope, string>();
        foreach (var (entity, actions) in Inventory)
        foreach (var action in actions.Split(' '))
        {
            var pair = action.Split('=');
            var scope = new ModelChangePolicyScope(entity, pair[0]);
            expected.Add(scope, pair.Length == 1 ? scope.Key : pair[1]);
        }

        Assert.Equal(260, expected.Count);
        Assert.Equal(expected.Count, ModelBusinessActionCatalog.All.Count);
        foreach (var (scope, authority) in expected)
        {
            var definition = ModelBusinessActionCatalog.Find(scope.EntityType, scope.OperationType);
            Assert.NotNull(definition);
            Assert.Contains(definition, ModelBusinessActionCatalog.All);
            Assert.Equal(authority, definition.PolicyKey);
            Assert.Equal(authority, ModelBusinessActionCatalog.CanonicalScope(scope.EntityType, scope.OperationType).Key);
        }

        var resolved = ModelBusinessActionCatalog.DistinctScopes(expected.Keys);
        Assert.Equal(209, resolved.Count);
        Assert.Equal(expected.Values.Distinct().Order(), resolved.Select(x => x.Key).Order());
        Assert.Throws<InvalidOperationException>(() =>
            ModelBusinessActionCatalog.CanonicalScope("SysGroup", "UnknownAction"));
    }
}
