namespace SATAxis.Domain.Entities;

public static class ExecutionQueueTypes
{
    public const string AccountRecipientRetentionReview = "AccountRecipientRetentionReview";
    public const string CertificationCampaign = "CertificationCampaign";
    public const string PermissionImport = "PermissionImport";
    public const string GrantPermission = "GrantPermission";
    public const string RevokePermission = "RevokePermission";
    public const string LaborRoleAssignment = "LaborRoleAssignment";
    public const string LaborRoleRemoval = "LaborRoleRemoval";
    public const string PositionModelApplication = "PositionModelApplication";
    public const string RoleModelApplication = "RoleModelApplication";
    public const string LaborRoleModelApplication = "LaborRoleModelApplication";
    public const string PermissionModelApplication = "PermissionModelApplication";
    public const string AgileRoleModelApplication = "AgileRoleModelApplication";
    public const string AgileStructureModelApplication = "AgileStructureModelApplication";
    public const string PersonAgileRoleAssignmentApplication = "PersonAgileRoleAssignmentApplication";
    public const string PersonAgileRoleAssignmentRemoval = "PersonAgileRoleAssignmentRemoval";
    public const string AgilePersonLifecycle = "AgilePersonLifecycle";
    public const string OrganizationUnitPositionLifecycle = "OrganizationUnitPositionLifecycle";
    public const string FormalOrganizationLifecycle = "FormalOrganizationLifecycle";
    public const string TechnicalCatalogLifecycle = "TechnicalCatalogLifecycle";
    public const string OperationalCatalogLifecycle = "OperationalCatalogLifecycle";
    public const string AccessModelReconciliation = "AccessModelReconciliation";
    public const string AccessModelPersonReconciliation = "AccessModelPersonReconciliation";
    public const string LogicalAccountRequirement = "LogicalAccountRequirement";
    public const string ResolveLogicalAccountRequirement = "ResolveLogicalAccountRequirement";
    public const string AccessRemediationExecution = "AccessRemediationExecution";
    public const string AccessRemediationObservation = "AccessRemediationObservation";
    public const string ConnectorRead = "ConnectorRead";
    public const string ReportGeneration = "ReportGeneration";
    public const string Notification = "Notification";
    public const string ScheduledJob = "ScheduledJob";

    public static bool UsesPerPersonReconciliationChildren(string? jobType, string? entityType = null)
    {
        return string.Equals(jobType, PositionModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, RoleModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, LaborRoleModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, PermissionModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, AgileRoleModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, AgileStructureModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, AccessModelReconciliation, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, FormalOrganizationLifecycle, StringComparison.OrdinalIgnoreCase)
               && (string.Equals(entityType, nameof(PositionLaborRole), StringComparison.OrdinalIgnoreCase)
                   || string.Equals(entityType, nameof(OrganizationUnitPositionLaborRole), StringComparison.OrdinalIgnoreCase));
    }

    public static bool RequiresCompletedParent(string? jobType)
    {
        return string.Equals(jobType, AccessRemediationExecution, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ResolveLogicalAccountRequirement, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, AccessModelPersonReconciliation, StringComparison.OrdinalIgnoreCase);
    }
}
