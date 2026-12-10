using SATAxis.Application.Agile;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Batch;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Worker.QueueProcessing;

public sealed partial class AccessImpactQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly IManualBusinessActionService? _manualActions;
    private readonly IAgileEnterpriseService? _agileEnterprise;
    private readonly IPersonIntegralCreationService? _personCreation;
    private readonly IAccessImpactService _impact;
    private readonly IAccessRemediationObservationExecutor? _observation;
    private readonly IAccessImpactPopulationQuery _population;
    private readonly IGovernancePolicyModelService? _governancePolicyModels;
    private readonly IOrganizationUnitPositionLifecycleService _organizationUnitPositions;
    private readonly IFormalOrganizationLifecycleService _formalOrganization;
    private readonly IFormalOrganizationRelationshipLifecycleService _formalRelationships;
    private readonly IPersonOrganizationalAssignmentLifecycleService _organizationalAssignments;
    private readonly ITechnicalCatalogLifecycleService _technicalCatalog;
    private readonly IScheduledJobService? _scheduledJobs;
    private readonly IReportService? _reports;
    private readonly ICertificationCampaignApplicationService? _certificationCampaigns;
    private readonly ICertificationWorkbenchApplicationService? _certificationWorkbench;
    private readonly IMatrixGroupManagementService? _matrixGroups;
    private readonly IMatrixTemplateApplicationService? _matrixTemplates;
    private readonly ISecurityMatrixService? _securityMatrices;
    private readonly IAccessPolicyExceptionLifecycleService? _accessPolicyExceptions;
    private readonly ISoDRuleLifecycleService? _soDRules;
    private readonly ISysUserSecurityAssignmentService? _sysUsers;
    private readonly ISysSecurityCatalogService? _sysSecurityCatalog;
    private readonly PopulationPersonOperationExecutor? _populationPersonOperations;
    private readonly IExecutionQueueService? _executionQueue;
    private readonly ITechnicalAccessModelService? _technicalModels;
    private readonly IAccountIdentityApplicationService? _accountIdentity;
    private readonly IPositionLaborRoleModelService? _positionModels;
    private readonly IBusinessApplicationManagementService? _businessApplications;
    private readonly ISoDActivationGuard? _sodActivationGuard;
    private readonly IMainAccountService? _mainAccounts;
    private readonly ICompanyModelService? _companies;
    private readonly IAccountModelService? _accountModels;
    private readonly IAccountDiscoveryOwnershipApplicationService? _discoveredOwnership;
    private readonly IOrganizationUnitTypeModelService? _organizationUnitTypes;
    private readonly IBusinessProcessModelService? _businessProcesses;
    private readonly ICostCenterApplicationService? _costCenters;
    private readonly IOrganizationTreeAdministrationService? _organizationUnits;
    private readonly ITechnicalPlatformModelService? _technicalPlatforms;
    private readonly IConnectorConsoleApplicationService? _connectorModels;
    private readonly ITechnicalConnectionConsoleApplicationService? _connectionModels;
    private readonly IConnectorOperationConfigurationService? _connectorOperations;

    public AccessImpactQueueJobHandler(
        IAccessImpactService impact,
        IAccessImpactPopulationQuery population,
        IOrganizationUnitPositionLifecycleService organizationUnitPositions,
        IFormalOrganizationLifecycleService formalOrganization,
        IFormalOrganizationRelationshipLifecycleService formalRelationships,
        IPersonOrganizationalAssignmentLifecycleService organizationalAssignments,
        ITechnicalCatalogLifecycleService technicalCatalog,
        IScheduledJobService? scheduledJobs = null,
        IReportService? reports = null,
        IMatrixTemplateApplicationService? matrixTemplates = null,
        ISecurityMatrixService? securityMatrices = null,
        IMatrixGroupManagementService? matrixGroups = null,
        ICertificationCampaignApplicationService? certificationCampaigns = null,
        IAccessPolicyExceptionLifecycleService? accessPolicyExceptions = null,
        ISoDRuleLifecycleService? soDRules = null,
        ISysUserSecurityAssignmentService? sysUsers = null,
        ISysSecurityCatalogService? sysSecurityCatalog = null,
        IAccessRemediationObservationExecutor? observation = null,
        PopulationPersonOperationExecutor? populationPersonOperations = null,
        IExecutionQueueService? executionQueue = null,
        ITechnicalAccessModelService? technicalModels = null,
        IAccountIdentityApplicationService? accountIdentity = null,
        IPositionLaborRoleModelService? positionModels = null,
        IBusinessApplicationManagementService? businessApplications = null,
        ISoDActivationGuard? sodActivationGuard = null,
        IMainAccountService? mainAccounts = null,
        IAgileEnterpriseService? agileEnterprise = null,
        ICompanyModelService? companies = null,
        IAccountModelService? accountModels = null,
        IAccountDiscoveryOwnershipApplicationService? discoveredOwnership = null,
        IOrganizationUnitTypeModelService? organizationUnitTypes = null,
        IBusinessProcessModelService? businessProcesses = null,
        ICostCenterApplicationService? costCenters = null,
        IOrganizationTreeAdministrationService? organizationUnits = null,
        ITechnicalPlatformModelService? technicalPlatforms = null,
        IConnectorConsoleApplicationService? connectorModels = null,
        ITechnicalConnectionConsoleApplicationService? connectionModels = null,
        IConnectorOperationConfigurationService? connectorOperations = null,
        ICertificationWorkbenchApplicationService? certificationWorkbench = null,
        IPersonIntegralCreationService? personCreation = null,
        IManualBusinessActionService? manualActions = null,
        IGovernancePolicyModelService? governancePolicyModels = null
    )
    {
        _manualActions = manualActions;
        _governancePolicyModels = governancePolicyModels;
        _agileEnterprise = agileEnterprise;
        _personCreation = personCreation;
        _organizationUnitTypes = organizationUnitTypes;
        _businessProcesses = businessProcesses;
        _costCenters = costCenters;
        _organizationUnits = organizationUnits;
        _technicalPlatforms = technicalPlatforms;
        _connectorModels = connectorModels;
        _connectionModels = connectionModels;
        _connectorOperations = connectorOperations;
        _impact = impact;
        _observation = observation;
        _population = population;
        _organizationUnitPositions = organizationUnitPositions;
        _formalOrganization = formalOrganization;
        _formalRelationships = formalRelationships;
        _organizationalAssignments = organizationalAssignments;
        _technicalCatalog = technicalCatalog;
        _scheduledJobs = scheduledJobs;
        _reports = reports;
        _certificationCampaigns = certificationCampaigns;
        _certificationWorkbench = certificationWorkbench;
        _matrixGroups = matrixGroups;
        _matrixTemplates = matrixTemplates;
        _securityMatrices = securityMatrices;
        _accessPolicyExceptions = accessPolicyExceptions;
        _soDRules = soDRules;
        _sysUsers = sysUsers;
        _sysSecurityCatalog = sysSecurityCatalog;
        _populationPersonOperations = populationPersonOperations;
        _executionQueue = executionQueue;
        _technicalModels = technicalModels;
        _accountIdentity = accountIdentity;
        _positionModels = positionModels;
        _businessApplications = businessApplications;
        _sodActivationGuard = sodActivationGuard;
        _mainAccounts = mainAccounts;
        _companies = companies;
        _accountModels = accountModels;
        _discoveredOwnership = discoveredOwnership;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, ExecutionQueueTypes.LaborRoleAssignment, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.LaborRoleRemoval, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.GrantPermission, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.RevokePermission, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.PositionModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.RoleModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.LaborRoleModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.PermissionModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AgileRoleModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AgileStructureModelApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.PersonAgileRoleAssignmentApplication, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AgilePersonLifecycle, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.OrganizationUnitPositionLifecycle, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.FormalOrganizationLifecycle, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.TechnicalCatalogLifecycle, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.OperationalCatalogLifecycle, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AccessModelReconciliation, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AccessModelPersonReconciliation, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.ResolveLogicalAccountRequirement, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AccessRemediationExecution, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, ExecutionQueueTypes.AccessRemediationObservation, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await HandleCoreAsync(context, cancellationToken);
        }
        catch (Exception error) when (FindPersonFunctionConflict(error) is not null)
        {
            throw new SataxisExecutionException(
                "PERSON_FUNCTION_CONFLICT",
                FindPersonFunctionConflict(error)!.Message,
                retryable: false,
                userAction: "Revise las funciones de la Identidad y la política global antes de volver a solicitar el cambio.",
                innerException: error);
        }
    }

    private static SATAxis.Application.Common.PersonFunctionConflictException? FindPersonFunctionConflict(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is SATAxis.Application.Common.PersonFunctionConflictException conflict) return conflict;
        return null;
    }

    private async Task<object> HandleCoreAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        if (context.Item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            var result = await (_accountModels ?? throw new InvalidOperationException("No está disponible el servicio del modelo de Cuenta."))
                .ResolveLogicalAccountRequirementByInternalIdAsync(context.Item.Id, cancellationToken);
            context.MarkAuthoritativeResultCommitted();
            return result;
        }
        if (context.Item.EntityType.StartsWith("AccessPolicyExceptionExpiration:", StringComparison.Ordinal))
        {
            if (!DateTimeOffset.TryParse(context.Payload.GetString("expirationAt", ""), out var expirationAt))
                throw new InvalidOperationException("La tarea de vencimiento de excepción no conserva una fecha válida.");
            if (expirationAt > DateTimeOffset.UtcNow)
                throw new InvalidOperationException("La excepción todavía está vigente; su reconciliación de vencimiento no puede ejecutarse antes de tiempo.");
        }
        IReadOnlyList<long>? technicalModelPeople = null;
        if (context.Payload.GetString("operationVariant", "") == "TechnicalModelProposal")
        {
            if (!context.Payload.GetBool("execute", true) || context.Payload.GetBool("dryRun", false))
                return new { success = true, planningOnly = true, message = "Simulación de la propuesta técnica; no se aplicó el modelo ni se verificaron accesos físicos." };
            if (_technicalModels is null)
                throw new InvalidOperationException("El servicio de propuestas técnicas no está disponible para aplicar esta tarea.");
            await context.EnsureCanContinueAsync(cancellationToken);
            if (ContainsActivation(context))
                await _technicalModels.PrepareActivationPopulationCheckpointByInternalTaskIdAsync(
                    context.Item.Id, cancellationToken);
            technicalModelPeople = await ExecuteActivationGuardedAsync(
                context,
                ct => _technicalModels.ApplyProposedModelByInternalTaskIdAsync(context.Item.Id, ct),
                cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.AccessRemediationObservation, StringComparison.OrdinalIgnoreCase))
        {
            if (_observation is null) throw new InvalidOperationException("El ejecutor de consultas de acceso no está disponible.");
            await context.UpdateProgressAsync(15, 0, 1, "Consultando el acceso actual sin modificaciones", cancellationToken);
            await context.EnsureCanContinueAsync(cancellationToken);
            var result = await _observation.ObserveAsync(context.Item.Id, context.Item.LockedByWorkerName, cancellationToken);
            if (result.Status != AccessRemediationStatuses.Verified)
                throw new SataxisExecutionException("ACCESS_REMEDIATION_OBSERVATION_FAILED", result.Message,
                    retryable: false, userAction: "Revise la evidencia de consulta. Un fallo no confirma ausencia ni autoriza reenviar la modificación.",
                    resultJson: JsonSerializer.Serialize(result));
            if (result.Mode is "ManualFailureRecovery" or "ExternalOutcomeRecovery")
            {
                context.MarkAuthoritativeResultCommitted();
                return result;
            }
            return result;
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.AccessRemediationExecution, StringComparison.OrdinalIgnoreCase))
        {
            return await ExecuteAccessRemediationTaskAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.AccessModelPersonReconciliation, StringComparison.OrdinalIgnoreCase))
        {
            return await ExecuteAccessModelPersonReconciliationAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.LaborRoleAssignment, StringComparison.OrdinalIgnoreCase))
        {
            return await AssignLaborRoleAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.LaborRoleRemoval, StringComparison.OrdinalIgnoreCase))
        {
            return await RemoveLaborRoleAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.GrantPermission, StringComparison.OrdinalIgnoreCase)
            || string.Equals(context.Item.JobType, ExecutionQueueTypes.RevokePermission, StringComparison.OrdinalIgnoreCase))
        {
            return await ExecutePermissionTaskAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.PositionModelApplication, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyPositionModelForPopulationAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.RoleModelApplication, StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(context.Item.OperationType, ExecutionOperationTypes.Delete, StringComparison.OrdinalIgnoreCase))
            {
                return await ApplyTechnicalModelDeleteForPopulationAsync(context, isRole: true, cancellationToken);
            }
            return await ApplyRoleModelForPopulationAsync(context, cancellationToken, technicalModelPeople);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.PermissionModelApplication, StringComparison.OrdinalIgnoreCase)
            && string.Equals(context.Item.OperationType, ExecutionOperationTypes.Delete, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyTechnicalModelDeleteForPopulationAsync(context, isRole: false, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.PersonAgileRoleAssignmentApplication, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyPersonAgileRoleAssignmentAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval, StringComparison.OrdinalIgnoreCase))
        {
            return await RemovePersonAgileRoleAssignmentAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.AgilePersonLifecycle, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyPersonAgileLifecycleAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.OrganizationUnitPositionLifecycle, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyOrganizationUnitPositionLifecycleAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.FormalOrganizationLifecycle, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyFormalOrganizationLifecycleAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.TechnicalCatalogLifecycle, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyTechnicalCatalogLifecycleAsync(context, cancellationToken);
        }
        if (string.Equals(context.Item.JobType, ExecutionQueueTypes.OperationalCatalogLifecycle, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyOperationalCatalogLifecycleAsync(context, cancellationToken);
        }
        return await ApplyGenericModelForPopulationAsync(context, cancellationToken, technicalModelPeople);
    }

    private async Task<object> ApplyOperationalCatalogLifecycleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        if (context.Item.EntityType is nameof(ActionGovernancePolicy) or nameof(AccessGovernancePolicy))
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await (_governancePolicyModels ?? throw new InvalidOperationException("No está disponible el gobierno de políticas."))
                .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó el cambio aprobado de la política de gobierno." };
        }
        if (context.Payload.GetString("operationVariant", "") == "ManualBusinessAction")
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            return await (_manualActions ?? throw new InvalidOperationException("No está disponible el gobierno de operaciones manuales."))
                .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
        }
        if (context.Item.OperationType != ExecutionOperationTypes.Delete)
        {
            if (context.Item.EntityType == nameof(CertificationCampaign))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_certificationWorkbench ?? throw new InvalidOperationException("No está disponible el gobierno de Campañas de Certificación."))
                    .ApplyScheduleByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la intención de agenda de la Campaña de Certificación." };
            }
            if (context.Item.EntityType == nameof(SecurityMatrix) && context.Item.OperationType == ExecutionOperationTypes.UpdateAttributes)
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_securityMatrices ?? throw new InvalidOperationException("No está disponible el gobierno de Matrices de Seguridad.")).ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la definición efectiva de la Matriz de Seguridad." };
            }
            if (context.Item.EntityType == nameof(SysUser))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_sysUsers ?? throw new InvalidOperationException("No está disponible el gobierno de Usuarios.")).ApplyModelByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó el Usuario con todas sus asignaciones aprobadas." };
            }
            if (context.Item.EntityType == nameof(MatrixGroup))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_matrixGroups ?? throw new InvalidOperationException("No está disponible el gobierno de Grupos de Matrices.")).ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la definición completa del Grupo de Matrices." };
            }
            if (context.Item.EntityType == nameof(MatrixTemplate))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_matrixTemplates ?? throw new InvalidOperationException("No está disponible el gobierno de Plantillas.")).ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la Plantilla y sus Campos completos." };
            }
            if (context.Item.EntityType == nameof(SoDRule))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_soDRules ?? throw new InvalidOperationException("No está disponible el gobierno de reglas SoD.")).ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la definición completa de la regla SoD." };
            }
        }
        if (context.Item.EntityType is nameof(SysGroup) or nameof(SysRole)
            && context.Item.OperationType != ExecutionOperationTypes.Delete)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await (_sysSecurityCatalog ?? throw new InvalidOperationException("No está disponible el gobierno de seguridad interna."))
                .ApplyModelByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó la definición completa de seguridad interna." };
        }
        if (context.Item.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate)
        {
            if (context.Item.EntityType == nameof(ScheduledJob))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_scheduledJobs ?? throw new InvalidOperationException("No está disponible el gobierno de procesos programados.")).ApplyConfigurationByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la configuración completa del proceso programado." };
            }
            if (context.Item.EntityType == nameof(ReportDefinition))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_reports ?? throw new InvalidOperationException("No está disponible el gobierno de Definiciones de Reporte.")).ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó la Definición de Reporte completa." };
            }
        }
        var isAccessPolicyException = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isSoDRule = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.SoDRuleEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isRevocation = isAccessPolicyException
                           && string.Equals(context.Item.OperationType, ExecutionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase);
        var isExceptionChange = isAccessPolicyException
                                && (string.Equals(context.Item.OperationType, ExecutionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(context.Item.OperationType, ExecutionOperationTypes.UpdateAttributes, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(context.Item.OperationType, ExecutionOperationTypes.ExtendValidity, StringComparison.OrdinalIgnoreCase));
        var isDeletion = !isAccessPolicyException
                          && string.Equals(context.Item.OperationType, ExecutionOperationTypes.Delete, StringComparison.OrdinalIgnoreCase);
        var isMatrixPublication = string.Equals(
                                      context.Item.EntityType,
                                      ModelActionExecutionPolicies.SecurityMatrixEntityType,
                                      StringComparison.OrdinalIgnoreCase)
                                  && string.Equals(
                                      context.Item.OperationType,
                                      ExecutionOperationTypes.PublishVersion,
                                      StringComparison.OrdinalIgnoreCase);
        if (!isDeletion && !isRevocation && !isExceptionChange && !isMatrixPublication)
        {
            throw new SataxisExecutionException(
                "OPERATIONAL_CATALOG_OPERATION_UNSUPPORTED",
                "La tarea no contiene una operación válida para el catálogo operativo.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el catálogo operativo.");
        }
        var isScheduledJob = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.ScheduledJobEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isReportDefinition = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.ReportDefinitionEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isCertificationCampaign = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isMatrixTemplate = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.MatrixTemplateEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isMatrixGroup = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.MatrixGroupEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isSecurityMatrix = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.SecurityMatrixEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isSysUser = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.SysUserEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isSysGroup = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.SysGroupEntityType,
            StringComparison.OrdinalIgnoreCase);
        var isSysRole = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.SysRoleEntityType,
            StringComparison.OrdinalIgnoreCase);
        if (!isScheduledJob && !isReportDefinition && !isCertificationCampaign && !isMatrixGroup && !isMatrixTemplate && !isSecurityMatrix && !isAccessPolicyException && !isSoDRule && !isSysUser && !isSysGroup && !isSysRole)
        {
            throw new SataxisExecutionException(
                "OPERATIONAL_CATALOG_ENTITY_UNSUPPORTED",
                $"La tarea identifica una entidad de catálogo operativo no soportada: {context.Item.EntityType}.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde un catálogo habilitado.");
        }

        var entityId = context.Item.EntityId ?? context.Payload.GetLong("entityId");
        if (entityId <= 0)
        {
            throw new SataxisExecutionException(
                "OPERATIONAL_CATALOG_ID_MISSING",
                isRevocation
                    ? "La tarea no identifica la excepción de acceso que debe revocar."
                    : isExceptionChange
                        ? "La tarea no identifica la excepción de acceso que debe conceder o modificar."
                    : isMatrixPublication
                        ? "La tarea no identifica la Matriz de Seguridad que debe publicar."
                        : "La tarea no identifica la entidad de catálogo operativo que debe eliminar.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el catálogo correspondiente.");
        }

        var entityLabel = isScheduledJob
            ? "proceso programado"
            : isReportDefinition
                ? "definición de reporte"
                : isCertificationCampaign
                    ? "campaña de certificación"
                : isMatrixGroup
                    ? "Grupo de Matrices"
                : isMatrixTemplate
                    ? "Plantilla de Matriz"
                : isAccessPolicyException
                    ? "excepción de acceso"
                : isSoDRule
                    ? "regla SoD"
                : isSysUser
                    ? "Usuario del Sistema"
                : isSysGroup
                    ? "Grupo de acceso del Sistema"
                : isSysRole
                    ? "Rol de acceso del Sistema"
                    : "Matriz de Seguridad";
        await context.UpdateProgressAsync(20, 0, 1, isRevocation
            ? $"Revalidando la revocación de {entityLabel}"
            : isExceptionChange
                ? $"Revalidando la concesión o modificación aprobada de {entityLabel}"
            : isMatrixPublication
                ? $"Revalidando la versión y el hash aprobados de {entityLabel}"
                : $"Revalidando la eliminación de {entityLabel}", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        UseCaseResponse response;
        if (isScheduledJob)
        {
            if (_scheduledJobs is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de procesos programados no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _scheduledJobs.ApplyDeleteByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isReportDefinition)
        {
            if (_reports is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de definiciones de reporte no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _reports.ApplyDeleteDefinitionByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isCertificationCampaign)
        {
            if (_certificationCampaigns is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de campañas de certificación no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _certificationCampaigns.ApplyDeleteCampaignByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isMatrixGroup)
        {
            if (_matrixGroups is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de Grupos de Matrices no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _matrixGroups.ApplyDeleteByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isMatrixTemplate)
        {
            if (_matrixTemplates is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de Plantillas de Matriz no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _matrixTemplates.ApplyDeleteTemplateByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isAccessPolicyException)
        {
            if (_accessPolicyExceptions is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de excepciones de acceso no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = isRevocation
                ? await _accessPolicyExceptions.ApplyRevokeByInternalIdAsync(entityId, context.Item.Id, cancellationToken)
                : await _accessPolicyExceptions.ApplyChangeByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isSoDRule)
        {
            if (_soDRules is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de reglas SoD no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _soDRules.ApplyDeleteByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isSysUser)
        {
            if (_sysUsers is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de Usuarios del Sistema no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _sysUsers.ApplyDeleteSysUserByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isSysGroup)
        {
            if (_sysSecurityCatalog is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de Grupos de acceso del Sistema no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _sysSecurityCatalog.ApplyDeleteGroupByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else if (isSysRole)
        {
            if (_sysSecurityCatalog is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de Roles de acceso del Sistema no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = await _sysSecurityCatalog.ApplyDeleteRoleByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        else
        {
            if (_securityMatrices is null)
            {
                throw new SataxisExecutionException(
                    "OPERATIONAL_CATALOG_LIFECYCLE_UNAVAILABLE",
                    "El ciclo de vida de Matrices de Seguridad no está disponible en el Worker.",
                    retryable: false,
                    userAction: "Revise la configuración del Worker antes de reintentar la tarea.");
            }
            response = isMatrixPublication
                ? await _securityMatrices.ApplyPublishVersionByInternalIdAsync(entityId, context.Item.Id, cancellationToken)
                : await _securityMatrices.ApplyDeleteMatrixByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        }
        if ((int)response.Status >= 400)
        {
            throw new SataxisExecutionException(
                isRevocation
                    ? "OPERATIONAL_CATALOG_REVOKE_BLOCKED"
                    : isExceptionChange
                        ? "ACCESS_POLICY_EXCEPTION_CHANGE_BLOCKED"
                    : isMatrixPublication
                        ? "SECURITY_MATRIX_PUBLICATION_BLOCKED"
                        : "OPERATIONAL_CATALOG_DELETE_BLOCKED",
                ReadUseCaseResponseMessage(response.Value, isRevocation
                    ? $"No se pudo aplicar la revocación gobernada de {entityLabel}."
                    : isExceptionChange
                        ? $"No se pudo aplicar la concesión o modificación gobernada de {entityLabel}."
                    : isMatrixPublication
                        ? $"No se pudo publicar la versión aprobada de {entityLabel}."
                        : $"No se pudo aplicar la eliminación gobernada de {entityLabel}."),
                retryable: false,
                userAction: isRevocation
                    ? "Resuelva el conflicto informado y genere una nueva solicitud de revocación."
                    : isExceptionChange
                        ? "Revise el alcance y la vigencia. Si cambiaron, genere una nueva solicitud de excepción."
                    : isMatrixPublication
                        ? "Revise la versión actual y su contenido. Si cambió, genere una nueva solicitud de publicación."
                        : "Resuelva las dependencias informadas y genere una nueva solicitud de eliminación.");
        }

        if (response.Value is not null)
        {
            return response.Value;
        }
        return isRevocation
            ? new { revoked = true, id = entityId }
            : isExceptionChange
                ? new { applied = true, id = entityId }
            : isMatrixPublication
                ? new { published = true, id = entityId }
                : (object)new { deleted = true, id = entityId };
    }

    private async Task<object> ApplyTechnicalModelDeleteForPopulationAsync(
        ExecutionQueueJobContext context,
        bool isRole,
        CancellationToken cancellationToken
    )
    {
        var entityId = context.Item.EntityId ?? context.Payload.GetLong("entityId");
        if (entityId <= 0)
        {
            throw new SataxisExecutionException(
                "TECHNICAL_MODEL_ID_MISSING",
                "La tarea no identifica el Rol o Permiso Técnico que debe eliminar.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el modelo de acceso.");
        }

        await context.UpdateProgressAsync(10, 0, 1, "Revalidando la baja del modelo técnico", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        IReadOnlyList<long> currentPersonIds;
        if (isRole)
        {
            var currentPopulation = await _population.GetForTechnicalRoleByInternalIdAsync(entityId, cancellationToken);
            currentPersonIds = currentPopulation?.PersonIds ?? Array.Empty<long>();
        }
        else
        {
            var currentPopulation = await _population.GetForTechnicalPermissionByInternalIdAsync(entityId, cancellationToken);
            currentPersonIds = currentPopulation?.PersonIds ?? Array.Empty<long>();
        }
        currentPersonIds = currentPersonIds.Where(id => id > 0).Distinct().OrderBy(id => id).ToArray();
        var response = isRole
            ? await _technicalCatalog.ApplyDeleteTechnicalRoleByInternalIdAsync(entityId, context.Item.Id, cancellationToken)
            : await _technicalCatalog.ApplyDeleteTechnicalPermissionByInternalIdAsync(entityId, context.Item.Id, cancellationToken);
        if ((int)response.Status >= 400)
        {
            throw new SataxisExecutionException(
                "TECHNICAL_MODEL_DELETE_BLOCKED",
                ReadUseCaseResponseMessage(response.Value, "No se pudo aplicar la baja gobernada del modelo técnico."),
                retryable: false,
                userAction: "Resuelva las dependencias informadas y genere una nueva solicitud de eliminación.");
        }

        await context.UpdateProgressAsync(20, 0, 1, "Baja lógica aplicada; reconciliando accesos afectados", cancellationToken);
        return await ApplyGenericModelForPopulationAsync(context, cancellationToken, currentPersonIds);
    }

    private async Task<object> ApplyTechnicalCatalogLifecycleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var isConfigurationOperation = context.Item.OperationType is ExecutionOperationTypes.Create
            or ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate;
        var isCredentialRotation = context.Item.EntityType == nameof(TechnicalConnection)
            && context.Item.OperationType == ExecutionOperationTypes.RotateCredentials;
        if ((context.Item.EntityType is nameof(Connector) or nameof(TechnicalConnection))
            && (isConfigurationOperation || isCredentialRotation))
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            if (context.Item.EntityType == nameof(TechnicalConnection))
            {
                if (_connectionModels is null) throw new InvalidOperationException("El servicio de Conexión Técnica no está disponible.");
                await _connectionModels.ApplyModelChangeByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            }
            else
            {
                using var payload = JsonDocument.Parse(context.Item.PayloadJson);
                if (payload.RootElement.GetProperty("operationVariant").GetString() == "ConnectorOperationsModel")
                {
                    if (_connectorOperations is null) throw new InvalidOperationException("El servicio de operaciones del Conector no está disponible.");
                    await _connectorOperations.ApplyModelChangeByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                }
                else
                {
                    if (_connectorModels is null) throw new InvalidOperationException("El servicio de Conector no está disponible.");
                    await _connectorModels.ApplyModelChangeByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                }
            }
            return new { success = true, modelApplied = true };
        }
        if (context.Item.EntityType == nameof(TechnicalPlatform)
            && context.Item.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes
                or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate)
        {
            if (_technicalPlatforms is null) throw new InvalidOperationException("El servicio de Plataforma Técnica no está disponible.");
            await context.EnsureCanContinueAsync(cancellationToken);
            await _technicalPlatforms.ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { success = true, modelApplied = true };
        }
        if (!string.Equals(context.Item.OperationType, ExecutionOperationTypes.Delete, StringComparison.OrdinalIgnoreCase))
        {
            throw new SataxisExecutionException(
                "TECHNICAL_CATALOG_OPERATION_UNSUPPORTED",
                "La tarea no contiene una operación válida para el catálogo técnico.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el catálogo técnico.");
        }

        var entityId = context.Item.EntityId ?? context.Payload.GetLong("entityId");
        if (entityId <= 0)
        {
            throw new SataxisExecutionException(
                "TECHNICAL_CATALOG_ID_MISSING",
                "La tarea no identifica la entidad del catálogo técnico que debe eliminar.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el catálogo técnico.");
        }

        await context.UpdateProgressAsync(20, 0, 1, "Revalidando la eliminación de la entidad del catálogo técnico", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        var response = context.Item.EntityType switch
        {
            ModelActionExecutionPolicies.TechnicalPlatformEntityType
                => await _technicalCatalog.ApplyDeleteTechnicalPlatformByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.BusinessApplicationEntityType
                => await _technicalCatalog.ApplyDeleteBusinessApplicationByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType
                => await _technicalCatalog.ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.ConnectorEntityType
                => await _technicalCatalog.ApplyDeleteConnectorByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.TechnicalConnectionEntityType
                => await _technicalCatalog.ApplyDeleteTechnicalConnectionByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.AccountEntityType
                => await _technicalCatalog.ApplyDeleteAccountByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            _ => throw new SataxisExecutionException(
                "TECHNICAL_CATALOG_ENTITY_UNSUPPORTED",
                $"La tarea identifica una entidad de catálogo técnico no soportada: {context.Item.EntityType}.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde un catálogo habilitado.")
        };
        if ((int)response.Status >= 400)
        {
            throw new SataxisExecutionException(
                "TECHNICAL_CATALOG_DELETE_BLOCKED",
                ReadUseCaseResponseMessage(response.Value, "No se pudo aplicar la eliminación gobernada del catálogo técnico."),
                retryable: false,
                userAction: "Resuelva las dependencias informadas y genere una nueva solicitud de eliminación.");
        }

        return response.Value ?? new { deleted = true, id = entityId };
    }

    private async Task<object> ApplyFormalOrganizationLifecycleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var personVariant = context.Payload.GetString("operationVariant", string.Empty);
        if (context.Item.EntityType == nameof(Person) && context.Item.OperationType == ExecutionOperationTypes.Create
            && personVariant == "PersonCreationModel")
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await (_personCreation ?? throw new InvalidOperationException("El servicio de altas de Identidad no está disponible."))
                .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó la Identidad con todas sus asignaciones iniciales." };
        }
        if (context.Item.EntityType == nameof(Person) && context.Item.OperationType == ExecutionOperationTypes.AssignRelation)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            if (personVariant == "PersonOrganizationalAssignmentCreation")
                await _organizationalAssignments.ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            else if (personVariant == "PersonAdditionalLaborRoleCreation")
                await _impact.ApplyAdditionalLaborRoleDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            else throw new InvalidOperationException("La tarea no contiene una definición de asignación reconocida.");
            return new { applied = true, message = "Se aplicó la asignación aprobada de la Identidad." };
        }
        if (context.Item.EntityType == nameof(PersonOrganizationalAssignment)
            && context.Item.OperationType == ExecutionOperationTypes.UpdateAttributes && personVariant == "PersonOrganizationalAssignmentPrimary")
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await _organizationalAssignments.ApplyDefinitionByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó el cambio completo de Posición principal." };
        }
        if (context.Item.EntityType == nameof(Person)
            && (context.Item.OperationType is ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Deactivate)
            && context.Payload.GetString("operationVariant", string.Empty) == "PersonProfileModel")
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await _formalOrganization.ApplyPersonProfileByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó el cambio de la Identidad." };
        }
        if (context.Item.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes
                or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate)
        {
            if (context.Item.EntityType == nameof(BusinessProcess))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_businessProcesses ?? throw new InvalidOperationException("El servicio de cambios de Proceso de Negocio no está disponible."))
                    .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó el cambio del Proceso de Negocio." };
            }
            if (context.Item.EntityType == nameof(CostCenter))
            {
                await context.EnsureCanContinueAsync(cancellationToken);
                await (_costCenters ?? throw new InvalidOperationException("El servicio de cambios de Centro de Costo no está disponible."))
                    .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
                return new { applied = true, message = "Se aplicó el cambio completo del Centro de Costo." };
            }
        }
        if (context.Item.EntityType == nameof(OrganizationUnitType)
            && context.Item.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes
                or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await (_organizationUnitTypes ?? throw new InvalidOperationException("El servicio de cambios de Tipo de Unidad Organizativa no está disponible."))
                .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó el cambio del Tipo de Unidad Organizativa." };
        }
        if (context.Item.EntityType == nameof(Company)
            && context.Item.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            await (_companies ?? throw new InvalidOperationException("El servicio de cambios de Empresa no está disponible."))
                .ApplyByInternalTaskIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Se aplicó el cambio de la Empresa." };
        }
        if (context.Item.EntityType == nameof(PersonAgileRoleAssignment)
            && context.Item.OperationType == ExecutionOperationTypes.UpdateAttributes)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            var result = await (_agileEnterprise ?? throw new InvalidOperationException("El servicio de programación Agile no está disponible."))
                .ApplyAssignmentPlanAsync(context.Item.EntityId ?? 0, context.Item.Id, cancellationToken);
            if (result.Status != UseCaseHttpStatus.Ok)
                throw new SataxisExecutionException("AGILE_PLAN_BLOCKED",
                    ReadUseCaseResponseMessage(result.Value, "La programación Agile ya no puede aplicarse."), false,
                    "Revise la vigencia desde la ficha de Identidad.");
            return result.Value ?? new { applied = true };
        }
        if (context.Item.EntityType == nameof(PersonOrganizationalAssignment)
            && context.Item.OperationType == ExecutionOperationTypes.Move
            && context.Payload.GetString("operationVariant", string.Empty) == OrganizationalPlanOperations.Move)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            var movement = await _organizationalAssignments.ApplyMovementByInternalIdAsync(
                context.Item.EntityId ?? 0, context.Item.Id, cancellationToken);
            if (movement.Status is not (UseCaseHttpStatus.Ok or UseCaseHttpStatus.Created))
                throw new SataxisExecutionException("PRIMARY_MOVEMENT_BLOCKED",
                    ReadUseCaseResponseMessage(movement.Value, "El movimiento ya no puede aplicarse."), retryable: false,
                    userAction: "Revise la programación desde la ficha de Identidad.");
            return movement.Value ?? new { applied = true };
        }
        if (context.Item.EntityType == nameof(PersonOrganizationalAssignment)
            && context.Item.OperationType == ExecutionOperationTypes.UpdateAttributes)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            var cancellation = await _organizationalAssignments.ApplyPlanCancellationByInternalIdAsync(
                context.Item.EntityId ?? 0, context.Item.Id, cancellationToken);
            if (cancellation.Status is not (UseCaseHttpStatus.Ok or UseCaseHttpStatus.Created))
                throw new SataxisExecutionException("ORGANIZATIONAL_PLAN_CANCELLATION_BLOCKED",
                    ReadUseCaseResponseMessage(cancellation.Value, "La programación ya no puede cancelarse."), retryable: false,
                    userAction: "Revise la programación desde la ficha de Identidad.");
            return cancellation.Value ?? new { applied = true };
        }
        if (!string.Equals(context.Item.OperationType, ExecutionOperationTypes.Delete, StringComparison.OrdinalIgnoreCase))
        {
            throw new SataxisExecutionException(
                "FORMAL_ORGANIZATION_CATALOG_OPERATION_UNSUPPORTED",
                "La tarea no contiene una operación válida para el catálogo de organización formal.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el listado del catálogo.");
        }

        var entityId = context.Item.EntityId ?? context.Payload.GetLong("entityId");
        if (entityId <= 0)
        {
            throw new SataxisExecutionException(
                "FORMAL_ORGANIZATION_CATALOG_ID_MISSING",
                "La tarea no identifica la entidad del catálogo que debe eliminar.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el listado del catálogo.");
        }

        if (string.Equals(
                context.Item.EntityType,
                ModelActionExecutionPolicies.PositionLaborRoleEntityType,
                StringComparison.OrdinalIgnoreCase)
            || string.Equals(
                context.Item.EntityType,
                ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType,
                StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyFormalOrganizationRelationshipDeletionAsync(
                context,
                entityId,
                cancellationToken);
        }

        await context.UpdateProgressAsync(20, 0, 1, "Revalidando la eliminación de la entidad formal", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        var response = context.Item.EntityType switch
        {
            ModelActionExecutionPolicies.OrganizationUnitEntityType
                => await _formalOrganization.ApplyDeleteOrganizationUnitByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.PositionEntityType
                => await _formalOrganization.ApplyDeletePositionByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.LaborRoleEntityType
                => await _formalOrganization.ApplyDeleteLaborRoleByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.PersonEntityType
                => await _formalOrganization.ApplyDeletePersonByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.OrganizationUnitTypeEntityType
                => await _formalOrganization.ApplyDeleteOrganizationUnitTypeByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.BusinessProcessEntityType
                => await _formalOrganization.ApplyDeleteBusinessProcessByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.CostCenterEntityType
                => await _formalOrganization.ApplyDeleteCostCenterByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType
                => await ApplyPersonOrganizationalAssignmentDeletionAsync(
                    context,
                    entityId,
                    cancellationToken),
            ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType
                => await _formalRelationships.ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken),
            _ => throw new SataxisExecutionException(
                "FORMAL_ORGANIZATION_CATALOG_ENTITY_UNSUPPORTED",
                $"La tarea identifica una entidad de catálogo no soportada: {context.Item.EntityType}.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde un catálogo habilitado.")
        };
        if ((int)response.Status >= 400)
        {
            var relationshipFailure = IsPureFormalRelationship(context.Item.EntityType);
            throw new SataxisExecutionException(
                relationshipFailure
                    ? "FORMAL_ORGANIZATION_RELATIONSHIP_RECONCILIATION_FAILED"
                    : "FORMAL_ORGANIZATION_CATALOG_DELETE_BLOCKED",
                ReadUseCaseResponseMessage(response.Value, "No se pudo aplicar la eliminación gobernada del catálogo formal."),
                retryable: relationshipFailure,
                userAction: relationshipFailure
                    ? "Revise los resultados técnicos y la configuración de los conectores. El Worker reintentará la tarea sin perder la relación."
                    : "Resuelva las dependencias informadas y genere una nueva solicitud de eliminación.");
        }

        return response.Value ?? new { deleted = true, id = entityId };
    }

    private async Task<object> ApplyFormalOrganizationRelationshipDeletionAsync(
        ExecutionQueueJobContext context,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        var reportedCurrent = context.Item.Attempts > 1
            ? Math.Max(0, context.Item.ProgressCurrent)
            : 0;
        await context.UpdateProgressAsync(
            10,
            reportedCurrent,
            Math.Max(context.Item.ProgressTotal, 1),
            "Fijando la población afectada y aplicando la baja de la relación formal",
            cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var deletion = string.Equals(
            context.Item.EntityType,
            ModelActionExecutionPolicies.PositionLaborRoleEntityType,
            StringComparison.OrdinalIgnoreCase)
            ? await _formalRelationships.ApplyDeletePositionLaborRoleByInternalIdAsync(
                entityId,
                context.Item.Id,
                cancellationToken)
            : await _formalRelationships.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(
                entityId,
                context.Item.Id,
                cancellationToken);
        if ((int)deletion.Response.Status >= 400)
        {
            throw new SataxisExecutionException(
                "FORMAL_ORGANIZATION_RELATIONSHIP_DELETE_BLOCKED",
                ReadUseCaseResponseMessage(
                    deletion.Response.Value,
                    "No se pudo aplicar la eliminación gobernada de la relación formal."),
                retryable: true,
                userAction: "Revise el estado de la tarea y vuelva a intentar la ejecución. La baja y su checkpoint de población se confirman en una única transacción corta.");
        }

        var personIds = deletion.ReconciliationPersonIds
            .Where(id => id > 0)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();
        var resumeFrom = ResolveResumeIndex(context, personIds);
        await context.UpdateProgressAsync(
            20,
            resumeFrom,
            personIds.Length,
            $"Relación eliminada; reconciliando accesos desde el checkpoint {resumeFrom}/{personIds.Length}",
            cancellationToken,
            BuildPopulationCheckpointToken(personIds));

        var (applied, failed, queued, samples, concurrencyConflicts) = await ApplyToPersonsAsync(
            personIds,
            personId => new AccessModelPersonReconciliationRequest(
                personId,
                AccessModelPersonReconciliationOperations.ReconcileAccess,
                PositionId: null,
                Execute: true,
                DryRun: false,
                Reason: context.Payload.GetString("reason", string.Empty),
                IdempotencyKey: $"formal-relationship-delete:{context.Item.EntityType}:{entityId}:{context.Item.Id}:{personId}"),
            context,
            "Reconciliación por baja de relación formal",
            cancellationToken,
            resumeFrom: resumeFrom);
        if (failed > 0)
        {
            throw new SataxisExecutionException(
                "FORMAL_ORGANIZATION_RELATIONSHIP_RECONCILIATION_FAILED",
                $"La baja de la relación quedó aplicada, pero falló la reconciliación de accesos en {applied}/{personIds.Length} Identidad(s).",
                retryable: true,
                userAction: "Revise los resultados técnicos y la configuración de los conectores. El Worker reintentará desde el último checkpoint confirmado.",
                resultJson: JsonSerializer.Serialize(new
                {
                    success = false,
                    affectedPersons = personIds.Length,
                    applied,
                    queued,
                    failed,
                    samples,
                    concurrencyConflicts
                }));
        }

        return new
        {
            success = true,
            deleted = true,
            physical = true,
            entityType = context.Item.EntityType,
            entityId,
            affectedPersons = personIds.Length,
            reconciledPersons = applied,
            applied,
            queued,
            failed,
            samples,
            concurrencyConflicts
        };
    }

    private async Task<UseCaseResponse> ApplyPersonOrganizationalAssignmentDeletionAsync(
        ExecutionQueueJobContext context,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        var operationVariant = context.Payload.GetString("operationVariant", string.Empty);
        if (!string.IsNullOrWhiteSpace(operationVariant))
        {
            if (string.Equals(
                    operationVariant,
                    PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation,
                    StringComparison.Ordinal))
            {
                return await _organizationalAssignments.ApplyCancelFutureByInternalIdAsync(
                    entityId,
                    context.Item.Id,
                    cancellationToken);
            }

            return UseCaseResponse.BadRequest("La tarea contiene un tipo de baja de asignación organizativa no soportado.");
        }
        var afterJson = context.Payload.GetString("afterJson", "{}");
        using var document = JsonDocument.Parse(afterJson);
        var root = document.RootElement;
        if (!root.TryGetProperty("ValidTo", out var validToElement))
        {
            return UseCaseResponse.BadRequest("La tarea no conserva la vigencia de la asignación organizativa.");
        }
        if (validToElement.ValueKind == JsonValueKind.Null)
        {
            return await _organizationalAssignments.ApplyCancelFutureByInternalIdAsync(
                entityId,
                context.Item.Id,
                cancellationToken);
        }
        if (validToElement.TryGetDateTimeOffset(out var effectiveAt))
        {
            return await _organizationalAssignments.ApplyCloseByInternalIdAsync(
                entityId,
                effectiveAt,
                context.Item.Id,
                cancellationToken);
        }

        return UseCaseResponse.BadRequest("La tarea contiene una baja de asignación organizativa no soportada.");
    }

    private static bool IsPureFormalRelationship(
        string entityType
    )
    {
        return string.Equals(entityType, ModelActionExecutionPolicies.PositionLaborRoleEntityType, StringComparison.OrdinalIgnoreCase)
               || string.Equals(entityType, ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<object> ApplyOrganizationUnitPositionLifecycleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        if (!string.Equals(context.Item.OperationType, ExecutionOperationTypes.Delete, StringComparison.OrdinalIgnoreCase))
        {
            throw new SataxisExecutionException(
                "ORGANIZATION_UNIT_POSITION_OPERATION_UNSUPPORTED",
                "La tarea no contiene una operación válida para la Posición habilitada por Unidad Organizativa.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el listado de Posiciones habilitadas.");
        }

        var entityId = context.Item.EntityId ?? context.Payload.GetLong("entityId");
        if (entityId <= 0)
        {
            throw new SataxisExecutionException(
                "ORGANIZATION_UNIT_POSITION_ID_MISSING",
                "La tarea no identifica la Posición habilitada por Unidad Organizativa que debe eliminar.",
                retryable: false,
                userAction: "Cancele la tarea y genere nuevamente la solicitud desde el listado de Posiciones habilitadas.");
        }

        await context.UpdateProgressAsync(20, 0, 1, "Revalidando la eliminación de la Posición habilitada", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        var response = await _organizationUnitPositions.ApplyDeleteByInternalIdAsync(
            entityId,
            context.Item.Id,
            cancellationToken);
        if ((int)response.Status >= 400)
        {
            throw new SataxisExecutionException(
                "ORGANIZATION_UNIT_POSITION_DELETE_BLOCKED",
                ReadUseCaseResponseMessage(response.Value, "No se pudo aplicar la eliminación gobernada de la Posición habilitada."),
                retryable: false,
                userAction: "Cierre o mueva las asignaciones efectivas o futuras que bloquean la baja y genere una nueva solicitud.");
        }

        return response.Value ?? new { deleted = true, id = entityId };
    }

    private static string ReadUseCaseResponseMessage(
        object? value,
        string fallback
    )
    {
        if (value is null)
        {
            return fallback;
        }
        try
        {
            using var document = System.Text.Json.JsonSerializer.SerializeToDocument(value);
            if (document.RootElement.TryGetProperty("message", out var message)
                && message.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrWhiteSpace(message.GetString()))
            {
                return message.GetString()!;
            }
        }
        catch
        {
            // El mensaje estable de fallback es suficiente si un resultado no es serializable.
        }
        return fallback;
    }

    private async Task<object> ExecuteAccessRemediationTaskAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var taskId = context.Payload.GetLong("accessRemediationTaskId");
        if (taskId <= 0)
        {
            taskId = context.Item.EntityId ?? 0;
        }
        if (taskId <= 0)
        {
            throw new SataxisExecutionException(
                "ACCESS_REMEDIATION_TASK_ID_MISSING",
                "La tarea del Worker no identifica la operación gobernada que debe ejecutar.",
                retryable: false,
                userAction: "Vuelva a enviar la operación desde Tareas pendientes.");
        }

        var isDryRun = context.Payload.GetBool("isDryRun", false);
        await context.UpdateProgressAsync(15, 0, 1, isDryRun ? "Simulando la operación gobernada" : "Ejecutando la operación gobernada", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        var result = await _impact.ExecuteAccessRemediationTaskByInternalIdAsync(
            taskId,
            new AutomatedRemediationRequest(
                IsDryRun: isDryRun,
                InternalExecutionQueueItemId: context.Item.Id,
                ExecutionQueueWorkerName: context.Item.LockedByWorkerName),
            cancellationToken);
        if (result is null)
        {
            throw new SataxisExecutionException(
                "ACCESS_REMEDIATION_TASK_NOT_EXECUTABLE",
                "No se encontró la tarea, su Identidad, su Cuenta o el acceso técnico que debía procesarse.",
                retryable: false,
                userAction: "Revise la Identidad, la Cuenta, la identidad externa y la definición del Permiso Técnico.");
        }

        var completed = AccessRemediationExecutionPolicy.IsCompleted(
            result.Status,
            isDryRun);
        if (completed) return result;
        await context.UpdateProgressAsync(
            completed ? 90 : 15,
            completed ? 1 : 0,
            1,
            completed ? "La operación gobernada fue procesada" : "La operación gobernada no quedó verificada",
            cancellationToken);
        if (!completed)
        {
            var retryable = AccessRemediationExecutionPolicy.CanRetryAutomatically(result.Status, result.ResultJson);
            throw new SataxisExecutionException(
                AccessRemediationFailureCodes.GetManualRetryFailureCode(result.ResultJson) ?? "ACCESS_REMEDIATION_EXECUTION_INCOMPLETE",
                string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? $"La operación gobernada no quedó verificada. Estado: {result.Status}."
                    : result.ErrorMessage,
                retryable,
                retryable
                    ? "El Worker reintentará la misma tarea gobernada sin crear un acceso efectivo anticipado."
                    : "Corrija la causa indicada y reintente manualmente si no hubo una modificación externa; en otro caso, verifique primero el estado real.",
                resultJson: result.ResultJson);
        }

        return result;
    }

    private async Task<object> ExecutePermissionTaskAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var taskId = context.Payload.GetLong("accessRemediationTaskId");
        if (taskId <= 0)
        {
            taskId = context.Payload.GetLong("remediationTaskId");
        }
        if (taskId <= 0)
        {
            taskId = context.Payload.GetLong("taskId");
        }
        if (taskId <= 0)
        {
            taskId = context.Item.EntityId ?? 0;
        }
        if (taskId <= 0)
        {
            throw new SataxisExecutionException(
                "PERMISSION_TASK_ID_MISSING",
                "La tarea de Worker no identifica la tarea gobernada del Permiso Técnico.",
                retryable: false,
                userAction: "Genere nuevamente la solicitud desde la Cuenta-Aplicación o desde la tarea de remediación.");
        }

        var operation = AccessRemediationExecutionPolicy.ResolveTechnicalPermissionOperation(
            context.Item.JobType);
        var dryRun = context.Payload.GetBool("dryRun", false);
        await context.UpdateProgressAsync(
            20,
            0,
            1,
            dryRun ? "Simulando la operación gobernada del Permiso Técnico" : "Ejecutando la operación gobernada del Permiso Técnico",
            cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var result = await _impact.ExecuteAccessRemediationTaskByInternalIdAsync(
            taskId,
            new AutomatedRemediationRequest(
                IsDryRun: dryRun,
                Operation: operation,
                RequestPayloadJson: "{}",
                InternalExecutionQueueItemId: context.Item.Id,
                ExecutionQueueWorkerName: context.Item.LockedByWorkerName),
            cancellationToken);
        if (result is null)
        {
            throw new SataxisExecutionException(
                "PERMISSION_TASK_NOT_FOUND",
                "No se encontró la tarea gobernada del Permiso Técnico o ya no tiene una Cuenta válida.",
                retryable: false,
                userAction: "Revise la tarea de remediación y genere una nueva solicitud si fue retirada.");
        }

        if (!AccessRemediationExecutionPolicy.IsCompleted(
                result.Status,
                dryRun))
        {
            var retryable = AccessRemediationExecutionPolicy.CanRetryAutomatically(result.Status, result.ResultJson);
            throw new SataxisExecutionException(
                AccessRemediationFailureCodes.GetManualRetryFailureCode(result.ResultJson) ?? "PERMISSION_TASK_EXECUTION_INCOMPLETE",
                string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? $"La operación {operation} no quedó verificada. Estado: {result.Status}."
                    : result.ErrorMessage,
                retryable,
                retryable
                    ? "El Worker reintentará la misma tarea gobernada sin crear una asignación efectiva anticipada."
                    : "Corrija la causa indicada y reintente manualmente si no hubo una modificación externa; en otro caso, verifique primero el estado real.",
                resultJson: result.ResultJson);
        }

        return result;
    }

    private async Task<object> ApplyPersonAgileLifecycleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var personId = context.Payload.GetLong("entityId");
        if (personId <= 0)
        {
            personId = context.Item.EntityId ?? 0;
        }
        if (personId <= 0)
        {
            throw new SataxisExecutionException("PERSON_LIFECYCLE_ID_MISSING", "La tarea no identifica la Identidad.", false, "Genere nuevamente la tarea desde la ficha de la Identidad.");
        }

        var action = context.Payload.GetString("lifecycleAction", context.Item.OperationType);
        var (reason, reasonContext) = ReadImpactReason(context, "Cambio de ciclo de vida de Identidad");
        await context.UpdateProgressAsync(15, 0, 1, "Aplicando el ciclo de vida de la Identidad y sus asignaciones", cancellationToken);

        await ExecuteActivationGuardedAsync(
            context,
            async ct =>
            {
                await _impact.ApplyPersonAgileLifecycleByInternalIdAsync(personId, action, context.Item.Id, ct);
                return true;
            },
            cancellationToken);
        await context.UpdateProgressAsync(55, 0, 1, "Recalculando el acceso efectivo de la Identidad", cancellationToken);
        var accessResult = await _impact.ReconcilePersonAccessByInternalIdAsync(
            personId,
            new AccessImpactRequest(
                context.Payload.GetBool("execute", true),
                context.Payload.GetBool("dryRun", false),
                reason,
                Force: false,
                InternalOriginExecutionQueueItemId: context.Item.Id,
                InternalOperationReasonContext: reasonContext),
            cancellationToken);
        if (accessResult is null || !accessResult.Success)
        {
            var failureResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                success = false,
                personId,
                lifecycleAction = action,
                accessResult,
                personResults = new[] { new { personId, success = accessResult?.Success ?? false, message = accessResult?.Message ?? "No se encontró la Identidad." } }
            });
            throw new SataxisExecutionException(
                "PERSON_LIFECYCLE_RECONCILIATION_FAILED",
                accessResult?.Message ?? "No se encontró la Identidad al reconciliar su acceso.",
                retryable: true,
                userAction: "Revise los conectores. El Worker conservará el resultado y reintentará la tarea según la política de cola.",
                resultJson: failureResultJson);
        }

        return new
        {
            success = true,
            personId,
            lifecycleAction = action,
            accessResult,
            reconciliation = accessResult.Reconciliation,
            personResults = new[] { new { personId, success = accessResult.Success, message = accessResult.Message } }
        };
    }

    private async Task<object> AssignLaborRoleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        await context.UpdateProgressAsync(25, null, null, "Asignando rol laboral y calculando permisos derivados", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var personId = context.Payload.GetLong("personId");
        var laborRoleId = context.Payload.GetLong("laborRoleId");
        var (reason, reasonContext) = ReadImpactReason(context, "Asignación batch desde cola SATAxis");
        var request = new AccessImpactRequest(
            context.Payload.GetBool("execute", true),
            context.Payload.GetBool("dryRun", false),
            reason,
            Force: false,
            InternalOriginExecutionQueueItemId: context.Item.Id,
            InternalOperationReasonContext: reasonContext);
        var result = await _impact.AssignLaborRoleByInternalIdAsync(personId, laborRoleId, request, cancellationToken);

        if (result is null || !result.Success)
            throw new SataxisExecutionException("LABOR_ROLE_ASSIGNMENT_CONTINUATION_FAILED",
                result?.Message ?? "No se encontró la Identidad o el Rol Laboral del trabajo original.",
                retryable: false, userAction: "Revise la asignación y el alcance del trabajo; el resultado no se marcó como aplicado.");
        return result;
    }

    private async Task<object> RemoveLaborRoleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        await context.UpdateProgressAsync(25, null, null, "Quitando rol laboral y calculando bajas derivadas", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var personId = context.Payload.GetLong("personId");
        var assignmentId = context.Payload.GetLong("assignmentId");
        if (personId <= 0 || assignmentId <= 0)
        {
            throw new SataxisExecutionException(
                "LABOR_ROLE_REMOVAL_ID_MISSING",
                "La tarea no contiene la Identidad y la asignación de Rol Laboral que debe eliminar.",
                retryable: false,
                userAction: "Revise el payload de la tarea y cree una nueva solicitud de baja.");
        }
        var (reason, reasonContext) = ReadImpactReason(context, "Baja batch desde cola SATAxis");
        var request = new AccessImpactRequest(
            context.Payload.GetBool("execute", true),
            context.Payload.GetBool("dryRun", false),
            reason,
            context.Payload.GetBool("force", false),
            InternalOriginExecutionQueueItemId: context.Item.Id,
            InternalOperationReasonContext: reasonContext);
        var result = await _impact.RemoveLaborRoleAssignmentByInternalIdAsync(personId, assignmentId, request, cancellationToken);
        if (result is null)
        {
            await context.UpdateProgressAsync(90, 0, 1, "No se encontró la Identidad o la asignación de Rol Laboral", cancellationToken);
            throw new SataxisExecutionException(
                "LABOR_ROLE_REMOVAL_NOT_FOUND",
                "No se encontró la Identidad, el Rol Laboral o la asignación que debe eliminarse.",
                retryable: false,
                userAction: "Revise si alguna entidad fue eliminada lógicamente antes de completar la baja.");
        }

        if (!result.Success)
        {
            var retryable = result.Operations.Any(operation => string.Equals(operation.Status, "Failed", StringComparison.OrdinalIgnoreCase));
            throw new SataxisExecutionException(
                "LABOR_ROLE_REMOVAL_FAILED",
                result.Message,
                retryable,
                retryable
                    ? "El Worker reintentará la baja según la política de la cola."
                    : "Corrija la relación de la Identidad o la configuración técnica antes de reintentar.");
        }

        return result;
    }

    private async Task<object> ApplyPositionModelForPopulationAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var positionId = context.Payload.GetLong("positionId");
        if (positionId <= 0)
        {
            positionId = context.Payload.GetLong("entityId");
        }
        if (positionId <= 0)
        {
            positionId = context.Item.EntityId ?? 0;
        }
        if (positionId <= 0)
        {
            return new { success = false, message = "El trabajo no tiene Posición Laboral definida." };
        }

        IReadOnlyList<long>? proposalPeople = null;
        var positionVariant = context.Payload.GetString("operationVariant", "");
        if (context.Item.EntityType != nameof(Position) || context.Item.EntityId != positionId)
            throw new InvalidOperationException("La tarea no corresponde a la Posición que debe reconciliar.");
        if (positionVariant is not (FormalOrganizationModelProposalVariants.Position or FormalOrganizationModelProposalVariants.PositionReconciliation))
            throw new InvalidOperationException("La tarea de Posición no conserva un comando reconocido con alcance verificable; vuelva a registrar la operación.");
        if (positionVariant is FormalOrganizationModelProposalVariants.Position or FormalOrganizationModelProposalVariants.PositionReconciliation)
        {
            if (positionVariant == FormalOrganizationModelProposalVariants.Position
                && (!context.Payload.GetBool("execute", true) || context.Payload.GetBool("dryRun", false)))
                return new { success = true, planningOnly = true, message = "Simulación de la propuesta de Posición; no se aplicó el modelo." };
            if (_positionModels is null)
                throw new InvalidOperationException("El servicio de propuestas de Posición Laboral no está disponible para aplicar esta tarea.");
            await context.EnsureCanContinueAsync(cancellationToken);
            proposalPeople = await ExecuteActivationGuardedAsync(
                context,
                ct => _positionModels.ApplyProposedModelByInternalTaskIdAsync(context.Item.Id, ct),
                cancellationToken);
        }

        var population = await _population.GetForPositionChangeByInternalIdAsync(positionId, cancellationToken);
        if (population is null)
        {
            return new { success = false, message = "No se encontró la Posición Laboral del trabajo." };
        }
        if (proposalPeople is not null)
            population = population with { PersonIds = proposalPeople };

        var execute = context.Payload.GetBool("execute", true);
        var dryRun = context.Payload.GetBool("dryRun", false);
        var reason = context.Payload.GetString("reason", string.Empty);
        var initialAffectedPersons = (int)Math.Clamp(
            context.Payload.GetLong("affectedPersons"),
            0L,
            int.MaxValue);
        var total = population.PersonIds.Count;
        var resumeFrom = ResolveResumeIndex(context, population.PersonIds);
        await context.UpdateProgressAsync(
            10,
            resumeFrom,
            total,
            $"Resolviendo alcance vigente de la Posición Laboral '{population.PositionName}': {total} Identidades",
            cancellationToken);

        var (applied, failed, queued, samples, concurrencyConflicts) = await ApplyToPersonsAsync(
            population.PersonIds,
            personId => new AccessModelPersonReconciliationRequest(
                personId,
                AccessModelPersonReconciliationOperations.ApplyPositionModel,
                positionId,
                execute,
                dryRun,
                reason,
                $"{context.Item.PublicId:N}:{personId}"),
            context,
            "Modelo de Posición Laboral",
            cancellationToken,
            resumeFrom: resumeFrom);

        return new
        {
            success = failed == 0,
            positionId,
            position = population.PositionName,
            affectedPersons = initialAffectedPersons,
            reconciledPersons = total,
            applied,
            queued,
            failed,
            samples,
            concurrencyConflicts
        };
    }

    private async Task<object> ApplyRoleModelForPopulationAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken,
        IReadOnlyList<long>? technicalModelPeople = null
    )
    {
        var technicalRoleId = context.Payload.GetLong("technicalRoleId");
        if (technicalRoleId <= 0)
        {
            technicalRoleId = context.Payload.GetLong("entityId");
        }
        if (technicalRoleId <= 0)
        {
            technicalRoleId = context.Item.EntityId ?? 0;
        }
        if (technicalRoleId <= 0)
        {
            return new { success = false, message = "El trabajo no tiene Rol Técnico definido." };
        }

        var population = await _population.GetForTechnicalRoleByInternalIdAsync(technicalRoleId, cancellationToken);
        if (population is null)
        {
            return new { success = false, message = "No se encontró el Rol Técnico del trabajo." };
        }

        if (technicalModelPeople is not null)
            population = population with { PersonIds = technicalModelPeople };

        var execute = context.Payload.GetBool("execute", true);
        var dryRun = context.Payload.GetBool("dryRun", false);
        var reason = context.Payload.GetString("reason", "Aplicación masiva por cambio de Rol Técnico");
        var initialAffectedPersons = (int)Math.Clamp(
            context.Payload.GetLong("affectedPersons"),
            0L,
            int.MaxValue);
        var total = population.PersonIds.Count;
        var resumeFrom = ResolveResumeIndex(context, population.PersonIds);
        await context.UpdateProgressAsync(
            10,
            resumeFrom,
            total,
            $"Resolviendo alcance vigente del Rol Técnico '{population.RoleName}': {total} Identidades",
            cancellationToken);

        var (applied, failed, queued, samples, concurrencyConflicts) = await ApplyToPersonsAsync(
            population.PersonIds,
            personId => new AccessModelPersonReconciliationRequest(
                personId,
                AccessModelPersonReconciliationOperations.ReconcileAccess,
                PositionId: null,
                execute,
                dryRun,
                reason,
                $"{context.Item.PublicId:N}:{personId}",
                ReconciliationScope: new PolicyAccessReconciliationScope([technicalRoleId], [], [])),
            context,
            "Modelo de Rol Técnico",
            cancellationToken,
            resumeFrom: resumeFrom);

        return new
        {
            success = failed == 0,
            technicalRoleId,
            role = population.RoleName,
            affectedRoles = population.AffectedRoleCount,
            affectedPositions = population.PositionIds.Count,
            affectedPersons = initialAffectedPersons,
            reconciledPersons = total,
            applied,
            queued,
            failed,
            samples,
            concurrencyConflicts
        };
    }

    private async Task<object> ApplyPersonAgileRoleAssignmentAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var assignmentId = context.Payload.GetLong("entityId");
        if (assignmentId <= 0)
        {
            assignmentId = context.Item.EntityId ?? 0;
        }
        if (assignmentId <= 0)
        {
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_ID_MISSING",
                "La tarea no contiene la asignación Agile que debe aplicarse.",
                retryable: false,
                userAction: "Revise el payload de la tarea y cree una nueva solicitud de aplicación.");
        }

        var (reason, reasonContext) = ReadImpactReason(context, "Aplicación gobernada de asignación Agile");
        var request = new AccessImpactRequest(
            context.Payload.GetBool("execute", true),
            context.Payload.GetBool("dryRun", false),
            reason,
            Force: false,
            InternalOriginExecutionQueueItemId: context.Item.Id,
            InternalOperationReasonContext: reasonContext);
        await context.UpdateProgressAsync(20, 0, 1, "Aplicando la asignación Agile en las plataformas relacionadas", cancellationToken);
        AccessImpactResultDto? result;
        try
        {
            result = await _impact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(
                assignmentId,
                request,
                cancellationToken);
        }
        catch (SataxisExecutionException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_FAILED",
                "No se pudo completar la aplicación de la asignación Agile.",
                retryable: true,
                userAction: "El Worker reintentará la aplicación según la política de la cola.",
                innerException: ex,
                resultJson: System.Text.Json.JsonSerializer.Serialize(new
                {
                    success = false,
                    assignmentId,
                    retryable = true
                }));
        }
        if (result is null)
        {
            await context.UpdateProgressAsync(90, 0, 1, "No se encontró la asignación Agile o su identidad relacionada", cancellationToken);
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_NOT_FOUND",
                "No se encontró la asignación Agile o su identidad relacionada.",
                retryable: false,
                userAction: "Verifique que la asignación siga vigente y vuelva a encolarla si fue retirada.");
        }
        if (!result.Success)
        {
            var retryable = result.Operations.Any(operation => string.Equals(operation.Status, "Failed", StringComparison.OrdinalIgnoreCase));
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_FAILED",
                result.Message,
                retryable,
                retryable
                    ? "El Worker reintentará la aplicación según la política de la cola."
                    : "Revise permisos de la identidad y configuración de Agile y vuelva a generar la tarea.");
        }

        return result;
    }

    private async Task<object> RemovePersonAgileRoleAssignmentAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var assignmentId = context.Payload.GetLong("entityId");
        if (assignmentId <= 0)
        {
            assignmentId = context.Item.EntityId ?? 0;
        }
        if (assignmentId <= 0)
        {
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_REMOVAL_ID_MISSING",
                "La tarea no contiene la asignación Agile que debe retirar.",
                retryable: false,
                userAction: "Revise el payload de la tarea y cree una nueva solicitud de baja.");
        }

        var (reason, reasonContext) = ReadImpactReason(context, "Retiro gobernado de asignación Agile");
        var request = new AccessImpactRequest(
            context.Payload.GetBool("execute", true),
            context.Payload.GetBool("dryRun", false),
            reason,
            context.Payload.GetBool("force", false),
            InternalOriginExecutionQueueItemId: context.Item.Id,
            InternalOperationReasonContext: reasonContext);
        await context.UpdateProgressAsync(20, 0, 1, "Retirando la asignación Agile en las plataformas relacionadas", cancellationToken);
        var result = await _impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(assignmentId, request, cancellationToken);
        if (result is null)
        {
            await context.UpdateProgressAsync(90, 0, 1, "No se encontró la asignación Agile o su identidad relacionada", cancellationToken);
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_REMOVAL_NOT_FOUND",
                "No se encontró la asignación Agile o su identidad relacionada.",
                retryable: false,
                userAction: "Revise si la asignación o la Identidad fueron eliminadas antes de completar la baja.");
        }

        if (!result.Success)
        {
            var retryable = result.Operations.Any(operation => string.Equals(operation.Status, "Failed", StringComparison.OrdinalIgnoreCase));
            throw new SataxisExecutionException(
                "AGILE_ASSIGNMENT_REMOVAL_FAILED",
                result.Message,
                retryable,
                retryable
                    ? "El Worker reintentará la baja según la política de la cola."
                    : "Corrija la relación de la Identidad o la configuración indicada antes de reintentar.");
        }
        return result;
    }

    private async Task<object> ApplyGenericModelForPopulationAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken,
        IReadOnlyList<long>? currentPersonIdsOverride = null
    )
    {
        if (context.Item.EntityType == nameof(BusinessApplication) && context.Payload.GetString("operationVariant", "") == "BusinessApplicationModel")
            return await ApplyBusinessApplicationDefinitionAsync(context, cancellationToken);
        var personIds = context.Payload.GetLongArray("personIds");
        var execute = context.Payload.GetBool("execute", true);
        var dryRun = context.Payload.GetBool("dryRun", false);
        var reason = context.Payload.GetString("reason", string.Empty);
        var entityType = context.Payload.GetString("entityType", context.Item.EntityType);
        var entityId = context.Payload.GetLong("entityId");
        ValidateGenericModelIdentity(context, entityType, entityId);
        if (entityType == nameof(Account) && context.Payload.GetString("operationVariant", "") == "DiscoveredAccountOwnership")
        {
            if (!execute || dryRun) throw new InvalidOperationException("La aceptación de titularidad requiere una solicitud de aplicación efectiva.");
            await (_discoveredOwnership ?? throw new InvalidOperationException("No está disponible el servicio de titularidad descubierta."))
                .ApplyOwnershipAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Titularidad aceptada sin crear accesos ni modificar la certificación histórica." };
        }
        if (entityType == nameof(Person) && context.Payload.GetString("operationVariant", "") == "AccountCreationPlan")
        {
            if (!execute || dryRun) throw new InvalidOperationException("El alta lógica de Cuentas requiere una solicitud de aplicación efectiva.");
            await (_accountModels ?? throw new InvalidOperationException("No está disponible el servicio del modelo de Cuenta."))
                .ApplyCreationPlanByInternalIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Cuentas lógicas y destinatarios aplicados; no se crearon Cuentas externas." };
        }
        if (entityType == nameof(Account) && context.Payload.GetString("operationVariant", "") is "AccountModelProposal" or "AccountDeactivationContinuation")
        {
            if (!execute || dryRun) throw new InvalidOperationException("El modelo de Cuenta requiere una solicitud de aplicación efectiva.");
            await (_accountModels ?? throw new InvalidOperationException("No está disponible el servicio del modelo de Cuenta."))
                .ApplyModelByInternalIdAsync(context.Item.Id, cancellationToken);
            return new { applied = true, message = "Modelo de Cuenta aplicado; los retiros conservan su verificación gobernada." };
        }
        if (entityType == nameof(Account) && context.Payload.GetString("operationVariant", "") == "MainAccountSelection")
        {
            if (!execute || dryRun)
                throw new InvalidOperationException("La selección principal requiere una solicitud de aplicación efectiva.");
            await (_mainAccounts ?? throw new InvalidOperationException("No está disponible el servicio de Cuenta principal."))
                .ApplyAsync(entityId, context.Item.Id, cancellationToken);
            return new { applied = true, message = "Cuenta principal actualizada sin generar cambios de acceso." };
        }
        IReadOnlyList<long> reconciliationPersonIds = currentPersonIdsOverride ?? personIds;
        IReadOnlyCollection<Guid> removedPermissionIds = [];
        IReadOnlyCollection<Guid>? affectedPermissionIds = null;
        PolicyAccessReconciliationScope? reconciliationScope = null;
        if (entityType.Equals("TechnicalPermission", StringComparison.OrdinalIgnoreCase))
            reconciliationScope = new PolicyAccessReconciliationScope([], [], [entityId]);
        var reportedCurrent = context.Item.Attempts > 1 ? Math.Max(0, context.Item.ProgressCurrent) : 0;
        var entityLabel = ModelEntityLabel(entityType);
        await context.UpdateProgressAsync(
            10,
            reportedCurrent,
            Math.Max(personIds.Count, context.Item.ProgressTotal),
            $"Resolviendo alcance vigente para {entityLabel}: alcance inicial de {personIds.Count} Identidades",
            cancellationToken);

        if (entityType.Equals("LaborRole", StringComparison.OrdinalIgnoreCase))
        {
            var afterJson = context.Payload.GetString("afterJson", "{}");
            removedPermissionIds = AccessModelPermissionDelta.ReadRemovedPermissions(
                context.Payload.GetString("beforeJson", "{}"), afterJson);
            affectedPermissionIds = AccessModelPermissionDelta.ReadAffectedPermissions(
                context.Payload.GetString("beforeJson", "{}"), afterJson);
            var currentPopulation = await _population.GetForLaborRoleByInternalIdAsync(entityId, cancellationToken);
            reconciliationPersonIds = currentPopulation?.PersonIds
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToArray()
                ?? Array.Empty<long>();
            await ExecuteActivationGuardedAsync(
                context,
                async ct =>
                {
                    await _impact.ApplyLaborRoleModelChangeByInternalIdAsync(entityId, afterJson, context.Item.Id, ct);
                    return true;
                },
                cancellationToken);
            var resumeFrom = ResolveResumeIndex(context, reconciliationPersonIds);
            await context.UpdateProgressAsync(20, resumeFrom, reconciliationPersonIds.Count, $"Cambio del Rol Laboral aplicado; reconciliando desde el checkpoint {resumeFrom}/{reconciliationPersonIds.Count}", cancellationToken);
        }
        else if (entityType.Equals("AgileStructureRoleConfiguration", StringComparison.OrdinalIgnoreCase))
        {
            var afterJson = context.Payload.GetString("afterJson", "{}");
            reconciliationScope = AgileConfigurationAccessDelta.Read(context.Payload.GetString("beforeJson", "{}"), afterJson);
            await PrepareAgileActivationCheckpointAsync(
                context, entityType, entityId, afterJson, cancellationToken);
            reconciliationPersonIds = await ExecuteActivationGuardedAsync(
                context,
                ct => _impact.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
                    entityId,
                    afterJson,
                    context.Item.Id,
                    ct),
                cancellationToken);
            reconciliationPersonIds = reconciliationPersonIds
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
            var resumeFrom = ResolveResumeIndex(context, reconciliationPersonIds);
            await context.UpdateProgressAsync(20, resumeFrom, reconciliationPersonIds.Count, $"Cambio de Rol Agile por estructura aplicado; reconciliando desde el checkpoint {resumeFrom}/{reconciliationPersonIds.Count}", cancellationToken);
        }
        else if (entityType.Equals("AgileRole", StringComparison.OrdinalIgnoreCase))
        {
            var afterJson = context.Payload.GetString("afterJson", "{}");
            var currentPopulation = await _population.GetForAgileRoleByInternalIdAsync(entityId, cancellationToken);
            reconciliationPersonIds = currentPopulation?.PersonIds
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToArray()
                ?? Array.Empty<long>();
            await PrepareAgileActivationCheckpointAsync(
                context, entityType, entityId, afterJson, cancellationToken);
            await ExecuteActivationGuardedAsync(
                context,
                async ct =>
                {
                    await _impact.ApplyAgileRoleChangeByInternalIdAsync(entityId, afterJson, context.Item.Id, ct);
                    return true;
                },
                cancellationToken);
            await context.UpdateProgressAsync(20, 0, reconciliationPersonIds.Count, "Cambio de Rol Agile aplicado; reconciliando accesos", cancellationToken);
        }
        else if (entityType.Equals("PositionLaborRole", StringComparison.OrdinalIgnoreCase)
                 && currentPersonIdsOverride is null)
        {
            var beforeJson = context.Payload.GetString("beforeJson", "{}");
            var afterJson = context.Payload.GetString("afterJson", "{}");
            var positions = FormalRoleLinkChangeScope.ReadPositionIds(beforeJson, afterJson);
            if (context.Payload.GetString("operationVariant", "") == FormalOrganizationModelProposalVariants.PositionLaborRole)
            {
                var application = await _formalRelationships.ApplyPositionLaborRoleChangeByInternalIdAsync(
                    entityId,
                    afterJson,
                    context.Item.Id,
                    cancellationToken);
                if ((int)application.Status >= 400)
                    throw new InvalidOperationException(
                        application.Value?.ToString() ?? "No se pudo aplicar la propuesta aprobada del vínculo Posición–Rol Laboral.");
                await context.UpdateProgressAsync(
                    20,
                    0,
                    personIds.Count,
                    "Vínculo Posición–Rol Laboral aprobado y aplicado; reconciliando sólo los destinos afectados",
                    cancellationToken);
            }
            var people = new HashSet<long>();
            foreach (var positionId in positions)
            {
                var currentPopulation = await _population.GetForPositionChangeByInternalIdAsync(positionId, cancellationToken)
                    ?? throw new InvalidOperationException("No se encontró una Posición afectada por el cambio de Rol Laboral.");
                people.UnionWith(currentPopulation.PersonIds);
            }
            reconciliationPersonIds = people.Order().ToArray();
        }
        else if (entityType.Equals("OrganizationUnit", StringComparison.OrdinalIgnoreCase)
                 && currentPersonIdsOverride is null)
        {
            if (context.Payload.GetString("operationVariant", "") == "OrganizationUnitModel")
            {
                if (!execute || dryRun) throw new InvalidOperationException("El guardado de Unidad requiere una aplicación efectiva.");
                reconciliationPersonIds = await ExecuteActivationGuardedAsync(context,
                    ct => (_organizationUnits ?? throw new InvalidOperationException("No está disponible el comando completo de Unidad Organizativa."))
                        .ApplyModelByInternalTaskIdAsync(context.Item.Id, ct), cancellationToken);
            }
            else
            {
                var application = await ExecuteActivationGuardedAsync(context,
                    ct => _formalOrganization.ApplyOrganizationUnitStateChangeByInternalIdAsync(entityId,
                        context.Payload.GetString("afterJson", "{}"), context.Item.Id, ct), cancellationToken);
                if ((int)application.Status >= 400) throw new InvalidOperationException("No se pudo aplicar el cambio de estado de la Unidad Organizativa.");
                var currentPopulation = await _population.GetForOrganizationUnitByInternalIdAsync(entityId, cancellationToken)
                    ?? throw new InvalidOperationException("No se encontró la Unidad Organizativa de la reconciliación.");
                reconciliationPersonIds = currentPopulation.PersonIds;
            }
            await context.UpdateProgressAsync(
                20,
                0,
                reconciliationPersonIds.Count,
                "Cambio de estado aprobado aplicado; reconciliando sólo los destinos afectados",
                cancellationToken);
        }
        else if (entityType.Equals("OrganizationUnitPosition", StringComparison.OrdinalIgnoreCase)
                 && currentPersonIdsOverride is null)
        {
            var application = await _organizationUnitPositions.ApplyLaborRoleChangeByInternalIdAsync(
                entityId,
                context.Payload.GetString("afterJson", "{}"),
                context.Item.Id,
                cancellationToken);
            if ((int)application.Status >= 400)
            {
                throw new InvalidOperationException(
                    application.Value?.ToString() ?? "No se pudo aplicar el cambio contextual aprobado.");
            }
            var currentPopulation = await _population.GetForOrganizationUnitPositionByInternalIdAsync(entityId, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró la combinación Unidad–Posición de la reconciliación.");
            reconciliationPersonIds = currentPopulation.PersonIds;
            await context.UpdateProgressAsync(
                20,
                0,
                reconciliationPersonIds.Count,
                "Cambio contextual aprobado aplicado; reconciliando sólo los destinos afectados",
                cancellationToken);
        }
        else if (entityType.Equals(nameof(Person), StringComparison.OrdinalIgnoreCase)
                 && currentPersonIdsOverride is null
                 && !string.Equals(context.Item.OperationType, ExecutionOperationTypes.Activate, StringComparison.OrdinalIgnoreCase)
                 && !string.Equals(context.Item.OperationType, ExecutionOperationTypes.Deactivate, StringComparison.OrdinalIgnoreCase))
        {
            // Las continuaciones técnicas no vuelven a aplicar el estado de la Identidad.
            // Sin la fotografía original, tampoco pueden reconciliar toda la Persona.
            var checkpoint = await ReadPopulationAccessCheckpointAsync(context, cancellationToken);
            if (context.Item.JobType != ExecutionQueueTypes.AccessModelReconciliation
                || checkpoint is null || !checkpoint.PopulationResolved
                || checkpoint.EntityType != nameof(Person) || checkpoint.EntityId != entityId
                || checkpoint.PersonScopes.Count != 1 || !checkpoint.PersonScopes.ContainsKey(entityId))
                throw new InvalidOperationException("La continuación de acceso no conserva el alcance de la Identidad original.");
            reconciliationPersonIds = [entityId];
            await context.UpdateProgressAsync(
                20, 0, 1, "Continuando la reconciliación de los destinos autorizados de la Identidad", cancellationToken);
        }
        else if (entityType.Equals(nameof(Person), StringComparison.OrdinalIgnoreCase)
                 && currentPersonIdsOverride is null)
        {
            var application = await ExecuteActivationGuardedAsync(
                context,
                ct => _formalOrganization.ApplyPersonStateChangeByInternalIdAsync(
                    entityId,
                    context.Payload.GetString("afterJson", "{}"),
                    context.Item.Id,
                    ct),
                cancellationToken);
            if ((int)application.Status >= 400)
            {
                throw new InvalidOperationException(
                    application.Value?.ToString() ?? "No se pudo aplicar el cambio de estado aprobado de la Identidad.");
            }
            reconciliationPersonIds = new[] { entityId };
            await context.UpdateProgressAsync(
                20,
                0,
                1,
                "Cambio de estado aprobado de la Identidad aplicado; reconciliando sólo sus fuentes vigentes",
                cancellationToken);
        }
        else if (entityType.Equals(nameof(Account), StringComparison.OrdinalIgnoreCase)
                  && currentPersonIdsOverride is null)
        {
            var application = await (_accountIdentity
                    ?? throw new InvalidOperationException("No está disponible el servicio de titularidad de Cuentas."))
                .ApplyPersonChangeByInternalIdAsync(
                    entityId,
                    context.Payload.GetString("afterJson", "{}"),
                    context.Item.Id,
                    cancellationToken);
            if (application.Status != OperationStatus.Success)
                throw new InvalidOperationException(application.Error
                    ?? "No se pudo aplicar el cambio de titularidad aprobado de la Cuenta.");
            await context.UpdateProgressAsync(
                20,
                0,
                reconciliationPersonIds.Count,
                "Cambio de titularidad aprobado aplicado; reconciliando sólo la Cuenta y las Identidades afectadas",
                cancellationToken);
        }
        else if (entityType.Equals(nameof(BusinessApplication), StringComparison.OrdinalIgnoreCase)
                  && currentPersonIdsOverride is null)
        {
            var currentPopulation = await _population.GetForBusinessApplicationByInternalIdAsync(entityId, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró la Aplicación de la reconciliación.");
            reconciliationPersonIds = currentPopulation.PersonIds;
            await ExecuteActivationGuardedAsync(
                context,
                async ct =>
                {
                    await (_businessApplications
                            ?? throw new InvalidOperationException("No está disponible el servicio de Aplicaciones."))
                        .ApplyStateChangeByInternalIdAsync(
                            entityId,
                            context.Payload.GetString("afterJson", "{}"),
                            context.Item.Id,
                            ct);
                    return true;
                },
                cancellationToken);
            await context.UpdateProgressAsync(
                20,
                0,
                reconciliationPersonIds.Count,
                "Cambio de estado aprobado de la Aplicación aplicado; reconciliando sólo sus destinos técnicos",
                cancellationToken);
        }
        else if (entityType.Equals("TechnicalPermission", StringComparison.OrdinalIgnoreCase)
                 && currentPersonIdsOverride is null)
        {
            var currentPopulation = await _population.GetForTechnicalPermissionByInternalIdAsync(entityId, cancellationToken);
            reconciliationPersonIds = currentPopulation?.PersonIds
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToArray()
                ?? Array.Empty<long>();
        }
        else
        {
            var structureType = entityType.ToUpperInvariant() switch
            {
                "AGILETRIBE" => "Tribe",
                "AGILESQUAD" => "Squad",
                "AGILECHAPTER" => "Chapter",
                "AGILEGUILD" => "Guild",
                _ => null
            };
            if (structureType is not null)
            {
                var afterJson = context.Payload.GetString("afterJson", "{}");
                var currentPopulation = await _population.GetForAgileStructureByInternalIdAsync(structureType, entityId, cancellationToken);
                reconciliationPersonIds = currentPopulation?.PersonIds
                    .Where(id => id > 0)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToArray()
                    ?? Array.Empty<long>();
                await PrepareAgileActivationCheckpointAsync(
                    context, entityType, entityId, afterJson, cancellationToken);
                await ExecuteActivationGuardedAsync(
                    context,
                    async ct =>
                    {
                        await _impact.ApplyAgileStructureChangeByInternalIdAsync(
                            structureType, entityId, afterJson, context.Item.Id, ct);
                        return true;
                    },
                    cancellationToken);
                await context.UpdateProgressAsync(20, 0, reconciliationPersonIds.Count, "Cambio de estructura Agile aplicado; reconciliando accesos", cancellationToken);
            }
        }

        var persistedScope = await ReadPopulationAccessCheckpointAsync(context, cancellationToken);
        if (persistedScope is not null)
        {
            // Vigencias Agile conservan la causa compuesta en la cola y un nombre breve en el payload.
            if (persistedScope.EntityType != context.Item.EntityType
                || persistedScope.EntityId != context.Item.EntityId || persistedScope.EntityId != entityId)
                throw new InvalidOperationException("El checkpoint de reconciliación no corresponde al modelo de la tarea.");
            reconciliationPersonIds = persistedScope.PersonScopes.Keys.Order().ToArray();
        }
        if (entityType is "AgileActivation" or "AgileExpiration" or "AgileValidityExtension" or "AccessPolicyExceptionReconciliation")
            await _impact.BeginTemporalReconciliationNoticeByInternalIdAsync(context.Item.Id, cancellationToken);
        var (applied, failed, queued, samples, concurrencyConflicts) = await ApplyToPersonsAsync(
            reconciliationPersonIds,
            personId => new AccessModelPersonReconciliationRequest(
                personId,
                AccessModelPersonReconciliationOperations.ReconcileAccess,
                PositionId: null,
                execute,
                dryRun,
                reason,
                $"{context.Item.PublicId:N}:{personId}",
                RemovedTechnicalPermissionIds: removedPermissionIds,
                AffectedTechnicalPermissionIds: affectedPermissionIds,
                ReconciliationScope: reconciliationScope),
            context,
            "Reconciliación de acceso",
            cancellationToken,
            shouldCaptureAllResults: entityType.StartsWith("Agile", StringComparison.OrdinalIgnoreCase),
            resumeFrom: ResolveResumeIndex(context, reconciliationPersonIds));

        if (failed > 0)
        {
            var failureResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                success = false,
                entityType,
                entityId,
                affectedPersons = personIds.Count,
                reconciledPersons = reconciliationPersonIds.Count,
                processed = applied,
                queued,
                failed,
                execute,
                dryRun,
                samples,
                concurrencyConflicts
            });
            throw new SataxisExecutionException(
                "ACCESS_MODEL_RECONCILIATION_FAILED",
                $"La reconciliación de acceso falló para {failed} de {reconciliationPersonIds.Count} Identidades del alcance vigente para {entityLabel}.",
                retryable: true,
                userAction: "Revise los resultados técnicos y la configuración de los conectores. El Worker reintentará la tarea según la política de la cola.",
                resultJson: failureResultJson);
        }

        return new
        {
            success = failed == 0,
            entityType,
            entityId,
            affectedPersons = personIds.Count,
            reconciledPersons = reconciliationPersonIds.Count,
            applied,
            queued,
            failed,
            execute,
            dryRun,
            samples,
            concurrencyConflicts
        };
    }

    private Task<TResult> ExecuteActivationGuardedAsync<TResult>(
        ExecutionQueueJobContext context,
        Func<CancellationToken, Task<TResult>> apply,
        CancellationToken cancellationToken)
    {
        var unitModel = context.Item.EntityType == nameof(OrganizationUnit) && context.Payload.GetString("operationVariant", "") == "OrganizationUnitModel";
        var activates = ContainsActivation(context);
        if (!unitModel && !activates && !(context.Item.EntityType == nameof(BusinessApplication)
            && context.Payload.GetString("operationVariant", "") == "BusinessApplicationModel"))
        {
            return apply(cancellationToken);
        }

        if (_sodActivationGuard is null)
        {
            throw new SataxisExecutionException(
                "SOD_ACTIVATION_GUARD_UNAVAILABLE",
                "La activación no puede ejecutarse porque la validación SoD no está disponible.",
                retryable: false,
                userAction: "Revise la configuración del Worker antes de volver a ejecutar la tarea.");
        }

        return _sodActivationGuard.ExecuteAsync(context.Item.Id, apply, cancellationToken);
    }

    private Task PrepareAgileActivationCheckpointAsync(
        ExecutionQueueJobContext context,
        string entityType,
        long entityId,
        string afterJson,
        CancellationToken cancellationToken)
    {
        return ContainsActivation(context)
            ? _impact.PrepareAgileActivationCheckpointByInternalIdAsync(
                entityType, entityId, afterJson, context.Item.Id, cancellationToken)
            : Task.CompletedTask;
    }

    private static bool ContainsActivation(ExecutionQueueJobContext context)
    {
        if (context.Item.OperationType == ExecutionOperationTypes.Activate) return true;
        using var payload = JsonDocument.Parse(context.Item.PayloadJson);
        return payload.RootElement.TryGetProperty("operationTypes", out var operations)
            && operations.ValueKind == JsonValueKind.Array
            && operations.EnumerateArray().Any(x => x.GetString() == ExecutionOperationTypes.Activate);
    }

    private static void ValidateGenericModelIdentity(ExecutionQueueJobContext context, string payloadEntityType, long entityId)
    {
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(context.Item.ResultJson);
        if (checkpoint is not null
            && (checkpoint.EntityType != context.Item.EntityType || checkpoint.EntityId != context.Item.EntityId))
            throw new InvalidOperationException("El checkpoint de reconciliación no corresponde al modelo de la tarea.");
        var parts = context.Item.EntityType.Split(':');
        var expectedPayloadType = context.Item.EntityType;
        if (parts[0] is "AgileActivation" or "AgileValidityExtension" or "AgileExpiration")
        {
            if (parts.Length != 3 || parts[1] != context.Payload.GetString("sourceType", "")
                || parts[1] is not ("AgileTribe" or "AgileSquad" or "AgileChapter" or "AgileGuild"
                    or "AgileRole" or "AgileStructureRoleConfiguration" or "PersonAgileRoleAssignment")
                || !long.TryParse(parts[2], out var ticks) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
                throw new InvalidOperationException("El pedido no corresponde a la causa completa de la tarea Agile.");
            expectedPayloadType = parts[0];
            if (checkpoint is null)
                throw new InvalidOperationException("La tarea de vigencia Agile no conserva su alcance; no puede recalcularlo al ejecutarse.");
        }
        else if (parts[0] == "AccessPolicyExceptionExpiration")
        {
            if (parts.Length != 2 || !long.TryParse(parts[1], out var ticks) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
                throw new InvalidOperationException("El pedido no corresponde a la causa completa del vencimiento de excepción.");
            expectedPayloadType = "AccessPolicyExceptionReconciliation";
        }
        else if (context.Item.EntityType == "AccessPolicyException")
        {
            expectedPayloadType = "AccessPolicyExceptionReconciliation";
        }
        if (!payloadEntityType.Equals(expectedPayloadType, StringComparison.OrdinalIgnoreCase)
            || entityId <= 0 || context.Item.EntityId != entityId)
            throw new InvalidOperationException("El pedido no corresponde a la entidad y al identificador de la tarea.");
    }

    private static string ModelEntityLabel(string entityType)
    {
        return entityType.ToUpperInvariant() switch
        {
            "POSITION" => "la Posición Laboral",
            "TECHNICALROLE" => "el Rol Técnico",
            "LABORROLE" => "el Rol Laboral",
            "TECHNICALPERMISSION" => "el Permiso Técnico",
            "BUSINESSAPPLICATION" => "la Aplicación",
            "AGILEROLE" => "el Rol Agile",
            "AGILESTRUCTUREROLECONFIGURATION" => "la configuración de Roles Agile",
            "AGILETRIBE" => "la Tribe",
            "AGILESQUAD" => "el Squad",
            "AGILECHAPTER" => "el Chapter",
            "AGILEGUILD" => "el Guild",
            "AGILEVALIDITYEXTENSION" => "la prórroga Agile",
            "ACCESSPOLICYEXCEPTIONRECONCILIATION" => "la excepción de acceso",
            _ => "la entidad del modelo de acceso"
        };
    }

    private async Task<object> ExecuteAccessModelPersonReconciliationAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var request = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(
            context.Payload.Raw,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("El trabajo individual no contiene una reconciliación válida.");
        if (request.PersonId <= 0)
        {
            throw new InvalidOperationException("El trabajo individual no identifica la Identidad que debe reconciliar.");
        }

        await context.UpdateProgressAsync(
            15,
            0,
            1,
            "Reconciliando el acceso efectivo de la Identidad",
            cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        var result = await ExecutePopulationPersonOperationAsync(
            _impact,
            request,
            context.Item.Id,
            cancellationToken);
        var blocked = result?.Reconciliation?.IsBlocked == true;
        if (result is null || !result.Success || blocked)
        {
            var message = result?.Message ?? "La reconciliación individual no devolvió un resultado válido.";
            var failureResultJson = result?.Reconciliation is { } reconciliation
                ? JsonSerializer.Serialize(new { success = false, request.PersonId, Message = message, reconciliation })
                : string.Empty;
            throw new SataxisExecutionException(
                "ACCESS_MODEL_PERSON_RECONCILIATION_FAILED",
                message,
                retryable: !blocked,
                userAction: "Corrija la causa informada en la reconciliación. Las demás Identidades conservan sus trabajos independientes.",
                resultJson: failureResultJson);
        }

        return new
        {
            success = true,
            request.PersonId,
            result.Message,
            reconciliation = result.Reconciliation
        };
    }

    private async Task<(int Applied, int Failed, int Queued, IReadOnlyList<object> Samples, IReadOnlyList<object> ConcurrencyConflicts)> ApplyToPersonsAsync(
        IReadOnlyList<long> personIds,
        Func<long, AccessModelPersonReconciliationRequest> operationFactory,
        ExecutionQueueJobContext context,
        string progressPrefix,
        CancellationToken cancellationToken,
        bool shouldCaptureAllResults = false,
        int resumeFrom = 0
    )
    {
        if (_executionQueue is not null)
        {
            return await QueuePopulationPersonChildrenAsync(
                personIds,
                operationFactory,
                context,
                cancellationToken,
                shouldCaptureAllResults,
                resumeFrom);
        }

        var accessCheckpoint = await ReadPopulationAccessCheckpointAsync(context, cancellationToken);
        if (accessCheckpoint is not null) personIds = accessCheckpoint.PersonScopes.Keys.Order().ToArray();
        var applied = Math.Clamp(resumeFrom, 0, personIds.Count);
        var failed = 0;
        var samples = new List<object>();
        var concurrencyConflicts = new List<object>();
        var checkpointToken = BuildPopulationCheckpointToken(personIds);
        if (accessCheckpoint is not null
            && (accessCheckpoint.EntityType != context.Item.EntityType || accessCheckpoint.EntityId != context.Item.EntityId))
            throw new InvalidOperationException("El alcance persistido no corresponde al trabajo de población.");
        if (personIds.Count == 0)
            await context.UpdateProgressAsync(90, 0, 0,
                "Alcance resuelto sin Identidades para reconciliar", cancellationToken, checkpointToken);
        for (var index = applied; index < personIds.Count; index++)
        {
            var personId = personIds[index];
            await context.EnsureCanContinueAsync(cancellationToken);
            var startingPercent = personIds.Count == 0 ? 90 : 20 + (int)Math.Round((double)applied / personIds.Count * 70);
            await context.UpdateProgressAsync(startingPercent, applied, personIds.Count, $"{progressPrefix}: procesando Identidad {index + 1}/{personIds.Count}", cancellationToken, checkpointToken);
            AccessImpactResultDto? result;
            var operation = operationFactory(personId);
            if (accessCheckpoint is not null)
            {
                if (!accessCheckpoint.PersonScopes.TryGetValue(personId, out var personScope))
                    throw new InvalidOperationException("La Identidad no está incluida en el alcance persistido del trabajo de población.");
                operation = operation with { ReconciliationScope = personScope };
            }
            try
            {
                if (_populationPersonOperations is null)
                {
                    // Compatibilidad para pruebas unitarias que construyen el handler a mano.
                    // La composición productiva siempre registra el ejecutor aislado.
                    result = await ExecutePopulationPersonOperationAsync(
                        _impact,
                        operation,
                        context.Item.Id,
                        cancellationToken);
                }
                else
                {
                    var execution = await _populationPersonOperations.ExecuteAsync(
                        (services, ct) => ExecutePopulationPersonOperationAsync(
                            services.GetRequiredService<IAccessImpactService>(),
                            operation,
                            context.Item.Id,
                            ct),
                        cancellationToken);
                    result = execution.Result;
                    for (var conflictIndex = 0; conflictIndex < execution.ConcurrencyConflicts.Count; conflictIndex++)
                    {
                        concurrencyConflicts.Add(BuildPopulationConcurrencyDiagnostic(
                            context,
                            personId,
                            index,
                            personIds.Count,
                            conflictIndex + 1,
                            willRetry: true,
                            recovered: true,
                            execution.ConcurrencyConflicts[conflictIndex]));
                    }

                    if (execution.ConcurrencyConflicts.Count > 0)
                    {
                        await context.UpdateProgressAsync(
                            startingPercent,
                            applied,
                            personIds.Count,
                            $"{progressPrefix}: conflicto interno recuperado con un contexto limpio para la Identidad {index + 1}/{personIds.Count}",
                            cancellationToken,
                            checkpointToken);
                    }
                }
            }
            catch (Exception exception) when (PopulationPersonOperationExecutor.ContainsPersistenceConcurrencyDiagnostic(exception))
            {
                var attempts = PopulationPersonOperationExecutor.ReadConcurrencyAttempts(exception);
                var attemptDetails = attempts
                    .Select((diagnostic, attemptIndex) => BuildPopulationConcurrencyDiagnostic(
                        context,
                        personId,
                        index,
                        personIds.Count,
                        attemptIndex + 1,
                        willRetry: attemptIndex + 1 < attempts.Count,
                        recovered: false,
                        diagnostic))
                    .ToArray();
                var failureResultJson = JsonSerializer.Serialize(new
                {
                    success = false,
                    errorCode = "DATABASE_CONCURRENCY_CONFLICT",
                    phase = "PlanificacionInternaAntesDePlataforma",
                    externalMutationStarted = false,
                    parentExecutionQueueItemId = context.Item.PublicId,
                    parentInternalExecutionQueueItemId = context.Item.Id,
                    personId,
                    personPosition = index + 1,
                    totalPersons = personIds.Count,
                    concurrencyAttempts = attemptDetails
                });
                throw new SataxisExecutionException(
                    "DATABASE_CONCURRENCY_CONFLICT",
                    "La planificación interna de una Identidad conservó un conflicto de concurrencia después de un reintento con contexto limpio.",
                    retryable: false,
                    userAction: "Revise la entidad, la clave y los RowVersion del diagnóstico. Luego reintente manualmente desde el último checkpoint confirmado.",
                    innerException: exception,
                    resultJson: failureResultJson,
                    technicalDetails: failureResultJson);
            }
            if (result is null || !result.Success)
            {
                failed++;
            }
            if (shouldCaptureAllResults || samples.Count < 40)
            {
                samples.Add(new { personId, result?.Success, result?.Message });
            }
            if (failed > 0)
            {
                await context.UpdateProgressAsync(startingPercent, applied, personIds.Count, $"{progressPrefix}: falló la Identidad {index + 1}/{personIds.Count}; checkpoint conservado en {applied}/{personIds.Count}", cancellationToken, checkpointToken);
                break;
            }
            applied++;
            var percent = personIds.Count == 0 ? 90 : 20 + (int)Math.Round((double)applied / personIds.Count * 70);
            await context.UpdateProgressAsync(percent, applied, personIds.Count, $"{progressPrefix}: checkpoint confirmado {applied}/{personIds.Count}", cancellationToken, checkpointToken);
        }
        return (applied, failed, 0, samples, concurrencyConflicts);
    }

    private async Task<(int Applied, int Failed, int Queued, IReadOnlyList<object> Samples, IReadOnlyList<object> ConcurrencyConflicts)> QueuePopulationPersonChildrenAsync(
        IReadOnlyList<long> personIds,
        Func<long, AccessModelPersonReconciliationRequest> operationFactory,
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken,
        bool shouldCaptureAllResults,
        int resumeFrom
    )
    {
        var inheritedReason = OperationReasonContinuation.FromPayload(context.Payload.Raw, context.Item.PublicId);
        var accessCheckpoint = await ReadPopulationAccessCheckpointAsync(context, cancellationToken);
        if (accessCheckpoint is not null) personIds = accessCheckpoint.PersonScopes.Keys.Order().ToArray();
        var queued = Math.Clamp(resumeFrom, 0, personIds.Count);
        var samples = new List<object>();
        var checkpointToken = BuildPopulationCheckpointToken(personIds);
        if (accessCheckpoint is not null
            && (accessCheckpoint.EntityType != context.Item.EntityType || accessCheckpoint.EntityId != context.Item.EntityId))
            throw new InvalidOperationException("El alcance persistido no corresponde al trabajo de población.");
        if (personIds.Count == 0)
            await context.UpdateProgressAsync(90, 0, 0,
                "Alcance resuelto sin Identidades para reconciliar", cancellationToken, checkpointToken);
        for (var index = queued; index < personIds.Count; index++)
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            var personId = personIds[index];
            var operation = operationFactory(personId);
            if (inheritedReason is not null)
                operation = operation with { Reason = inheritedReason.Reason, ReasonContext = inheritedReason.Context };
            if (accessCheckpoint is not null)
            {
                if (!accessCheckpoint.PersonScopes.TryGetValue(personId, out var personScope))
                    throw new InvalidOperationException("La Identidad no está incluida en el alcance persistido del trabajo de población.");
                operation = operation with { ReconciliationScope = personScope };
            }
            if (operation.PersonId != personId)
            {
                throw new InvalidOperationException("La reconciliación individual no coincide con la Identidad de la población.");
            }

            var child = await _executionQueue!.EnqueueAsync(new EnqueueExecutionRequest(
                JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
                QueueName: ExecutionQueueNames.IamAccess,
                PayloadJson: JsonSerializer.Serialize(operation),
                Priority: context.Item.Priority,
                PriorityWeight: context.Item.PriorityWeight,
                RequestSource: "SATAxis.AccessModelPopulation",
                EntityType: nameof(Person),
                InternalEntityId: personId,
                MaxAttempts: context.Item.MaxAttempts,
                InternalParentExecutionQueueItemId: context.Item.Id,
                Resources:
                [
                    new EnqueueExecutionResourceRequest(
                        $"person-access:{personId:D20}",
                        "el acceso efectivo de la Identidad")
                ]), cancellationToken);
            if (shouldCaptureAllResults || samples.Count < 40)
            {
                samples.Add(new
                {
                    personId,
                    executionQueueItemId = child.Id,
                    status = child.Status
                });
            }

            queued++;
            var percent = personIds.Count == 0
                ? 90
                : 20 + (int)Math.Round((double)queued / personIds.Count * 70);
            await context.UpdateProgressAsync(
                percent,
                queued,
                personIds.Count,
                $"Programando reconciliaciones: {queued} de {personIds.Count} Identidades",
                cancellationToken,
                checkpointToken);
        }

        return (0, 0, queued, samples, Array.Empty<object>());
    }

    private async Task<PolicyAccessReconciliationCheckpoint?> ReadPopulationAccessCheckpointAsync(
        ExecutionQueueJobContext context, CancellationToken cancellationToken)
    {
        var resultJson = context.Item.ResultJson;
        if (_executionQueue is not null)
        {
            var current = await _executionQueue.GetByInternalIdAsync(context.Item.Id, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró el trabajo padre que conserva el alcance de la población.");
            resultJson = current.ResultJson;
        }
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(resultJson);
        if (context.Item.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && context.Item.EntityType == nameof(BusinessApplication)
            && context.Payload.GetString("operationVariant", "") == "BusinessApplicationModel"
            && (checkpoint is null || !checkpoint.PopulationResolved))
            throw new InvalidOperationException("La definición de Aplicación aplicada no conserva los destinos confirmados por Identidad.");
        if (context.Item.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && (context.Item.EntityType is nameof(OrganizationUnitPosition) or nameof(OrganizationUnit)
                || context.Item.EntityType == nameof(PositionLaborRole) && context.Payload.GetString("operationVariant", "") == FormalOrganizationModelProposalVariants.PositionLaborRole)
            && (checkpoint is null || !checkpoint.PopulationResolved))
            throw new InvalidOperationException("El vínculo formal aplicado no conserva su población y destinos confirmados; no puede reconciliar sin alcance.");
        if (context.Item.JobType == ExecutionQueueTypes.PositionModelApplication
            && (checkpoint is null || !checkpoint.PopulationResolved))
            throw new InvalidOperationException("La Posición aplicada no conserva su población y destinos confirmados; no puede reconciliar sin alcance.");
        if (context.Item.JobType == ExecutionQueueTypes.LaborRoleModelApplication
            && (checkpoint is null || !checkpoint.PopulationResolved))
            throw new InvalidOperationException("El Rol Laboral aplicado no conserva su población y destinos confirmados; no puede programar reconciliaciones sin alcance.");
        if (checkpoint is null && context.Item.JobType is ExecutionQueueTypes.RoleModelApplication or ExecutionQueueTypes.PermissionModelApplication
            && context.Payload.GetString("operationVariant", "") == "TechnicalModelProposal")
            throw new InvalidOperationException("La propuesta técnica aplicada no conserva sus destinos físicos; no puede programar reconciliaciones sin alcance.");
        return checkpoint;
    }

    private static (string Reason, OperationReasonContext? Context) ReadImpactReason(
        ExecutionQueueJobContext context, string fallback)
    {
        var reason = context.Payload.GetString("reason", fallback);
        var continuation = OperationReasonContinuation.FromPayload(context.Payload.Raw, context.Item.PublicId);
        return (reason, string.Equals(continuation?.Reason, reason, StringComparison.Ordinal)
            ? continuation?.Context : null);
    }

    private static Task<AccessImpactResultDto?> ExecutePopulationPersonOperationAsync(
        IAccessImpactService impact,
        AccessModelPersonReconciliationRequest operation,
        long originExecutionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        var request = new AccessImpactRequest(
            operation.Execute,
            operation.DryRun,
            operation.Reason,
            Force: false,
            IdempotencyKey: operation.IdempotencyKey,
            RemovedTechnicalPermissionIds: operation.RemovedTechnicalPermissionIds,
            InternalOriginExecutionQueueItemId: originExecutionQueueItemId,
            AffectedTechnicalPermissionIds: operation.AffectedTechnicalPermissionIds,
            ReconciliationScope: operation.ReconciliationScope,
            InternalOperationReasonContext: operation.ReasonContext);
        return operation.Operation switch
        {
            AccessModelPersonReconciliationOperations.ReconcileAccess =>
                impact.ReconcilePersonAccessByInternalIdAsync(
                    operation.PersonId,
                    request,
                    cancellationToken),
            AccessModelPersonReconciliationOperations.ApplyPositionModel when operation.PositionId.GetValueOrDefault() > 0 =>
                impact.ApplyPositionModelByInternalIdAsync(
                    operation.PersonId,
                    operation.PositionId!.Value,
                    request,
                    cancellationToken),
            AccessModelPersonReconciliationOperations.ApplyPositionModel =>
                throw new InvalidOperationException("La reconciliación individual no identifica la Posición Laboral."),
            _ => throw new InvalidOperationException("La operación de reconciliación individual no es válida.")
        };
    }

    private static object BuildPopulationConcurrencyDiagnostic(
        ExecutionQueueJobContext context,
        long personId,
        int personIndex,
        int totalPersons,
        int attempt,
        bool willRetry,
        bool recovered,
        PersistenceConcurrencyDiagnostic persistence
    )
    {
        return new
        {
            parentExecutionQueueItemId = context.Item.PublicId,
            parentInternalExecutionQueueItemId = context.Item.Id,
            personId,
            personPosition = personIndex + 1,
            totalPersons,
            attempt,
            phase = "PlanificacionInternaAntesDePlataforma",
            externalMutationStarted = false,
            willRetry,
            recovered,
            persistence
        };
    }

    private static int ResolveResumeIndex(
        ExecutionQueueJobContext context,
        IReadOnlyList<long> personIds
    )
    {
        var populationCount = personIds.Count;
        if (context.Item.Attempts <= 1
            || context.Item.ProgressTotal != populationCount
            || context.Item.ProgressCurrent <= 0
            || !TryReadPopulationCheckpointToken(context.Item.ResultJson, out var persistedToken)
            || !string.Equals(persistedToken, BuildPopulationCheckpointToken(personIds), StringComparison.Ordinal))
        {
            return 0;
        }

        return (int)Math.Clamp(context.Item.ProgressCurrent, 0, populationCount);
    }

    private static string BuildPopulationCheckpointToken(
        IReadOnlyList<long> personIds
    )
    {
        var canonicalPopulation = string.Join(",", personIds);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalPopulation));
        return $"person-prefix-v1:{personIds.Count}:{Convert.ToHexString(hash)}";
    }

    private static bool TryReadPopulationCheckpointToken(
        string resultJson,
        out string checkpointToken
    )
    {
        checkpointToken = string.Empty;
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(resultJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("workerCheckpointToken", out var tokenElement)
                && tokenElement.ValueKind == JsonValueKind.String)
            {
                checkpointToken = tokenElement.GetString() ?? string.Empty;
                return !string.IsNullOrWhiteSpace(checkpointToken);
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }
}
