using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Certification;
using SATAxis.Application.Dashboard;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Batch;
using SATAxis.Application.Connectors;
using SATAxis.Application.Persistence;
using SATAxis.Application.Operations;
using SATAxis.Application.Lookups;
using SATAxis.Application.Matrices;
using SATAxis.Application.Scheduling;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Data;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSataxisInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var dynamicQueryDefaults = new DynamicEntityQueryOptions();
        services.AddSingleton(new DynamicEntityQueryOptions
        {
            DefaultPageSize = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:DefaultPageSize", dynamicQueryDefaults.DefaultPageSize),
            MaximumPageSize = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumPageSize", dynamicQueryDefaults.MaximumPageSize),
            MaximumFilterNodes = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumFilterNodes", dynamicQueryDefaults.MaximumFilterNodes),
            MaximumFilterGroupDepth = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumFilterGroupDepth", dynamicQueryDefaults.MaximumFilterGroupDepth),
            MaximumPropertyPathDepth = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumPropertyPathDepth", dynamicQueryDefaults.MaximumPropertyPathDepth),
            MaximumOrderFields = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumOrderFields", dynamicQueryDefaults.MaximumOrderFields),
            MaximumSelectedFields = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumSelectedFields", dynamicQueryDefaults.MaximumSelectedFields),
            MaximumExplicitExpands = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumExplicitExpands", dynamicQueryDefaults.MaximumExplicitExpands),
            MaximumExpandDepth = ReadPositiveInt(configuration, "SATAxis:DynamicQueries:MaximumExpandDepth", dynamicQueryDefaults.MaximumExpandDepth)
        });
        services.AddSataxisDatabaseLifecycle(configuration);
        services.AddSingleton<CertificationEvaluationEngine>();
        services.AddScoped<ICertificationCampaignApplicationService, CertificationCampaignApplicationService>();
        services.AddScoped<ICertificationWorkbenchApplicationService, CertificationWorkbenchApplicationService>();
        services.AddScoped<IEnterpriseLookupService, EnterpriseLookupService>();
        services.AddScoped<ICertificationScopeResolver, CertificationScopeResolver>();
        services.AddScoped<IExecutiveDashboardQueryService, ExecutiveDashboardQueryService>();
        services.AddScoped<SATAxis.Application.Positions.IPositionAccessModelService, PositionAccessModelService>();
        services.AddScoped<SATAxis.Application.Positions.IPositionLaborRoleModelService, PositionLaborRoleModelService>();
        services.AddScoped<ICompanyModelService, CompanyModelService>();
        services.AddScoped<IOrganizationUnitTypeModelService, OrganizationUnitTypeModelService>();
        services.AddScoped<ITechnicalPlatformModelService, TechnicalPlatformModelService>();
        services.AddScoped<IBusinessProcessModelService, BusinessProcessModelService>();
        services.AddScoped<SATAxis.Application.LaborRoles.ITechnicalAccessCatalogService, TechnicalAccessCatalogService>();
        services.AddScoped<SATAxis.Application.LaborRoles.ILaborRoleModelService, LaborRoleModelService>();
        services.AddScoped<SATAxis.Application.TechnicalAccess.ITechnicalAccessModelService, TechnicalAccessModelService>();
        services.AddScoped<SATAxis.Application.ReadModels.IPlatformOperationalReadStore, PlatformOperationalReadStore>();
        services.AddScoped<SATAxis.Application.Agile.IAgileGovernanceStore, AgileGovernanceStore>();
        services.AddScoped<SATAxis.Application.Agile.IAgileEnterpriseService, AgileEnterpriseService>();
        services.AddScoped<IAgileExpirationService, AgileExpirationService>();
        services.AddScoped<PersonAdditionalLaborRoleExpirationService>();
        services.AddScoped<PersonOrganizationalAssignmentExpirationService>();
        services.AddScoped<AccountTechnicalPermissionAssignmentExpirationService>();
        services.AddScoped<TechnicalAccessAssignmentStateService>();
        services.AddScoped<IExternalSqlReadService, ExternalSqlReadService>();
        services.AddScoped<IConnectorCaptureService, ConnectorCaptureService>();
        services.AddSingleton(new Services.Sap.SapRoleClient(configuration["SATAxis:Sap:BridgePath"], configuration["SATAxis:Sap:NcoDirectory"]));
        services.AddScoped<Services.Sap.SapRoleWriteService>();
        services.AddScoped<IScheduledExecutionCoordinator, ScheduledExecutionCoordinator>();
        services.AddScoped<IAccessImpactPopulationQuery, AccessImpactPopulationQuery>();
        services.AddScoped<INotificationJobProcessor, NotificationJobProcessor>();
        services.AddScoped<IScheduledJobExecutionProcessor, ScheduledJobExecutionProcessor>();
        services.AddScoped<ActiveDirectoryAuthenticator>();
        services.AddScoped<IExternalDirectoryConnectionProbe, ExternalDirectoryConnectionProbe>();
        services.AddScoped<IExternalDirectorySessionValidator, ExternalDirectorySessionValidator>();
        services.AddScoped<IExternalDirectoryAuthenticator>(provider => provider.GetRequiredService<ActiveDirectoryAuthenticator>());
        services.AddScoped<IExternalDirectoryAuthorizationReader>(provider => provider.GetRequiredService<ActiveDirectoryAuthenticator>());
        services.AddScoped<IExternalDirectoryConfigurationTester>(provider => provider.GetRequiredService<ActiveDirectoryAuthenticator>());
        services.AddScoped<IExecutionFailureClassifier, ExecutionFailureClassifier>();
        services.AddScoped<IRuntimeDatabaseReadinessService, RuntimeDatabaseReadinessService>();
        services.AddScoped<SATAxis.Application.TestData.ITestDataSet, SATAxis.Infrastructure.TestData.Sets.Default.DefaultTestDataSet>();
        services.AddScoped<SATAxis.Application.TestData.ITestDataSet, SATAxis.Infrastructure.TestData.Sets.Demo.DemoTestDataSet>();
        services.AddScoped<SATAxis.Application.TestData.ITestDataSet, SATAxis.Infrastructure.TestData.Sets.Pr2.Pr2TestDataSet>();
        services.AddScoped<IDemoDataService, DemoDataService>();
        services.AddScoped<IDevelopmentDatabaseResetService, DevelopmentDatabaseResetService>();
        services.AddScoped<ISystemTimeZoneProvider, SystemTimeZoneProvider>();
        services.AddScoped<IEnterpriseConfigurationService, EnterpriseConfigurationService>();
        services.AddScoped<SATAxis.Application.AccountDiscovery.IAccountPolicyService, AccountDiscovery.AccountPolicyService>();
        services.AddScoped<AccountDiscovery.AccountDiscoveryInputReader>();
        services.AddScoped<AccountDiscovery.AccountDiscoverySourceReader>();
        services.AddScoped<AccountDiscovery.AccountDiscoveryComparisonService>();
        services.AddScoped<AccountDiscovery.AccountDiscoveryService>();
        services.AddScoped<SATAxis.Application.AccountDiscovery.IAccountDiscoveryOwnershipApplicationService>(provider => provider.GetRequiredService<AccountDiscovery.AccountDiscoveryService>());
        services.AddScoped<SATAxis.Application.AccountDiscovery.IAccountDiscoveryReviewService>(provider => provider.GetRequiredService<AccountDiscovery.AccountDiscoveryService>());
        services.AddScoped<SATAxis.Application.PersonFunctions.IPersonFunctionPolicyService, PersonFunctionPolicyService>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<ExternalOperationErrorDiagnostics>();
        services.AddScoped<SATAxis.Application.Diagnostics.IExternalOperationErrorDiagnostics>(
            provider => provider.GetRequiredService<ExternalOperationErrorDiagnostics>());
        services.AddScoped(typeof(ICrudService<>), typeof(CrudService<>));
        services.AddScoped(typeof(IDynamicEntityQueryService<>), typeof(DynamicEntityQueryService<>));
        services.AddScoped<IDynamicEntityQueryService<ReportRun>, CertificationPdfReportRunQueryService>();
        services.AddScoped(typeof(IInternalEntityDeletionService<>), typeof(CrudService<>));
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IResourcePermissionEvaluator, ResourcePermissionEvaluator>();
        services.AddScoped<IDirectoryAuthorizationSessionRetention, DirectoryAuthorizationSessionRetention>();
        services.AddScoped<ISecurityMatrixService, SecurityMatrixService>();
        services.AddScoped<IDashboardMetricsService, DashboardMetricsService>();

        services.AddScoped<IMatrixImportService, MatrixImportService>();
        services.AddScoped<IConnectorService, ConnectorService>();
        services.AddScoped<IConnectorOperationConfigurationService, ConnectorOperationConfigurationService>();
        services.AddScoped<IEnterpriseConnectorService, EnterpriseConnectorService>();
        services.AddScoped<IAccessReconciliationService, AccessReconciliationService>();
        services.AddScoped<ICertificationService, CertificationService>();
        services.AddScoped<IAccessRemediationTaskService, AccessRemediationTaskService>();
        services.AddScoped<UserNotificationCenterService>();
        services.AddScoped<SATAxis.Application.Notifications.IUserNotificationCenterService>(provider => provider.GetRequiredService<UserNotificationCenterService>());
        services.AddScoped<SATAxis.Application.Notifications.INotificationRetentionService, NotificationRetentionService>();
        services.AddScoped<AccessImpactService>();
        services.AddScoped<IAccessImpactService>(provider => provider.GetRequiredService<AccessImpactService>());
        services.AddScoped<IAccessRemediationObservationExecutor>(provider => provider.GetRequiredService<AccessImpactService>());
        services.AddScoped<IAccessRemediationObservationService, AccessRemediationObservationService>();
        services.AddScoped<IExternalAccountResolutionTestService>(provider => provider.GetRequiredService<AccessImpactService>());
        services.AddScoped<IEffectiveAccessCalculationService, EffectiveAccessCalculationService>();
        services.AddScoped<IPersonAccessExclusionService, PersonAccessExclusionService>();
        services.AddScoped<IApplicationConnectorAccountRecipientAccessService, ApplicationConnectorAccountRecipientAccessService>();
        services.AddScoped<IAccountModelService>(provider => (IAccountModelService)provider.GetRequiredService<IApplicationConnectorAccountRecipientAccessService>());
        services.AddScoped<IBusinessApplicationManagementService, BusinessApplicationManagementService>();
        services.AddScoped<IBusinessApplicationDefinitionService, BusinessApplicationDefinitionService>();
        services.AddScoped<IBusinessProcessCatalogService, BusinessProcessCatalogService>();
        services.AddSingleton<IReportArtifactStore, ReportArtifactStore>();
        services.AddScoped<IReportWorkbookPreviewService, ReportWorkbookPreviewService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IReportViewService>(provider => (IReportViewService)provider.GetRequiredService<IReportService>());
        services.AddScoped<ICertificationRunPdfExportService, CertificationRunPdfExportService>();
        services.AddScoped<IScheduledJobService, ScheduledJobService>();
        services.AddScoped<ISoDService, SoDService>();
        services.AddScoped<ISoDActivationGuard, SoDActivationGuard>();
        services.AddScoped<ICertificationEvidencePackageService, CertificationEvidencePackageService>();
        services.AddScoped<IAdvancedDashboardService, AdvancedDashboardService>();
        services.AddScoped<IExecutionQueueService, ExecutionQueueService>();
        // La resolución diferida evita el ciclo Cuenta -> Cola -> Cuenta.
        services.AddScoped<Func<IApplicationConnectorAccountRecipientAccessService>>(provider =>
            () => provider.GetRequiredService<IApplicationConnectorAccountRecipientAccessService>());
        services.AddScoped<IExecutionQueueTraceService, ExecutionQueueTraceService>();
        services.AddScoped<IAccountIdentityApplicationService, AccountIdentityApplicationService>();
        services.AddScoped<SATAxis.Application.AccountDiscovery.IMainAccountService, SATAxis.Infrastructure.AccountDiscovery.MainAccountService>();
        services.AddSingleton<SATAxis.Infrastructure.AccountDiscovery.AccountNamePolicyValidator>();
        services.AddScoped<IAuditLogApplicationService, AuditLogApplicationService>();
        services.AddScoped<IConnectorManagementQueryService, ConnectorManagementQueryService>();
        services.AddScoped<IMatrixTemplateApplicationService, MatrixTemplateApplicationService>();
        services.AddScoped<IMatrixPublicBoundaryService, MatrixPublicBoundaryService>();
        services.AddScoped<IAccessCatalogPublicBoundaryService, AccessCatalogPublicBoundaryService>();
        services.AddScoped<IAccessDeviationQueryService, AccessDeviationQueryService>();
        services.AddScoped<IAccessPolicyExceptionLifecycleService, AccessPolicyExceptionLifecycleService>();
        services.AddScoped<ISoDRuleLifecycleService, SoDRuleLifecycleService>();
        services.AddScoped<IOrganizationDirectoryQueryService, OrganizationDirectoryQueryService>();
        services.AddScoped<ISapHrRunQueryService, SapHrRunQueryService>();
        services.AddScoped<IResponsibleManagementService, ResponsibleManagementService>();
        services.AddScoped<ISecurityMatrixExportQueryService, SecurityMatrixExportQueryService>();
        services.AddScoped<IMatrixGroupManagementService, MatrixGroupManagementService>();
        services.AddScoped<ISysUserSecurityAssignmentService, SysUserSecurityAssignmentService>();
        services.AddScoped<ISysSecurityCatalogService, SysSecurityCatalogService>();
        services.AddScoped<IOrganizationTreeAdministrationService, OrganizationTreeAdministrationService>();
        services.AddScoped<IOrganizationUnitPositionLifecycleService, OrganizationUnitPositionLifecycleService>();
        services.AddScoped<ICostCenterApplicationService, CostCenterApplicationService>();
        services.AddScoped<IPersonPublicBoundaryService, PersonPublicBoundaryService>();
        services.AddScoped<IRelationshipPublicBoundaryService, RelationshipPublicBoundaryService>();
        services.AddScoped<ICatalogUpdateExecution, CatalogUpdateExecution>();
        services.AddScoped<IFormalOrganizationLifecycleService, FormalOrganizationLifecycleService>();
        services.AddScoped<ITechnicalCatalogLifecycleService, TechnicalCatalogLifecycleService>();
        services.AddScoped<IFormalOrganizationRelationshipLifecycleService, FormalOrganizationRelationshipLifecycleService>();
        services.AddScoped<IPersonOrganizationalAssignmentLifecycleService, PersonOrganizationalAssignmentLifecycleService>();
        services.AddScoped<IPersonIntegralCreationService, PersonIntegralCreationService>();
        services.AddScoped<IPersonWorkspaceQueryService, PersonWorkspaceQueryService>();
        services.AddScoped<IGovernedEntityStateQueryService, GovernedEntityStateQueryService>();
        services.AddGovernedEntityStateResolver<AgileTribe>("Tribe", nameof(AgileTribe));
        services.AddGovernedEntityStateResolver<AgileSquad>("Squad", nameof(AgileSquad));
        services.AddGovernedEntityStateResolver<AgileChapter>("Chapter", nameof(AgileChapter));
        services.AddGovernedEntityStateResolver<AgileGuild>("Guild", nameof(AgileGuild));
        services.AddGovernedEntityStateResolver<AgileRole>(nameof(AgileRole));
        services.AddGovernedEntityStateResolver<AgileStructureRoleConfiguration>(nameof(AgileStructureRoleConfiguration));
        services.AddGovernedEntityStateResolver<Person>(nameof(Person));
        services.AddGovernedEntityStateResolver<PersonOrganizationalAssignment>(nameof(PersonOrganizationalAssignment));
        services.AddGovernedEntityStateResolver<OrganizationUnitPosition>(nameof(OrganizationUnitPosition));
        services.AddGovernedEntityStateResolver<LaborRole>(nameof(LaborRole));
        services.AddGovernedEntityStateResolver<Position>(nameof(Position));
        services.AddGovernedEntityStateResolver<BusinessProcess>(nameof(BusinessProcess));
        services.AddGovernedEntityStateResolver<OrganizationUnitType>(nameof(OrganizationUnitType));
        services.AddGovernedEntityStateResolver<CostCenter>(nameof(CostCenter));
        services.AddGovernedEntityStateResolver<OrganizationUnit>(nameof(OrganizationUnit));
        services.AddGovernedEntityStateResolver<Account>(nameof(Account));
        services.AddGovernedEntityStateResolver<BusinessApplication>(nameof(BusinessApplication));
        services.AddGovernedEntityStateResolver<TechnicalPlatform>(nameof(TechnicalPlatform));
        services.AddGovernedEntityStateResolver<TechnicalConnection>(nameof(TechnicalConnection));
        services.AddGovernedEntityStateResolver<Connector>(nameof(Connector));
        services.AddGovernedEntityStateResolver<TechnicalRole>(nameof(TechnicalRole));
        services.AddGovernedEntityStateResolver<TechnicalPermission>(nameof(TechnicalPermission));
        services.AddGovernedEntityStateResolver<TechnicalAccessResource>(nameof(TechnicalAccessResource));
        services.AddGovernedEntityStateResolver<CertificationCampaign>(nameof(CertificationCampaign));
        services.AddGovernedEntityStateResolver<CertificationCampaignRun>(nameof(CertificationCampaignRun));
        services.AddGovernedEntityStateResolver<AccessDeviation>(nameof(AccessDeviation));
        services.AddGovernedEntityStateResolver<AccessPolicyException>(nameof(AccessPolicyException));
        services.AddGovernedEntityStateResolver<SoDRule>(nameof(SoDRule));
        services.AddGovernedEntityStateResolver<ReportDefinition>(nameof(ReportDefinition));
        services.AddGovernedEntityStateResolver<ReportRun>(nameof(ReportRun));
        services.AddGovernedEntityStateResolver<ScheduledJob>(nameof(ScheduledJob));
        services.AddGovernedEntityStateResolver<SysUser>(nameof(SysUser));
        services.AddGovernedEntityStateResolver<SysGroup>(nameof(SysGroup));
        services.AddGovernedEntityStateResolver<SysRole>(nameof(SysRole));
        services.AddScoped<IGovernedEntityStateResolver, GovernancePolicyStateResolver<ActionGovernancePolicy>>();
        services.AddScoped<IGovernedEntityStateResolver, GovernancePolicyStateResolver<AccessGovernancePolicy>>();
        services.AddScoped<IPersonProfileApplicationService, PersonProfileApplicationService>();
        services.AddScoped<AccessGovernancePolicyService>();
        services.AddScoped<IAccessGovernancePolicyService>(provider => provider.GetRequiredService<AccessGovernancePolicyService>());
        services.AddScoped<IAccessPolicyPendingTaskCoordinator>(provider => provider.GetRequiredService<AccessGovernancePolicyService>());
        services.AddScoped<IAccessGovernancePolicyDefinitionValidator>(provider => provider.GetRequiredService<AccessGovernancePolicyService>());
        services.AddScoped<IGovernancePolicyModelService, GovernancePolicyModelService>();
        services.AddScoped<IWorkerDispatchModeResolver, WorkerDispatchModeResolver>();
        services.AddScoped<IAccessChangeTaskApplicationService, AccessChangeTaskApplicationService>();
        services.AddScoped<IChangeTaskAuthorization, ChangeTaskAuthorization>();
        services.AddScoped<IManualBusinessActionService, ManualBusinessActionService>();
        services.AddScoped<IConnectorConsoleApplicationService, ConnectorConsoleApplicationService>();
        services.AddScoped<IRecipientRetentionQueries, RecipientRetentionQueries>();
        services.AddScoped<ITechnicalCatalogTableQueryService, TechnicalCatalogTableQueryService>();
        services.AddScoped<ITechnicalConnectionConsoleApplicationService, TechnicalConnectionConsoleApplicationService>();
        services.AddScoped<IOrganizationTreeApplicationService, OrganizationTreeApplicationService>();
        services.AddScoped<IOrganizationTreeCatalogService, OrganizationTreeCatalogService>();
        return services;
    }

    private static int ReadPositiveInt(
        IConfiguration configuration,
        string key,
        int fallback
    )
    {
        return int.TryParse(configuration[key], out var value) && value > 0 ? value : fallback;
    }

    private static void AddGovernedEntityStateResolver<TEntity>(
        this IServiceCollection services,
        string resourceType,
        string? governedEntityType = null)
        where TEntity : PublicEntity
    {
        services.AddScoped<IGovernedEntityStateResolver>(provider =>
            new GovernedEntityStateResolver<TEntity>(
                provider.GetRequiredService<SataxisDbContext>(),
                resourceType,
                governedEntityType ?? typeof(TEntity).Name));
    }
}
