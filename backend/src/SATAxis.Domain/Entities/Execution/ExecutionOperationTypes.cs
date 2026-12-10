namespace SATAxis.Domain.Entities;

public static class ExecutionOperationTypes
{
    public const string AcceptRisk = "AcceptRisk";
    public const string MarkFalsePositive = "MarkFalsePositive";
    public const string SynchronizeAccess = "SynchronizeAccess";
    public const string Create = "Create";
    public const string UpdateAttributes = "UpdateAttributes";
    public const string RotateCredentials = "RotateCredentials";
    public const string Move = "Move";
    public const string Activate = "Activate";
    public const string Deactivate = "Deactivate";
    public const string Expire = "Expire";
    public const string Delete = "Delete";
    public const string AssignRelation = "AssignRelation";
    public const string RemoveRelation = "RemoveRelation";
    public const string ChangeTechnicalComposition = "ChangeTechnicalComposition";
    public const string Reconcile = "Reconcile";
    public const string Grant = "Grant";
    public const string Revoke = "Revoke";
    public const string Query = "Query";
    public const string Verify = "Verify";
    public const string PublishVersion = "PublishVersion";
    public const string ExtendValidity = "ExtendValidity";
    public const string UpdateSystemAssignments = "UpdateSystemAssignments";
    public const string UpdateSystemRoles = "UpdateSystemRoles";
    public const string UpdateSystemGroups = "UpdateSystemGroups";
    public const string UpdateSystemPermissions = "UpdateSystemPermissions";
    public const string ActivateStructureRole = "ActivateStructureRole";
    public const string AddAdditionalLaborRole = "AddAdditionalLaborRole";
    public const string AddContextualLaborRole = "AddContextualLaborRole";
    public const string AddLaborRole = "AddLaborRole";
    public const string AddPosition = "AddPosition";
    public const string AssignAgileRoleInChapter = "AssignAgileRoleInChapter";
    public const string AssignAgileRoleInGuild = "AssignAgileRoleInGuild";
    public const string AssignAgileRoleInSquad = "AssignAgileRoleInSquad";
    public const string AssignAgileRoleInTribe = "AssignAgileRoleInTribe";
    public const string AssignIdentity = "AssignIdentity";
    public const string AssignOrganizationalPosition = "AssignOrganizationalPosition";
    public const string AssignStructureRole = "AssignStructureRole";
    public const string CancelOrganizationalSchedule = "CancelOrganizationalSchedule";
    public const string CancelSchedule = "CancelSchedule";
    public const string DeactivateStructureRole = "DeactivateStructureRole";
    public const string ExtendAgileAssignment = "ExtendAgileAssignment";
    public const string ExtendAgileAssignmentInChapter = "ExtendAgileAssignmentInChapter";
    public const string ExtendAgileAssignmentInGuild = "ExtendAgileAssignmentInGuild";
    public const string ExtendAgileAssignmentInSquad = "ExtendAgileAssignmentInSquad";
    public const string ExtendAgileAssignmentInTribe = "ExtendAgileAssignmentInTribe";
    public const string MoveOrganizationalPosition = "MoveOrganizationalPosition";
    public const string PauseSchedule = "PauseSchedule";
    public const string RemoveAdditionalLaborRole = "RemoveAdditionalLaborRole";
    public const string RemoveAgileAssignmentInChapter = "RemoveAgileAssignmentInChapter";
    public const string RemoveAgileAssignmentInGuild = "RemoveAgileAssignmentInGuild";
    public const string RemoveAgileAssignmentInSquad = "RemoveAgileAssignmentInSquad";
    public const string RemoveAgileAssignmentInTribe = "RemoveAgileAssignmentInTribe";
    public const string RemoveContextualLaborRole = "RemoveContextualLaborRole";
    public const string RemoveIdentityAssignment = "RemoveIdentityAssignment";
    public const string RemoveLaborRole = "RemoveLaborRole";
    public const string RemoveOrganizationalAssignment = "RemoveOrganizationalAssignment";
    public const string RemovePosition = "RemovePosition";
    public const string RemoveStructureRole = "RemoveStructureRole";
    public const string ResumeSchedule = "ResumeSchedule";
    public const string RunManually = "RunManually";
    public const string Schedule = "Schedule";
    public const string UpdateConnectors = "UpdateConnectors";
    public const string UpdateExternalIdentifier = "UpdateExternalIdentifier";
    public const string UpdateMainAccount = "UpdateMainAccount";
    public const string UpdateOwnership = "UpdateOwnership";
    public const string UpdatePrimaryOrganizationalPosition = "UpdatePrimaryOrganizationalPosition";
    public const string UpdateStructureRoleValidity = "UpdateStructureRoleValidity";

    public static readonly string[] All =
    {
        AcceptRisk,
        MarkFalsePositive,
        SynchronizeAccess,
        Create,
        UpdateAttributes,
        RotateCredentials,
        Move,
        Activate,
        Deactivate,
        Expire,
        Delete,
        AssignRelation,
        RemoveRelation,
        ChangeTechnicalComposition,
        Reconcile,
        Grant,
        Revoke,
        Query,
        Verify,
        PublishVersion,
        ExtendValidity,
        UpdateSystemAssignments,
        UpdateSystemRoles,
        UpdateSystemGroups,
        UpdateSystemPermissions,
        ActivateStructureRole,
        AddAdditionalLaborRole,
        AddContextualLaborRole,
        AddLaborRole,
        AddPosition,
        AssignAgileRoleInChapter,
        AssignAgileRoleInGuild,
        AssignAgileRoleInSquad,
        AssignAgileRoleInTribe,
        AssignIdentity,
        AssignOrganizationalPosition,
        AssignStructureRole,
        CancelOrganizationalSchedule,
        CancelSchedule,
        DeactivateStructureRole,
        ExtendAgileAssignment,
        ExtendAgileAssignmentInChapter,
        ExtendAgileAssignmentInGuild,
        ExtendAgileAssignmentInSquad,
        ExtendAgileAssignmentInTribe,
        MoveOrganizationalPosition,
        PauseSchedule,
        RemoveAdditionalLaborRole,
        RemoveAgileAssignmentInChapter,
        RemoveAgileAssignmentInGuild,
        RemoveAgileAssignmentInSquad,
        RemoveAgileAssignmentInTribe,
        RemoveContextualLaborRole,
        RemoveIdentityAssignment,
        RemoveLaborRole,
        RemoveOrganizationalAssignment,
        RemovePosition,
        RemoveStructureRole,
        ResumeSchedule,
        RunManually,
        Schedule,
        UpdateConnectors,
        UpdateExternalIdentifier,
        UpdateMainAccount,
        UpdateOwnership,
        UpdatePrimaryOrganizationalPosition,
        UpdateStructureRoleValidity
    };
}
