using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class DynamicEntityQueryTests
{
    [Fact]
    public async Task AccountListAppliesStatusFilterBeforePaginationAndCount()
    {
        await using var db = await CreateDatabaseAsync();
        var platform = new TechnicalPlatform { Code = "AD", Name = "Active Directory" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        db.Accounts.AddRange(
            new Account { TechnicalPlatformId = platform.Id, Username = "activa", Status = "Active" },
            new Account { TechnicalPlatformId = platform.Id, Username = "inactiva", Status = "Inactive" });
        await db.SaveChangesAsync();

        var controller = new AccountsController(CreateCrudService<Account>(db), null!, null!,
            new AccessCatalogPublicBoundaryService(db))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.QueryString = new QueryString("?filter.status=Inactive");
        var action = await controller.List(1, 1, null, "username", "asc", CancellationToken.None);
        var page = Assert.IsType<PagedResult<AccountResponse>>(
            Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Equal(1, page.Total);
        Assert.Equal("inactiva", Assert.Single(page.Items).Username);
        Assert.Equal("Inactive", page.Items[0].Status);
    }

    [Fact]
    public async Task AccountListResolvesPersonAndTechnicalPlatformPublicIdFilters()
    {
        await using var db = await CreateDatabaseAsync();
        var selectedPerson = new Person
        {
            PublicId = Guid.NewGuid(), EmployeeNumber = "FILTER-1", FirstName = "Ana", LastName = "Pérez"
        };
        var otherPerson = new Person
        {
            PublicId = Guid.NewGuid(), EmployeeNumber = "FILTER-2", FirstName = "Luis", LastName = "Gómez"
        };
        var selectedPlatform = new TechnicalPlatform
        {
            PublicId = Guid.NewGuid(), Code = "SELECTED", Name = "Plataforma seleccionada"
        };
        var otherPlatform = new TechnicalPlatform
        {
            PublicId = Guid.NewGuid(), Code = "OTHER", Name = "Otra plataforma"
        };
        db.AddRange(selectedPerson, otherPerson, selectedPlatform, otherPlatform);
        await db.SaveChangesAsync();
        db.Accounts.AddRange(
            new Account
            {
                PersonId = selectedPerson.Id, TechnicalPlatformId = selectedPlatform.Id,
                Username = "coincide", Status = "Active"
            },
            new Account
            {
                PersonId = otherPerson.Id, TechnicalPlatformId = selectedPlatform.Id,
                Username = "otra-identidad", Status = "Active"
            },
            new Account
            {
                PersonId = selectedPerson.Id, TechnicalPlatformId = otherPlatform.Id,
                Username = "otra-plataforma", Status = "Active"
            });
        await db.SaveChangesAsync();

        var controller = new AccountsController(CreateCrudService<Account>(db), null!, null!,
            new AccessCatalogPublicBoundaryService(db))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.QueryString = new QueryString(
            $"?filter.personId={selectedPerson.PublicId:D}&filter.technicalPlatformId={selectedPlatform.PublicId:D}");

        var action = await controller.List(1, 10, null, "username", "asc", CancellationToken.None);
        var page = Assert.IsType<PagedResult<AccountResponse>>(
            Assert.IsType<OkObjectResult>(action.Result).Value);

        Assert.Equal(1, page.Total);
        Assert.Equal("coincide", Assert.Single(page.Items).Username);
    }

    [Theory]
    [InlineData(typeof(CompaniesController), "api/companies")]
    [InlineData(typeof(OrganizationUnitTypesController), "api/organizationunittypes")]
    [InlineData(typeof(OrganizationUnitsController), "api/organizationunits")]
    [InlineData(typeof(CostCentersController), "api/costcenters")]
    [InlineData(typeof(PositionsController), "api/positions")]
    [InlineData(typeof(LaborRolesController), "api/laborroles")]
    [InlineData(typeof(PersonsController), "api/persons")]
    [InlineData(typeof(OrganizationUnitPositionsController), "api/organizationunitpositions")]
    [InlineData(typeof(PersonOrganizationalAssignmentsController), "api/personorganizationalassignments")]
    [InlineData(typeof(PersonAdditionalLaborRoleAssignmentsController), "api/personadditionallaborroleassignments")]
    [InlineData(typeof(PositionLaborRolesController), "api/positionlaborroles")]
    [InlineData(typeof(SysUsersController), "api/sysusers")]
    [InlineData(typeof(SysRolesController), "api/sysroles")]
    [InlineData(typeof(SysGroupsController), "api/sysgroups")]
    [InlineData(typeof(AccessGovernancePoliciesController), "api/accessgovernancepolicies")]
    [InlineData(typeof(AccountsController), "api/accounts")]
    [InlineData(typeof(TechnicalPlatformsController), "api/technicalplatforms")]
    [InlineData(typeof(BusinessApplicationsController), "api/applications")]
    [InlineData(typeof(TechnicalAccessResourcesController), "api/technicalaccessresources")]
    [InlineData(typeof(TechnicalRolesController), "api/technicalroles")]
    [InlineData(typeof(TechnicalPermissionsController), "api/technicalpermissions")]
    [InlineData(typeof(AccountTechnicalPermissionAssignmentsController), "api/accounttechnicalpermissionassignments")]
    [InlineData(typeof(AccountTechnicalRoleAssignmentsController), "api/accounttechnicalroleassignments")]
    [InlineData(typeof(AgileTribesController), "api/agile/tribes")]
    [InlineData(typeof(AgileSquadsController), "api/agile/squads")]
    [InlineData(typeof(AgileGuildsController), "api/agile/guilds")]
    [InlineData(typeof(AgileChaptersController), "api/agile/chapters")]
    [InlineData(typeof(AgileRolesController), "api/agile/roles")]
    [InlineData(typeof(AgileStructureRoleConfigurationsController), "api/agile/structureroleconfigurations")]
    [InlineData(typeof(PersonAgileRoleAssignmentsController), "api/agile/personroleassignments")]
    [InlineData(typeof(ConnectorsController), "api/connectors")]
    [InlineData(typeof(ConnectorRunsController), "api/connectorruns")]
    [InlineData(typeof(AccessReconciliationRunsController), "api/accessreconciliation/runs")]
    [InlineData(typeof(ReportsController), "api/reports")]
    [InlineData(typeof(ReportRunsController), "api/reports/runs")]
    [InlineData(typeof(AccessDeviationsController), "api/accessdeviations")]
    [InlineData(typeof(AccessPolicyExceptionsController), "api/accesspolicyexceptions")]
    [InlineData(typeof(SoDRulesController), "api/sodrules")]
    [InlineData(typeof(SoDViolationsController), "api/sodviolations")]
    [InlineData(typeof(MatrixGroupsController), "api/matrixgroups")]
    [InlineData(typeof(MatrixImportBatchesController), "api/matriximportbatches")]
    [InlineData(typeof(MatrixTemplatesController), "api/matrixtemplates")]
    [InlineData(typeof(SecurityMatricesController), "api/securitymatrices")]
    [InlineData(typeof(SecurityMatrixVersionsController), "api/securitymatrixversions")]
    [InlineData(typeof(CertificationCampaignsController), "api/certificationcampaigns")]
    [InlineData(typeof(CertificationCampaignRunsController), "api/certificationcampaignruns")]
    [InlineData(typeof(CertificationItemsController), "api/certificationitems")]
    [InlineData(typeof(AccessRemediationTasksController), "api/accessremediationtasks")]
    [InlineData(typeof(ActionGovernancePoliciesController), "api/actiongovernancepolicies")]
    [InlineData(typeof(AutomatedRemediationRunsController), "api/automatedremediationruns")]
    [InlineData(typeof(ExecutionQueueController), "api/executionqueue")]
    [InlineData(typeof(ScheduledJobsController), "api/scheduledjobs")]
    [InlineData(typeof(ScheduledJobRunsController), "api/scheduledjobruns")]
    public void SupportedPublicEntityControllersExposeDynamicSearchAndGetById(
        Type controllerType,
        string expectedRoute
    )
    {
        Assert.Equal(expectedRoute, controllerType.GetCustomAttribute<RouteAttribute>()?.Template);

        var search = controllerType.GetMethod(
            "Search",
            BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(search);
        Assert.Equal("search", Assert.Single(search.GetCustomAttributes<HttpPostAttribute>()).Template);
        Assert.NotNull(search.GetCustomAttribute<DynamicEntityQueryModelStateFilterAttribute>());
        Assert.Equal(
            new[] { typeof(EntityGetManyDto), typeof(CancellationToken) },
            search.GetParameters().Select(parameter => parameter.ParameterType));

        var getById = controllerType.GetMethod(
            "GetDynamicById",
            BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(getById);
        Assert.Equal("{id}", Assert.Single(getById.GetCustomAttributes<HttpPostAttribute>()).Template);
        Assert.NotNull(getById.GetCustomAttribute<DynamicEntityQueryModelStateFilterAttribute>());
        Assert.Equal(
            new[] { typeof(string), typeof(EntityGetSingleDto), typeof(CancellationToken) },
            getById.GetParameters().Select(parameter => parameter.ParameterType));
    }

    [Theory]
    [InlineData(typeof(OrganizationUnitPositionLaborRolesController), "api/organizationunitpositionlaborroles", typeof(OrganizationUnitPositionLaborRoleDynamicQueryDto))]
    [InlineData(typeof(SysUserRolesController), "api/sysuserroles", typeof(SysUserRoleDynamicQueryDto))]
    [InlineData(typeof(SysUserGroupsController), "api/sysusergroups", typeof(SysUserGroupDynamicQueryDto))]
    [InlineData(typeof(SysGroupRolesController), "api/sysgrouproles", typeof(SysGroupRoleDynamicQueryDto))]
    [InlineData(typeof(AccountTechnicalConnectionsController), "api/accounttechnicalconnections", typeof(AccountTechnicalConnectionDynamicQueryDto))]
    [InlineData(typeof(AccountTechnicalPermissionAssignmentSourcesController), "api/accounttechnicalpermissionassignmentsources", typeof(AccountTechnicalPermissionAssignmentSourceDynamicQueryDto))]
    [InlineData(typeof(AccountTechnicalRoleAssignmentSourcesController), "api/accounttechnicalroleassignmentsources", typeof(AccountTechnicalRoleAssignmentSourceDynamicQueryDto))]
    [InlineData(typeof(ApplicationConnectorAccountRecipientsController), "api/applicationconnectoraccountrecipients", typeof(ApplicationConnectorAccountRecipientDynamicQueryDto))]
    [InlineData(typeof(BusinessApplicationConnectorsController), "api/businessapplicationconnectors", typeof(BusinessApplicationConnectorDynamicQueryDto))]
    [InlineData(typeof(BusinessApplicationBusinessProcessesController), "api/businessapplicationbusinessprocesses", typeof(BusinessApplicationBusinessProcessDynamicQueryDto))]
    [InlineData(typeof(LaborRoleTechnicalPermissionRequirementsController), "api/laborroletechnicalpermissionrequirements", typeof(LaborRoleTechnicalPermissionRequirementDynamicQueryDto))]
    [InlineData(typeof(LaborRoleTechnicalRoleRequirementsController), "api/laborroletechnicalrolerequirements", typeof(LaborRoleTechnicalRoleRequirementDynamicQueryDto))]
    [InlineData(typeof(TechnicalPermissionOperationsController), "api/technicalpermissionoperations", typeof(TechnicalPermissionOperationDynamicQueryDto))]
    [InlineData(typeof(TechnicalRoleCompositionsController), "api/technicalrolecompositions", typeof(TechnicalRoleCompositionDynamicQueryDto))]
    [InlineData(typeof(TechnicalRoleOperationsController), "api/technicalroleoperations", typeof(TechnicalRoleOperationDynamicQueryDto))]
    [InlineData(typeof(TechnicalRolePermissionsController), "api/technicalrolepermissions", typeof(TechnicalRolePermissionDynamicQueryDto))]
    [InlineData(typeof(AgileStructureRoleTechnicalRolesController), "api/agile/structureroletechnicalroles", typeof(AgileStructureRoleTechnicalRoleDynamicQueryDto))]
    [InlineData(typeof(AgileStructureRoleTechnicalPermissionsController), "api/agile/structureroletechnicalpermissions", typeof(AgileStructureRoleTechnicalPermissionDynamicQueryDto))]
    [InlineData(typeof(AgileTribeBusinessProcessesController), "api/agile/tribebusinessprocesses", typeof(AgileTribeBusinessProcessDynamicQueryDto))]
    [InlineData(typeof(TechnicalConnectionParametersController), "api/technicalconnectionparameters", typeof(TechnicalConnectionParameterDynamicQueryDto))]
    [InlineData(typeof(ConnectorOperationConfigurationsController), "api/connectoroperationconfigurations", typeof(ConnectorOperationConfigurationDynamicQueryDto))]
    [InlineData(typeof(ConnectorRawSnapshotsController), "api/connectorrawsnapshots", typeof(ConnectorRawSnapshotDynamicQueryDto))]
    [InlineData(typeof(ConnectorRunLogsController), "api/connectorrunlogs", typeof(ConnectorRunLogDynamicQueryDto))]
    [InlineData(typeof(ConnectorSyncErrorsController), "api/connectorsyncerrors", typeof(ConnectorSyncErrorDynamicQueryDto))]
    [InlineData(typeof(ConnectorSyncWarningsController), "api/connectorsyncwarnings", typeof(ConnectorSyncWarningDynamicQueryDto))]
    [InlineData(typeof(DetectedAccountsController), "api/detectedaccounts", typeof(DetectedAccountDynamicQueryDto))]
    [InlineData(typeof(DetectedIdentitiesController), "api/detectedidentities", typeof(DetectedIdentityDynamicQueryDto))]
    [InlineData(typeof(DetectedTechnicalAccessesController), "api/detectedtechnicalaccesses", typeof(DetectedTechnicalAccessDynamicQueryDto))]
    [InlineData(typeof(AccessReconciliationResultsController), "api/accessreconciliation/results", typeof(AccessReconciliationResultDynamicQueryDto))]
    [InlineData(typeof(AuditLogsController), "api/auditlogs", typeof(AuditLogDynamicQueryDto))]
    [InlineData(typeof(SystemParametersController), "api/systemparameters", typeof(SystemParameterDynamicQueryDto))]
    [InlineData(typeof(MatrixImportChangesController), "api/matriximportchanges", typeof(MatrixImportChangeDynamicQueryDto))]
    [InlineData(typeof(MatrixImportCommitsController), "api/matriximportcommits", typeof(MatrixImportCommitDynamicQueryDto))]
    [InlineData(typeof(MatrixImportFilesController), "api/matriximportfiles", typeof(MatrixImportFileDynamicQueryDto))]
    [InlineData(typeof(MatrixImportRowsController), "api/matriximportrows", typeof(MatrixImportRowDynamicQueryDto))]
    [InlineData(typeof(MatrixImportWarningsController), "api/matriximportwarnings", typeof(MatrixImportWarningDynamicQueryDto))]
    [InlineData(typeof(MatrixTemplateFieldsController), "api/matrixtemplatefields", typeof(MatrixTemplateFieldDynamicQueryDto))]
    [InlineData(typeof(SecurityMatrixApprovalsController), "api/securitymatrixapprovals", typeof(SecurityMatrixApprovalDynamicQueryDto))]
    [InlineData(typeof(SecurityMatrixRowsController), "api/securitymatrixrows", typeof(SecurityMatrixRowDynamicQueryDto))]
    [InlineData(typeof(CertificationCampaignEventsController), "api/certificationcampaignevents", typeof(CertificationCampaignEventDynamicQueryDto))]
    [InlineData(typeof(CertificationItemAnnotationsController), "api/certificationitemannotations", typeof(CertificationItemAnnotationDynamicQueryDto))]
    [InlineData(typeof(AccessChangeEntitySnapshotsController), "api/accesschangeentitysnapshots", typeof(AccessChangeEntitySnapshotDynamicQueryDto))]
    [InlineData(typeof(AccessRemediationApprovalsController), "api/accessremediationapprovals", typeof(AccessRemediationApprovalDynamicQueryDto))]
    [InlineData(typeof(AccessRemediationEvidenceController), "api/accessremediationevidence", typeof(AccessRemediationEvidenceDynamicQueryDto))]
    [InlineData(typeof(AccessRemediationTaskOriginsController), "api/accessremediationtaskorigins", typeof(AccessRemediationTaskOriginDynamicQueryDto))]
    [InlineData(typeof(ExecutionQueueItemLogsController), "api/executionqueueitemlogs", typeof(ExecutionQueueItemLogDynamicQueryDto))]
    [InlineData(typeof(ExecutionQueueItemResourcesController), "api/executionqueueitemresources", typeof(ExecutionQueueItemResourceDynamicQueryDto))]
    [InlineData(typeof(PlatformAccessChangeEvidenceController), "api/platformaccesschangeevidence", typeof(PlatformAccessChangeEvidenceDynamicQueryDto))]
    [InlineData(typeof(WorkerControlCommandsController), "api/workercontrolcommands", typeof(WorkerControlCommandDynamicQueryDto))]
    [InlineData(typeof(WorkerNodesController), "api/workernodes", typeof(WorkerNodeDynamicQueryDto))]
    public void SearchOnlyControllersExposeSearchWithoutInternalIdRoute(
        Type controllerType,
        string expectedRoute,
        Type expectedDtoType
    )
    {
        Assert.Equal(expectedRoute, controllerType.GetCustomAttribute<RouteAttribute>()?.Template);

        var search = controllerType.GetMethod("Search", BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(search);
        Assert.Equal("search", Assert.Single(search.GetCustomAttributes<HttpPostAttribute>()).Template);
        Assert.NotNull(search.GetCustomAttribute<DynamicEntityQueryModelStateFilterAttribute>());
        Assert.Null(controllerType.GetMethod("GetDynamicById", BindingFlags.Instance | BindingFlags.Public));

        if (controllerType == typeof(AuditLogsController))
        {
            Assert.Equal(typeof(AuditLogDynamicQueryDto), expectedDtoType);
            Assert.Equal([typeof(EntityGetManyDto), typeof(CancellationToken)], search.GetParameters().Select(p => p.ParameterType));
            var requirements = search.GetCustomAttributes<ResourcePermissionAttribute>()
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>()
                .SelectMany(requirement => requirement.AnyOf).ToArray();
            Assert.Contains(AuditLogPermissions.ReadTechnical, requirements);
            Assert.Contains(AuditLogPermissions.ReadDetails, requirements);
            return;
        }

        var dynamicBase = controllerType.BaseType!;
        Assert.Equal(typeof(DynamicSearchController<,>), dynamicBase.GetGenericTypeDefinition());
        Assert.Equal(expectedDtoType, dynamicBase.GetGenericArguments()[1]);
    }

    [Theory]
    [InlineData(typeof(CompaniesController), typeof(CompanyDynamicQueryDto))]
    [InlineData(typeof(OrganizationUnitTypesController), typeof(OrganizationUnitTypeDynamicQueryDto))]
    [InlineData(typeof(BusinessProcessesController), typeof(BusinessProcessDynamicQueryDto))]
    [InlineData(typeof(OrganizationUnitsController), typeof(OrganizationUnitDynamicQueryDto))]
    [InlineData(typeof(CostCentersController), typeof(CostCenterDynamicQueryDto))]
    [InlineData(typeof(PositionsController), typeof(PositionDynamicQueryDto))]
    [InlineData(typeof(LaborRolesController), typeof(LaborRoleDynamicQueryDto))]
    [InlineData(typeof(PersonsController), typeof(PersonDynamicQueryDto))]
    [InlineData(typeof(OrganizationUnitPositionsController), typeof(OrganizationUnitPositionDynamicQueryDto))]
    [InlineData(typeof(PersonOrganizationalAssignmentsController), typeof(PersonOrganizationalAssignmentDynamicQueryDto))]
    [InlineData(typeof(PersonOrganizationalMovementsController), typeof(PersonOrganizationalMovementDynamicQueryDto))]
    [InlineData(typeof(PersonAdditionalLaborRoleAssignmentsController), typeof(PersonAdditionalLaborRoleAssignmentDynamicQueryDto))]
    [InlineData(typeof(PositionLaborRolesController), typeof(PositionLaborRoleDynamicQueryDto))]
    [InlineData(typeof(SysUsersController), typeof(SysUserDynamicQueryDto))]
    [InlineData(typeof(SysRolesController), typeof(SysRoleDynamicQueryDto))]
    [InlineData(typeof(SysGroupsController), typeof(SysGroupDynamicQueryDto))]
    [InlineData(typeof(AccessGovernancePoliciesController), typeof(AccessGovernancePolicyDynamicQueryDto))]
    [InlineData(typeof(AccountsController), typeof(AccountDynamicQueryDto))]
    [InlineData(typeof(TechnicalPlatformsController), typeof(TechnicalPlatformDynamicQueryDto))]
    [InlineData(typeof(BusinessApplicationsController), typeof(BusinessApplicationDynamicQueryDto))]
    [InlineData(typeof(TechnicalAccessResourcesController), typeof(TechnicalAccessResourceCatalogQueryDto))]
    [InlineData(typeof(TechnicalRolesController), typeof(TechnicalRoleDynamicQueryDto))]
    [InlineData(typeof(TechnicalPermissionsController), typeof(TechnicalPermissionDynamicQueryDto))]
    [InlineData(typeof(AccountTechnicalPermissionAssignmentsController), typeof(AccountTechnicalPermissionAssignmentDynamicQueryDto))]
    [InlineData(typeof(AccountTechnicalRoleAssignmentsController), typeof(AccountTechnicalRoleAssignmentDynamicQueryDto))]
    [InlineData(typeof(AgileTribesController), typeof(AgileTribeDynamicQueryDto))]
    [InlineData(typeof(AgileSquadsController), typeof(AgileSquadDynamicQueryDto))]
    [InlineData(typeof(AgileGuildsController), typeof(AgileGuildDynamicQueryDto))]
    [InlineData(typeof(AgileChaptersController), typeof(AgileChapterDynamicQueryDto))]
    [InlineData(typeof(AgileRolesController), typeof(AgileRoleDynamicQueryDto))]
    [InlineData(typeof(AgileStructureRoleConfigurationsController), typeof(AgileStructureRoleConfigurationDynamicQueryDto))]
    [InlineData(typeof(PersonAgileRoleAssignmentsController), typeof(PersonAgileRoleAssignmentDynamicQueryDto))]
    [InlineData(typeof(ConnectorsController), typeof(ConnectorDynamicQueryDto))]
    [InlineData(typeof(ConnectorRunsController), typeof(ConnectorRunDynamicQueryDto))]
    [InlineData(typeof(AccessReconciliationRunsController), typeof(AccessReconciliationRunDynamicQueryDto))]
    [InlineData(typeof(ReportsController), typeof(ReportDefinitionDynamicQueryDto))]
    [InlineData(typeof(ReportRunsController), typeof(ReportRunDynamicQueryDto))]
    [InlineData(typeof(AccessDeviationsController), typeof(AccessDeviationDynamicQueryDto))]
    [InlineData(typeof(AccessPolicyExceptionsController), typeof(AccessPolicyExceptionDynamicQueryDto))]
    [InlineData(typeof(SoDRulesController), typeof(SoDRuleDynamicQueryDto))]
    [InlineData(typeof(SoDViolationsController), typeof(SoDViolationDynamicQueryDto))]
    [InlineData(typeof(MatrixGroupsController), typeof(MatrixGroupDynamicQueryDto))]
    [InlineData(typeof(MatrixImportBatchesController), typeof(MatrixImportBatchDynamicQueryDto))]
    [InlineData(typeof(MatrixTemplatesController), typeof(MatrixTemplateDynamicQueryDto))]
    [InlineData(typeof(SecurityMatricesController), typeof(SecurityMatrixDynamicQueryDto))]
    [InlineData(typeof(SecurityMatrixVersionsController), typeof(SecurityMatrixVersionDynamicQueryDto))]
    [InlineData(typeof(CertificationCampaignsController), typeof(CertificationCampaignDynamicQueryDto))]
    [InlineData(typeof(CertificationCampaignRunsController), typeof(CertificationCampaignRunDynamicQueryDto))]
    [InlineData(typeof(AccountDiscoveryExecutionsController), typeof(AccountDiscoveryExecutionDynamicQueryDto))]
    [InlineData(typeof(AccountDiscoveryObservationsController), typeof(AccountDiscoveryObservationDynamicQueryDto))]
    [InlineData(typeof(AccountOwnershipResolutionsController), typeof(AccountOwnershipResolutionDynamicQueryDto))]
    [InlineData(typeof(CertificationItemsController), typeof(CertificationItemDynamicQueryDto))]
    [InlineData(typeof(AccessRemediationTasksController), typeof(AccessRemediationTaskDynamicQueryDto))]
    [InlineData(typeof(ActionGovernancePoliciesController), typeof(ActionGovernancePolicyDynamicQueryDto))]
    [InlineData(typeof(AutomatedRemediationRunsController), typeof(AutomatedRemediationRunDynamicQueryDto))]
    [InlineData(typeof(ExecutionQueueController), typeof(ExecutionQueueItemDynamicQueryDto))]
    [InlineData(typeof(ScheduledJobsController), typeof(ScheduledJobDynamicQueryDto))]
    [InlineData(typeof(ScheduledJobRunsController), typeof(ScheduledJobRunDynamicQueryDto))]
    public void SupportedControllersUseExplicitDynamicQueryDtos(
        Type controllerType,
        Type expectedDtoType
    )
    {
        if (controllerType == typeof(ReportsController))
        {
            Assert.Equal(typeof(ReportDefinitionDynamicQueryDto), expectedDtoType);
            Assert.Equal([typeof(EntityGetManyDto), typeof(CancellationToken)],
                controllerType.GetMethod(nameof(ReportsController.Search))!.GetParameters().Select(p => p.ParameterType));
            Assert.Equal([typeof(string), typeof(EntityGetSingleDto), typeof(CancellationToken)],
                controllerType.GetMethod(nameof(ReportsController.GetDynamicById))!.GetParameters().Select(p => p.ParameterType));
            return;
        }

        var dynamicBase = Enumerable.Range(0, 8)
            .Select(_ => controllerType = controllerType.BaseType!)
            .First(type => type.IsGenericType
                           && type.GetGenericTypeDefinition() is var definition
                           && (definition == typeof(DynamicCrudController<,>)
                               || definition == typeof(DynamicPublicDtoCrudController<,,,>)
                               || definition == typeof(DynamicReadOnlyPublicDtoController<,,>)
                               || definition == typeof(DynamicEntityQueryController<,>)));

        Assert.Equal(expectedDtoType, dynamicBase.GetGenericArguments()[^1]);
        Assert.True(typeof(DynamicPublicEntityDto).IsAssignableFrom(expectedDtoType));
    }

    [Fact]
    public async Task EveryPublishedDynamicDtoNormalizesItsWildcardAndFirstLevelNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        await AssertDynamicContractAsync<Company, CompanyDynamicQueryDto>(db);
        await AssertDynamicContractAsync<OrganizationUnitType, OrganizationUnitTypeDynamicQueryDto>(db);
        await AssertDynamicContractAsync<OrganizationUnit, OrganizationUnitDynamicQueryDto>(db);
        await AssertDynamicContractAsync<CostCenter, CostCenterDynamicQueryDto>(db);
        await AssertDynamicContractAsync<Position, PositionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<LaborRole, LaborRoleDynamicQueryDto>(db);
        await AssertDynamicContractAsync<Person, PersonDynamicQueryDto>(db);
        await AssertDynamicContractAsync<OrganizationUnitPosition, OrganizationUnitPositionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<PersonOrganizationalAssignment, PersonOrganizationalAssignmentDynamicQueryDto>(db);
        await AssertDynamicContractAsync<PersonOrganizationalMovement, PersonOrganizationalMovementDynamicQueryDto>(db);
        await AssertDynamicContractAsync<PersonAdditionalLaborRoleAssignment, PersonAdditionalLaborRoleAssignmentDynamicQueryDto>(db);
        await AssertDynamicContractAsync<PositionLaborRole, PositionLaborRoleDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SysUser, SysUserDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SysRole, SysRoleDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SysGroup, SysGroupDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccessGovernancePolicy, AccessGovernancePolicyDynamicQueryDto>(db);
        await AssertDynamicContractAsync<Account, AccountDynamicQueryDto>(db);
        await AssertDynamicContractAsync<TechnicalPlatform, TechnicalPlatformDynamicQueryDto>(db);
        await AssertDynamicContractAsync<BusinessApplication, BusinessApplicationDynamicQueryDto>(db);
        await AssertDynamicContractAsync<TechnicalAccessResource, TechnicalAccessResourceDynamicQueryDto>(db);
        await AssertDynamicContractAsync<TechnicalRole, TechnicalRoleDynamicQueryDto>(db);
        await AssertDynamicContractAsync<TechnicalPermission, TechnicalPermissionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccountTechnicalPermissionAssignment, AccountTechnicalPermissionAssignmentDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccountTechnicalRoleAssignment, AccountTechnicalRoleAssignmentDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AgileTribe, AgileTribeDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AgileSquad, AgileSquadDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AgileGuild, AgileGuildDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AgileChapter, AgileChapterDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AgileRole, AgileRoleDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AgileStructureRoleConfiguration, AgileStructureRoleConfigurationDynamicQueryDto>(db);
        await AssertDynamicContractAsync<PersonAgileRoleAssignment, PersonAgileRoleAssignmentDynamicQueryDto>(db);
        await AssertDynamicContractAsync<Connector, ConnectorDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ConnectorRun, ConnectorRunDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccessReconciliationRun, AccessReconciliationRunDynamicQueryDto>(db);
        await AssertDynamicContractAsync<Notification, NotificationDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ReportDefinition, ReportDefinitionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ReportRun, ReportRunDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccessDeviation, AccessDeviationDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccessPolicyException, AccessPolicyExceptionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SoDRule, SoDRuleDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SoDViolation, SoDViolationDynamicQueryDto>(db);
        await AssertDynamicContractAsync<MatrixGroup, MatrixGroupDynamicQueryDto>(db);
        await AssertDynamicContractAsync<MatrixImportBatch, MatrixImportBatchDynamicQueryDto>(db);
        await AssertDynamicContractAsync<MatrixTemplate, MatrixTemplateDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SecurityMatrix, SecurityMatrixDynamicQueryDto>(db);
        await AssertDynamicContractAsync<SecurityMatrixVersion, SecurityMatrixVersionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<CertificationCampaign, CertificationCampaignDynamicQueryDto>(db);
        await AssertDynamicContractAsync<CertificationCampaignRun, CertificationCampaignRunDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccountDiscoveryExecution, AccountDiscoveryExecutionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccountDiscoveryObservation, AccountDiscoveryObservationDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccountOwnershipResolution, AccountOwnershipResolutionDynamicQueryDto>(db);
        await AssertDynamicContractAsync<CertificationEvidencePackage, CertificationEvidencePackageDynamicQueryDto>(db);
        await AssertDynamicContractAsync<CertificationItem, CertificationItemDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AccessRemediationTask, AccessRemediationTaskDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ActionGovernancePolicy, ActionGovernancePolicyDynamicQueryDto>(db);
        await AssertDynamicContractAsync<AutomatedRemediationRun, AutomatedRemediationRunDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ExecutionQueueItem, ExecutionQueueItemDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ScheduledJob, ScheduledJobDynamicQueryDto>(db);
        await AssertDynamicContractAsync<ScheduledJobRun, ScheduledJobRunDynamicQueryDto>(db);
    }

    [Theory]
    [InlineData(typeof(CrudController<>))]
    [InlineData(typeof(PublicDtoCrudController<,,>))]
    [InlineData(typeof(ReadOnlyPublicDtoController<,>))]
    public void GeneralControllerBasesRequireExplicitDynamicOptIn(Type controllerType)
    {
        Assert.Null(controllerType.GetMethod("Search", BindingFlags.Instance | BindingFlags.Public));
        Assert.Null(controllerType.GetMethod("GetDynamicById", BindingFlags.Instance | BindingFlags.Public));
    }

    [Theory]
    [InlineData(typeof(Company))]
    [InlineData(typeof(OrganizationUnitType))]
    [InlineData(typeof(OrganizationUnit))]
    [InlineData(typeof(CostCenter))]
    [InlineData(typeof(Position))]
    [InlineData(typeof(LaborRole))]
    [InlineData(typeof(Person))]
    [InlineData(typeof(OrganizationUnitPosition))]
    [InlineData(typeof(PersonOrganizationalAssignment))]
    [InlineData(typeof(PersonAdditionalLaborRoleAssignment))]
    [InlineData(typeof(PositionLaborRole))]
    [InlineData(typeof(SysUser))]
    [InlineData(typeof(SysRole))]
    [InlineData(typeof(SysGroup))]
    [InlineData(typeof(AccessGovernancePolicy))]
    [InlineData(typeof(Account))]
    [InlineData(typeof(TechnicalPlatform))]
    [InlineData(typeof(BusinessApplication))]
    [InlineData(typeof(TechnicalAccessResource))]
    [InlineData(typeof(TechnicalRole))]
    [InlineData(typeof(TechnicalPermission))]
    [InlineData(typeof(AccountTechnicalPermissionAssignment))]
    [InlineData(typeof(AccountTechnicalRoleAssignment))]
    [InlineData(typeof(AgileTribe))]
    [InlineData(typeof(AgileSquad))]
    [InlineData(typeof(AgileGuild))]
    [InlineData(typeof(AgileChapter))]
    [InlineData(typeof(AgileRole))]
    [InlineData(typeof(AgileStructureRoleConfiguration))]
    [InlineData(typeof(PersonAgileRoleAssignment))]
    [InlineData(typeof(Connector))]
    [InlineData(typeof(ConnectorRun))]
    [InlineData(typeof(AccessReconciliationRun))]
    [InlineData(typeof(Notification))]
    [InlineData(typeof(ReportDefinition))]
    [InlineData(typeof(ReportRun))]
    [InlineData(typeof(AccessDeviation))]
    [InlineData(typeof(AccessPolicyException))]
    [InlineData(typeof(SoDRule))]
    [InlineData(typeof(SoDViolation))]
    [InlineData(typeof(MatrixGroup))]
    [InlineData(typeof(MatrixImportBatch))]
    [InlineData(typeof(MatrixTemplate))]
    [InlineData(typeof(SecurityMatrix))]
    [InlineData(typeof(SecurityMatrixVersion))]
    [InlineData(typeof(CertificationCampaign))]
    [InlineData(typeof(CertificationCampaignRun))]
    [InlineData(typeof(CertificationEvidencePackage))]
    [InlineData(typeof(CertificationItem))]
    [InlineData(typeof(AccessRemediationTask))]
    [InlineData(typeof(ActionGovernancePolicy))]
    [InlineData(typeof(AutomatedRemediationRun))]
    [InlineData(typeof(ExecutionQueueItem))]
    [InlineData(typeof(ScheduledJob))]
    [InlineData(typeof(ScheduledJobRun))]
    public void SupportedDynamicRootEntitiesExposePublicId(Type entityType)
    {
        Assert.True(typeof(PublicEntity).IsAssignableFrom(entityType));
    }

    [Fact]
    public async Task EntitiesWithoutPublicIdSupportSearchButRejectDynamicGetById()
    {
        await using var db = await CreateDatabaseAsync();

        await AssertSearchOnlyRootAsync<OrganizationUnitPositionLaborRole, OrganizationUnitPositionLaborRoleDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<SysUserRole, SysUserRoleDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<SysUserGroup, SysUserGroupDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<SysGroupRole, SysGroupRoleDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccountTechnicalConnection, AccountTechnicalConnectionDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccountTechnicalPermissionAssignmentSource, AccountTechnicalPermissionAssignmentSourceDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccountTechnicalRoleAssignmentSource, AccountTechnicalRoleAssignmentSourceDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ApplicationConnectorAccountRecipient, ApplicationConnectorAccountRecipientDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<BusinessApplicationConnector, BusinessApplicationConnectorDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<LaborRoleTechnicalPermissionRequirement, LaborRoleTechnicalPermissionRequirementDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<LaborRoleTechnicalRoleRequirement, LaborRoleTechnicalRoleRequirementDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<TechnicalPermissionOperation, TechnicalPermissionOperationDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<TechnicalRoleComposition, TechnicalRoleCompositionDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<TechnicalRoleOperation, TechnicalRoleOperationDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<TechnicalRolePermission, TechnicalRolePermissionDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AgileStructureRoleTechnicalRole, AgileStructureRoleTechnicalRoleDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AgileStructureRoleTechnicalPermission, AgileStructureRoleTechnicalPermissionDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<TechnicalConnectionParameter, TechnicalConnectionParameterDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ConnectorOperationConfiguration, ConnectorOperationConfigurationDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ConnectorRawSnapshot, ConnectorRawSnapshotDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ConnectorRunLog, ConnectorRunLogDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ConnectorSyncError, ConnectorSyncErrorDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ConnectorSyncWarning, ConnectorSyncWarningDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<DetectedAccount, DetectedAccountDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<DetectedIdentity, DetectedIdentityDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<DetectedTechnicalAccess, DetectedTechnicalAccessDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccessReconciliationResult, AccessReconciliationResultDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AuditLog, AuditLogDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<SystemParameter, SystemParameterDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<MatrixImportChange, MatrixImportChangeDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<MatrixImportCommit, MatrixImportCommitDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<MatrixImportFile, MatrixImportFileDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<MatrixImportRow, MatrixImportRowDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<MatrixImportWarning, MatrixImportWarningDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<MatrixTemplateField, MatrixTemplateFieldDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<SecurityMatrixApproval, SecurityMatrixApprovalDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<SecurityMatrixRow, SecurityMatrixRowDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<CertificationCampaignEvent, CertificationCampaignEventDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<CertificationEvidencePackageItem, CertificationEvidencePackageItemDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<CertificationItemAnnotation, CertificationItemAnnotationDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccessChangeEntitySnapshot, AccessChangeEntitySnapshotDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccessRemediationApproval, AccessRemediationApprovalDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<AccessRemediationEvidence, AccessRemediationEvidenceDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ExecutionQueueItemLog, ExecutionQueueItemLogDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<ExecutionQueueItemResource, ExecutionQueueItemResourceDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<PlatformAccessChangeEvidence, PlatformAccessChangeEvidenceDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<WorkerControlCommand, WorkerControlCommandDynamicQueryDto>(db);
        await AssertSearchOnlyRootAsync<WorkerNode, WorkerNodeDynamicQueryDto>(db);
    }

    [Fact]
    public async Task EveryPublicCrudRootHasOneDynamicControllerAndInternalRootsHaveNone()
    {
        await using var db = await CreateDatabaseAsync();
        var modelRoots = db.Model.GetEntityTypes()
            .Where(entityType => !entityType.IsOwned())
            .Select(entityType => entityType.ClrType)
            .Where(type => type.IsClass && !type.IsAbstract)
            .Distinct()
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        var registrations = typeof(CompaniesController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .Select(type => (Controller: type, DynamicBase: FindDynamicControllerBase(type)))
            .Where(item => item.DynamicBase is not null)
            .Select(item => (
                item.Controller,
                DynamicBase: item.DynamicBase!,
                Entity: item.DynamicBase!.GetGenericArguments()[0]))
            .ToArray();

        Type[] internalRoots =
        [
            // Sólo admite el contrato contextual de Identidad. El CRUD genérico omitiría la vista previa y el motivo.
            typeof(PersonAccessExclusion),
            typeof(ActionGovernancePolicyOperation),
            typeof(ApprovalWorkflow), typeof(ApprovalWorkflowDecision),
            typeof(NotificationOccurrence), typeof(NotificationFollowUp), typeof(UserNotification), typeof(NotificationBulkOperation)
        ];
        Assert.Equal(123, modelRoots.Length);
        Assert.All(internalRoots, entity => Assert.Contains(entity, modelRoots));
        Assert.DoesNotContain(registrations, item => internalRoots.Contains(item.Entity));
        Assert.Empty(registrations
            .GroupBy(item => item.Entity)
            .Where(group => group.Count() != 1)
            .Select(group => group.Key.Name));
        Assert.Equal(modelRoots.Except(internalRoots).OrderBy(type => type.FullName, StringComparer.Ordinal), registrations
            .Select(item => item.Entity)
            .Distinct()
            .OrderBy(type => type.FullName, StringComparer.Ordinal));
        Assert.Equal(64, registrations.Count(item => typeof(PublicEntity).IsAssignableFrom(item.Entity)));
        Assert.Equal(51, registrations.Count(item => !typeof(PublicEntity).IsAssignableFrom(item.Entity)));

        var routes = registrations
            .Select(item => (
                item.Controller,
                Route: item.Controller.GetCustomAttribute<RouteAttribute>()?.Template))
            .ToArray();
        Assert.All(routes, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Route));
            Assert.DoesNotContain('-', item.Route!);
        });
        Assert.Empty(routes
            .GroupBy(item => item.Route!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() != 1)
            .Select(group => group.Key));

        foreach (var registration in registrations)
        {
            var isPublicEntity = typeof(PublicEntity).IsAssignableFrom(registration.Entity);
            var isSearchOnly = registration.DynamicBase.GetGenericTypeDefinition() == typeof(DynamicSearchController<,>);
            Assert.Equal(!isPublicEntity, isSearchOnly);
        }
    }

    [Fact]
    public async Task ApprovalFlowsStoredAsJsonAreReturnedAsTypedValuesWithoutNavigationExpands()
    {
        await using var db = await CreateDatabaseAsync();
        var approver = new SysUser { Username = "aprobador-json", DisplayName = "Aprobador JSON", IsActive = true };
        db.SysUsers.Add(approver);
        await db.SaveChangesAsync();
        var policy = new ActionGovernancePolicy
        {
            Code = "APPROVAL_JSON", Name = "Política JSON", EntityType = "Person", OperationType = "Create",
            ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1,
            ApprovalLevels = [new ApprovalLevelDefinition { UserId = approver.PublicId, Label = "Nivel 1" }],
            Status = GovernancePolicyStatuses.Active
        };
        policy.Operations.AddRange([new() { OperationType = "Create" }, new() { OperationType = "UpdateAttributes" }]);
        db.ActionGovernancePolicies.Add(policy);
        await db.SaveChangesAsync();

        var result = await CreateService<ActionGovernancePolicy>(db).SearchAsync<ActionGovernancePolicyDynamicQueryDto>(
            new EntityGetManyDto
            {
                Fields = ["*"], Expand = ["Operations"],
                Filter = Group(Filter("Operations.OperationType", QueryFilterOperator.EQUAL, "UpdateAttributes"))
            });
        var record = Assert.Single(result.Records);
        var operations = Assert.IsAssignableFrom<IEnumerable<IReadOnlyDictionary<string, object?>>>(record["operations"]);
        Assert.Equal(new[] { "Create", "UpdateAttributes" }, operations.Select(item => (string)item["operationType"]!).Order());
        var flows = Assert.IsType<List<ApprovalPolicyFlowDefinition>>(record["flows"]);
        Assert.Equal(approver.PublicId, Assert.Single(Assert.Single(flows).Levels).UserId);
        var resolver = new DynamicPropertyPathResolver(db.Model.FindEntityType(typeof(ActionGovernancePolicy))!, typeof(ActionGovernancePolicyDynamicQueryDto), 8);
        Assert.DoesNotContain(resolver.PublicNavigationPaths(), path => path.Segments[0].ContractProperty?.Name == nameof(ActionGovernancePolicy.Flows));
        var invalid = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<ActionGovernancePolicy>(db).SearchAsync<ActionGovernancePolicyDynamicQueryDto>(
                new EntityGetManyDto { Fields = ["Flows.Levels"] }));
        Assert.Equal("FIELD_NOT_FOUND", invalid.Code);
    }

    [Fact]
    public async Task InternalPublicIdJoinsDoNotConsumeExplicitExpandLimit()
    {
        await using var db = await CreateDatabaseAsync();
        var service = new DynamicEntityQueryService<SecurityMatrix>(
            db,
            new DynamicEntityQueryOptions { MaximumExplicitExpands = 1 },
            Array.Empty<IDynamicEntityReadScope<SecurityMatrix>>());

        var result = await service.SearchAsync<SecurityMatrixDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "BusinessApplicationId", "TechnicalPlatformId" }
        });
        Assert.Empty(result.Records);

        var exception = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.SearchAsync<SecurityMatrixDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "Id" },
                Expand = new[] { "BusinessApplication", "TechnicalPlatform" }
            }));
        Assert.Equal("EXPAND_DEPTH_EXCEEDED", exception.Code);
    }

    [Theory]
    [InlineData(typeof(ConnectorDynamicQueryDto), "ConfigurationJson")]
    [InlineData(typeof(TechnicalConnectionParameterDynamicQueryDto), "Value")]
    [InlineData(typeof(ConnectorOperationConfigurationDynamicQueryDto), "CommandTemplate")]
    [InlineData(typeof(ConnectorRawSnapshotDynamicQueryDto), "ContentJson")]
    [InlineData(typeof(ConnectorRunLogDynamicQueryDto), "DetailsJson")]
    [InlineData(typeof(ConnectorSyncErrorDynamicQueryDto), "DetailsJson")]
    [InlineData(typeof(ConnectorSyncWarningDynamicQueryDto), "DetailsJson")]
    [InlineData(typeof(DetectedAccountDynamicQueryDto), "RawJson")]
    [InlineData(typeof(DetectedIdentityDynamicQueryDto), "RawJson")]
    [InlineData(typeof(DetectedTechnicalAccessDynamicQueryDto), "RawJson")]
    [InlineData(typeof(AuditLogDynamicQueryDto), "OldValuesJson")]
    [InlineData(typeof(AuditLogDynamicQueryDto), "NewValuesJson")]
    [InlineData(typeof(ReportRunDynamicQueryDto), "Content")]
    [InlineData(typeof(ReportRunDynamicQueryDto), "FiltersJson")]
    [InlineData(typeof(ReportRunDynamicQueryDto), "Error")]
    [InlineData(typeof(SystemParameterDynamicQueryDto), "Value")]
    [InlineData(typeof(MatrixImportChangeDynamicQueryDto), "NewValuesJson")]
    [InlineData(typeof(MatrixImportFileDynamicQueryDto), "ContentBase64")]
    [InlineData(typeof(MatrixImportRowDynamicQueryDto), "RawJson")]
    [InlineData(typeof(SecurityMatrixRowDynamicQueryDto), "DynamicValuesJson")]
    [InlineData(typeof(CertificationCampaignDynamicQueryDto), "ScopeJson")]
    [InlineData(typeof(CertificationCampaignDynamicQueryDto), "LastExecutionSummaryJson")]
    [InlineData(typeof(CertificationCampaignRunDynamicQueryDto), "ScopeSnapshotJson")]
    [InlineData(typeof(CertificationCampaignRunDynamicQueryDto), "SummaryJson")]
    [InlineData(typeof(CertificationCampaignRunDynamicQueryDto), "EvidenceSourcesJson")]
    [InlineData(typeof(AccountDiscoveryExecutionDynamicQueryDto), "PolicySnapshotJson")]
    [InlineData(typeof(AccountDiscoveryExecutionDynamicQueryDto), "PersonInputsJson")]
    [InlineData(typeof(AccountDiscoveryExecutionDynamicQueryDto), "PersonCoverageJson")]
    [InlineData(typeof(AccountDiscoveryExecutionDynamicQueryDto), "ApplicationIdsJson")]
    [InlineData(typeof(AccountDiscoveryObservationDynamicQueryDto), "CandidatePersonIdsJson")]
    [InlineData(typeof(CertificationEvidencePackageDynamicQueryDto), "ScopeSummaryJson")]
    [InlineData(typeof(CertificationEvidencePackageDynamicQueryDto), "StorageReference")]
    [InlineData(typeof(CertificationEvidencePackageItemDynamicQueryDto), "EvidenceJson")]
    [InlineData(typeof(CertificationItemDynamicQueryDto), "AccessEvaluationEvidenceJson")]
    [InlineData(typeof(CertificationItemDynamicQueryDto), "EffectiveCapabilitiesSnapshotJson")]
    [InlineData(typeof(CertificationItemDynamicQueryDto), "ExpectedAccessSourcesJson")]
    [InlineData(typeof(CertificationItemDynamicQueryDto), "FulfillmentTargetSnapshotJson")]
    [InlineData(typeof(CertificationItemDynamicQueryDto), "ObservedAccessSourcesJson")]
    [InlineData(typeof(CertificationItemDynamicQueryDto), "TechnicalRoleResolutionSnapshotJson")]
    [InlineData(typeof(CertificationItemAnnotationDynamicQueryDto), "FileContent")]
    [InlineData(typeof(AccessChangeEntitySnapshotDynamicQueryDto), "BeforeJson")]
    [InlineData(typeof(AccessChangeEntitySnapshotDynamicQueryDto), "AfterJson")]
    [InlineData(typeof(AccessChangeEntitySnapshotDynamicQueryDto), "ReversalJson")]
    [InlineData(typeof(AccessChangeEntitySnapshotDynamicQueryDto), "EntityId")]
    [InlineData(typeof(AccessRemediationEvidenceDynamicQueryDto), "StorageReference")]
    [InlineData(typeof(AccessRemediationTaskDynamicQueryDto), "AssignmentSourcesSnapshotJson")]
    [InlineData(typeof(AccessRemediationTaskDynamicQueryDto), "EffectiveOperationSnapshotJson")]
    [InlineData(typeof(AccessRemediationTaskDynamicQueryDto), "WorkerDispatchMetadataJson")]
    [InlineData(typeof(AutomatedRemediationRunDynamicQueryDto), "RequestPayloadJson")]
    [InlineData(typeof(AutomatedRemediationRunDynamicQueryDto), "ResultJson")]
    [InlineData(typeof(ExecutionQueueItemDynamicQueryDto), "EntityId")]
    [InlineData(typeof(ExecutionQueueItemDynamicQueryDto), "PayloadJson")]
    [InlineData(typeof(ExecutionQueueItemDynamicQueryDto), "ResourceKeysJson")]
    [InlineData(typeof(ExecutionQueueItemDynamicQueryDto), "ResultJson")]
    [InlineData(typeof(ExecutionQueueItemLogDynamicQueryDto), "DetailsJson")]
    [InlineData(typeof(PlatformAccessChangeEvidenceDynamicQueryDto), "RequestJson")]
    [InlineData(typeof(PlatformAccessChangeEvidenceDynamicQueryDto), "ResultJson")]
    [InlineData(typeof(PlatformAccessChangeEvidenceDynamicQueryDto), "VerificationJson")]
    [InlineData(typeof(ScheduledJobDynamicQueryDto), "ParametersJson")]
    [InlineData(typeof(ScheduledJobRunDynamicQueryDto), "DetailsJson")]
    [InlineData(typeof(WorkerControlCommandDynamicQueryDto), "DetailsJson")]
    [InlineData(typeof(WorkerNodeDynamicQueryDto), "DetailsJson")]
    public void SensitiveDynamicContractsExcludeSecretsAndRawPayloads(
        Type contractType,
        string excludedProperty
    )
    {
        Assert.Null(contractType.GetProperty(excludedProperty));
    }

    [Fact]
    public async Task DynamicReadScopesApplyBeforePaginationCount()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.AddRange(
            CreateCompany("VISIBLE", "Visible"),
            CreateCompany("HIDDEN", "Oculta"));
        await db.SaveChangesAsync();

        var service = new DynamicEntityQueryService<Company>(
            db,
            new DynamicEntityQueryOptions(),
            new IDynamicEntityReadScope<Company>[] { new VisibleCompanyReadScope() });
        var result = await service.SearchAsync<CompanyDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "Id", "Code" },
            GetPaginationInfo = true
        });

        Assert.Equal(1, result.PaginationInfo.RecordCount);
        Assert.Equal("VISIBLE", Assert.Single(result.Records)["code"]);
    }

    [Fact]
    public async Task IndependentEfRelationshipSupportsSearchWithoutInternalIdentifiers()
    {
        await using var db = await CreateDatabaseAsync();
        var service = CreateService<TechnicalRolePermission>(db);

        var result = await service.SearchAsync<TechnicalRolePermissionSearchContract>(new EntityGetManyDto
        {
            Fields = new[] { "TechnicalRoleId", "TechnicalPermissionId" }
        });
        Assert.Empty(result.Records);

        var includeDeleted = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.SearchAsync<TechnicalRolePermissionSearchContract>(new EntityGetManyDto
            {
                Fields = new[] { "TechnicalRoleId" },
                IncludeDeleted = true
            }));
        Assert.Equal("SOFT_DELETE_NOT_SUPPORTED", includeDeleted.Code);
    }

    [Fact]
    public async Task RemediationOriginSearchExposesOnlyPublicEndpointIdentifiers()
    {
        await using var db = await CreateDatabaseAsync();
        var job = new ExecutionQueueItem { JobType = "Cambio de prueba", Status = "Completed" };
        var task = new AccessRemediationTask { TaskNumber = "TRAZA-CONSULTA", Status = "Failed" };
        db.ExecutionQueueItems.Add(job);
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        db.AccessRemediationTaskOrigins.Add(new AccessRemediationTaskOrigin
            { ExecutionQueueItemId = job.Id, AccessRemediationTaskId = task.Id });
        await db.SaveChangesAsync();

        var service = CreateService<AccessRemediationTaskOrigin>(db);
        var result = await service.SearchAsync<AccessRemediationTaskOriginDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "ExecutionQueueItemId", "AccessRemediationTaskId" },
            Filter = Group(Filter("ExecutionQueueItemId", QueryFilterOperator.EQUAL, job.PublicId))
        });
        var record = Assert.Single(result.Records);
        Assert.Equal(job.PublicId, Assert.IsType<Guid>(record["executionQueueItemId"]));
        Assert.Equal(task.PublicId, Assert.IsType<Guid>(record["accessRemediationTaskId"]));
        Assert.False(record.ContainsKey("id"));

        var numeric = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.SearchAsync<AccessRemediationTaskOriginDynamicQueryDto>(new EntityGetManyDto
            {
                Filter = Group(Filter("ExecutionQueueItemId", QueryFilterOperator.EQUAL, job.Id))
            }));
        Assert.Equal("FILTER_VALUE_INVALID", numeric.Code);
        var internalId = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.SearchAsync<AccessRemediationTaskOriginDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "Id" }
            }));
        Assert.Equal("FIELD_NOT_FOUND", internalId.Code);
    }

    [Fact]
    public async Task IndependentSnapshotAppliesItsExplicitRootSoftDeleteFilter()
    {
        await using var db = await CreateDatabaseAsync();
        db.AccessChangeEntitySnapshots.AddRange(
            new AccessChangeEntitySnapshot { EntityType = "Company", EntityId = 1, Status = "Active" },
            new AccessChangeEntitySnapshot { EntityType = "Company", EntityId = 2, Status = "Deleted", IsDeleted = true });
        await db.SaveChangesAsync();

        var service = CreateService<AccessChangeEntitySnapshot>(db);
        var active = await service.SearchAsync<AccessChangeEntitySnapshotSearchContract>(new EntityGetManyDto
        {
            Fields = new[] { "EntityType", "Status", "IsDeleted" },
            GetPaginationInfo = true
        });
        Assert.Equal(1, active.PaginationInfo.RecordCount);
        Assert.Equal("Active", Assert.Single(active.Records)["status"]);

        var all = await service.SearchAsync<AccessChangeEntitySnapshotSearchContract>(new EntityGetManyDto
        {
            Fields = new[] { "Status" },
            IncludeDeleted = true,
            GetPaginationInfo = true
        });
        Assert.Equal(2, all.PaginationInfo.RecordCount);
    }

    [Fact]
    public async Task OrdinaryCrudFiltersResolveIdAsPublicIdAndRejectNumericIdentifiers()
    {
        await using var db = await CreateDatabaseAsync();
        var expected = CreateCompany("PUB", "Empresa pública");
        var other = CreateCompany("OTH", "Otra empresa");
        db.Companies.AddRange(expected, other);
        await db.SaveChangesAsync();
        var service = CreateCrudService<Company>(db);

        var result = await service.ListAsync(new PagedRequest(
            1,
            50,
            null,
            "id",
            "asc",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["id"] = expected.PublicId.ToString()
            }));

        Assert.Equal(expected.PublicId, Assert.Single(result.Items).PublicId);
        var exception = await Assert.ThrowsAsync<DynamicEntityQueryException>(() => service.ListAsync(
            new PagedRequest(
                1,
                50,
                null,
                null,
                null,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Id"] = "123" })));
        Assert.Equal("PUBLIC_IDENTIFIER_INVALID", exception.Code);
        Assert.Equal(400, exception.StatusCode);
    }

    [Fact]
    public async Task DynamicQueriesResolveIdAsPublicIdAndRejectInternalForeignKeys()
    {
        await using var db = await CreateDatabaseAsync();
        var expected = CreateCompany("PUB", "Empresa pública");
        db.Companies.AddRange(expected, CreateCompany("OTH", "Otra empresa"));
        await db.SaveChangesAsync();

        var result = await CreateService<Company>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("id", QueryFilterOperator.EQUAL, expected.PublicId)),
            Fields = new[] { "id", "name" }
        });

        Assert.Equal(expected.PublicId, Assert.IsType<Guid>(Assert.Single(result.Records)["id"]));
        var exception = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<OrganizationUnit>(db).SearchAsync(new EntityGetManyDto
            {
                Filter = Group(Filter("CompanyId", QueryFilterOperator.EQUAL, 1)),
                Fields = new[] { "Id" }
            }));
        Assert.Equal("FILTER_FIELD_NOT_FOUND", exception.Code);
        Assert.Equal(400, exception.StatusCode);
    }

    [Fact]
    public async Task DynamicDtoMapsPublicForeignKeysAndRejectsEntityOnlyMembers()
    {
        await using var db = await CreateDatabaseAsync();
        var company = CreateCompany("DTO", "Empresa DTO");
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        db.OrganizationUnitTypes.AddRange(
            new OrganizationUnitType
            {
                CompanyId = company.Id,
                Code = "AREA",
                Name = "Área",
                Description = "Tipo de unidad",
                Status = "Active"
            },
            new OrganizationUnitType
            {
                Code = "GLOBAL",
                Name = "Global",
                Description = "Sin empresa",
                Status = "Active"
            });
        await db.SaveChangesAsync();

        var service = CreateService<OrganizationUnitType>(db);
        var result = await service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
        {
            Filter = Group(Filter("companyid", QueryFilterOperator.EQUAL, company.PublicId)),
            Order = new[] { new QueryOrderDto { Field = "CompanyId", Direction = QueryOrderDirection.ASC } },
            Fields = new[] { "Id", "CompanyId", "Name" }
        });

        var record = Assert.Single(result.Records);
        Assert.Equal(company.PublicId, Assert.IsType<Guid>(record["companyId"]));
        Assert.Equal("Área", record["name"]);

        var withoutCompany = await service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
        {
            Filter = Group(Filter("CompanyId", QueryFilterOperator.EQUAL, null)),
            Fields = new[] { "Id", "CompanyId" }
        });
        Assert.Null(Assert.Single(withoutCompany.Records)["companyId"]);

        var invalidValue = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
            {
                Filter = Group(Filter("CompanyId", QueryFilterOperator.EQUAL, company.Id))
            }));
        Assert.Equal("FILTER_VALUE_INVALID", invalidValue.Code);

        var entityOnly = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "CreatedBySysUserId" }
            }));
        Assert.Equal("FIELD_NOT_FOUND", entityOnly.Code);
    }

    [Fact]
    public async Task DtoWildcardIncludesOnlyNavigationsAuthorizedByExpand()
    {
        await using var db = await CreateDatabaseAsync();
        var company = CreateCompany("EXP", "Empresa expandida");
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        db.OrganizationUnitTypes.Add(new OrganizationUnitType
        {
            CompanyId = company.Id,
            Code = "DEPT",
            Name = "Departamento",
            Description = "Tipo expandible",
            Status = "Active"
        });
        await db.SaveChangesAsync();

        var service = CreateService<OrganizationUnitType>(db);
        var withoutExpand = await service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "*" },
            Expand = Array.Empty<string>()
        });
        Assert.DoesNotContain("company", Assert.Single(withoutExpand.Records).Keys);

        var expanded = await service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "*" },
            Expand = new[] { "Company" }
        });
        var expandedRecord = Assert.Single(expanded.Records);
        var expandedCompany = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(expandedRecord["company"]);
        Assert.Equal(company.PublicId, expandedCompany["id"]);
        Assert.Equal("Empresa expandida", expandedCompany["name"]);
        Assert.DoesNotContain("organizationUnitTypes", expandedCompany.Keys);

        var loadOnly = await service.SearchAsync<OrganizationUnitTypeDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "Id" },
            Expand = new[] { "Company" }
        });
        Assert.DoesNotContain("company", Assert.Single(loadOnly.Records).Keys);
    }

    [Fact]
    public async Task SecurityJoinDtosUseEndpointPublicIdsAndDoNotInventLinkIds()
    {
        await using var db = await CreateDatabaseAsync();

        var users = await CreateService<SysUser>(db).SearchAsync<SysUserDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[]
            {
                "Id",
                "UserRoles.SysRoleId",
                "UserRoles.IsSystemAssignment",
                "UserRoles.SysRole.Id",
                "UserGroups.SysGroupId",
                "UserGroups.Source",
                "UserGroups.SysGroup.Id"
            },
            Expand = new[] { "UserRoles", "UserRoles.SysRole", "UserGroups", "UserGroups.SysGroup" }
        });
        Assert.Empty(users.Records);

        var roles = await CreateService<SysRole>(db).SearchAsync<SysRoleDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[]
            {
                "Id",
                "UserRoles.SysUserId",
                "UserRoles.IsSystemAssignment",
                "UserRoles.SysUser.Id",
                "GroupRoles.SysGroupId",
                "GroupRoles.IsSystemAssignment",
                "GroupRoles.SysGroup.Id"
            },
            Expand = new[] { "UserRoles", "UserRoles.SysUser", "GroupRoles", "GroupRoles.SysGroup" }
        });
        Assert.Empty(roles.Records);

        var groups = await CreateService<SysGroup>(db).SearchAsync<SysGroupDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = new[]
            {
                "Id",
                "UserGroups.SysUserId",
                "UserGroups.Source",
                "UserGroups.SysUser.Id",
                "GroupRoles.SysRoleId",
                "GroupRoles.IsSystemAssignment",
                "GroupRoles.SysRole.Id"
            },
            Expand = new[] { "UserGroups", "UserGroups.SysUser", "GroupRoles", "GroupRoles.SysRole" }
        });
        Assert.Empty(groups.Records);

        var invalidUserRoleId = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<SysUser>(db).SearchAsync<SysUserDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "UserRoles.Id" }
            }));
        Assert.Equal("FIELD_NOT_FOUND", invalidUserRoleId.Code);

        var invalidGroupRoleId = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<SysGroup>(db).SearchAsync<SysGroupDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "GroupRoles.Id" }
            }));
        Assert.Equal("FIELD_NOT_FOUND", invalidGroupRoleId.Code);

        var invalidUserGroupId = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<SysGroup>(db).SearchAsync<SysGroupDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "UserGroups.Id" }
            }));
        Assert.Equal("FIELD_NOT_FOUND", invalidUserGroupId.Code);
    }

    [Fact]
    public async Task SearchAppliesDefaultPaginationStablePrimaryKeyOrderAndOptionalCount()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.AddRange(Enumerable.Range(1, 35).Select(index => new Company
        {
            Code = $"C{index:00}",
            Name = $"Company {index:00}",
            LegalName = $"Legal {index:00}"
        }));
        await db.SaveChangesAsync();
        var service = CreateService<Company>(db);

        var result = await service.SearchAsync(new EntityGetManyDto
        {
            Fields = new[] { "Id", "Name" }
        });

        Assert.Equal(30, result.Records.Count);
        Assert.Equal(1, result.PaginationInfo.Page);
        Assert.Equal(30, result.PaginationInfo.Size);
        Assert.Null(result.PaginationInfo.RecordCount);
        Assert.Null(result.PaginationInfo.PageCount);
        var ids = result.Records.Select(record => Assert.IsType<Guid>(record["id"])).ToArray();
        Assert.All(ids, id => Assert.NotEqual(Guid.Empty, id));
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.Equal(
            Enumerable.Range(1, 30).Select(index => $"Company {index:00}"),
            result.Records.Select(record => Assert.IsType<string>(record["name"])));
    }

    [Fact]
    public async Task SearchCountsOnlyWhenRequestedAndReturnsEmptyPageAfterEnd()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.AddRange(Enumerable.Range(1, 7).Select(index => new Company
        {
            Code = $"C{index}",
            Name = $"Company {index}",
            LegalName = $"Legal {index}"
        }));
        await db.SaveChangesAsync();

        var result = await CreateService<Company>(db).SearchAsync(new EntityGetManyDto
        {
            Pagination = new QueryPaginationDto { Page = 3, Size = 5 },
            GetPaginationInfo = true,
            Fields = new[] { "Id" }
        });

        Assert.Empty(result.Records);
        Assert.Equal(7, result.PaginationInfo.RecordCount);
        Assert.Equal(2, result.PaginationInfo.PageCount);
    }

    [Fact]
    public async Task SearchCombinesNestedAndOrGroupsAndNormalizesFieldCasing()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.AddRange(
            CreateCompany("FIN", "Finanzas central"),
            CreateCompany("ADM", "Finanzas administración"),
            CreateCompany("FIN", "Tecnología"),
            CreateCompany("FIN", "Finanzas", "30-00000000-0"));
        await db.SaveChangesAsync();

        var result = await CreateService<Company>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = new QueryFilterGroupDto
            {
                Operator = QueryLogicalOperator.AND,
                Filters = new[]
                {
                    Filter("name", QueryFilterOperator.CONTAINS, "Finanzas"),
                    Filter("TAXID", QueryFilterOperator.EQUAL, "20-00000000-0")
                },
                Groups = new[]
                {
                    new QueryFilterGroupDto
                    {
                        Operator = QueryLogicalOperator.OR,
                        Filters = new[]
                        {
                            Filter("Code", QueryFilterOperator.EQUAL, "FIN"),
                            Filter("Code", QueryFilterOperator.EQUAL, "ADM")
                        }
                    }
                }
            },
            Order = new[] { new QueryOrderDto { Field = "name", Direction = QueryOrderDirection.ASC } },
            Fields = new[] { "ID", "nAmE", "Code" }
        });

        Assert.Equal(2, result.Records.Count);
        Assert.Equal(new[] { "Finanzas administración", "Finanzas central" },
            result.Records.Select(record => Assert.IsType<string>(record["name"])));
    }

    [Fact]
    public async Task FieldsWildcardPreservesNullAndValidatesCompanionExclusions()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.Add(CreateCompany("FIN", "Finanzas", taxId: null));
        await db.SaveChangesAsync();

        var result = await CreateService<Company>(db).SearchAsync(new EntityGetManyDto
        {
            Fields = new[] { "*", "-Description" }
        });

        var record = Assert.Single(result.Records);
        Assert.True(record.ContainsKey("id"));
        Assert.True(record.ContainsKey("taxId"));
        Assert.Null(record["taxId"]);
        Assert.False(record.ContainsKey("description"));
    }

    [Fact]
    public async Task InBetweenAndNullOperatorsUseTypedLiteralRules()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.AddRange(
            CreateCompany("A", "Alpha", "20-1"),
            CreateCompany("B", "Beta", null),
            CreateCompany("C", "Gamma", "30-1"));
        await db.SaveChangesAsync();
        var service = CreateService<Company>(db);

        var inResult = await service.SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Code", QueryFilterOperator.IN, new[] { "A", "C", "A" })),
            Fields = new[] { "Code" },
            Order = new[] { new QueryOrderDto { Field = "Code", Direction = QueryOrderDirection.ASC } }
        });
        Assert.Equal(new[] { "A", "C" },
            inResult.Records.Select(record => Assert.IsType<string>(record["code"])));

        var betweenResult = await service.SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("CreatedAt", QueryFilterOperator.BETWEEN, new object?[] { null, DateTimeOffset.UtcNow.AddDays(1).ToString("O") })),
            Fields = new[] { "Id" }
        });
        Assert.Equal(3, betweenResult.Records.Count);

        var nullResult = await service.SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("TaxId", QueryFilterOperator.EQUAL, null)),
            Fields = new[] { "Code", "TaxId" }
        });
        Assert.Single(nullResult.Records);
        Assert.Equal("B", nullResult.Records[0]["code"]);
    }

    [Fact]
    public async Task DynamicSingleUsesOnlyRouteIdAndHonorsSoftDelete()
    {
        await using var db = await CreateDatabaseAsync();
        var company = CreateCompany("DEL", "Eliminada");
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        company.IsDeleted = true;
        company.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var service = CreateService<Company>(db);

        var invalid = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.GetByIdAsync("no-es-un-id", new EntityGetSingleDto()));
        Assert.Equal("ENTITY_ID_INVALID", invalid.Code);

        var missing = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.GetByIdAsync(company.PublicId.ToString(), new EntityGetSingleDto()));
        Assert.Equal("ENTITY_NOT_FOUND", missing.Code);
        Assert.Equal(404, missing.StatusCode);

        var included = await service.GetByIdAsync(company.PublicId.ToString(), new EntityGetSingleDto
        {
            Fields = new[] { "Id", "Name", "IsDeleted" },
            IncludeDeleted = true
        });
        Assert.Equal(company.PublicId, included["id"]);
        Assert.Equal(true, included["isDeleted"]);
    }

    [Fact]
    public async Task JsonIgnoredEfNavigationIsNotPartOfThePublicDynamicContract()
    {
        await using var db = await CreateDatabaseAsync();
        var assignment = new AccountTechnicalPermissionAssignment
        {
            AccountId = 10,
            TechnicalPermissionId = 20,
            DesiredState = "Present",
            ObservedState = "Present"
        };
        var source = new AccountTechnicalPermissionAssignmentSource
        {
            AccountTechnicalPermissionAssignment = assignment,
            SourceCategory = "Justification",
            SourceType = "Manual",
            SourceReference = "REF-1",
            SourceRouteKey = "route-1",
            SourceName = "Manual",
            Reason = "Prueba",
            ResolutionFingerprint = "fingerprint",
            Status = "Active"
        };
        db.Add(source);
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<AccountTechnicalPermissionAssignmentSource>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter(
                "accounttechnicalpermissionassignment.status",
                QueryFilterOperator.EQUAL,
                "Active")),
            Fields = new[] { "SourceCategory" }
        }));

        Assert.Equal("FILTER_FIELD_NOT_FOUND", error.Code);
        Assert.Equal("filter.field", error.Field);
    }

    [Fact]
    public async Task PropertyPathResolverHandlesPublicReferencesCollectionsAndCasing()
    {
        var options = new DbContextOptionsBuilder<PropertyPathTestDbContext>()
            .UseInMemoryDatabase($"dynamic-path-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PropertyPathTestDbContext(options);
        var entityType = db.Model.FindEntityType(typeof(PropertyPathRoot))!;
        var resolver = new DynamicPropertyPathResolver(entityType, typeof(PropertyPathRoot), maximumDepth: 8);

        var reference = resolver.ResolveScalar(
            "rEfErEnCe.nAmE",
            "FILTER_FIELD_NOT_FOUND",
            "FILTER_OPERATOR_NOT_SUPPORTED",
            "filter.field");
        var collection = resolver.ResolveScalar(
            "cHiLdReN.nAmE",
            "FILTER_FIELD_NOT_FOUND",
            "FILTER_OPERATOR_NOT_SUPPORTED",
            "filter.field");

        Assert.Equal("Reference.Name", reference.CanonicalPath);
        Assert.False(reference.TraversesCollection);
        Assert.Equal("Children.Name", collection.CanonicalPath);
        Assert.True(collection.TraversesCollection);
    }

    [Fact]
    public async Task PublicNavigationPathsFilterShapeAndCountWithoutLoadingCountElements()
    {
        await using var db = await CreatePropertyPathDatabaseAsync();
        db.Add(new PropertyPathRoot
        {
            Reference = new PropertyPathReference { Name = "Referencia" },
            Children =
            {
                new PropertyPathChild { Name = "Administrador" },
                new PropertyPathChild { Name = "Operador" }
            }
        });
        await db.SaveChangesAsync();

        var result = await CreateService<PropertyPathRoot>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("children.name", QueryFilterOperator.CONTAINS, "ministra")),
            Fields = new[] { "Id", "reference.name", "children.name", "children.count" }
        });

        var record = Assert.Single(result.Records);
        var reference = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(record["reference"]);
        var children = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(record["children"]);
        Assert.Equal("Referencia", reference["name"]);
        Assert.Equal(2, children.Count);
        Assert.Equal(2, record["children@count"]);
    }

    [Fact]
    public async Task ExpandLoadsNavigationButFieldsAloneControlTheResponseShape()
    {
        await using var db = await CreatePropertyPathDatabaseAsync();
        db.Add(new PropertyPathRoot
        {
            Reference = new PropertyPathReference { Name = "No debe aparecer" }
        });
        await db.SaveChangesAsync();

        var result = await CreateService<PropertyPathRoot>(db).SearchAsync(new EntityGetManyDto
        {
            Fields = new[] { "Id" },
            Expand = new[] { "Reference" }
        });

        var record = Assert.Single(result.Records);
        Assert.Contains("id", record.Keys);
        Assert.DoesNotContain("reference", record.Keys);
    }

    [Fact]
    public async Task OrganizationUnitTypeAndOrganizationUnitExposeTheirRealEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();
        var company = new Company
        {
            Code = "NOV",
            Name = "Novasys",
            LegalName = "Novasys S.A."
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var responsiblePerson = new Person
        {
            EmployeeNumber = "RESP-1",
            FirstName = "Ana",
            LastName = "Responsable",
            Email = "ana@example.test",
            CompanyId = company.Id,
            EmploymentStatus = "Active"
        };
        var parentResponsible = new Person
        {
            EmployeeNumber = "RESP-DIR", FirstName = "Pedro", LastName = "Responsable",
            Email = "pedro@example.test", CompanyId = company.Id, EmploymentStatus = "Active"
        };
        db.Persons.AddRange(responsiblePerson, parentResponsible);
        await db.SaveChangesAsync();

        var unitType = new OrganizationUnitType
        {
            CompanyId = company.Id,
            Code = "AREA",
            Name = "Área",
            Status = "Active"
        };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();

        var parent = new OrganizationUnit
        {
            Code = "DIR",
            Name = "Dirección",
            OrganizationUnitTypeId = unitType.Id,
            CompanyId = company.Id,
            ResponsiblePersonId = parentResponsible.Id,
            Status = "Active"
        };
        db.OrganizationUnits.Add(parent);
        await db.SaveChangesAsync();

        var child = new OrganizationUnit
        {
            Code = "FIN",
            Name = "Finanzas",
            OrganizationUnitTypeId = unitType.Id,
            ParentOrganizationUnitId = parent.Id,
            CompanyId = company.Id,
            ResponsiblePersonId = responsiblePerson.Id,
            Status = "Active"
        };
        db.OrganizationUnits.Add(child);
        await db.SaveChangesAsync();

        var typeMetadata = db.Model.FindEntityType(typeof(OrganizationUnitType))!;
        var unitMetadata = db.Model.FindEntityType(typeof(OrganizationUnit))!;
        var typeCompanyNavigation = typeMetadata.FindNavigation(nameof(OrganizationUnitType.Company));
        Assert.NotNull(typeCompanyNavigation);
        Assert.Equal(nameof(OrganizationUnitType.CompanyId),
            Assert.Single(typeCompanyNavigation.ForeignKey.Properties).Name);
        Assert.Equal(DeleteBehavior.NoAction, typeCompanyNavigation.ForeignKey.DeleteBehavior);
        Assert.NotNull(typeMetadata.FindNavigation(nameof(OrganizationUnitType.OrganizationUnits)));
        var unitCompanyNavigation = unitMetadata.FindNavigation(nameof(OrganizationUnit.Company));
        Assert.NotNull(unitCompanyNavigation);
        Assert.Equal(nameof(OrganizationUnit.CompanyId),
            Assert.Single(unitCompanyNavigation.ForeignKey.Properties).Name);
        Assert.Equal(DeleteBehavior.NoAction, unitCompanyNavigation.ForeignKey.DeleteBehavior);
        Assert.NotNull(unitMetadata.FindNavigation(nameof(OrganizationUnit.OrganizationUnitType)));
        Assert.NotNull(unitMetadata.FindNavigation(nameof(OrganizationUnit.ParentOrganizationUnit)));
        Assert.NotNull(unitMetadata.FindNavigation(nameof(OrganizationUnit.ChildOrganizationUnits)));
        var responsiblePersonNavigation = unitMetadata.FindNavigation(nameof(OrganizationUnit.ResponsiblePerson));
        Assert.NotNull(responsiblePersonNavigation);
        Assert.Equal(nameof(OrganizationUnit.ResponsiblePersonId),
            Assert.Single(responsiblePersonNavigation.ForeignKey.Properties).Name);
        Assert.Equal(DeleteBehavior.NoAction, responsiblePersonNavigation.ForeignKey.DeleteBehavior);

        var typeSearch = await CreateService<OrganizationUnitType>(db).SearchAsync(new EntityGetManyDto
        {
            Fields = new[]
            {
                "Id",
                "Code",
                "Company.Id",
                "Company.Name",
                "OrganizationUnits.Id",
                "OrganizationUnits.Code",
                "OrganizationUnits.Name"
            },
            Expand = new[] { "Company", "OrganizationUnits" }
        });

        var typeRecord = Assert.Single(typeSearch.Records);
        var typeCompany = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            typeRecord["company"]);
        var units = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            typeRecord["organizationUnits"]);
        Assert.Equal(unitType.PublicId, Assert.IsType<Guid>(typeRecord["id"]));
        Assert.Equal(company.PublicId, Assert.IsType<Guid>(typeCompany["id"]));
        Assert.Equal("Novasys", typeCompany["name"]);
        Assert.Equal(
            new[] { parent.PublicId, child.PublicId }.OrderBy(id => id),
            units.Select(unit => Assert.IsType<Guid>(unit["id"])).OrderBy(id => id));
        Assert.Equal(new[] { "DIR", "FIN" },
            units.Select(unit => Assert.IsType<string>(unit["code"])).OrderBy(code => code));

        var unitSearch = await CreateService<OrganizationUnit>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Name", QueryFilterOperator.EQUAL, "Finanzas")),
            Fields = new[]
            {
                "Id",
                "Name",
                "Company.Id",
                "Company.Name",
                "OrganizationUnitType.Id",
                "OrganizationUnitType.Name",
                "ParentOrganizationUnit.Id",
                "ParentOrganizationUnit.Name",
                "ResponsiblePerson.Id",
                "ResponsiblePerson.FirstName",
                "ResponsiblePerson.LastName"
            },
            Expand = new[]
            {
                "Company",
                "OrganizationUnitType",
                "ParentOrganizationUnit",
                "ResponsiblePerson"
            }
        });

        var unitRecord = Assert.Single(unitSearch.Records);
        var selectedCompany = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            unitRecord["company"]);
        var selectedType = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            unitRecord["organizationUnitType"]);
        var selectedParent = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            unitRecord["parentOrganizationUnit"]);
        var selectedResponsiblePerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            unitRecord["responsiblePerson"]);
        Assert.Equal(child.PublicId, Assert.IsType<Guid>(unitRecord["id"]));
        Assert.Equal(company.PublicId, Assert.IsType<Guid>(selectedCompany["id"]));
        Assert.Equal(unitType.PublicId, Assert.IsType<Guid>(selectedType["id"]));
        Assert.Equal(parent.PublicId, Assert.IsType<Guid>(selectedParent["id"]));
        Assert.Equal(responsiblePerson.PublicId, Assert.IsType<Guid>(selectedResponsiblePerson["id"]));
        Assert.Equal("Novasys", selectedCompany["name"]);
        Assert.Equal("Área", selectedType["name"]);
        Assert.Equal("Dirección", selectedParent["name"]);
        Assert.Equal("Ana", selectedResponsiblePerson["firstName"]);
        Assert.Equal("Responsable", selectedResponsiblePerson["lastName"]);

        var typeSingle = await CreateService<OrganizationUnitType>(db).GetByIdAsync(
            unitType.PublicId.ToString(),
            new EntityGetSingleDto { Fields = new[] { "Id", "Name" } });
        Assert.Equal(unitType.PublicId, Assert.IsType<Guid>(typeSingle["id"]));

        var unitSingle = await CreateService<OrganizationUnit>(db).GetByIdAsync(
            child.PublicId.ToString(),
            new EntityGetSingleDto { Fields = new[] { "Id", "Name" } });
        Assert.Equal(child.PublicId, Assert.IsType<Guid>(unitSingle["id"]));
    }

    [Fact]
    public async Task FormalOrganizationEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type DependentType, string Navigation, string ForeignKey, string? Inverse)[]
        {
            (typeof(OrganizationUnitType), nameof(OrganizationUnitType.Company), nameof(OrganizationUnitType.CompanyId), nameof(Company.OrganizationUnitTypes)),
            (typeof(BusinessProcess), nameof(BusinessProcess.Company), nameof(BusinessProcess.CompanyId), nameof(Company.BusinessProcesses)),
            (typeof(OrganizationUnit), nameof(OrganizationUnit.Company), nameof(OrganizationUnit.CompanyId), nameof(Company.OrganizationUnits)),
            (typeof(OrganizationUnit), nameof(OrganizationUnit.OrganizationUnitType), nameof(OrganizationUnit.OrganizationUnitTypeId), nameof(OrganizationUnitType.OrganizationUnits)),
            (typeof(OrganizationUnit), nameof(OrganizationUnit.ParentOrganizationUnit), nameof(OrganizationUnit.ParentOrganizationUnitId), nameof(OrganizationUnit.ChildOrganizationUnits)),
            (typeof(Position), nameof(Position.ResponsiblePerson), nameof(Position.ResponsiblePersonId), null),
            (typeof(OrganizationUnit), nameof(OrganizationUnit.ResponsiblePerson), nameof(OrganizationUnit.ResponsiblePersonId), null),
            (typeof(CostCenter), nameof(CostCenter.Company), nameof(CostCenter.CompanyId), nameof(Company.CostCenters)),
            (typeof(Person), nameof(Person.Company), nameof(Person.CompanyId), nameof(Company.Persons)),
            (typeof(Person), nameof(Person.CostCenter), nameof(Person.CostCenterId), nameof(CostCenter.Persons)),
            (typeof(OrganizationUnitPosition), nameof(OrganizationUnitPosition.OrganizationUnit), nameof(OrganizationUnitPosition.OrganizationUnitId), nameof(OrganizationUnit.OrganizationUnitPositions)),
            (typeof(OrganizationUnitPosition), nameof(OrganizationUnitPosition.Position), nameof(OrganizationUnitPosition.PositionId), nameof(Position.OrganizationUnitPositions)),
            (typeof(PersonOrganizationalAssignment), nameof(PersonOrganizationalAssignment.Person), nameof(PersonOrganizationalAssignment.PersonId), nameof(Person.OrganizationalAssignments)),
            (typeof(PersonOrganizationalAssignment), nameof(PersonOrganizationalAssignment.OrganizationUnitPosition), nameof(PersonOrganizationalAssignment.OrganizationUnitPositionId), nameof(OrganizationUnitPosition.PersonOrganizationalAssignments)),
            (typeof(PersonOrganizationalAssignment), nameof(PersonOrganizationalAssignment.SourceMatrixVersion), nameof(PersonOrganizationalAssignment.SourceMatrixVersionId), null),
            (typeof(PersonAdditionalLaborRoleAssignment), nameof(PersonAdditionalLaborRoleAssignment.Person), nameof(PersonAdditionalLaborRoleAssignment.PersonId), nameof(Person.AdditionalLaborRoleAssignments)),
            (typeof(PersonAdditionalLaborRoleAssignment), nameof(PersonAdditionalLaborRoleAssignment.LaborRole), nameof(PersonAdditionalLaborRoleAssignment.LaborRoleId), nameof(LaborRole.AdditionalLaborRoleAssignments)),
            (typeof(PersonAdditionalLaborRoleAssignment), nameof(PersonAdditionalLaborRoleAssignment.PersonOrganizationalAssignment), nameof(PersonAdditionalLaborRoleAssignment.PersonOrganizationalAssignmentId), nameof(PersonOrganizationalAssignment.AdditionalLaborRoleAssignments)),
            (typeof(PersonAdditionalLaborRoleAssignment), nameof(PersonAdditionalLaborRoleAssignment.SourceMatrixVersion), nameof(PersonAdditionalLaborRoleAssignment.SourceMatrixVersionId), null),
            (typeof(PositionLaborRole), nameof(PositionLaborRole.Position), nameof(PositionLaborRole.PositionId), nameof(Position.PositionLaborRoles)),
            (typeof(PositionLaborRole), nameof(PositionLaborRole.LaborRole), nameof(PositionLaborRole.LaborRoleId), nameof(LaborRole.PositionLaborRoles)),
            (typeof(OrganizationUnitPositionLaborRole), nameof(OrganizationUnitPositionLaborRole.OrganizationUnitPosition), nameof(OrganizationUnitPositionLaborRole.OrganizationUnitPositionId), nameof(OrganizationUnitPosition.LaborRoleAssignments)),
            (typeof(OrganizationUnitPositionLaborRole), nameof(OrganizationUnitPositionLaborRole.LaborRole), nameof(OrganizationUnitPositionLaborRole.LaborRoleId), nameof(LaborRole.OrganizationUnitPositionLaborRoles))
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.DependentType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKey, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        AssertCollectionNavigation(typeof(Person), nameof(Person.Accounts), nameof(Account.PersonId), nameof(Account.Person));
        AssertCollectionNavigation(typeof(Person), nameof(Person.AgileRoleAssignments), nameof(PersonAgileRoleAssignment.PersonId), nameof(PersonAgileRoleAssignment.Person));
        AssertCollectionNavigation(typeof(LaborRole), nameof(LaborRole.TechnicalRoleRequirements), nameof(LaborRoleTechnicalRoleRequirement.LaborRoleId), nameof(LaborRoleTechnicalRoleRequirement.LaborRole));
        AssertCollectionNavigation(typeof(LaborRole), nameof(LaborRole.TechnicalPermissionRequirements), nameof(LaborRoleTechnicalPermissionRequirement.LaborRoleId), nameof(LaborRoleTechnicalPermissionRequirement.LaborRole));

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(Company)] =
            [
                nameof(Company.CostCenters),
                nameof(Company.BusinessProcesses),
                nameof(Company.OrganizationUnits),
                nameof(Company.OrganizationUnitTypes),
                nameof(Company.Persons)
            ],
            [typeof(OrganizationUnitType)] =
            [
                nameof(OrganizationUnitType.Company),
                nameof(OrganizationUnitType.OrganizationUnits)
            ],
            [typeof(BusinessProcess)] =
            [
                nameof(BusinessProcess.AgileTribeLinks),
                nameof(BusinessProcess.BusinessApplicationLinks),
                nameof(BusinessProcess.Company)
            ],
            [typeof(OrganizationUnit)] =
            [
                nameof(OrganizationUnit.ChildOrganizationUnits),
                nameof(OrganizationUnit.Company),
                nameof(OrganizationUnit.OrganizationUnitPositions),
                nameof(OrganizationUnit.OrganizationUnitType),
                nameof(OrganizationUnit.ParentOrganizationUnit),
                nameof(OrganizationUnit.ResponsiblePerson)
            ],
            [typeof(CostCenter)] = [nameof(CostCenter.Company), nameof(CostCenter.Persons)],
            [typeof(Position)] = [nameof(Position.OrganizationUnitPositions), nameof(Position.PositionLaborRoles), nameof(Position.ResponsiblePerson)],
            [typeof(LaborRole)] =
            [
                nameof(LaborRole.AdditionalLaborRoleAssignments),
                nameof(LaborRole.OrganizationUnitPositionLaborRoles),
                nameof(LaborRole.PositionLaborRoles),
                nameof(LaborRole.TechnicalPermissionRequirements),
                nameof(LaborRole.TechnicalRoleRequirements)
            ],
            [typeof(Person)] =
            [
                nameof(Person.Accounts),
                nameof(Person.AdditionalLaborRoleAssignments),
                nameof(Person.AgileRoleAssignments),
                nameof(Person.Company),
                nameof(Person.CostCenter),
                nameof(Person.OrganizationalAssignments),
                nameof(Person.SysUsers)
            ],
            [typeof(OrganizationUnitPosition)] =
            [
                nameof(OrganizationUnitPosition.LaborRoleAssignments),
                nameof(OrganizationUnitPosition.OrganizationUnit),
                nameof(OrganizationUnitPosition.PersonOrganizationalAssignments),
                nameof(OrganizationUnitPosition.Position)
            ],
            [typeof(PersonOrganizationalAssignment)] =
            [
                nameof(PersonOrganizationalAssignment.AdditionalLaborRoleAssignments),
                nameof(PersonOrganizationalAssignment.ContinuationOfAssignment),
                nameof(PersonOrganizationalAssignment.OrganizationUnitPosition),
                nameof(PersonOrganizationalAssignment.Person),
                nameof(PersonOrganizationalAssignment.SourceMatrixVersion)
            ],
            [typeof(PersonOrganizationalMovement)] =
            [
                nameof(PersonOrganizationalMovement.Person),
                nameof(PersonOrganizationalMovement.PreparationQueueItem),
                nameof(PersonOrganizationalMovement.ReturnAssignment),
                nameof(PersonOrganizationalMovement.SourceAssignment),
                nameof(PersonOrganizationalMovement.TargetAssignment)
            ],
            [typeof(PersonAdditionalLaborRoleAssignment)] =
            [
                nameof(PersonAdditionalLaborRoleAssignment.LaborRole),
                nameof(PersonAdditionalLaborRoleAssignment.Person),
                nameof(PersonAdditionalLaborRoleAssignment.PersonOrganizationalAssignment),
                nameof(PersonAdditionalLaborRoleAssignment.SourceMatrixVersion)
            ],
            [typeof(PositionLaborRole)] = [nameof(PositionLaborRole.LaborRole), nameof(PositionLaborRole.Position)],
            [typeof(OrganizationUnitPositionLaborRole)] =
            [
                nameof(OrganizationUnitPositionLaborRole.LaborRole),
                nameof(OrganizationUnitPositionLaborRole.OrganizationUnitPosition)
            ]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(
                expected.Value.OrderBy(name => name),
                entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }

        Assert.Null(db.Model.FindEntityType(typeof(OrganizationUnit))!.FindNavigation("Persons"));
        Assert.Null(db.Model.FindEntityType(typeof(Position))!.FindNavigation("Persons"));
        Assert.Null(db.Model.FindEntityType(typeof(LaborRole))!.FindNavigation("Persons"));

        void AssertCollectionNavigation(
            Type principalType,
            string navigationName,
            string foreignKeyName,
            string? inverseNavigationName
        )
        {
            var navigation = db.Model.FindEntityType(principalType)!.FindNavigation(navigationName);
            Assert.NotNull(navigation);
            Assert.True(navigation.IsCollection);
            Assert.Equal(foreignKeyName, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(inverseNavigationName, navigation.Inverse?.Name);
        }
    }

    [Fact]
    public async Task FormalOrganizationPersonPathsExpandOnlyWhenExplicitlyRequested()
    {
        Assert.Equal(6, new DynamicEntityQueryOptions().MaximumExpandDepth);

        await using var db = await CreateDatabaseAsync();
        var company = new Company { Code = "ORG-NOV", Name = "Novasys", LegalName = "Novasys S.A." };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var unitType = new OrganizationUnitType
        {
            CompanyId = company.Id,
            Code = "AREA-ORG",
            Name = "Área",
            Status = "Active"
        };
        var person = new Person
        {
            EmployeeNumber = "ORG-1",
            FirstName = "Ana",
            LastName = "Asignada",
            Email = "ana.asignada@example.test",
            CompanyId = company.Id,
            EmploymentStatus = "Active"
        };
        var position = new Position { Code = "ANALISTA-ORG", Name = "Analista", Status = "Active" };
        var laborRole = new LaborRole { Code = "ROL-ORG", Name = "Rol formal", Status = "Active" };
        db.AddRange(unitType, person, position, laborRole);
        await db.SaveChangesAsync();

        var unit = new OrganizationUnit
        {
            OrganizationUnitTypeId = unitType.Id,
            CompanyId = company.Id,
            Code = "FIN-ORG",
            Name = "Finanzas",
            Status = "Active"
        };
        db.OrganizationUnits.Add(unit);
        await db.SaveChangesAsync();

        var unitPosition = new OrganizationUnitPosition
        {
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        };
        db.OrganizationUnitPositions.Add(unitPosition);
        await db.SaveChangesAsync();

        db.PersonOrganizationalAssignments.Add(new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = unitPosition.Id,
            IsPrimary = true,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        db.PersonAdditionalLaborRoleAssignments.Add(new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1),
            Status = "Active",
            AssignmentReason = "Prueba de navegación"
        });
        db.PositionLaborRoles.Add(new PositionLaborRole
        {
            PositionId = position.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active"
        });
        db.OrganizationUnitPositionLaborRoles.Add(new OrganizationUnitPositionLaborRole
        {
            OrganizationUnitPositionId = unitPosition.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var ordinaryUnitSearch = await CreateService<OrganizationUnit>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Code", QueryFilterOperator.EQUAL, "FIN-ORG")),
            Fields = new[] { "Id", "Name" }
        });
        Assert.DoesNotContain("organizationUnitPositions", Assert.Single(ordinaryUnitSearch.Records).Keys);

        var expandedUnitSearch = await CreateService<OrganizationUnit>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Code", QueryFilterOperator.EQUAL, "FIN-ORG")),
            Fields = new[]
            {
                "Id",
                "OrganizationUnitPositions.Id",
                "OrganizationUnitPositions.PersonOrganizationalAssignments.Id",
                "OrganizationUnitPositions.PersonOrganizationalAssignments.Person.Id",
                "OrganizationUnitPositions.PersonOrganizationalAssignments.Person.FirstName"
            },
            Expand = new[] { "OrganizationUnitPositions.PersonOrganizationalAssignments.Person" }
        });
        var unitPositions = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            Assert.Single(expandedUnitSearch.Records)["organizationUnitPositions"]);
        var organizationalAssignments = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            Assert.Single(unitPositions)["personOrganizationalAssignments"]);
        var assignedPerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(organizationalAssignments)["person"]);
        Assert.Equal(person.PublicId, Assert.IsType<Guid>(assignedPerson["id"]));
        Assert.Equal("Ana", assignedPerson["firstName"]);

        var expandedPositionSearch = await CreateService<Position>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Code", QueryFilterOperator.EQUAL, "ANALISTA-ORG")),
            Fields = new[]
            {
                "Id",
                "OrganizationUnitPositions.PersonOrganizationalAssignments.Person.Id"
            },
            Expand = new[] { "OrganizationUnitPositions.PersonOrganizationalAssignments.Person" }
        });
        var positionUnitPositions = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            Assert.Single(expandedPositionSearch.Records)["organizationUnitPositions"]);
        var positionAssignments = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            Assert.Single(positionUnitPositions)["personOrganizationalAssignments"]);
        var positionPerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(positionAssignments)["person"]);
        Assert.Equal(person.PublicId, Assert.IsType<Guid>(positionPerson["id"]));

        var expandedLaborRoleSearch = await CreateService<LaborRole>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Code", QueryFilterOperator.EQUAL, "ROL-ORG")),
            Fields = new[]
            {
                "Id",
                "PositionLaborRoles.Position.OrganizationUnitPositions.PersonOrganizationalAssignments.Person.Id",
                "OrganizationUnitPositionLaborRoles.OrganizationUnitPosition.PersonOrganizationalAssignments.Person.Id",
                "AdditionalLaborRoleAssignments.Person.Id"
            },
            Expand = new[]
            {
                "PositionLaborRoles.Position.OrganizationUnitPositions.PersonOrganizationalAssignments.Person",
                "OrganizationUnitPositionLaborRoles.OrganizationUnitPosition.PersonOrganizationalAssignments.Person",
                "AdditionalLaborRoleAssignments.Person"
            }
        });
        var laborRoleRecord = Assert.Single(expandedLaborRoleSearch.Records);
        var generalRoleLinks = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            laborRoleRecord["positionLaborRoles"]);
        var generalPosition = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(generalRoleLinks)["position"]);
        var generalUnitPositions = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            generalPosition["organizationUnitPositions"]);
        var generalAssignments = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            Assert.Single(generalUnitPositions)["personOrganizationalAssignments"]);
        var generalPerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(generalAssignments)["person"]);
        Assert.Equal(person.PublicId, Assert.IsType<Guid>(generalPerson["id"]));

        var contextualRoleLinks = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            laborRoleRecord["organizationUnitPositionLaborRoles"]);
        var contextualUnitPosition = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(contextualRoleLinks)["organizationUnitPosition"]);
        var contextualAssignments = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            contextualUnitPosition["personOrganizationalAssignments"]);
        var contextualPerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(contextualAssignments)["person"]);
        Assert.Equal(person.PublicId, Assert.IsType<Guid>(contextualPerson["id"]));

        var additionalAssignments = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            laborRoleRecord["additionalLaborRoleAssignments"]);
        var additionalPerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(additionalAssignments)["person"]);
        Assert.Equal(person.PublicId, Assert.IsType<Guid>(additionalPerson["id"]));
    }

    [Fact]
    public void UnloadedFormalOrganizationNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new Company(), [nameof(Company.CostCenters), nameof(Company.OrganizationUnits), nameof(Company.OrganizationUnitTypes), nameof(Company.Persons)]),
            (new OrganizationUnitType(), [nameof(OrganizationUnitType.Company), nameof(OrganizationUnitType.OrganizationUnits)]),
            (new OrganizationUnit(), [nameof(OrganizationUnit.ChildOrganizationUnits), nameof(OrganizationUnit.Company), nameof(OrganizationUnit.OrganizationUnitPositions), nameof(OrganizationUnit.OrganizationUnitType), nameof(OrganizationUnit.ParentOrganizationUnit), nameof(OrganizationUnit.ResponsiblePerson)]),
            (new CostCenter(), [nameof(CostCenter.Company), nameof(CostCenter.Persons)]),
            (new Position(), [nameof(Position.OrganizationUnitPositions), nameof(Position.PositionLaborRoles), nameof(Position.ResponsiblePerson)]),
            (new LaborRole(), [nameof(LaborRole.AdditionalLaborRoleAssignments), nameof(LaborRole.OrganizationUnitPositionLaborRoles), nameof(LaborRole.PositionLaborRoles), nameof(LaborRole.TechnicalPermissionRequirements), nameof(LaborRole.TechnicalRoleRequirements)]),
            (new Person(), [nameof(Person.Accounts), nameof(Person.AdditionalLaborRoleAssignments), nameof(Person.AgileRoleAssignments), nameof(Person.Company), nameof(Person.CostCenter), nameof(Person.OrganizationalAssignments), nameof(Person.SysUsers)]),
            (new OrganizationUnitPosition(), [nameof(OrganizationUnitPosition.LaborRoleAssignments), nameof(OrganizationUnitPosition.OrganizationUnit), nameof(OrganizationUnitPosition.PersonOrganizationalAssignments), nameof(OrganizationUnitPosition.Position)]),
            (new PersonOrganizationalAssignment(), [nameof(PersonOrganizationalAssignment.AdditionalLaborRoleAssignments), nameof(PersonOrganizationalAssignment.OrganizationUnitPosition), nameof(PersonOrganizationalAssignment.Person), nameof(PersonOrganizationalAssignment.SourceMatrixVersion)]),
            (new PersonAdditionalLaborRoleAssignment(), [nameof(PersonAdditionalLaborRoleAssignment.LaborRole), nameof(PersonAdditionalLaborRoleAssignment.Person), nameof(PersonAdditionalLaborRoleAssignment.PersonOrganizationalAssignment), nameof(PersonAdditionalLaborRoleAssignment.SourceMatrixVersion)]),
            (new PositionLaborRole(), [nameof(PositionLaborRole.LaborRole), nameof(PositionLaborRole.Position)]),
            (new OrganizationUnitPositionLaborRole(), [nameof(OrganizationUnitPositionLaborRole.LaborRole), nameof(OrganizationUnitPositionLaborRole.OrganizationUnitPosition)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }

        var deserialized = JsonSerializer.Deserialize<OrganizationUnit>(
            """{"company":{"name":"No permitido"},"responsiblePerson":{"firstName":"No permitido"},"organizationUnitPositions":[]}""",
            options);
        Assert.NotNull(deserialized);
        Assert.Null(deserialized.Company);
        Assert.Null(deserialized.ResponsiblePerson);
        Assert.Null(deserialized.OrganizationUnitPositions);
    }

    [Fact]
    public async Task AccessEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type DependentType, string Navigation, string ForeignKey, string? Inverse)[]
        {
            (typeof(TechnicalPlatform), nameof(TechnicalPlatform.TechnicalOwnerPerson), nameof(TechnicalPlatform.TechnicalOwnerPersonId), null),
            (typeof(TechnicalPlatform), nameof(TechnicalPlatform.FunctionalOwnerPerson), nameof(TechnicalPlatform.FunctionalOwnerPersonId), null),
            (typeof(TechnicalPlatform), nameof(TechnicalPlatform.SecurityOwnerPerson), nameof(TechnicalPlatform.SecurityOwnerPersonId), null),
            (typeof(BusinessApplication), nameof(BusinessApplication.FunctionalOwnerPerson), nameof(BusinessApplication.FunctionalOwnerPersonId), null),
            (typeof(BusinessApplication), nameof(BusinessApplication.TechnicalOwnerPerson), nameof(BusinessApplication.TechnicalOwnerPersonId), null),
            (typeof(BusinessApplicationBusinessProcess), nameof(BusinessApplicationBusinessProcess.BusinessApplication), nameof(BusinessApplicationBusinessProcess.BusinessApplicationId), nameof(BusinessApplication.BusinessProcessLinks)),
            (typeof(BusinessApplicationBusinessProcess), nameof(BusinessApplicationBusinessProcess.BusinessProcess), nameof(BusinessApplicationBusinessProcess.BusinessProcessId), nameof(BusinessProcess.BusinessApplicationLinks)),
            (typeof(BusinessApplicationConnector), nameof(BusinessApplicationConnector.BusinessApplication), nameof(BusinessApplicationConnector.BusinessApplicationId), nameof(BusinessApplication.ConnectorLinks)),
            (typeof(BusinessApplicationConnector), nameof(BusinessApplicationConnector.Connector), nameof(BusinessApplicationConnector.ConnectorId), nameof(Connector.BusinessApplicationConnectors)),
            (typeof(Account), nameof(Account.Person), nameof(Account.PersonId), nameof(Person.Accounts)),
            (typeof(Account), nameof(Account.TechnicalPlatform), nameof(Account.TechnicalPlatformId), nameof(TechnicalPlatform.Accounts)),
            (typeof(AccountTechnicalConnection), nameof(AccountTechnicalConnection.Account), nameof(AccountTechnicalConnection.AccountId), nameof(Account.AccountTechnicalConnections)),
            (typeof(AccountTechnicalConnection), nameof(AccountTechnicalConnection.TechnicalConnection), nameof(AccountTechnicalConnection.TechnicalConnectionId), nameof(TechnicalConnection.AccountTechnicalConnections)),
            (typeof(Connector), nameof(Connector.TechnicalConnection), nameof(Connector.TechnicalConnectionId), nameof(TechnicalConnection.Connectors)),
            (typeof(Connector), nameof(Connector.TechnicalOwnerPerson), nameof(Connector.TechnicalOwnerPersonId), null),
            (typeof(TechnicalConnection), nameof(TechnicalConnection.TechnicalPlatform), nameof(TechnicalConnection.TechnicalPlatformId), nameof(TechnicalPlatform.TechnicalConnections)),
            (typeof(TechnicalConnectionParameter), nameof(TechnicalConnectionParameter.TechnicalConnection), nameof(TechnicalConnectionParameter.TechnicalConnectionId), nameof(TechnicalConnection.Parameters)),
            (typeof(ApplicationConnectorAccountRecipient), nameof(ApplicationConnectorAccountRecipient.Person), nameof(ApplicationConnectorAccountRecipient.PersonId), null),
            (typeof(ApplicationConnectorAccountRecipient), nameof(ApplicationConnectorAccountRecipient.BusinessApplicationConnector), nameof(ApplicationConnectorAccountRecipient.BusinessApplicationConnectorId), nameof(BusinessApplicationConnector.AccountRecipients)),
            (typeof(ApplicationConnectorAccountRecipient), nameof(ApplicationConnectorAccountRecipient.AccountTechnicalConnection), nameof(ApplicationConnectorAccountRecipient.AccountTechnicalConnectionId), nameof(AccountTechnicalConnection.AccountRecipients)),
            (typeof(TechnicalAccessResource), nameof(TechnicalAccessResource.TechnicalConnection), nameof(TechnicalAccessResource.TechnicalConnectionId), nameof(TechnicalConnection.TechnicalAccessResources)),
            (typeof(TechnicalAccessResource), nameof(TechnicalAccessResource.BusinessApplication), nameof(TechnicalAccessResource.BusinessApplicationId), nameof(BusinessApplication.TechnicalAccessResources)),
            (typeof(TechnicalAccessResource), nameof(TechnicalAccessResource.ParentTechnicalAccessResource), nameof(TechnicalAccessResource.ParentTechnicalAccessResourceId), nameof(TechnicalAccessResource.ChildTechnicalAccessResources)),
            (typeof(TechnicalRole), nameof(TechnicalRole.BusinessApplication), nameof(TechnicalRole.BusinessApplicationId), nameof(BusinessApplication.TechnicalRoles)),
            (typeof(TechnicalRole), nameof(TechnicalRole.Connector), nameof(TechnicalRole.ConnectorId), nameof(Connector.TechnicalRoles)),
            (typeof(TechnicalRole), nameof(TechnicalRole.TechnicalAccessResource), nameof(TechnicalRole.TechnicalAccessResourceId), nameof(TechnicalAccessResource.TechnicalRoles)),
            (typeof(TechnicalPermission), nameof(TechnicalPermission.BusinessApplication), nameof(TechnicalPermission.BusinessApplicationId), nameof(BusinessApplication.TechnicalPermissions)),
            (typeof(TechnicalPermission), nameof(TechnicalPermission.Connector), nameof(TechnicalPermission.ConnectorId), nameof(Connector.TechnicalPermissions)),
            (typeof(TechnicalPermission), nameof(TechnicalPermission.TechnicalAccessResource), nameof(TechnicalPermission.TechnicalAccessResourceId), nameof(TechnicalAccessResource.TechnicalPermissions)),
            (typeof(TechnicalRolePermission), nameof(TechnicalRolePermission.TechnicalRole), nameof(TechnicalRolePermission.TechnicalRoleId), nameof(TechnicalRole.PermissionLinks)),
            (typeof(TechnicalRolePermission), nameof(TechnicalRolePermission.TechnicalPermission), nameof(TechnicalRolePermission.TechnicalPermissionId), nameof(TechnicalPermission.RoleLinks)),
            (typeof(TechnicalRoleComposition), nameof(TechnicalRoleComposition.ReceivingTechnicalRole), nameof(TechnicalRoleComposition.ReceivingTechnicalRoleId), nameof(TechnicalRole.ReceivingCompositions)),
            (typeof(TechnicalRoleComposition), nameof(TechnicalRoleComposition.ContributingTechnicalRole), nameof(TechnicalRoleComposition.ContributingTechnicalRoleId), nameof(TechnicalRole.ContributingCompositions)),
            (typeof(AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignment.Account), nameof(AccountTechnicalPermissionAssignment.AccountId), nameof(Account.TechnicalPermissionAssignments)),
            (typeof(AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignment.TechnicalPermission), nameof(AccountTechnicalPermissionAssignment.TechnicalPermissionId), null),
            (typeof(AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignment.ApplicationConnectorAccountRecipient), nameof(AccountTechnicalPermissionAssignment.ApplicationConnectorAccountRecipientId), nameof(ApplicationConnectorAccountRecipient.TechnicalPermissionAssignments)),
            (typeof(AccountTechnicalPermissionAssignmentSource), nameof(AccountTechnicalPermissionAssignmentSource.AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignmentSource.AccountTechnicalPermissionAssignmentId), nameof(AccountTechnicalPermissionAssignment.Sources)),
            (typeof(AccountTechnicalPermissionAssignmentSource), nameof(AccountTechnicalPermissionAssignmentSource.RequestedTechnicalRole), nameof(AccountTechnicalPermissionAssignmentSource.RequestedTechnicalRoleId), null),
            (typeof(AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignment.Account), nameof(AccountTechnicalRoleAssignment.AccountId), nameof(Account.TechnicalRoleAssignments)),
            (typeof(AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignment.TechnicalRole), nameof(AccountTechnicalRoleAssignment.TechnicalRoleId), null),
            (typeof(AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignment.ApplicationConnectorAccountRecipient), nameof(AccountTechnicalRoleAssignment.ApplicationConnectorAccountRecipientId), nameof(ApplicationConnectorAccountRecipient.TechnicalRoleAssignments)),
            (typeof(AccountTechnicalRoleAssignmentSource), nameof(AccountTechnicalRoleAssignmentSource.AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignmentSource.AccountTechnicalRoleAssignmentId), nameof(AccountTechnicalRoleAssignment.Sources)),
            (typeof(AccountTechnicalRoleAssignmentSource), nameof(AccountTechnicalRoleAssignmentSource.RequestedTechnicalRole), nameof(AccountTechnicalRoleAssignmentSource.RequestedTechnicalRoleId), null),
            (typeof(LaborRoleTechnicalRoleRequirement), nameof(LaborRoleTechnicalRoleRequirement.LaborRole), nameof(LaborRoleTechnicalRoleRequirement.LaborRoleId), nameof(LaborRole.TechnicalRoleRequirements)),
            (typeof(LaborRoleTechnicalRoleRequirement), nameof(LaborRoleTechnicalRoleRequirement.TechnicalRole), nameof(LaborRoleTechnicalRoleRequirement.TechnicalRoleId), nameof(TechnicalRole.LaborRoleRequirements)),
            (typeof(LaborRoleTechnicalPermissionRequirement), nameof(LaborRoleTechnicalPermissionRequirement.LaborRole), nameof(LaborRoleTechnicalPermissionRequirement.LaborRoleId), nameof(LaborRole.TechnicalPermissionRequirements)),
            (typeof(LaborRoleTechnicalPermissionRequirement), nameof(LaborRoleTechnicalPermissionRequirement.TechnicalPermission), nameof(LaborRoleTechnicalPermissionRequirement.TechnicalPermissionId), nameof(TechnicalPermission.LaborRoleRequirements)),
            (typeof(TechnicalPermissionOperation), nameof(TechnicalPermissionOperation.TechnicalPermission), nameof(TechnicalPermissionOperation.TechnicalPermissionId), nameof(TechnicalPermission.Operations)),
            (typeof(TechnicalRoleOperation), nameof(TechnicalRoleOperation.TechnicalRole), nameof(TechnicalRoleOperation.TechnicalRoleId), nameof(TechnicalRole.Operations)),
            (typeof(AccessGovernancePolicy), nameof(AccessGovernancePolicy.TechnicalPlatform), nameof(AccessGovernancePolicy.TechnicalPlatformId), null),
            (typeof(AccessGovernancePolicy), nameof(AccessGovernancePolicy.BusinessApplication), nameof(AccessGovernancePolicy.BusinessApplicationId), null),
            (typeof(AccessGovernancePolicy), nameof(AccessGovernancePolicy.Connector), nameof(AccessGovernancePolicy.ConnectorId), null),
            (typeof(AccessGovernancePolicy), nameof(AccessGovernancePolicy.TechnicalRole), nameof(AccessGovernancePolicy.TechnicalRoleId), null),
            (typeof(AccessGovernancePolicy), nameof(AccessGovernancePolicy.TechnicalPermission), nameof(AccessGovernancePolicy.TechnicalPermissionId), null)
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.DependentType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKey, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(TechnicalPlatform)] = [nameof(TechnicalPlatform.Accounts), nameof(TechnicalPlatform.FunctionalOwnerPerson), nameof(TechnicalPlatform.SecurityOwnerPerson), nameof(TechnicalPlatform.TechnicalConnections), nameof(TechnicalPlatform.TechnicalOwnerPerson)],
            [typeof(BusinessApplication)] = [nameof(BusinessApplication.BusinessProcessLinks), nameof(BusinessApplication.ConnectorLinks), nameof(BusinessApplication.FunctionalOwnerPerson), nameof(BusinessApplication.TechnicalAccessResources), nameof(BusinessApplication.TechnicalOwnerPerson), nameof(BusinessApplication.TechnicalPermissions), nameof(BusinessApplication.TechnicalRoles)],
            [typeof(BusinessApplicationBusinessProcess)] = [nameof(BusinessApplicationBusinessProcess.BusinessApplication), nameof(BusinessApplicationBusinessProcess.BusinessProcess)],
            [typeof(BusinessApplicationConnector)] = [nameof(BusinessApplicationConnector.AccountRecipients), nameof(BusinessApplicationConnector.BusinessApplication), nameof(BusinessApplicationConnector.Connector)],
            [typeof(Account)] = [nameof(Account.AccountTechnicalConnections), nameof(Account.Person), nameof(Account.TechnicalPermissionAssignments), nameof(Account.TechnicalPlatform), nameof(Account.TechnicalRoleAssignments)],
            [typeof(AccountTechnicalConnection)] = [nameof(AccountTechnicalConnection.Account), nameof(AccountTechnicalConnection.AccountRecipients), nameof(AccountTechnicalConnection.Connector), nameof(AccountTechnicalConnection.TechnicalConnection)],
            [typeof(TechnicalConnection)] = [nameof(TechnicalConnection.AccountTechnicalConnections), nameof(TechnicalConnection.Connectors), nameof(TechnicalConnection.Parameters), nameof(TechnicalConnection.Runs), nameof(TechnicalConnection.TechnicalAccessResources), nameof(TechnicalConnection.TechnicalPlatform)],
            [typeof(ApplicationConnectorAccountRecipient)] = [nameof(ApplicationConnectorAccountRecipient.AccountTechnicalConnection), nameof(ApplicationConnectorAccountRecipient.BusinessApplicationConnector), nameof(ApplicationConnectorAccountRecipient.Person), nameof(ApplicationConnectorAccountRecipient.TechnicalPermissionAssignments), nameof(ApplicationConnectorAccountRecipient.TechnicalRoleAssignments)],
            [typeof(TechnicalAccessResource)] = [nameof(TechnicalAccessResource.BusinessApplication), nameof(TechnicalAccessResource.ChildTechnicalAccessResources), nameof(TechnicalAccessResource.ParentTechnicalAccessResource), nameof(TechnicalAccessResource.TechnicalConnection), nameof(TechnicalAccessResource.TechnicalPermissions), nameof(TechnicalAccessResource.TechnicalRoles)],
            [typeof(TechnicalRole)] = [nameof(TechnicalRole.AgileStructureRoleLinks), nameof(TechnicalRole.BusinessApplication), nameof(TechnicalRole.Connector), nameof(TechnicalRole.ContributingCompositions), nameof(TechnicalRole.LaborRoleRequirements), nameof(TechnicalRole.Operations), nameof(TechnicalRole.PermissionLinks), nameof(TechnicalRole.ReceivingCompositions), nameof(TechnicalRole.TechnicalAccessResource)],
            [typeof(TechnicalPermission)] = [nameof(TechnicalPermission.AgileStructureRoleLinks), nameof(TechnicalPermission.BusinessApplication), nameof(TechnicalPermission.Connector), nameof(TechnicalPermission.LaborRoleRequirements), nameof(TechnicalPermission.Operations), nameof(TechnicalPermission.RoleLinks), nameof(TechnicalPermission.TechnicalAccessResource)],
            [typeof(TechnicalRolePermission)] = [nameof(TechnicalRolePermission.TechnicalPermission), nameof(TechnicalRolePermission.TechnicalRole)],
            [typeof(TechnicalRoleComposition)] = [nameof(TechnicalRoleComposition.ContributingTechnicalRole), nameof(TechnicalRoleComposition.ReceivingTechnicalRole)],
            [typeof(AccountTechnicalPermissionAssignment)] = [nameof(AccountTechnicalPermissionAssignment.Account), nameof(AccountTechnicalPermissionAssignment.ApplicationConnectorAccountRecipient), nameof(AccountTechnicalPermissionAssignment.Sources), nameof(AccountTechnicalPermissionAssignment.TechnicalPermission)],
            [typeof(AccountTechnicalPermissionAssignmentSource)] = [nameof(AccountTechnicalPermissionAssignmentSource.AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignmentSource.RequestedTechnicalRole)],
            [typeof(AccountTechnicalRoleAssignment)] = [nameof(AccountTechnicalRoleAssignment.Account), nameof(AccountTechnicalRoleAssignment.ApplicationConnectorAccountRecipient), nameof(AccountTechnicalRoleAssignment.Sources), nameof(AccountTechnicalRoleAssignment.TechnicalRole)],
            [typeof(AccountTechnicalRoleAssignmentSource)] = [nameof(AccountTechnicalRoleAssignmentSource.AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignmentSource.RequestedTechnicalRole)],
            [typeof(LaborRoleTechnicalRoleRequirement)] = [nameof(LaborRoleTechnicalRoleRequirement.LaborRole), nameof(LaborRoleTechnicalRoleRequirement.TechnicalRole)],
            [typeof(LaborRoleTechnicalPermissionRequirement)] = [nameof(LaborRoleTechnicalPermissionRequirement.LaborRole), nameof(LaborRoleTechnicalPermissionRequirement.TechnicalPermission)],
            [typeof(TechnicalPermissionOperation)] = [nameof(TechnicalPermissionOperation.TechnicalPermission)],
            [typeof(TechnicalRoleOperation)] = [nameof(TechnicalRoleOperation.TechnicalRole)],
            [typeof(AccessGovernancePolicy)] = [nameof(AccessGovernancePolicy.BusinessApplication), nameof(AccessGovernancePolicy.Connector), nameof(AccessGovernancePolicy.TechnicalPermission), nameof(AccessGovernancePolicy.TechnicalPlatform), nameof(AccessGovernancePolicy.TechnicalRole)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(
                expected.Value.OrderBy(name => name),
                entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }

        var connectionCollection = db.Model.FindEntityType(typeof(TechnicalPlatform))!
            .FindNavigation(nameof(TechnicalPlatform.TechnicalConnections));
        Assert.NotNull(connectionCollection);
        Assert.True(connectionCollection.IsCollection);
        Assert.Equal(nameof(TechnicalConnection.TechnicalPlatformId), Assert.Single(connectionCollection.ForeignKey.Properties).Name);
        Assert.Equal(nameof(TechnicalConnection.TechnicalPlatform), connectionCollection.Inverse?.Name);
        Assert.Equal(DeleteBehavior.NoAction, connectionCollection.ForeignKey.DeleteBehavior);
    }

    [Fact]
    public void UnloadedAccessNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new TechnicalPlatform(), [nameof(TechnicalPlatform.Accounts), nameof(TechnicalPlatform.FunctionalOwnerPerson), nameof(TechnicalPlatform.SecurityOwnerPerson), nameof(TechnicalPlatform.TechnicalConnections), nameof(TechnicalPlatform.TechnicalOwnerPerson)]),
            (new BusinessApplication(), [nameof(BusinessApplication.ConnectorLinks), nameof(BusinessApplication.FunctionalOwnerPerson), nameof(BusinessApplication.TechnicalAccessResources), nameof(BusinessApplication.TechnicalOwnerPerson), nameof(BusinessApplication.TechnicalPermissions), nameof(BusinessApplication.TechnicalRoles)]),
            (new BusinessApplicationConnector(), [nameof(BusinessApplicationConnector.AccountRecipients), nameof(BusinessApplicationConnector.BusinessApplication), nameof(BusinessApplicationConnector.Connector)]),
            (new Account(), [nameof(Account.AccountTechnicalConnections), nameof(Account.Person), nameof(Account.TechnicalPermissionAssignments), nameof(Account.TechnicalPlatform), nameof(Account.TechnicalRoleAssignments)]),
            (new AccountTechnicalConnection(), [nameof(AccountTechnicalConnection.Account), nameof(AccountTechnicalConnection.AccountRecipients), nameof(AccountTechnicalConnection.TechnicalConnection)]),
            (new TechnicalConnection(), [nameof(TechnicalConnection.AccountTechnicalConnections), nameof(TechnicalConnection.Connectors), nameof(TechnicalConnection.Parameters), nameof(TechnicalConnection.Runs), nameof(TechnicalConnection.TechnicalAccessResources), nameof(TechnicalConnection.TechnicalPlatform)]),
            (new ApplicationConnectorAccountRecipient(), [nameof(ApplicationConnectorAccountRecipient.AccountTechnicalConnection), nameof(ApplicationConnectorAccountRecipient.BusinessApplicationConnector), nameof(ApplicationConnectorAccountRecipient.Person), nameof(ApplicationConnectorAccountRecipient.TechnicalPermissionAssignments), nameof(ApplicationConnectorAccountRecipient.TechnicalRoleAssignments)]),
            (new TechnicalAccessResource(), [nameof(TechnicalAccessResource.BusinessApplication), nameof(TechnicalAccessResource.ChildTechnicalAccessResources), nameof(TechnicalAccessResource.ParentTechnicalAccessResource), nameof(TechnicalAccessResource.TechnicalConnection), nameof(TechnicalAccessResource.TechnicalPermissions), nameof(TechnicalAccessResource.TechnicalRoles)]),
            (new TechnicalRole(), [nameof(TechnicalRole.AgileStructureRoleLinks), nameof(TechnicalRole.BusinessApplication), nameof(TechnicalRole.Connector), nameof(TechnicalRole.ContributingCompositions), nameof(TechnicalRole.LaborRoleRequirements), nameof(TechnicalRole.Operations), nameof(TechnicalRole.PermissionLinks), nameof(TechnicalRole.ReceivingCompositions), nameof(TechnicalRole.TechnicalAccessResource)]),
            (new TechnicalPermission(), [nameof(TechnicalPermission.AgileStructureRoleLinks), nameof(TechnicalPermission.BusinessApplication), nameof(TechnicalPermission.Connector), nameof(TechnicalPermission.LaborRoleRequirements), nameof(TechnicalPermission.Operations), nameof(TechnicalPermission.RoleLinks), nameof(TechnicalPermission.TechnicalAccessResource)]),
            (new TechnicalRolePermission(), [nameof(TechnicalRolePermission.TechnicalPermission), nameof(TechnicalRolePermission.TechnicalRole)]),
            (new TechnicalRoleComposition(), [nameof(TechnicalRoleComposition.ContributingTechnicalRole), nameof(TechnicalRoleComposition.ReceivingTechnicalRole)]),
            (new AccountTechnicalPermissionAssignment(), [nameof(AccountTechnicalPermissionAssignment.Account), nameof(AccountTechnicalPermissionAssignment.ApplicationConnectorAccountRecipient), nameof(AccountTechnicalPermissionAssignment.Sources), nameof(AccountTechnicalPermissionAssignment.TechnicalPermission)]),
            (new AccountTechnicalPermissionAssignmentSource(), [nameof(AccountTechnicalPermissionAssignmentSource.AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignmentSource.RequestedTechnicalRole)]),
            (new AccountTechnicalRoleAssignment(), [nameof(AccountTechnicalRoleAssignment.Account), nameof(AccountTechnicalRoleAssignment.ApplicationConnectorAccountRecipient), nameof(AccountTechnicalRoleAssignment.Sources), nameof(AccountTechnicalRoleAssignment.TechnicalRole)]),
            (new AccountTechnicalRoleAssignmentSource(), [nameof(AccountTechnicalRoleAssignmentSource.AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignmentSource.RequestedTechnicalRole)]),
            (new LaborRoleTechnicalRoleRequirement(), [nameof(LaborRoleTechnicalRoleRequirement.LaborRole), nameof(LaborRoleTechnicalRoleRequirement.TechnicalRole)]),
            (new LaborRoleTechnicalPermissionRequirement(), [nameof(LaborRoleTechnicalPermissionRequirement.LaborRole), nameof(LaborRoleTechnicalPermissionRequirement.TechnicalPermission)]),
            (new TechnicalPermissionOperation(), [nameof(TechnicalPermissionOperation.TechnicalPermission)]),
            (new TechnicalRoleOperation(), [nameof(TechnicalRoleOperation.TechnicalRole)]),
            (new AccessGovernancePolicy(), [nameof(AccessGovernancePolicy.BusinessApplication), nameof(AccessGovernancePolicy.Connector), nameof(AccessGovernancePolicy.TechnicalPermission), nameof(AccessGovernancePolicy.TechnicalPlatform), nameof(AccessGovernancePolicy.TechnicalRole)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task AgileEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type DependentType, string Navigation, string ForeignKey, string? Inverse)[]
        {
            (typeof(AgileTribe), nameof(AgileTribe.TribeOwnerPerson), nameof(AgileTribe.TribeOwnerPersonId), null),
            (typeof(AgileTribe), nameof(AgileTribe.SponsorOrganizationUnit), nameof(AgileTribe.SponsorOrganizationUnitId), null),
            (typeof(AgileTribeBusinessProcess), nameof(AgileTribeBusinessProcess.AgileTribe), nameof(AgileTribeBusinessProcess.AgileTribeId), nameof(AgileTribe.BusinessProcessLinks)),
            (typeof(AgileTribeBusinessProcess), nameof(AgileTribeBusinessProcess.BusinessProcess), nameof(AgileTribeBusinessProcess.BusinessProcessId), nameof(BusinessProcess.AgileTribeLinks)),
            (typeof(AgileSquad), nameof(AgileSquad.Tribe), nameof(AgileSquad.TribeId), nameof(AgileTribe.Squads)),
            (typeof(AgileSquad), nameof(AgileSquad.ProductOwnerPerson), nameof(AgileSquad.ProductOwnerPersonId), null),
            (typeof(AgileSquad), nameof(AgileSquad.TechnicalLeadPerson), nameof(AgileSquad.TechnicalLeadPersonId), null),
            (typeof(AgileSquad), nameof(AgileSquad.FunctionalOwnerPerson), nameof(AgileSquad.FunctionalOwnerPersonId), null),
            (typeof(AgileChapter), nameof(AgileChapter.ChapterLeadPerson), nameof(AgileChapter.ChapterLeadPersonId), null),
            (typeof(AgileGuild), nameof(AgileGuild.CommunityLeadPerson), nameof(AgileGuild.CommunityLeadPersonId), null),
            (typeof(AgileStructureRoleConfiguration), nameof(AgileStructureRoleConfiguration.AgileRole), nameof(AgileStructureRoleConfiguration.AgileRoleId), nameof(AgileRole.StructureConfigurations)),
            (typeof(AgileStructureRoleConfiguration), nameof(AgileStructureRoleConfiguration.Tribe), nameof(AgileStructureRoleConfiguration.TribeId), nameof(AgileTribe.RoleConfigurations)),
            (typeof(AgileStructureRoleConfiguration), nameof(AgileStructureRoleConfiguration.Squad), nameof(AgileStructureRoleConfiguration.SquadId), nameof(AgileSquad.RoleConfigurations)),
            (typeof(AgileStructureRoleConfiguration), nameof(AgileStructureRoleConfiguration.Chapter), nameof(AgileStructureRoleConfiguration.ChapterId), nameof(AgileChapter.RoleConfigurations)),
            (typeof(AgileStructureRoleConfiguration), nameof(AgileStructureRoleConfiguration.Guild), nameof(AgileStructureRoleConfiguration.GuildId), nameof(AgileGuild.RoleConfigurations)),
            (typeof(AgileStructureRoleConfiguration), nameof(AgileStructureRoleConfiguration.ExecutionQueueItem), nameof(AgileStructureRoleConfiguration.ExecutionQueueItemId), null),
            (typeof(AgileStructureRoleTechnicalRole), nameof(AgileStructureRoleTechnicalRole.AgileStructureRoleConfiguration), nameof(AgileStructureRoleTechnicalRole.AgileStructureRoleConfigurationId), nameof(AgileStructureRoleConfiguration.TechnicalRoleLinks)),
            (typeof(AgileStructureRoleTechnicalRole), nameof(AgileStructureRoleTechnicalRole.TechnicalRole), nameof(AgileStructureRoleTechnicalRole.TechnicalRoleId), nameof(TechnicalRole.AgileStructureRoleLinks)),
            (typeof(AgileStructureRoleTechnicalPermission), nameof(AgileStructureRoleTechnicalPermission.AgileStructureRoleConfiguration), nameof(AgileStructureRoleTechnicalPermission.AgileStructureRoleConfigurationId), nameof(AgileStructureRoleConfiguration.TechnicalPermissionLinks)),
            (typeof(AgileStructureRoleTechnicalPermission), nameof(AgileStructureRoleTechnicalPermission.TechnicalPermission), nameof(AgileStructureRoleTechnicalPermission.TechnicalPermissionId), nameof(TechnicalPermission.AgileStructureRoleLinks)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.Person), nameof(PersonAgileRoleAssignment.PersonId), nameof(Person.AgileRoleAssignments)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.AgileRole), nameof(PersonAgileRoleAssignment.AgileRoleId), nameof(AgileRole.PersonAssignments)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.Tribe), nameof(PersonAgileRoleAssignment.TribeId), nameof(AgileTribe.PersonRoleAssignments)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.Squad), nameof(PersonAgileRoleAssignment.SquadId), nameof(AgileSquad.PersonRoleAssignments)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.Chapter), nameof(PersonAgileRoleAssignment.ChapterId), nameof(AgileChapter.PersonRoleAssignments)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.Guild), nameof(PersonAgileRoleAssignment.GuildId), nameof(AgileGuild.PersonRoleAssignments)),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.ExecutionQueueItem), nameof(PersonAgileRoleAssignment.ExecutionQueueItemId), null),
            (typeof(PersonAgileRoleAssignment), nameof(PersonAgileRoleAssignment.RequestedBySysUser), nameof(PersonAgileRoleAssignment.RequestedBySysUserId), null)
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.DependentType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKey, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(AgileTribe)] = [nameof(AgileTribe.BusinessProcessLinks), nameof(AgileTribe.PersonRoleAssignments), nameof(AgileTribe.RoleConfigurations), nameof(AgileTribe.SponsorOrganizationUnit), nameof(AgileTribe.Squads), nameof(AgileTribe.TribeOwnerPerson)],
            [typeof(AgileTribeBusinessProcess)] = [nameof(AgileTribeBusinessProcess.AgileTribe), nameof(AgileTribeBusinessProcess.BusinessProcess)],
            [typeof(AgileSquad)] = [nameof(AgileSquad.FunctionalOwnerPerson), nameof(AgileSquad.PersonRoleAssignments), nameof(AgileSquad.ProductOwnerPerson), nameof(AgileSquad.RoleConfigurations), nameof(AgileSquad.TechnicalLeadPerson), nameof(AgileSquad.Tribe)],
            [typeof(AgileChapter)] = [nameof(AgileChapter.ChapterLeadPerson), nameof(AgileChapter.PersonRoleAssignments), nameof(AgileChapter.RoleConfigurations)],
            [typeof(AgileGuild)] = [nameof(AgileGuild.CommunityLeadPerson), nameof(AgileGuild.PersonRoleAssignments), nameof(AgileGuild.RoleConfigurations)],
            [typeof(AgileRole)] = [nameof(AgileRole.PersonAssignments), nameof(AgileRole.StructureConfigurations)],
            [typeof(AgileStructureRoleConfiguration)] = [nameof(AgileStructureRoleConfiguration.AgileRole), nameof(AgileStructureRoleConfiguration.Chapter), nameof(AgileStructureRoleConfiguration.ExecutionQueueItem), nameof(AgileStructureRoleConfiguration.Guild), nameof(AgileStructureRoleConfiguration.Squad), nameof(AgileStructureRoleConfiguration.TechnicalPermissionLinks), nameof(AgileStructureRoleConfiguration.TechnicalRoleLinks), nameof(AgileStructureRoleConfiguration.Tribe)],
            [typeof(AgileStructureRoleTechnicalRole)] = [nameof(AgileStructureRoleTechnicalRole.AgileStructureRoleConfiguration), nameof(AgileStructureRoleTechnicalRole.TechnicalRole)],
            [typeof(AgileStructureRoleTechnicalPermission)] = [nameof(AgileStructureRoleTechnicalPermission.AgileStructureRoleConfiguration), nameof(AgileStructureRoleTechnicalPermission.TechnicalPermission)],
            [typeof(PersonAgileRoleAssignment)] = [nameof(PersonAgileRoleAssignment.AgileRole), nameof(PersonAgileRoleAssignment.Chapter), nameof(PersonAgileRoleAssignment.ExecutionQueueItem), nameof(PersonAgileRoleAssignment.Guild), nameof(PersonAgileRoleAssignment.Person), nameof(PersonAgileRoleAssignment.RequestedBySysUser), nameof(PersonAgileRoleAssignment.Squad), nameof(PersonAgileRoleAssignment.Tribe)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(
                expected.Value.OrderBy(name => name),
                entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }
    }

    [Fact]
    public void UnloadedAgileNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new AgileTribe(), [nameof(AgileTribe.PersonRoleAssignments), nameof(AgileTribe.RoleConfigurations), nameof(AgileTribe.SponsorOrganizationUnit), nameof(AgileTribe.Squads), nameof(AgileTribe.TribeOwnerPerson)]),
            (new AgileSquad(), [nameof(AgileSquad.FunctionalOwnerPerson), nameof(AgileSquad.PersonRoleAssignments), nameof(AgileSquad.ProductOwnerPerson), nameof(AgileSquad.RoleConfigurations), nameof(AgileSquad.TechnicalLeadPerson), nameof(AgileSquad.Tribe)]),
            (new AgileChapter(), [nameof(AgileChapter.ChapterLeadPerson), nameof(AgileChapter.PersonRoleAssignments), nameof(AgileChapter.RoleConfigurations)]),
            (new AgileGuild(), [nameof(AgileGuild.CommunityLeadPerson), nameof(AgileGuild.PersonRoleAssignments), nameof(AgileGuild.RoleConfigurations)]),
            (new AgileRole(), [nameof(AgileRole.PersonAssignments), nameof(AgileRole.StructureConfigurations)]),
            (new AgileStructureRoleConfiguration(), [nameof(AgileStructureRoleConfiguration.AgileRole), nameof(AgileStructureRoleConfiguration.Chapter), nameof(AgileStructureRoleConfiguration.ExecutionQueueItem), nameof(AgileStructureRoleConfiguration.Guild), nameof(AgileStructureRoleConfiguration.Squad), nameof(AgileStructureRoleConfiguration.TechnicalPermissionLinks), nameof(AgileStructureRoleConfiguration.TechnicalRoleLinks), nameof(AgileStructureRoleConfiguration.Tribe)]),
            (new AgileStructureRoleTechnicalRole(), [nameof(AgileStructureRoleTechnicalRole.AgileStructureRoleConfiguration), nameof(AgileStructureRoleTechnicalRole.TechnicalRole)]),
            (new AgileStructureRoleTechnicalPermission(), [nameof(AgileStructureRoleTechnicalPermission.AgileStructureRoleConfiguration), nameof(AgileStructureRoleTechnicalPermission.TechnicalPermission)]),
            (new PersonAgileRoleAssignment(), [nameof(PersonAgileRoleAssignment.AgileRole), nameof(PersonAgileRoleAssignment.Chapter), nameof(PersonAgileRoleAssignment.ExecutionQueueItem), nameof(PersonAgileRoleAssignment.Guild), nameof(PersonAgileRoleAssignment.Person), nameof(PersonAgileRoleAssignment.RequestedBySysUser), nameof(PersonAgileRoleAssignment.Squad), nameof(PersonAgileRoleAssignment.Tribe)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task ConnectorEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type DependentType, string Navigation, string ForeignKey, string? Inverse)[]
        {
            (typeof(TechnicalConnection), nameof(TechnicalConnection.TechnicalPlatform), nameof(TechnicalConnection.TechnicalPlatformId), nameof(TechnicalPlatform.TechnicalConnections)),
            (typeof(Connector), nameof(Connector.TechnicalConnection), nameof(Connector.TechnicalConnectionId), nameof(TechnicalConnection.Connectors)),
            (typeof(TechnicalConnectionParameter), nameof(TechnicalConnectionParameter.TechnicalConnection), nameof(TechnicalConnectionParameter.TechnicalConnectionId), nameof(TechnicalConnection.Parameters)),
            (typeof(ConnectorOperationConfiguration), nameof(ConnectorOperationConfiguration.Connector), nameof(ConnectorOperationConfiguration.ConnectorId), nameof(Connector.OperationConfigurations)),
            (typeof(ConnectorRun), nameof(ConnectorRun.Connector), nameof(ConnectorRun.ConnectorId), nameof(Connector.Runs)),
            (typeof(ConnectorRun), nameof(ConnectorRun.TechnicalConnection), nameof(ConnectorRun.TechnicalConnectionId), nameof(TechnicalConnection.Runs)),
            (typeof(ConnectorRun), nameof(ConnectorRun.TechnicalPlatform), nameof(ConnectorRun.TechnicalPlatformId), null),
            (typeof(ConnectorRunLog), nameof(ConnectorRunLog.ConnectorRun), nameof(ConnectorRunLog.ConnectorRunId), nameof(ConnectorRun.Logs)),
            (typeof(ConnectorRawSnapshot), nameof(ConnectorRawSnapshot.ConnectorRun), nameof(ConnectorRawSnapshot.ConnectorRunId), nameof(ConnectorRun.RawSnapshots)),
            (typeof(DetectedIdentity), nameof(DetectedIdentity.ConnectorRun), nameof(DetectedIdentity.ConnectorRunId), nameof(ConnectorRun.DetectedIdentities)),
            (typeof(DetectedIdentity), nameof(DetectedIdentity.Person), nameof(DetectedIdentity.PersonId), null),
            (typeof(DetectedAccount), nameof(DetectedAccount.ConnectorRun), nameof(DetectedAccount.ConnectorRunId), nameof(ConnectorRun.DetectedAccounts)),
            (typeof(DetectedAccount), nameof(DetectedAccount.Account), nameof(DetectedAccount.AccountId), null),
            (typeof(DetectedAccount), nameof(DetectedAccount.Person), nameof(DetectedAccount.PersonId), null),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.ConnectorRun), nameof(DetectedTechnicalAccess.ConnectorRunId), nameof(ConnectorRun.DetectedTechnicalAccesses)),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.Person), nameof(DetectedTechnicalAccess.PersonId), null),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.Account), nameof(DetectedTechnicalAccess.AccountId), null),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.TechnicalPlatform), nameof(DetectedTechnicalAccess.TechnicalPlatformId), null),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.BusinessApplication), nameof(DetectedTechnicalAccess.BusinessApplicationId), null),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.TechnicalRole), nameof(DetectedTechnicalAccess.TechnicalRoleId), null),
            (typeof(DetectedTechnicalAccess), nameof(DetectedTechnicalAccess.TechnicalPermission), nameof(DetectedTechnicalAccess.TechnicalPermissionId), null),
            (typeof(ConnectorSyncError), nameof(ConnectorSyncError.ConnectorRun), nameof(ConnectorSyncError.ConnectorRunId), nameof(ConnectorRun.SyncErrors)),
            (typeof(ConnectorSyncWarning), nameof(ConnectorSyncWarning.ConnectorRun), nameof(ConnectorSyncWarning.ConnectorRunId), nameof(ConnectorRun.SyncWarnings)),
            (typeof(AccessReconciliationRun), nameof(AccessReconciliationRun.ConnectorRun), nameof(AccessReconciliationRun.ConnectorRunId), nameof(ConnectorRun.AccessReconciliationRuns)),
            (typeof(AccessReconciliationRun), nameof(AccessReconciliationRun.SecurityMatrix), nameof(AccessReconciliationRun.SecurityMatrixId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.AccessReconciliationRun), nameof(AccessReconciliationResult.AccessReconciliationRunId), nameof(AccessReconciliationRun.Results)),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.SecurityMatrixRow), nameof(AccessReconciliationResult.SecurityMatrixRowId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.DetectedTechnicalAccess), nameof(AccessReconciliationResult.DetectedTechnicalAccessId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.Person), nameof(AccessReconciliationResult.PersonId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.Account), nameof(AccessReconciliationResult.AccountId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.TechnicalPlatform), nameof(AccessReconciliationResult.TechnicalPlatformId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.BusinessApplication), nameof(AccessReconciliationResult.BusinessApplicationId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.TechnicalRole), nameof(AccessReconciliationResult.TechnicalRoleId), null),
            (typeof(AccessReconciliationResult), nameof(AccessReconciliationResult.TechnicalPermission), nameof(AccessReconciliationResult.TechnicalPermissionId), null)
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.DependentType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKey, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var matrixVersion = db.Model.FindEntityType(typeof(AccessReconciliationRun))!
            .FindNavigation(nameof(AccessReconciliationRun.SecurityMatrixVersion));
        Assert.NotNull(matrixVersion);
        Assert.Equal(
            new[] { nameof(AccessReconciliationRun.SecurityMatrixVersionId), nameof(AccessReconciliationRun.SecurityMatrixId) },
            matrixVersion.ForeignKey.Properties.Select(property => property.Name).ToArray());
        Assert.Null(matrixVersion.Inverse);
        Assert.Equal(DeleteBehavior.NoAction, matrixVersion.ForeignKey.DeleteBehavior);

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(TechnicalConnection)] = [nameof(TechnicalConnection.AccountTechnicalConnections), nameof(TechnicalConnection.Connectors), nameof(TechnicalConnection.Parameters), nameof(TechnicalConnection.Runs), nameof(TechnicalConnection.TechnicalAccessResources), nameof(TechnicalConnection.TechnicalPlatform)],
            [typeof(Connector)] = [nameof(Connector.BusinessApplicationConnectors), nameof(Connector.OperationConfigurations), nameof(Connector.Runs), nameof(Connector.TechnicalConnection), nameof(Connector.TechnicalOwnerPerson), nameof(Connector.TechnicalPermissions), nameof(Connector.TechnicalRoles)],
            [typeof(TechnicalConnectionParameter)] = [nameof(TechnicalConnectionParameter.TechnicalConnection)],
            [typeof(ConnectorOperationConfiguration)] = [nameof(ConnectorOperationConfiguration.Connector)],
            [typeof(ConnectorRun)] = [nameof(ConnectorRun.AccessReconciliationRuns), nameof(ConnectorRun.Connector), nameof(ConnectorRun.DetectedAccounts), nameof(ConnectorRun.DetectedIdentities), nameof(ConnectorRun.DetectedTechnicalAccesses), nameof(ConnectorRun.Logs), nameof(ConnectorRun.RawSnapshots), nameof(ConnectorRun.SyncErrors), nameof(ConnectorRun.SyncWarnings), nameof(ConnectorRun.TechnicalConnection), nameof(ConnectorRun.TechnicalPlatform)],
            [typeof(ConnectorRunLog)] = [nameof(ConnectorRunLog.ConnectorRun)],
            [typeof(ConnectorRawSnapshot)] = [nameof(ConnectorRawSnapshot.ConnectorRun)],
            [typeof(DetectedIdentity)] = [nameof(DetectedIdentity.ConnectorRun), nameof(DetectedIdentity.Person)],
            [typeof(DetectedAccount)] = [nameof(DetectedAccount.Account), nameof(DetectedAccount.ConnectorRun), nameof(DetectedAccount.Person)],
            [typeof(DetectedTechnicalAccess)] = [nameof(DetectedTechnicalAccess.Account), nameof(DetectedTechnicalAccess.BusinessApplication), nameof(DetectedTechnicalAccess.ConnectorRun), nameof(DetectedTechnicalAccess.Person), nameof(DetectedTechnicalAccess.TechnicalPermission), nameof(DetectedTechnicalAccess.TechnicalPlatform), nameof(DetectedTechnicalAccess.TechnicalRole)],
            [typeof(ConnectorSyncError)] = [nameof(ConnectorSyncError.ConnectorRun)],
            [typeof(ConnectorSyncWarning)] = [nameof(ConnectorSyncWarning.ConnectorRun)],
            [typeof(AccessReconciliationRun)] = [nameof(AccessReconciliationRun.AccessDeviations), nameof(AccessReconciliationRun.ConnectorRun), nameof(AccessReconciliationRun.Results), nameof(AccessReconciliationRun.SecurityMatrix), nameof(AccessReconciliationRun.SecurityMatrixVersion)],
            [typeof(AccessReconciliationResult)] = [nameof(AccessReconciliationResult.AccessReconciliationRun), nameof(AccessReconciliationResult.Account), nameof(AccessReconciliationResult.BusinessApplication), nameof(AccessReconciliationResult.DetectedTechnicalAccess), nameof(AccessReconciliationResult.Person), nameof(AccessReconciliationResult.SecurityMatrixRow), nameof(AccessReconciliationResult.TechnicalPermission), nameof(AccessReconciliationResult.TechnicalPlatform), nameof(AccessReconciliationResult.TechnicalRole)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(
                expected.Value.OrderBy(name => name),
                entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }
    }

    [Fact]
    public void UnloadedConnectorNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new TechnicalConnection(), [nameof(TechnicalConnection.AccountTechnicalConnections), nameof(TechnicalConnection.Connectors), nameof(TechnicalConnection.Parameters), nameof(TechnicalConnection.Runs), nameof(TechnicalConnection.TechnicalAccessResources), nameof(TechnicalConnection.TechnicalPlatform)]),
            (new Connector(), [nameof(Connector.BusinessApplicationConnectors), nameof(Connector.OperationConfigurations), nameof(Connector.Runs), nameof(Connector.TechnicalConnection), nameof(Connector.TechnicalOwnerPerson), nameof(Connector.TechnicalPermissions), nameof(Connector.TechnicalRoles)]),
            (new TechnicalConnectionParameter(), [nameof(TechnicalConnectionParameter.TechnicalConnection)]),
            (new ConnectorOperationConfiguration(), [nameof(ConnectorOperationConfiguration.Connector)]),
            (new ConnectorRun(), [nameof(ConnectorRun.AccessReconciliationRuns), nameof(ConnectorRun.Connector), nameof(ConnectorRun.DetectedAccounts), nameof(ConnectorRun.DetectedIdentities), nameof(ConnectorRun.DetectedTechnicalAccesses), nameof(ConnectorRun.Logs), nameof(ConnectorRun.RawSnapshots), nameof(ConnectorRun.SyncErrors), nameof(ConnectorRun.SyncWarnings), nameof(ConnectorRun.TechnicalConnection), nameof(ConnectorRun.TechnicalPlatform)]),
            (new ConnectorRunLog(), [nameof(ConnectorRunLog.ConnectorRun)]),
            (new ConnectorRawSnapshot(), [nameof(ConnectorRawSnapshot.ConnectorRun)]),
            (new DetectedIdentity(), [nameof(DetectedIdentity.ConnectorRun), nameof(DetectedIdentity.Person)]),
            (new DetectedAccount(), [nameof(DetectedAccount.Account), nameof(DetectedAccount.ConnectorRun), nameof(DetectedAccount.Person)]),
            (new DetectedTechnicalAccess(), [nameof(DetectedTechnicalAccess.Account), nameof(DetectedTechnicalAccess.BusinessApplication), nameof(DetectedTechnicalAccess.ConnectorRun), nameof(DetectedTechnicalAccess.Person), nameof(DetectedTechnicalAccess.TechnicalPermission), nameof(DetectedTechnicalAccess.TechnicalPlatform), nameof(DetectedTechnicalAccess.TechnicalRole)]),
            (new ConnectorSyncError(), [nameof(ConnectorSyncError.ConnectorRun)]),
            (new ConnectorSyncWarning(), [nameof(ConnectorSyncWarning.ConnectorRun)]),
            (new AccessReconciliationRun(), [nameof(AccessReconciliationRun.AccessDeviations), nameof(AccessReconciliationRun.ConnectorRun), nameof(AccessReconciliationRun.Results), nameof(AccessReconciliationRun.SecurityMatrix), nameof(AccessReconciliationRun.SecurityMatrixVersion)]),
            (new AccessReconciliationResult(), [nameof(AccessReconciliationResult.AccessReconciliationRun), nameof(AccessReconciliationResult.Account), nameof(AccessReconciliationResult.BusinessApplication), nameof(AccessReconciliationResult.DetectedTechnicalAccess), nameof(AccessReconciliationResult.Person), nameof(AccessReconciliationResult.SecurityMatrixRow), nameof(AccessReconciliationResult.TechnicalPermission), nameof(AccessReconciliationResult.TechnicalPlatform), nameof(AccessReconciliationResult.TechnicalRole)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task MatrixEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type EntityType, string Navigation, string[] ForeignKeys, string? Inverse)[]
        {
            (typeof(SecurityMatrix), nameof(SecurityMatrix.MatrixGroup), [nameof(SecurityMatrix.MatrixGroupId)], nameof(MatrixGroup.SecurityMatrices)),
            (typeof(SecurityMatrix), nameof(SecurityMatrix.TechnicalPlatform), [nameof(SecurityMatrix.TechnicalPlatformId)], null),
            (typeof(SecurityMatrix), nameof(SecurityMatrix.BusinessApplication), [nameof(SecurityMatrix.BusinessApplicationId)], null),
            (typeof(SecurityMatrix), nameof(SecurityMatrix.OrganizationUnit), [nameof(SecurityMatrix.OrganizationUnitId)], null),
            (typeof(SecurityMatrix), nameof(SecurityMatrix.OwnerPerson), [nameof(SecurityMatrix.OwnerPersonId)], null),
            (typeof(SecurityMatrix), nameof(SecurityMatrix.CurrentVersion), [nameof(SecurityMatrix.CurrentVersionId), nameof(SecurityMatrix.Id)], null),
            (typeof(SecurityMatrix), nameof(SecurityMatrix.PublishedVersion), [nameof(SecurityMatrix.PublishedVersionId), nameof(SecurityMatrix.Id)], null),
            (typeof(SecurityMatrixVersion), nameof(SecurityMatrixVersion.SecurityMatrix), [nameof(SecurityMatrixVersion.SecurityMatrixId)], nameof(SecurityMatrix.Versions)),
            (typeof(SecurityMatrixVersion), nameof(SecurityMatrixVersion.CreatedFromVersion), [nameof(SecurityMatrixVersion.CreatedFromVersionId), nameof(SecurityMatrixVersion.SecurityMatrixId)], nameof(SecurityMatrixVersion.DerivedVersions)),
            (typeof(SecurityMatrixVersion), nameof(SecurityMatrixVersion.SubmittedBySysUser), [nameof(SecurityMatrixVersion.SubmittedBySysUserId)], null),
            (typeof(SecurityMatrixVersion), nameof(SecurityMatrixVersion.ApprovedBySysUser), [nameof(SecurityMatrixVersion.ApprovedBySysUserId)], null),
            (typeof(SecurityMatrixVersion), nameof(SecurityMatrixVersion.PublishedBySysUser), [nameof(SecurityMatrixVersion.PublishedBySysUserId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.SecurityMatrixVersion), [nameof(SecurityMatrixRow.SecurityMatrixVersionId)], nameof(SecurityMatrixVersion.Rows)),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.Person), [nameof(SecurityMatrixRow.PersonId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.Account), [nameof(SecurityMatrixRow.AccountId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.TechnicalPlatform), [nameof(SecurityMatrixRow.TechnicalPlatformId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.BusinessApplication), [nameof(SecurityMatrixRow.BusinessApplicationId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.OrganizationUnit), [nameof(SecurityMatrixRow.OrganizationUnitId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.Position), [nameof(SecurityMatrixRow.PositionId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.TechnicalAccessResource), [nameof(SecurityMatrixRow.TechnicalAccessResourceId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.TechnicalRole), [nameof(SecurityMatrixRow.TechnicalRoleId)], null),
            (typeof(SecurityMatrixRow), nameof(SecurityMatrixRow.TechnicalPermission), [nameof(SecurityMatrixRow.TechnicalPermissionId)], null),
            (typeof(MatrixTemplate), nameof(MatrixTemplate.TechnicalPlatform), [nameof(MatrixTemplate.TechnicalPlatformId)], null),
            (typeof(MatrixTemplate), nameof(MatrixTemplate.BusinessApplication), [nameof(MatrixTemplate.BusinessApplicationId)], null),
            (typeof(MatrixTemplateField), nameof(MatrixTemplateField.MatrixTemplate), [nameof(MatrixTemplateField.MatrixTemplateId)], nameof(MatrixTemplate.Fields)),
            (typeof(SecurityMatrixApproval), nameof(SecurityMatrixApproval.SecurityMatrix), [nameof(SecurityMatrixApproval.SecurityMatrixId)], nameof(SecurityMatrix.Approvals)),
            (typeof(SecurityMatrixApproval), nameof(SecurityMatrixApproval.SecurityMatrixVersion), [nameof(SecurityMatrixApproval.SecurityMatrixVersionId), nameof(SecurityMatrixApproval.SecurityMatrixId)], nameof(SecurityMatrixVersion.Approvals)),
            (typeof(SecurityMatrixApproval), nameof(SecurityMatrixApproval.ApproverSysUser), [nameof(SecurityMatrixApproval.ApproverSysUserId)], null),
            (typeof(MatrixImportBatch), nameof(MatrixImportBatch.MatrixGroup), [nameof(MatrixImportBatch.MatrixGroupId)], null),
            (typeof(MatrixImportBatch), nameof(MatrixImportBatch.SecurityMatrix), [nameof(MatrixImportBatch.MatrixId), nameof(MatrixImportBatch.MatrixGroupId)], null),
            (typeof(MatrixImportBatch), nameof(MatrixImportBatch.MatrixTemplate), [nameof(MatrixImportBatch.TemplateId)], null),
            (typeof(MatrixImportBatch), nameof(MatrixImportBatch.CreatedVersion), [nameof(MatrixImportBatch.CreatedVersionId)], null),
            (typeof(MatrixImportFile), nameof(MatrixImportFile.MatrixImportBatch), [nameof(MatrixImportFile.BatchId)], nameof(MatrixImportBatch.Files)),
            (typeof(MatrixImportRow), nameof(MatrixImportRow.MatrixImportBatch), [nameof(MatrixImportRow.BatchId)], nameof(MatrixImportBatch.Rows)),
            (typeof(MatrixImportWarning), nameof(MatrixImportWarning.MatrixImportBatch), [nameof(MatrixImportWarning.BatchId)], nameof(MatrixImportBatch.Warnings)),
            (typeof(MatrixImportCommit), nameof(MatrixImportCommit.MatrixImportBatch), [nameof(MatrixImportCommit.BatchId)], nameof(MatrixImportBatch.Commit)),
            (typeof(MatrixImportCommit), nameof(MatrixImportCommit.SecurityMatrix), [nameof(MatrixImportCommit.SecurityMatrixId)], null),
            (typeof(MatrixImportCommit), nameof(MatrixImportCommit.SecurityMatrixVersion), [nameof(MatrixImportCommit.SecurityMatrixVersionId)], null),
            (typeof(MatrixImportChange), nameof(MatrixImportChange.MatrixImportBatch), [nameof(MatrixImportChange.BatchId)], nameof(MatrixImportBatch.Changes)),
            (typeof(MatrixImportChange), nameof(MatrixImportChange.SecurityMatrix), [nameof(MatrixImportChange.SecurityMatrixId)], null),
            (typeof(MatrixImportChange), nameof(MatrixImportChange.PreviousVersion), [nameof(MatrixImportChange.PreviousVersionId)], null),
            (typeof(MatrixImportChange), nameof(MatrixImportChange.NewVersion), [nameof(MatrixImportChange.NewVersionId)], null)
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.EntityType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKeys, navigation.ForeignKey.Properties.Select(property => property.Name).ToArray());
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(MatrixGroup)] = [nameof(MatrixGroup.SecurityMatrices)],
            [typeof(SecurityMatrix)] = [nameof(SecurityMatrix.Approvals), nameof(SecurityMatrix.BusinessApplication), nameof(SecurityMatrix.CurrentVersion), nameof(SecurityMatrix.MatrixGroup), nameof(SecurityMatrix.OrganizationUnit), nameof(SecurityMatrix.OwnerPerson), nameof(SecurityMatrix.PublishedVersion), nameof(SecurityMatrix.TechnicalPlatform), nameof(SecurityMatrix.Versions)],
            [typeof(SecurityMatrixVersion)] = [nameof(SecurityMatrixVersion.ApprovedBySysUser), nameof(SecurityMatrixVersion.Approvals), nameof(SecurityMatrixVersion.CreatedFromVersion), nameof(SecurityMatrixVersion.DerivedVersions), nameof(SecurityMatrixVersion.PublishedBySysUser), nameof(SecurityMatrixVersion.Rows), nameof(SecurityMatrixVersion.SecurityMatrix), nameof(SecurityMatrixVersion.SubmittedBySysUser)],
            [typeof(SecurityMatrixRow)] = [nameof(SecurityMatrixRow.Account), nameof(SecurityMatrixRow.BusinessApplication), nameof(SecurityMatrixRow.OrganizationUnit), nameof(SecurityMatrixRow.Person), nameof(SecurityMatrixRow.Position), nameof(SecurityMatrixRow.SecurityMatrixVersion), nameof(SecurityMatrixRow.TechnicalAccessResource), nameof(SecurityMatrixRow.TechnicalPermission), nameof(SecurityMatrixRow.TechnicalPlatform), nameof(SecurityMatrixRow.TechnicalRole)],
            [typeof(MatrixTemplate)] = [nameof(MatrixTemplate.BusinessApplication), nameof(MatrixTemplate.Fields), nameof(MatrixTemplate.TechnicalPlatform)],
            [typeof(MatrixTemplateField)] = [nameof(MatrixTemplateField.MatrixTemplate)],
            [typeof(SecurityMatrixApproval)] = [nameof(SecurityMatrixApproval.ApproverSysUser), nameof(SecurityMatrixApproval.SecurityMatrix), nameof(SecurityMatrixApproval.SecurityMatrixVersion)],
            [typeof(MatrixImportBatch)] = [nameof(MatrixImportBatch.Changes), nameof(MatrixImportBatch.Commit), nameof(MatrixImportBatch.CreatedVersion), nameof(MatrixImportBatch.Files), nameof(MatrixImportBatch.MatrixGroup), nameof(MatrixImportBatch.Rows), nameof(MatrixImportBatch.SecurityMatrix), nameof(MatrixImportBatch.MatrixTemplate), nameof(MatrixImportBatch.Warnings)],
            [typeof(MatrixImportFile)] = [nameof(MatrixImportFile.MatrixImportBatch)],
            [typeof(MatrixImportRow)] = [nameof(MatrixImportRow.MatrixImportBatch)],
            [typeof(MatrixImportWarning)] = [nameof(MatrixImportWarning.MatrixImportBatch)],
            [typeof(MatrixImportCommit)] = [nameof(MatrixImportCommit.MatrixImportBatch), nameof(MatrixImportCommit.SecurityMatrix), nameof(MatrixImportCommit.SecurityMatrixVersion)],
            [typeof(MatrixImportChange)] = [nameof(MatrixImportChange.MatrixImportBatch), nameof(MatrixImportChange.NewVersion), nameof(MatrixImportChange.PreviousVersion), nameof(MatrixImportChange.SecurityMatrix)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(expected.Value.OrderBy(name => name), entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }
    }

    [Fact]
    public void UnloadedMatrixNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new MatrixGroup(), [nameof(MatrixGroup.SecurityMatrices)]),
            (new SecurityMatrix(), [nameof(SecurityMatrix.Approvals), nameof(SecurityMatrix.BusinessApplication), nameof(SecurityMatrix.CurrentVersion), nameof(SecurityMatrix.MatrixGroup), nameof(SecurityMatrix.OrganizationUnit), nameof(SecurityMatrix.OwnerPerson), nameof(SecurityMatrix.PublishedVersion), nameof(SecurityMatrix.TechnicalPlatform), nameof(SecurityMatrix.Versions)]),
            (new SecurityMatrixVersion(), [nameof(SecurityMatrixVersion.ApprovedBySysUser), nameof(SecurityMatrixVersion.Approvals), nameof(SecurityMatrixVersion.CreatedFromVersion), nameof(SecurityMatrixVersion.DerivedVersions), nameof(SecurityMatrixVersion.PublishedBySysUser), nameof(SecurityMatrixVersion.Rows), nameof(SecurityMatrixVersion.SecurityMatrix), nameof(SecurityMatrixVersion.SubmittedBySysUser)]),
            (new SecurityMatrixRow(), [nameof(SecurityMatrixRow.Account), nameof(SecurityMatrixRow.BusinessApplication), nameof(SecurityMatrixRow.OrganizationUnit), nameof(SecurityMatrixRow.Person), nameof(SecurityMatrixRow.Position), nameof(SecurityMatrixRow.SecurityMatrixVersion), nameof(SecurityMatrixRow.TechnicalAccessResource), nameof(SecurityMatrixRow.TechnicalPermission), nameof(SecurityMatrixRow.TechnicalPlatform), nameof(SecurityMatrixRow.TechnicalRole)]),
            (new MatrixTemplate(), [nameof(MatrixTemplate.BusinessApplication), nameof(MatrixTemplate.Fields), nameof(MatrixTemplate.TechnicalPlatform)]),
            (new MatrixTemplateField(), [nameof(MatrixTemplateField.MatrixTemplate)]),
            (new SecurityMatrixApproval(), [nameof(SecurityMatrixApproval.ApproverSysUser), nameof(SecurityMatrixApproval.SecurityMatrix), nameof(SecurityMatrixApproval.SecurityMatrixVersion)]),
            (new MatrixImportBatch(), [nameof(MatrixImportBatch.Changes), nameof(MatrixImportBatch.Commit), nameof(MatrixImportBatch.CreatedVersion), nameof(MatrixImportBatch.Files), nameof(MatrixImportBatch.MatrixGroup), nameof(MatrixImportBatch.Rows), nameof(MatrixImportBatch.SecurityMatrix), nameof(MatrixImportBatch.MatrixTemplate), nameof(MatrixImportBatch.Warnings)]),
            (new MatrixImportFile(), [nameof(MatrixImportFile.MatrixImportBatch)]),
            (new MatrixImportRow(), [nameof(MatrixImportRow.MatrixImportBatch)]),
            (new MatrixImportWarning(), [nameof(MatrixImportWarning.MatrixImportBatch)]),
            (new MatrixImportCommit(), [nameof(MatrixImportCommit.MatrixImportBatch), nameof(MatrixImportCommit.SecurityMatrix), nameof(MatrixImportCommit.SecurityMatrixVersion)]),
            (new MatrixImportChange(), [nameof(MatrixImportChange.MatrixImportBatch), nameof(MatrixImportChange.NewVersion), nameof(MatrixImportChange.PreviousVersion), nameof(MatrixImportChange.SecurityMatrix)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task CertificationEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type EntityType, string Navigation, string[] ForeignKeys, string? Inverse)[]
        {
            (typeof(CertificationCampaign), nameof(CertificationCampaign.Company), [nameof(CertificationCampaign.CompanyId)], null),
            (typeof(CertificationCampaign), nameof(CertificationCampaign.OwnerPerson), [nameof(CertificationCampaign.OwnerPersonId)], null),
            (typeof(CertificationCampaign), nameof(CertificationCampaign.SourceCampaign), [nameof(CertificationCampaign.SourceCertificationCampaignId)], null),
            (typeof(CertificationCampaignRun), nameof(CertificationCampaignRun.CertificationCampaign), [nameof(CertificationCampaignRun.CertificationCampaignId)], nameof(CertificationCampaign.Runs)),
            (typeof(CertificationCampaignRun), nameof(CertificationCampaignRun.RetryOfCertificationCampaignRun), [nameof(CertificationCampaignRun.RetryOfCertificationCampaignRunId)], null),
            (typeof(CertificationCampaignRun), nameof(CertificationCampaignRun.VerifiedBySysUser), [nameof(CertificationCampaignRun.VerifiedBySysUserId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.CertificationCampaign), [nameof(CertificationItem.CertificationCampaignId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.CertificationCampaignRun), [nameof(CertificationItem.CertificationCampaignRunId), nameof(CertificationItem.CertificationCampaignId)], nameof(CertificationCampaignRun.Items)),
            (typeof(CertificationItem), nameof(CertificationItem.Person), [nameof(CertificationItem.PersonId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.Account), [nameof(CertificationItem.AccountId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.TechnicalPlatform), [nameof(CertificationItem.TechnicalPlatformId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.BusinessApplication), [nameof(CertificationItem.BusinessApplicationId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.TechnicalRole), [nameof(CertificationItem.TechnicalRoleId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.TechnicalPermission), [nameof(CertificationItem.TechnicalPermissionId)], null),
            (typeof(CertificationItem), nameof(CertificationItem.AccessDeviation), [nameof(AccessDeviation.CertificationItemId)], nameof(AccessDeviation.CertificationItem)),
            (typeof(CertificationItemAnnotation), nameof(CertificationItemAnnotation.CertificationItem), [nameof(CertificationItemAnnotation.CertificationItemId)], nameof(CertificationItem.Annotations)),
            (typeof(CertificationCampaignEvent), nameof(CertificationCampaignEvent.CertificationCampaign), [nameof(CertificationCampaignEvent.CertificationCampaignId)], nameof(CertificationCampaign.Events)),
            (typeof(CertificationCampaignEvent), nameof(CertificationCampaignEvent.CertificationCampaignRun), [nameof(CertificationCampaignEvent.CertificationCampaignRunId), nameof(CertificationCampaignEvent.CertificationCampaignId)], nameof(CertificationCampaignRun.Events)),
            (typeof(CertificationEvidencePackage), nameof(CertificationEvidencePackage.CertificationCampaignRun), [nameof(CertificationEvidencePackage.CertificationCampaignRunId)], nameof(CertificationCampaignRun.EvidencePackages)),
            (typeof(CertificationEvidencePackageItem), nameof(CertificationEvidencePackageItem.CertificationEvidencePackage), [nameof(CertificationEvidencePackageItem.CertificationEvidencePackageId)], nameof(CertificationEvidencePackage.Items))
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.EntityType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKeys, navigation.ForeignKey.Properties.Select(property => property.Name).ToArray());
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(CertificationCampaign)] = [nameof(CertificationCampaign.Company), nameof(CertificationCampaign.Events), nameof(CertificationCampaign.OwnerPerson), nameof(CertificationCampaign.Runs), nameof(CertificationCampaign.SourceCampaign)],
            [typeof(CertificationCampaignRun)] = [nameof(CertificationCampaignRun.CertificationCampaign), nameof(CertificationCampaignRun.EvidencePackages), nameof(CertificationCampaignRun.Events), nameof(CertificationCampaignRun.Items), nameof(CertificationCampaignRun.RetryOfCertificationCampaignRun), nameof(CertificationCampaignRun.VerifiedBySysUser)],
            [typeof(CertificationItem)] = [nameof(CertificationItem.AccessDeviation), nameof(CertificationItem.Account), nameof(CertificationItem.Annotations), nameof(CertificationItem.BusinessApplication), nameof(CertificationItem.CertificationCampaign), nameof(CertificationItem.CertificationCampaignRun), nameof(CertificationItem.Person), nameof(CertificationItem.TechnicalPermission), nameof(CertificationItem.TechnicalPlatform), nameof(CertificationItem.TechnicalRole)],
            [typeof(CertificationItemAnnotation)] = [nameof(CertificationItemAnnotation.CertificationItem)],
            [typeof(CertificationCampaignEvent)] = [nameof(CertificationCampaignEvent.CertificationCampaign), nameof(CertificationCampaignEvent.CertificationCampaignRun)],
            [typeof(CertificationEvidencePackage)] = [nameof(CertificationEvidencePackage.CertificationCampaignRun), nameof(CertificationEvidencePackage.Items)],
            [typeof(CertificationEvidencePackageItem)] = [nameof(CertificationEvidencePackageItem.CertificationEvidencePackage)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(expected.Value.OrderBy(name => name), entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }

        Assert.Null(typeof(CertificationCampaign).GetProperty("DerivedCampaigns"));
        Assert.Null(typeof(CertificationCampaign).GetProperty("CertificationItems"));
        Assert.Null(typeof(CertificationCampaignRun).GetProperty("Retries"));
        Assert.Null(typeof(CertificationItem).GetProperty("RemediationTasks"));
    }

    [Fact]
    public void UnloadedCertificationNavigationsAndAnnotationBinaryDoNotAlterTheJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new CertificationCampaign(), [nameof(CertificationCampaign.Company), nameof(CertificationCampaign.Events), nameof(CertificationCampaign.OwnerPerson), nameof(CertificationCampaign.Runs), nameof(CertificationCampaign.SourceCampaign)]),
            (new CertificationCampaignRun(), [nameof(CertificationCampaignRun.CertificationCampaign), nameof(CertificationCampaignRun.EvidencePackages), nameof(CertificationCampaignRun.Events), nameof(CertificationCampaignRun.Items), nameof(CertificationCampaignRun.RetryOfCertificationCampaignRun), nameof(CertificationCampaignRun.VerifiedBySysUser)]),
            (new CertificationItem(), [nameof(CertificationItem.AccessDeviation), nameof(CertificationItem.Account), nameof(CertificationItem.Annotations), nameof(CertificationItem.BusinessApplication), nameof(CertificationItem.CertificationCampaign), nameof(CertificationItem.CertificationCampaignRun), nameof(CertificationItem.Person), nameof(CertificationItem.TechnicalPermission), nameof(CertificationItem.TechnicalPlatform), nameof(CertificationItem.TechnicalRole)]),
            (new CertificationItemAnnotation { FileContent = [1, 2, 3] }, [nameof(CertificationItemAnnotation.CertificationItem), nameof(CertificationItemAnnotation.FileContent)]),
            (new CertificationCampaignEvent(), [nameof(CertificationCampaignEvent.CertificationCampaign), nameof(CertificationCampaignEvent.CertificationCampaignRun)]),
            (new CertificationEvidencePackage(), [nameof(CertificationEvidencePackage.CertificationCampaignRun), nameof(CertificationEvidencePackage.Items)]),
            (new CertificationEvidencePackageItem(), [nameof(CertificationEvidencePackageItem.CertificationEvidencePackage)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task DeviationTrackingQueriesExposePublicIdentifiersAndKeepInternalEvidencePrivate()
    {
        await using var db = await CreateDatabaseAsync();
        var deviation = new AccessDeviation
        {
            DeviationNumber = "DEV-CONSULTA", DeviationType = AccessDeviationTypes.UnauthorizedAccess,
            Description = "Desvío de prueba", Severity = "Medium",
            SourceDetectedAt = DateTimeOffset.UtcNow, SourceEvidenceAt = DateTimeOffset.UtcNow
        };
        db.AccessDeviations.Add(deviation);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var trackingCase = await db.AccessDeviationCases.SingleAsync();
        var detection = await db.AccessDeviationDetections.SingleAsync();

        var caseResult = await CreateService<AccessDeviationCase>(db).SearchAsync<AccessDeviationCaseDynamicQueryDto>(new()
        {
            Fields = ["*"]
        });
        var caseRecord = Assert.Single(caseResult.Records);
        Assert.Equal(trackingCase.PublicId, caseRecord["id"]);
        Assert.Equal("DEV-CONSULTA", caseRecord["caseNumber"]);
        Assert.DoesNotContain("identityKey", caseRecord.Keys);
        Assert.DoesNotContain("targetKey", caseRecord.Keys);
        Assert.DoesNotContain("stateHistoryJson", caseRecord.Keys);
        Assert.DoesNotContain("companyId", caseRecord.Keys);
        var singleCase = await CreateService<AccessDeviationCase>(db).GetByIdAsync<AccessDeviationCaseDynamicQueryDto>(
            trackingCase.PublicId.ToString("D"), new());
        Assert.Equal(trackingCase.PublicId, singleCase["id"]);

        var detectionResult = await CreateService<AccessDeviationDetection>(db).SearchAsync<AccessDeviationDetectionDynamicQueryDto>(new()
        {
            Fields = ["*"]
        });
        var detectionRecord = Assert.Single(detectionResult.Records);
        Assert.Equal(detection.PublicId, detectionRecord["id"]);
        Assert.Equal(trackingCase.PublicId, detectionRecord["accessDeviationCaseId"]);
        Assert.Equal(deviation.PublicId, detectionRecord["accessDeviationId"]);
        Assert.DoesNotContain("originKey", detectionRecord.Keys);
        Assert.DoesNotContain("certificationCampaignRunId", detectionRecord.Keys);
        var singleDetection = await CreateService<AccessDeviationDetection>(db).GetByIdAsync<AccessDeviationDetectionDynamicQueryDto>(
            detection.PublicId.ToString("D"), new());
        Assert.Equal(detection.PublicId, singleDetection["id"]);
    }

    [Fact]
    public void DeviationTrackingControllersExposeOnlyAuthorizedDynamicReadActions()
    {
        foreach (var controller in new[] { typeof(AccessDeviationCasesController), typeof(AccessDeviationDetectionsController) })
        {
            var requirements = controller.GetCustomAttributes<ResourcePermissionAttribute>()
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>();
            Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([AccessDeviationPermissions.Read]));
            var actions = controller.GetMethods().Where(method =>
                method.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any());
            Assert.Equal(new[] { "GetDynamicById", "Search" }, actions.Select(method => method.Name).OrderBy(name => name));
        }
    }

    [Fact]
    public async Task RiskEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type EntityType, string Navigation, string[] ForeignKeys, string? Inverse)[]
        {
            (typeof(AccessDeviation), nameof(AccessDeviation.AccessReconciliationRun), [nameof(AccessDeviation.AccessReconciliationRunId)], nameof(AccessReconciliationRun.AccessDeviations)),
            (typeof(AccessDeviation), nameof(AccessDeviation.CertificationCampaign), [nameof(AccessDeviation.CertificationCampaignId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.CertificationItem), [nameof(AccessDeviation.CertificationItemId)], nameof(CertificationItem.AccessDeviation)),
            (typeof(AccessDeviation), nameof(AccessDeviation.Person), [nameof(AccessDeviation.PersonId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.Account), [nameof(AccessDeviation.AccountId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.TechnicalPlatform), [nameof(AccessDeviation.TechnicalPlatformId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.BusinessApplication), [nameof(AccessDeviation.BusinessApplicationId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.BusinessApplicationConnector), [nameof(AccessDeviation.BusinessApplicationConnectorId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.TechnicalRole), [nameof(AccessDeviation.TechnicalRoleId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.TechnicalPermission), [nameof(AccessDeviation.TechnicalPermissionId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.AssignedSysUser), [nameof(AccessDeviation.AssignedSysUserId)], null),
            (typeof(AccessDeviation), nameof(AccessDeviation.TrackingCase), [nameof(AccessDeviation.AccessDeviationCaseId)], nameof(AccessDeviationCase.Deviations)),
            (typeof(AccessDeviationDetection), nameof(AccessDeviationDetection.Case), [nameof(AccessDeviationDetection.AccessDeviationCaseId)], nameof(AccessDeviationCase.Detections)),
            (typeof(AccessDeviationDetection), nameof(AccessDeviationDetection.Deviation), [nameof(AccessDeviationDetection.AccessDeviationId)], nameof(AccessDeviation.Detections)),
            (typeof(AccessPolicyException), nameof(AccessPolicyException.AccessDeviation), [nameof(AccessPolicyException.AccessDeviationId)], nameof(AccessDeviation.PolicyExceptions)),
            (typeof(AccessPolicyException), nameof(AccessPolicyException.CertificationCampaign), [nameof(AccessPolicyException.CertificationCampaignId)], null),
            (typeof(AccessPolicyException), nameof(AccessPolicyException.CertificationItem), [nameof(AccessPolicyException.CertificationItemId)], null),
            (typeof(AccessPolicyException), nameof(AccessPolicyException.ApprovedBySysUser), [nameof(AccessPolicyException.ApprovedBySysUserId)], null),
            (typeof(SoDRule), nameof(SoDRule.TechnicalPlatform), [nameof(SoDRule.TechnicalPlatformId)], null),
            (typeof(SoDRule), nameof(SoDRule.BusinessApplication), [nameof(SoDRule.BusinessApplicationId)], null),
            (typeof(SoDRule), nameof(SoDRule.FirstTechnicalRole), [nameof(SoDRule.FirstTechnicalRoleId)], null),
            (typeof(SoDRule), nameof(SoDRule.SecondTechnicalRole), [nameof(SoDRule.SecondTechnicalRoleId)], null),
            (typeof(SoDRule), nameof(SoDRule.FirstTechnicalPermission), [nameof(SoDRule.FirstTechnicalPermissionId)], null),
            (typeof(SoDRule), nameof(SoDRule.SecondTechnicalPermission), [nameof(SoDRule.SecondTechnicalPermissionId)], null),
            (typeof(SoDRule), nameof(SoDRule.SuggestedBySecurityMatrixVersion), [nameof(SoDRule.SuggestedBySecurityMatrixVersionId)], null),
            (typeof(SoDViolation), nameof(SoDViolation.SoDRule), [nameof(SoDViolation.SoDRuleId)], null),
            (typeof(SoDViolation), nameof(SoDViolation.Person), [nameof(SoDViolation.PersonId)], null),
            (typeof(SoDViolation), nameof(SoDViolation.Account), [nameof(SoDViolation.AccountId)], null),
            (typeof(SoDViolation), nameof(SoDViolation.TechnicalPlatform), [nameof(SoDViolation.TechnicalPlatformId)], null),
            (typeof(SoDViolation), nameof(SoDViolation.BusinessApplication), [nameof(SoDViolation.BusinessApplicationId)], null),
            (typeof(SoDViolation), nameof(SoDViolation.AccessDeviation), [nameof(SoDViolation.AccessDeviationId)], nameof(AccessDeviation.SoDViolations))
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.EntityType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKeys, navigation.ForeignKey.Properties.Select(property => property.Name).ToArray());
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(AccessDeviation)] = [nameof(AccessDeviation.AccessReconciliationRun), nameof(AccessDeviation.AssignedSysUser), nameof(AccessDeviation.Account), nameof(AccessDeviation.BusinessApplication), nameof(AccessDeviation.BusinessApplicationConnector), nameof(AccessDeviation.CertificationCampaign), nameof(AccessDeviation.CertificationItem), nameof(AccessDeviation.Detections), nameof(AccessDeviation.Person), nameof(AccessDeviation.PolicyExceptions), nameof(AccessDeviation.RemediationTasks), nameof(AccessDeviation.SoDViolations), nameof(AccessDeviation.TechnicalPermission), nameof(AccessDeviation.TechnicalPlatform), nameof(AccessDeviation.TechnicalRole), nameof(AccessDeviation.TrackingCase)],
            [typeof(AccessDeviationCase)] = [nameof(AccessDeviationCase.Deviations), nameof(AccessDeviationCase.Detections)],
            [typeof(AccessDeviationDetection)] = [nameof(AccessDeviationDetection.Case), nameof(AccessDeviationDetection.Deviation)],
            [typeof(AccessPolicyException)] = [nameof(AccessPolicyException.AccessDeviation), nameof(AccessPolicyException.ApprovedBySysUser), nameof(AccessPolicyException.CertificationCampaign), nameof(AccessPolicyException.CertificationItem)],
            [typeof(SoDRule)] = [nameof(SoDRule.BusinessApplication), nameof(SoDRule.FirstTechnicalPermission), nameof(SoDRule.FirstTechnicalRole), nameof(SoDRule.SecondTechnicalPermission), nameof(SoDRule.SecondTechnicalRole), nameof(SoDRule.SuggestedBySecurityMatrixVersion), nameof(SoDRule.TechnicalPlatform)],
            [typeof(SoDViolation)] = [nameof(SoDViolation.AccessDeviation), nameof(SoDViolation.Account), nameof(SoDViolation.BusinessApplication), nameof(SoDViolation.Person), nameof(SoDViolation.SoDRule), nameof(SoDViolation.TechnicalPlatform)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(expected.Value.OrderBy(name => name), entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }

        Assert.Null(typeof(SoDRule).GetProperty("Violations"));
        Assert.Null(typeof(SecurityMatrixVersion).GetProperty("SuggestedSoDRules"));
        Assert.Null(typeof(AccessReconciliationResult).GetProperty("AccessDeviations"));
    }

    [Fact]
    public void UnloadedRiskNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new AccessDeviation(), [nameof(AccessDeviation.AccessReconciliationRun), nameof(AccessDeviation.AssignedSysUser), nameof(AccessDeviation.Account), nameof(AccessDeviation.BusinessApplication), nameof(AccessDeviation.BusinessApplicationConnector), nameof(AccessDeviation.CertificationCampaign), nameof(AccessDeviation.CertificationItem), nameof(AccessDeviation.Person), nameof(AccessDeviation.PolicyExceptions), nameof(AccessDeviation.RemediationTasks), nameof(AccessDeviation.SoDViolations), nameof(AccessDeviation.TechnicalPermission), nameof(AccessDeviation.TechnicalPlatform), nameof(AccessDeviation.TechnicalRole)]),
            (new AccessPolicyException(), [nameof(AccessPolicyException.AccessDeviation), nameof(AccessPolicyException.ApprovedBySysUser), nameof(AccessPolicyException.CertificationCampaign), nameof(AccessPolicyException.CertificationItem)]),
            (new SoDRule(), [nameof(SoDRule.BusinessApplication), nameof(SoDRule.FirstTechnicalPermission), nameof(SoDRule.FirstTechnicalRole), nameof(SoDRule.SecondTechnicalPermission), nameof(SoDRule.SecondTechnicalRole), nameof(SoDRule.SuggestedBySecurityMatrixVersion), nameof(SoDRule.TechnicalPlatform)]),
            (new SoDViolation(), [nameof(SoDViolation.AccessDeviation), nameof(SoDViolation.Account), nameof(SoDViolation.BusinessApplication), nameof(SoDViolation.Person), nameof(SoDViolation.SoDRule), nameof(SoDViolation.TechnicalPlatform)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task ExecutionEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type EntityType, string Navigation, string[] ForeignKeys, string? Inverse)[]
        {
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.AccessDeviation), [nameof(AccessRemediationTask.AccessDeviationId)], nameof(AccessDeviation.RemediationTasks)),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.CertificationCampaign), [nameof(AccessRemediationTask.CertificationCampaignId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.CertificationItem), [nameof(AccessRemediationTask.CertificationItemId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.TechnicalPlatform), [nameof(AccessRemediationTask.TechnicalPlatformId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.BusinessApplication), [nameof(AccessRemediationTask.BusinessApplicationId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.Person), [nameof(AccessRemediationTask.PersonId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.Account), [nameof(AccessRemediationTask.AccountId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.ApplicationConnectorAccountRecipient), [nameof(AccessRemediationTask.ApplicationConnectorAccountRecipientId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.Connector), [nameof(AccessRemediationTask.ConnectorId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.AccountTechnicalConnection), [nameof(AccessRemediationTask.AccountTechnicalConnectionId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.TechnicalRole), [nameof(AccessRemediationTask.TechnicalRoleId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.TechnicalPermission), [nameof(AccessRemediationTask.TechnicalPermissionId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.ResponsibleSysUser), [nameof(AccessRemediationTask.ResponsibleSysUserId)], null),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.VerifierSysUser), [nameof(AccessRemediationTask.VerifierSysUserId)], null),
            (typeof(AccessRemediationApproval), nameof(AccessRemediationApproval.AccessRemediationTask), [nameof(AccessRemediationApproval.AccessRemediationTaskId)], nameof(AccessRemediationTask.Approvals)),
            (typeof(AccessRemediationApproval), nameof(AccessRemediationApproval.ApproverSysUser), [nameof(AccessRemediationApproval.ApproverSysUserId)], null),
            (typeof(AccessRemediationEvidence), nameof(AccessRemediationEvidence.AccessRemediationTask), [nameof(AccessRemediationEvidence.AccessRemediationTaskId)], nameof(AccessRemediationTask.Evidence)),
            (typeof(AutomatedRemediationRun), nameof(AutomatedRemediationRun.AccessRemediationTask), [nameof(AutomatedRemediationRun.AccessRemediationTaskId)], nameof(AccessRemediationTask.AutomatedRuns)),
            (typeof(AutomatedRemediationRun), nameof(AutomatedRemediationRun.Connector), [nameof(AutomatedRemediationRun.ConnectorId)], null),
            (typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.RequestedBySysUser), [nameof(ExecutionQueueItem.RequestedBySysUserId)], null),
            (typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.PredecessorExecutionQueueItem), [nameof(ExecutionQueueItem.PredecessorExecutionQueueItemId)], null),
            (typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.ParentExecutionQueueItem), [nameof(ExecutionQueueItem.ParentExecutionQueueItemId)], null),
            (typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.WaitingForExecutionQueueItem), [nameof(ExecutionQueueItem.WaitingForExecutionQueueItemId)], null),
            (typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.AccessChangeEntitySnapshot), [nameof(AccessChangeEntitySnapshot.ExecutionQueueItemId)], nameof(AccessChangeEntitySnapshot.ExecutionQueueItem)),
            (typeof(AccessChangeEntitySnapshot), nameof(AccessChangeEntitySnapshot.ExecutionQueueItem), [nameof(AccessChangeEntitySnapshot.ExecutionQueueItemId)], nameof(ExecutionQueueItem.AccessChangeEntitySnapshot)),
            (typeof(AccessChangeEntitySnapshot), nameof(AccessChangeEntitySnapshot.RebasedFromExecutionQueueItem), [nameof(AccessChangeEntitySnapshot.RebasedFromExecutionQueueItemId)], null),
            (typeof(ExecutionQueueItemLog), nameof(ExecutionQueueItemLog.ExecutionQueueItem), [nameof(ExecutionQueueItemLog.ExecutionQueueItemId)], nameof(ExecutionQueueItem.Logs)),
            (typeof(ExecutionQueueItemResource), nameof(ExecutionQueueItemResource.ExecutionQueueItem), [nameof(ExecutionQueueItemResource.ExecutionQueueItemId)], nameof(ExecutionQueueItem.Resources)),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.ExecutionQueueItem), [nameof(PlatformAccessChangeEvidence.ExecutionQueueItemId)], null),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.AccessRemediationTask), [nameof(PlatformAccessChangeEvidence.AccessRemediationTaskId)], null),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.Connector), [nameof(PlatformAccessChangeEvidence.ConnectorId)], null),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.Person), [nameof(PlatformAccessChangeEvidence.PersonId)], null),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.Account), [nameof(PlatformAccessChangeEvidence.AccountId)], null),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.TechnicalRole), [nameof(PlatformAccessChangeEvidence.TechnicalRoleId)], null),
            (typeof(PlatformAccessChangeEvidence), nameof(PlatformAccessChangeEvidence.TechnicalPermission), [nameof(PlatformAccessChangeEvidence.TechnicalPermissionId)], null),
            (typeof(ScheduledJobRun), nameof(ScheduledJobRun.ScheduledJob), [nameof(ScheduledJobRun.ScheduledJobId)], nameof(ScheduledJob.Runs)),
            (typeof(WorkerControlCommand), nameof(WorkerControlCommand.RequestedBySysUser), [nameof(WorkerControlCommand.RequestedBySysUserId)], null)
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.EntityType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKeys, navigation.ForeignKey.Properties.Select(property => property.Name).ToArray());
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(reference.Inverse, navigation.Inverse?.Name);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(AccessRemediationTask)] = [nameof(AccessRemediationTask.AccessDeviation), nameof(AccessRemediationTask.Account), nameof(AccessRemediationTask.AccountTechnicalConnection), nameof(AccessRemediationTask.ApplicationConnectorAccountRecipient), nameof(AccessRemediationTask.Approvals), nameof(AccessRemediationTask.AutomatedRuns), nameof(AccessRemediationTask.BusinessApplication), nameof(AccessRemediationTask.CertificationCampaign), nameof(AccessRemediationTask.CertificationItem), nameof(AccessRemediationTask.Connector), nameof(AccessRemediationTask.Evidence), nameof(AccessRemediationTask.Person), nameof(AccessRemediationTask.ResponsibleSysUser), nameof(AccessRemediationTask.TechnicalPermission), nameof(AccessRemediationTask.TechnicalPlatform), nameof(AccessRemediationTask.TechnicalRole), nameof(AccessRemediationTask.VerifierSysUser)],
            [typeof(AccessRemediationApproval)] = [nameof(AccessRemediationApproval.AccessRemediationTask), nameof(AccessRemediationApproval.ApproverSysUser)],
            [typeof(AccessRemediationEvidence)] = [nameof(AccessRemediationEvidence.AccessRemediationTask)],
            [typeof(AutomatedRemediationRun)] = [nameof(AutomatedRemediationRun.AccessRemediationTask), nameof(AutomatedRemediationRun.Connector)],
            [typeof(ExecutionQueueItem)] = [nameof(ExecutionQueueItem.AccessChangeEntitySnapshot), nameof(ExecutionQueueItem.Logs), nameof(ExecutionQueueItem.ParentExecutionQueueItem), nameof(ExecutionQueueItem.PredecessorExecutionQueueItem), nameof(ExecutionQueueItem.RequestedBySysUser), nameof(ExecutionQueueItem.Resources), nameof(ExecutionQueueItem.WaitingForExecutionQueueItem)],
            [typeof(AccessChangeEntitySnapshot)] = [nameof(AccessChangeEntitySnapshot.ExecutionQueueItem), nameof(AccessChangeEntitySnapshot.RebasedFromExecutionQueueItem)],
            [typeof(ExecutionQueueItemLog)] = [nameof(ExecutionQueueItemLog.ExecutionQueueItem)],
            [typeof(ExecutionQueueItemResource)] = [nameof(ExecutionQueueItemResource.ExecutionQueueItem)],
            [typeof(PlatformAccessChangeEvidence)] = [nameof(PlatformAccessChangeEvidence.AccessRemediationTask), nameof(PlatformAccessChangeEvidence.Account), nameof(PlatformAccessChangeEvidence.Connector), nameof(PlatformAccessChangeEvidence.ExecutionQueueItem), nameof(PlatformAccessChangeEvidence.Person), nameof(PlatformAccessChangeEvidence.TechnicalPermission), nameof(PlatformAccessChangeEvidence.TechnicalRole)],
            [typeof(ScheduledJob)] = [nameof(ScheduledJob.Runs)],
            [typeof(ScheduledJobRun)] = [nameof(ScheduledJobRun.ScheduledJob)],
            [typeof(WorkerControlCommand)] = [nameof(WorkerControlCommand.RequestedBySysUser)]
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(expected.Value.OrderBy(name => name), entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }

        Assert.Null(typeof(AccessRemediationTask).GetProperty("PlatformAccessChangeEvidences"));
        Assert.Null(typeof(CertificationCampaign).GetProperty("RemediationTasks"));
        Assert.Null(typeof(CertificationItem).GetProperty("RemediationTasks"));
        Assert.Null(typeof(ExecutionQueueItem).GetProperty("PlatformAccessChangeEvidences"));
        Assert.Null(typeof(ExecutionQueueItem).GetProperty("Successors"));
        Assert.Null(typeof(ExecutionQueueItem).GetProperty("ChildExecutionQueueItems"));
        Assert.Null(typeof(ExecutionQueueItem).GetProperty("WaitingExecutionQueueItems"));
        Assert.Null(typeof(AccessChangeEntitySnapshot).GetProperty("RebasedSnapshots"));
    }

    [Fact]
    public void UnloadedExecutionNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string[] NavigationNames)[]
        {
            (new AccessRemediationTask(), [nameof(AccessRemediationTask.AccessDeviation), nameof(AccessRemediationTask.Account), nameof(AccessRemediationTask.AccountTechnicalConnection), nameof(AccessRemediationTask.ApplicationConnectorAccountRecipient), nameof(AccessRemediationTask.Approvals), nameof(AccessRemediationTask.AutomatedRuns), nameof(AccessRemediationTask.BusinessApplication), nameof(AccessRemediationTask.CertificationCampaign), nameof(AccessRemediationTask.CertificationItem), nameof(AccessRemediationTask.Connector), nameof(AccessRemediationTask.Evidence), nameof(AccessRemediationTask.Person), nameof(AccessRemediationTask.ResponsibleSysUser), nameof(AccessRemediationTask.TechnicalPermission), nameof(AccessRemediationTask.TechnicalPlatform), nameof(AccessRemediationTask.TechnicalRole), nameof(AccessRemediationTask.VerifierSysUser)]),
            (new AccessRemediationApproval(), [nameof(AccessRemediationApproval.AccessRemediationTask), nameof(AccessRemediationApproval.ApproverSysUser)]),
            (new AccessRemediationEvidence(), [nameof(AccessRemediationEvidence.AccessRemediationTask)]),
            (new AutomatedRemediationRun(), [nameof(AutomatedRemediationRun.AccessRemediationTask), nameof(AutomatedRemediationRun.Connector)]),
            (new ExecutionQueueItem(), [nameof(ExecutionQueueItem.AccessChangeEntitySnapshot), nameof(ExecutionQueueItem.Logs), nameof(ExecutionQueueItem.ParentExecutionQueueItem), nameof(ExecutionQueueItem.PredecessorExecutionQueueItem), nameof(ExecutionQueueItem.RequestedBySysUser), nameof(ExecutionQueueItem.Resources), nameof(ExecutionQueueItem.WaitingForExecutionQueueItem)]),
            (new AccessChangeEntitySnapshot(), [nameof(AccessChangeEntitySnapshot.ExecutionQueueItem), nameof(AccessChangeEntitySnapshot.RebasedFromExecutionQueueItem)]),
            (new ExecutionQueueItemLog(), [nameof(ExecutionQueueItemLog.ExecutionQueueItem)]),
            (new ExecutionQueueItemResource(), [nameof(ExecutionQueueItemResource.ExecutionQueueItem)]),
            (new PlatformAccessChangeEvidence(), [nameof(PlatformAccessChangeEvidence.AccessRemediationTask), nameof(PlatformAccessChangeEvidence.Account), nameof(PlatformAccessChangeEvidence.Connector), nameof(PlatformAccessChangeEvidence.ExecutionQueueItem), nameof(PlatformAccessChangeEvidence.Person), nameof(PlatformAccessChangeEvidence.TechnicalPermission), nameof(PlatformAccessChangeEvidence.TechnicalRole)]),
            (new ScheduledJob(), [nameof(ScheduledJob.Runs)]),
            (new ScheduledJobRun(), [nameof(ScheduledJobRun.ScheduledJob)]),
            (new WorkerControlCommand(), [nameof(WorkerControlCommand.RequestedBySysUser)])
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            foreach (var navigationName in item.NavigationNames)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(navigationName);
                Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task OperationsEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        var references = new (Type EntityType, string Navigation, string ForeignKey)[]
        {
            (typeof(ReportRun), nameof(ReportRun.ReportDefinition), nameof(ReportRun.ReportDefinitionId)),
            (typeof(Notification), nameof(Notification.RecipientSysUser), nameof(Notification.RecipientSysUserId)),
            (typeof(Notification), nameof(Notification.ExecutionQueueItem), nameof(Notification.ExecutionQueueItemId))
        };

        foreach (var reference in references)
        {
            var navigation = db.Model.FindEntityType(reference.EntityType)!.FindNavigation(reference.Navigation);
            Assert.NotNull(navigation);
            Assert.Equal(reference.ForeignKey, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Null(navigation.Inverse);
        }

        var expectedNavigations = new Dictionary<Type, string[]>
        {
            [typeof(ReportDefinition)] = [],
            [typeof(ReportRun)] = [nameof(ReportRun.ReportDefinition)],
            [typeof(Notification)] = [nameof(Notification.RecipientSysUser), nameof(Notification.ExecutionQueueItem)],
            [typeof(AuditLog)] = [],
            [typeof(SystemParameter)] = []
        };

        foreach (var expected in expectedNavigations)
        {
            var entityType = db.Model.FindEntityType(expected.Key)!;
            Assert.Equal(expected.Value.OrderBy(name => name), entityType.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
            Assert.Empty(entityType.GetSkipNavigations());
        }

        Assert.Null(typeof(ReportDefinition).GetProperty("Runs"));
        Assert.Null(typeof(SysUser).GetProperty("Notifications"));
    }

    [Fact]
    public void UnloadedOperationsNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = new (object Entity, string NavigationName)[]
        {
            (new ReportRun(), nameof(ReportRun.ReportDefinition)),
            (new Notification(), nameof(Notification.RecipientSysUser))
        };

        foreach (var item in cases)
        {
            var json = JsonSerializer.Serialize(item.Entity, item.Entity.GetType(), options);
            var jsonName = JsonNamingPolicy.CamelCase.ConvertName(item.NavigationName);
            Assert.DoesNotContain($"\"{jsonName}\"", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SysSecurityEntitiesExposeOnlyTheApprovedEfNavigations()
    {
        await using var db = await CreateDatabaseAsync();

        AssertReferenceNavigation(
            db,
            typeof(SysUser),
            nameof(SysUser.Person),
            nameof(SysUser.PersonId),
            nameof(Person.SysUsers));
        AssertReferenceNavigation(
            db,
            typeof(SysUserRole),
            nameof(SysUserRole.SysUser),
            nameof(SysUserRole.SysUserId),
            nameof(SysUser.UserRoles));
        AssertReferenceNavigation(
            db,
            typeof(SysUserRole),
            nameof(SysUserRole.SysRole),
            nameof(SysUserRole.SysRoleId),
            nameof(SysRole.UserRoles));
        AssertReferenceNavigation(
            db,
            typeof(SysUserGroup),
            nameof(SysUserGroup.SysUser),
            nameof(SysUserGroup.SysUserId),
            nameof(SysUser.UserGroups));
        AssertReferenceNavigation(
            db,
            typeof(SysUserGroup),
            nameof(SysUserGroup.SysGroup),
            nameof(SysUserGroup.SysGroupId),
            nameof(SysGroup.UserGroups));
        AssertReferenceNavigation(
            db,
            typeof(SysGroupRole),
            nameof(SysGroupRole.SysGroup),
            nameof(SysGroupRole.SysGroupId),
            nameof(SysGroup.GroupRoles));
        AssertReferenceNavigation(
            db,
            typeof(SysGroupRole),
            nameof(SysGroupRole.SysRole),
            nameof(SysGroupRole.SysRoleId),
            nameof(SysRole.GroupRoles));

        AssertNavigationNames(db, typeof(SysUser), nameof(SysUser.Person), nameof(SysUser.UserGroups), nameof(SysUser.UserRoles));
        AssertNavigationNames(db, typeof(SysRole), nameof(SysRole.GroupRoles), nameof(SysRole.UserRoles));
        AssertNavigationNames(db, typeof(SysGroup), nameof(SysGroup.GroupRoles), nameof(SysGroup.UserGroups));
        AssertNavigationNames(db, typeof(SysUserRole), nameof(SysUserRole.SysRole), nameof(SysUserRole.SysUser));
        AssertNavigationNames(db, typeof(SysUserGroup), nameof(SysUserGroup.SysGroup), nameof(SysUserGroup.SysUser));
        AssertNavigationNames(db, typeof(SysGroupRole), nameof(SysGroupRole.SysGroup), nameof(SysGroupRole.SysRole));

        Assert.Empty(db.Model.FindEntityType(typeof(SysUser))!.GetSkipNavigations());
        Assert.Empty(db.Model.FindEntityType(typeof(SysRole))!.GetSkipNavigations());
        Assert.Empty(db.Model.FindEntityType(typeof(SysGroup))!.GetSkipNavigations());

        static void AssertReferenceNavigation(
            SataxisDbContext context,
            Type dependentType,
            string navigationName,
            string foreignKeyName,
            string? inverseNavigationName
        )
        {
            var navigation = context.Model.FindEntityType(dependentType)!.FindNavigation(navigationName);
            Assert.NotNull(navigation);
            Assert.Equal(foreignKeyName, Assert.Single(navigation.ForeignKey.Properties).Name);
            Assert.Equal(DeleteBehavior.NoAction, navigation.ForeignKey.DeleteBehavior);
            Assert.Equal(inverseNavigationName, navigation.Inverse?.Name);
        }

        static void AssertNavigationNames(
            SataxisDbContext context,
            Type entityType,
            params string[] expectedNames
        )
        {
            Assert.Equal(
                expectedNames.OrderBy(name => name),
                context.Model.FindEntityType(entityType)!.GetNavigations().Select(navigation => navigation.Name).OrderBy(name => name));
        }
    }

    [Fact]
    public async Task SysSecurityNavigationsExpandOnlyWhenExplicitlyRequested()
    {
        await using var db = await CreateDatabaseAsync();
        var company = new Company
        {
            Code = "SYS-NOV",
            Name = "Novasys",
            LegalName = "Novasys S.A."
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var person = new Person
        {
            EmployeeNumber = "SYS-1",
            FirstName = "Ana",
            LastName = "Seguridad",
            Email = "ana.seguridad@example.test",
            CompanyId = company.Id,
            EmploymentStatus = "Active"
        };
        db.Persons.Add(person);
        await db.SaveChangesAsync();

        var user = new SysUser
        {
            Username = "ana.seguridad",
            Email = "ana.seguridad@example.test",
            DisplayName = "Ana Seguridad",
            PersonId = person.Id,
            IsActive = true
        };
        var role = new SysRole
        {
            Code = "SYS_TEST",
            Name = "Rol de prueba",
            IsActive = true
        };
        db.AddRange(user, role);
        await db.SaveChangesAsync();

        db.SysUserRoles.Add(new SysUserRole
        {
            SysUserId = user.Id,
            SysRoleId = role.Id,
            IsSystemAssignment = false
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var ordinarySearch = await CreateService<SysUser>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Username", QueryFilterOperator.EQUAL, "ana.seguridad")),
            Fields = new[] { "Id", "Username" }
        });
        var ordinaryRecord = Assert.Single(ordinarySearch.Records);
        Assert.DoesNotContain("person", ordinaryRecord.Keys);
        Assert.DoesNotContain("userRoles", ordinaryRecord.Keys);

        var expandedUserSearch = await CreateService<SysUser>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Username", QueryFilterOperator.EQUAL, "ana.seguridad")),
            Fields = new[] { "Id", "Username", "Person.Id", "Person.FirstName" },
            Expand = new[] { "Person" }
        });
        var expandedUserRecord = Assert.Single(expandedUserSearch.Records);
        var expandedPerson = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            expandedUserRecord["person"]);
        Assert.Equal(person.PublicId, Assert.IsType<Guid>(expandedPerson["id"]));
        Assert.Equal("Ana", expandedPerson["firstName"]);

        var expandedRoleSearch = await CreateService<SysRole>(db).SearchAsync(new EntityGetManyDto
        {
            Filter = Group(Filter("Code", QueryFilterOperator.EQUAL, "SYS_TEST")),
            Fields = new[] { "Id", "Code", "UserRoles.IsSystemAssignment" },
            Expand = new[] { "UserRoles" }
        });
        var expandedRoleRecord = Assert.Single(expandedRoleSearch.Records);
        var userRoles = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(
            expandedRoleRecord["userRoles"]);
        Assert.False(Assert.IsType<bool>(Assert.Single(userRoles)["isSystemAssignment"]));
    }

    [Fact]
    public void UnloadedSysSecurityNavigationsDoNotAlterTheOrdinaryCrudJsonContract()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var userJson = JsonSerializer.Serialize(new SysUser(), options);
        var roleJson = JsonSerializer.Serialize(new SysRole(), options);
        var groupJson = JsonSerializer.Serialize(new SysGroup(), options);
        var userRoleJson = JsonSerializer.Serialize(new SysUserRole(), options);
        var userGroupJson = JsonSerializer.Serialize(new SysUserGroup(), options);
        var groupRoleJson = JsonSerializer.Serialize(new SysGroupRole(), options);

        Assert.DoesNotContain("\"person\"", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"userRoles\"", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"userGroups\"", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"userRoles\"", roleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"groupRoles\"", roleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"userGroups\"", groupJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"groupRoles\"", groupJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sysUser\"", userRoleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sysRole\"", userRoleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sysUser\"", userGroupJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sysGroup\"", userGroupJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sysGroup\"", groupRoleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sysRole\"", groupRoleJson, StringComparison.Ordinal);

        var deserialized = JsonSerializer.Deserialize<SysUserRole>(
            """{"sysUser":{"username":"No permitido"},"sysRole":{"name":"No permitido"}}""",
            options);
        Assert.NotNull(deserialized);
        Assert.Null(deserialized.SysUser);
        Assert.Null(deserialized.SysRole);
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task InvalidContractsReturnStableValidationCodes(
        EntityGetManyDto request,
        string expectedCode
    )
    {
        await using var db = await CreateDatabaseAsync();
        var exception = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            CreateService<Company>(db).SearchAsync(request));
        Assert.Equal(expectedCode, exception.Code);
        Assert.Equal(400, exception.StatusCode);
    }

    [Fact]
    public void QueryEnumsRejectNumericJsonValues()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var exception = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<QueryOrderDto>(
            """{"field":"Name","direction":1}""",
            options));
        Assert.Contains("debe ser un texto", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DynamicSingleRejectsRouteIdAndQueryMembersInTheBody()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EntityGetSingleDto>(
            """{"id":42}""",
            options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EntityGetSingleDto>(
            """{"filter":{"operator":"AND","filters":[],"groups":[]}}""",
            options));
    }

    [Theory]
    [InlineData("$.Filter.Filters[0].Operator", "FILTER_OPERATOR_INVALID", "filter.filters[0].operator")]
    [InlineData("$.Order[0].Direction", "ORDER_DIRECTION_INVALID", "order[0].direction")]
    [InlineData("$", "INVALID_JSON", null)]
    public void DynamicModelStateErrorsReturnStableCodes(
        string modelStateKey,
        string expectedCode,
        string? expectedField
    )
    {
        var httpContext = new DefaultHttpContext { TraceIdentifier = "dynamic-model-state-test" };
        var modelState = new ModelStateDictionary();
        modelState.AddModelError(modelStateKey, "Valor JSON inválido.");
        var actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor(),
            modelState);
        var executingContext = new ActionExecutingContext(
            actionContext,
            Array.Empty<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            new object());
        var filter = new DynamicEntityQueryModelStateFilterAttribute();

        filter.OnActionExecuting(executingContext);

        Assert.True(filter.Order < -2000);
        var result = Assert.IsType<ObjectResult>(executingContext.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        var json = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(expectedCode, json.GetProperty("errorCode").GetString());
        Assert.Equal(expectedField, json.GetProperty("field").GetString());
    }

    [Fact]
    public async Task SystemParameterDynamicResponsesNeverExposeStoredValues()
    {
        await using var db = await CreateDatabaseAsync();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = "Prueba.Secreto",
            Value = "valor-que-no-debe-salir",
            IsSensitive = true
        });
        await db.SaveChangesAsync();
        var payload = await CreateService<SystemParameter>(db).SearchAsync(new EntityGetManyDto
        {
            Fields = new[] { "Key", "Value", "IsSensitive" }
        });

        var record = Assert.Single(payload.Records);
        Assert.NotEqual("valor-que-no-debe-salir", record["value"]);
        Assert.Equal(true, record["isSensitive"]);
    }

    [Fact]
    public async Task CancellationReachesEfExecution()
    {
        await using var db = await CreateDatabaseAsync();
        db.Companies.Add(CreateCompany("CAN", "Cancelación"));
        await db.SaveChangesAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService<Company>(db).SearchAsync(new EntityGetManyDto(), cancellation.Token));
    }

    public static IEnumerable<object[]> InvalidRequests()
    {
        yield return new object[]
        {
            new EntityGetManyDto { Fields = Array.Empty<string>() },
            "FIELDS_EMPTY"
        };
        yield return new object[]
        {
            new EntityGetManyDto { Fields = new[] { "*", "DoesNotExist" } },
            "FIELD_NOT_FOUND"
        };
        yield return new object[]
        {
            new EntityGetManyDto { Expand = new[] { "Name" } },
            "EXPAND_PATH_IS_NOT_NAVIGATION"
        };
        yield return new object[]
        {
            new EntityGetManyDto { Expand = new[] { "*0" } },
            "EXPAND_DEPTH_EXCEEDED"
        };
        yield return new object[]
        {
            new EntityGetManyDto { Pagination = new QueryPaginationDto { Page = 1, Size = 201 } },
            "PAGINATION_SIZE_INVALID"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = Group(Filter("Name", QueryFilterOperator.GREATER, "A"))
            },
            "FILTER_OPERATOR_NOT_SUPPORTED"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = Group(Filter("Name", QueryFilterOperator.IN, Array.Empty<string>()))
            },
            "FILTER_ARRAY_EMPTY"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = Group(Filter("Name", QueryFilterOperator.BETWEEN, new[] { "A" }))
            },
            "FILTER_OPERATOR_NOT_SUPPORTED"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = new QueryFilterGroupDto()
            },
            "FILTER_TOO_COMPLEX"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Order = new[] { new QueryOrderDto { Field = "DoesNotExist" } }
            },
            "ORDER_FIELD_NOT_FOUND"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = Group(new QueryFilterParamDto
                {
                    Field = "Name",
                    Value = JsonSerializer.SerializeToElement("Alpha")
                })
            },
            "FILTER_OPERATOR_INVALID"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Order = new[] { new QueryOrderDto { Field = "Name" } }
            },
            "ORDER_DIRECTION_INVALID"
        };
        yield return new object[]
        {
            new EntityGetManyDto { Order = new QueryOrderDto[] { null! } },
            "ORDER_FIELD_NOT_FOUND"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = new QueryFilterGroupDto
                {
                    Filters = new QueryFilterParamDto[] { null! }
                }
            },
            "FILTER_FIELD_REQUIRED"
        };
        yield return new object[]
        {
            new EntityGetManyDto
            {
                Filter = new QueryFilterGroupDto
                {
                    Groups = new QueryFilterGroupDto[] { null! }
                }
            },
            "FILTER_TOO_COMPLEX"
        };
    }

    private static DynamicEntityQueryService<TEntity> CreateService<TEntity>(SataxisDbContext db)
        where TEntity : class
    {
        return new(db, new DynamicEntityQueryOptions(), Array.Empty<IDynamicEntityReadScope<TEntity>>());
    }

    private static CrudService<TEntity> CreateCrudService<TEntity>(SataxisDbContext db)
        where TEntity : BaseEntity
    {
        return new(db, new NullAuditWriter());
    }

    private static async Task AssertDynamicContractAsync<TEntity, TQueryDto>(SataxisDbContext db)
        where TEntity : class
    {
        DynamicEntitySearchResult result;
        try
        {
            result = await CreateService<TEntity>(db).SearchAsync<TQueryDto>(new EntityGetManyDto
            {
                Fields = new[] { "*" },
                Expand = new[] { "*1" }
            });
        }
        catch (DynamicEntityQueryException exception)
        {
            throw new InvalidOperationException($"Contrato dinámico {typeof(TEntity).Name}/{typeof(TQueryDto).Name}: {exception.Message}", exception);
        }
        Assert.Empty(result.Records);
    }

    private static async Task AssertSearchOnlyRootAsync<TEntity, TQueryDto>(SataxisDbContext db)
        where TEntity : class
    {
        Assert.False(typeof(PublicEntity).IsAssignableFrom(typeof(TEntity)));

        var service = CreateService<TEntity>(db);
        var search = await service.SearchAsync<TQueryDto>(new EntityGetManyDto
        {
            Fields = new[] { "*" },
            Expand = new[] { "*1" }
        });
        Assert.Empty(search.Records);

        var exception = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            service.GetByIdAsync<TQueryDto>("1", new EntityGetSingleDto()));
        Assert.Equal("ENTITY_KEY_NOT_SUPPORTED", exception.Code);
        Assert.Equal(StatusCodes.Status400BadRequest, exception.StatusCode);
    }

    private static Type? FindDynamicControllerBase(Type controllerType)
    {
        for (var current = controllerType; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (!current.IsGenericType) continue;
            var definition = current.GetGenericTypeDefinition();
            if (definition == typeof(DynamicSearchController<,>)
                || definition == typeof(DynamicEntityQueryController<,>)
                || definition == typeof(DynamicCrudController<,>)
                || definition == typeof(DynamicPublicDtoCrudController<,,,>)
                || definition == typeof(DynamicReadOnlyPublicDtoController<,,>))
            {
                return current;
            }
        }

        return null;
    }

    private static async Task<SataxisDbContext> CreateDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("dynamic-query-" + Guid.NewGuid().ToString("N"))
            .Options;
        var db = new SataxisDbContext(options, new TestCurrentSysUserService());
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private static async Task<SataxisDbContext> CreatePropertyPathDatabaseAsync()
    {
        var modelOptions = new DbContextOptionsBuilder<PropertyPathTestDbContext>()
            .UseInMemoryDatabase($"dynamic-path-model-{Guid.NewGuid():N}")
            .Options;
        await using var modelDb = new PropertyPathTestDbContext(modelOptions);
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"dynamic-path-data-{Guid.NewGuid():N}")
            .UseModel(modelDb.Model)
            .Options;
        var db = new SataxisDbContext(options, new TestCurrentSysUserService());
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private static Company CreateCompany(
        string code,
        string name,
        string? taxId = "20-00000000-0"
    )
    {
        return new()
        {
            Code = code,
            Name = name,
            LegalName = name,
            TaxId = taxId,
            Description = "Descripción"
        };
    }

    private static QueryFilterParamDto Filter(
        string field,
        QueryFilterOperator filterOperator,
        object? value
    )
    {
        return new()
        {
            Field = field,
            Operator = filterOperator,
            Value = JsonSerializer.SerializeToElement(value)
        };
    }

    private static QueryFilterGroupDto Group(params QueryFilterParamDto[] filters)
    {
        return new() { Filters = filters };
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public string Username => "dynamic-query-test";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "DynamicEntityQueryTests";
        public string CorrelationId => "dynamic-query-test";
        public string RequestPath => "/api/companies/search";
        public string HttpMethod => "POST";
    }

    private sealed class VisibleCompanyReadScope : IDynamicEntityReadScope<Company>
    {
        public IQueryable<Company> Apply(IQueryable<Company> query)
        {
            return query.Where(company => company.Code == "VISIBLE");
        }
    }

    private sealed class TechnicalRolePermissionSearchContract
    {
        public Guid TechnicalRoleId { get; init; }
        public Guid TechnicalPermissionId { get; init; }
    }

    private sealed class AccessChangeEntitySnapshotSearchContract
    {
        public string EntityType { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public bool IsDeleted { get; init; }
    }

    private sealed class PropertyPathTestDbContext(DbContextOptions<PropertyPathTestDbContext> options)
        : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PropertyPathRoot>()
                .HasOne(entity => entity.Reference)
                .WithMany()
                .HasForeignKey(entity => entity.ReferenceId);
            modelBuilder.Entity<PropertyPathRoot>()
                .HasMany(entity => entity.Children)
                .WithOne()
                .HasForeignKey(entity => entity.RootId);
        }
    }

    private sealed class PropertyPathRoot : SATAxis.Domain.Common.PublicEntity
    {
        public long ReferenceId { get; set; }
        public PropertyPathReference Reference { get; set; } = null!;
        public List<PropertyPathChild> Children { get; set; } = new();
    }

    private sealed class PropertyPathReference : SATAxis.Domain.Common.PublicEntity
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class PropertyPathChild : SATAxis.Domain.Common.PublicEntity
    {
        public long RootId { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}
