using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ResourcePermissionTests
{
    [Fact]
    public void ReportPoliciesRequireSourceAndKeepExportSeparate()
    {
        var read = ReportSourcePermissions.RequireFor("AUD_ACTIVITY", export: false);
        var export = ReportSourcePermissions.RequireFor("AUD_ACTIVITY", export: true);
        Assert.Contains(ReportCenterPermissions.Read, read);
        Assert.Contains(AuditLogPermissions.ReadDetails, read);
        Assert.DoesNotContain(ReportCenterPermissions.Export, read);
        Assert.Contains(AuditLogPermissions.Export, export);
        Assert.Contains(ReportCenterPermissions.Export, export);
        Assert.Throws<UnauthorizedAccessException>(() => ReportSourcePermissions.RequireFor("CUSTOM_REPORT", export: true));
        Assert.Equal("CERT_CAMPAIGN_RESULTS", ReportSourcePermissions.ResolveCode("CUSTOM_REPORT", "CERTIFICATION_EXECUTIVE_SUMMARY"));
    }

    [Fact]
    public void CatalogUsesCanonicalKeysAndOnlyOffersImplementedActions()
    {
        Assert.Equal(ResourcePermissionCatalog.All.Count,
            ResourcePermissionCatalog.All.Select(action => action.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(ResourcePermissionCatalog.All, action => action.Key == "Company.Create");
        Assert.Contains(ResourcePermissionCatalog.All, action => action.Key == "Person.AssignAgileRoleInChapter");
        Assert.DoesNotContain(ResourcePermissionCatalog.All, action => action.Key == "AgileChapter.AssignIdentity");
        Assert.Equal(318, ResourcePermissionCatalog.Assignable.Count);
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == OrganizationUnitPermissions.Move);
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == LaborRolePermissions.ChangeTechnicalComposition);
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == PersonPermissions.ManageAccessExclusions);
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == "Person.AssignAgileRoleInSquad");
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == BusinessApplicationPermissions.UpdateConnectors);
        Assert.DoesNotContain(ConnectorPermissions.ExecuteRead, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.ReadOnlyUser));
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == OrganizationUnitTypePermissions.Read);
        Assert.Contains(ResourcePermissionCatalog.Assignable, permission => permission.Key == CostCenterPermissions.UpdateMembership);
        Assert.DoesNotContain(ResourcePermissionCatalog.Assignable, permission => permission.Key == "Company.Create");
        Assert.DoesNotContain(ResourcePermissionCatalog.Assignable, permission => UnavailableModelResources.ContainsPermission(permission.Key));
        Assert.DoesNotContain(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator),
            UnavailableModelResources.ContainsPermission);
        Assert.False(ResourcePermissionCatalog.IsValidSelection([PositionPermissions.Read, PositionPermissions.Read]));
        Assert.True(ResourcePermissionCatalog.IsValidSelection(["Person.AssignAgileRoleInChapter"]));
    }

    [Theory]
    [InlineData("SecurityAdministration.ManagePrivilegedAccess")]
    [InlineData("CertificationEvidencePackage.Read")]
    [InlineData("CertificationEvidencePackage.Generate")]
    [InlineData("NotificationAdministration.Read")]
    [InlineData("Position.SynchronizeAccess")]
    [InlineData("TechnicalRole.SynchronizeAccess")]
    [InlineData("Configuration.ReadRawParameters")]
    [InlineData("CertificationCampaignRun.RunDirect")]
    public void RetiredPermissionsAreNoLongerAssignable(string key)
    {
        Assert.True(ResourcePermissionCatalog.IsUnavailablePermission(key));
        Assert.False(ResourcePermissionCatalog.IsAssignable(key));
        Assert.DoesNotContain(key, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator));
        Assert.DoesNotContain(key, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.Auditor));
    }

    [Fact]
    public void InitialConnectorOperatorReceivesOnlyItsOperationalActionsInAdditionToCatalogReads()
    {
        var assigned = ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.ConnectorOperator);
        var operational = assigned.Except(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.ReadOnlyUser), StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        Assert.True(operational.SetEquals([ConnectorPermissions.TestConnection, ConnectorPermissions.PreviewData,
            ConnectorPermissions.ExecuteRead, ConnectorPermissions.ReadExecutionDetails, AccessReconciliationPermissions.Run]));
        Assert.Contains(ConnectorPermissions.Read, assigned);
        Assert.Contains(TechnicalConnectionPermissions.Read, assigned);
        Assert.DoesNotContain(ConnectorPermissions.ReadRawSnapshots, assigned);
        Assert.DoesNotContain(TechnicalConnectionPermissions.RotateCredentials, assigned);
        Assert.Contains(TechnicalConnectionPermissions.RotateCredentials, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.IamAdministrator));
        Assert.DoesNotContain(ConfigurationPermissions.ManageGovernance, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.IamAdministrator));
        Assert.Contains(ConfigurationPermissions.ManageGovernance, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator));
        Assert.DoesNotContain(AccessDeviationPermissions.Grant, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.ReadOnlyUser));
        Assert.Contains(AccessDeviationPermissions.Grant, ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.Remediator));
        Assert.Empty(ResourcePermissionCatalog.InitialPermissions("ROL_LOCAL"));
    }

    [Fact]
    public void TaskPermissionsSeparateDispatchRetryAndWithdrawal()
    {
        var menuOnly = new SysRole { Code = SysRoleCodes.SuperAdministrator,
            SysMenuPermissionsJson = """{"version":3,"permissions":[{"menuKey":"access-change-tasks","view":true,"dispatch":true},{"menuKey":"access-change-approve","decide":true}]}""" };
        Assert.False(NotificationAccessPolicy.CanView([menuOnly], SysMenuPermissionsDocument.ChangeTasks));
        var taskReader = new SysRole { Code = "LECTOR_TAREAS", TaskPermissionKeys = [ChangeTaskPermissions.Read] };
        var dispatcher = new SysRole { Code = "DESPACHO_TAREAS", TaskPermissionKeys = [ChangeTaskPermissions.Dispatch] };
        Assert.False(ChangeTaskAuthorization.CanOperate([dispatcher], ChangeTaskAction.Dispatch));
        Assert.True(ChangeTaskAuthorization.CanOperate([taskReader, dispatcher], ChangeTaskAction.Dispatch));
        Assert.False(ChangeTaskAuthorization.CanOperate([taskReader, dispatcher], ChangeTaskAction.RetryDispatch));
        Assert.False(ChangeTaskAuthorization.CanOperate([taskReader, dispatcher], ChangeTaskAction.Withdraw));
        Assert.False(ResourcePermissionCatalog.IsAssignable("Approval.DecideAccess"));
        Assert.False(ResourcePermissionCatalog.IsAssignable("Approval.DecideModel"));
    }

    [Fact]
    public async Task ReportsAuthorizeEachPublishedRouteByPermissionWithoutBuiltInRoles()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(ReportsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        var routes = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerName is "Reports" or "ReportViews" or "ReportRuns")
            .ToArray();
        Assert.Contains(routes, endpoint => endpoint.RoutePattern.RawText == "api/reports/{id}/delete");
        foreach (var endpoint in routes)
        {
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var route = endpoint.RoutePattern.RawText!;
            var read = route.StartsWith("api/reports/runs", StringComparison.Ordinal) || route.StartsWith("api/reportruns", StringComparison.Ordinal)
                ? ReportRunPermissions.Read
                : route is "api/reports" or "api/reports/search" || route.StartsWith("api/reports/{id}", StringComparison.Ordinal)
                    ? ReportDefinitionPermissions.Read
                    : ReportCenterPermissions.Read;
            var requirements = endpoint.Metadata.OfType<ResourcePermissionAttribute>()
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>().ToArray();
            Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([read]));
        }
    }

    [Fact]
    public async Task EveryPublishedMvcRouteDeclaresItsAuthorizationOrHasAnExplicitContract()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(ReportsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        // These actions authorize the requested entity, return personal data, or expose minimal shared settings.
        string[] checkedInTheActionOrService =
        [
            "GET api/agile/{kind:regex(^(tribes|squads|chapters|guilds)$)}",
            "POST api/agile/{kind:regex(^(tribes|squads|chapters|guilds)$)}",
            "GET api/agile/{kind:regex(^(tribes|squads|chapters|guilds)$)}/{id}",
            "DELETE api/agile/{kind:regex(^(tribes|squads|chapters|guilds)$)}/{id}",
            "GET api/enterpriselookups/{kind}", "POST api/enterpriselookups/{kind}/byids",
            "POST api/governedoperations/{entityType}/states", "GET api/governedoperations/{entityType}/{entityId}",
            "POST api/modelapprovalpreview", "GET api/modelchangesubmissions/{key}",
            "GET api/resource-operation-policies/reason-mode", "GET api/resource-operation-policies/{entityType}",
            "GET api/auth/me", "GET api/accountpolicies", "GET api/personfunctionpolicies", "GET api/systemTimeZone"
        ];
        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        var unclassified = endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && endpoint.Metadata.GetMetadata<AccessTaskReadPermissionAttribute>() is null
                && endpoint.Metadata.GetMetadata<PersonalNotificationAccessAttribute>() is null
                && endpoint.Metadata.GetMetadata<PersonalQueryCancellationAccessAttribute>() is null
                && !endpoint.Metadata.OfType<IAuthorizeData>().Any(item => !string.IsNullOrWhiteSpace(item.Roles))
                && !endpoint.Metadata.OfType<ResourcePermissionAttribute>().Any())
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(verb => $"{verb} {endpoint.RoutePattern.RawText}"))
            .Except(checkedInTheActionOrService, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(unclassified.Length == 0, $"Rutas MVC sin contrato de autorización explícito: {string.Join(", ", unclassified)}");

        var fixedRoles = endpoints
            .Where(endpoint => endpoint.Metadata.OfType<IAuthorizeData>().Any(item => !string.IsNullOrWhiteSpace(item.Roles)))
            .Select(endpoint => endpoint.RoutePattern.RawText).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.True(fixedRoles.Length == 0, $"Rutas MVC con un rol fijo: {string.Join(", ", fixedRoles)}");
    }

    [Fact]
    public async Task RelatedDetailsUseTheReadGrantOfTheirDestination()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(CertificationCampaignOperationsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        (string Controller, string Method, string Permission)[] cases =
        [
            ("CertificationCampaignOperations", nameof(CertificationCampaignOperationsController.RunFindings), CertificationCampaignRunPermissions.Read),
            ("AccessDeviations", nameof(AccessDeviationsController.Get), AccessDeviationPermissions.Read),
            ("RecipientRetentionReviewResults", nameof(RecipientRetentionReviewResultsController.Get), WorkerPermissions.Read)
        ];
        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        foreach (var (controller, method, permission) in cases)
        {
            var endpoint = Assert.Single(endpoints.Where(item => item.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
                && action.ControllerName == controller && action.MethodInfo.Name == method));
            Assert.Contains(endpoint.Metadata.OfType<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
                .OfType<ResourcePermissionRequirement>(), requirement => requirement.AnyOf.SequenceEqual([permission]));
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
        }
    }

    [Fact]
    public async Task RelatedTechnicalSearchesUseOnlyTheirCanonicalReadPermissions()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(ConnectorsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        (string Route, string[] Permissions)[] cases =
        [
            ("api/technicalconnectionparameters/search", [TechnicalConnectionPermissions.Read]),
            ("api/connectoroperationconfigurations/search", [ConnectorPermissions.Read]),
            ("api/accounttechnicalroleassignmentsources/search",
                [AccountPermissions.Read, PersonPermissions.Read, TechnicalRolePermissions.Read, AccessOperationPermissions.ReadEvidence]),
            ("api/accounttechnicalpermissionassignmentsources/search",
                [AccountPermissions.Read, PersonPermissions.Read, TechnicalPermissionPermissions.Read,
                    TechnicalRolePermissions.Read, AccessOperationPermissions.ReadEvidence])
        ];

        foreach (var (route, permissions) in cases)
        {
            var endpoint = Assert.Single(endpoints.Where(endpoint => endpoint.RoutePattern.RawText == route));
            Assert.Equal(["POST"], endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods);
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var requiredPermissions = endpoint.Metadata.OfType<ResourcePermissionAttribute>()
                .SelectMany(attribute => attribute.GetRequirements())
                .OfType<ResourcePermissionRequirement>()
                .Select(requirement => Assert.Single(requirement.AnyOf));
            Assert.Equal(permissions.Order(StringComparer.Ordinal), requiredPermissions.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task TechnicalResourceCatalogUsesBothReadGrantsAndPublishesOnlyQueries()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(TechnicalAccessResourcesController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();
        var routes = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerName == "TechnicalAccessResources")
            .ToArray();
        Assert.Equal(new[] { "GET api/technicalaccessresources", "GET api/technicalaccessresources/{id}",
                "POST api/technicalaccessresources/search", "POST api/technicalaccessresources/{id}" },
            routes.Select(endpoint => $"{Assert.Single(endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods)} {endpoint.RoutePattern.RawText}")
                .Order(StringComparer.Ordinal));
        foreach (var endpoint in routes)
        {
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var required = endpoint.Metadata.OfType<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
                .OfType<ResourcePermissionRequirement>().Select(requirement => Assert.Single(requirement.AnyOf));
            Assert.Equal(new[] { TechnicalPermissionPermissions.Read, TechnicalRolePermissions.Read }, required.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task SapDiscoveryAndAgileAuxiliaryRoutesUseNamedPermissions()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(AgileGovernanceController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        string[] sapHr = [ConnectorPermissions.Read, ConnectorPermissions.ReadExecutionDetails];
        string[] discovery = [AccountPermissions.Read, AccountPermissions.ReadDiscovery, ConnectorPermissions.Read, PersonPermissions.Read];
        string[] agileLookups = [AgileRolePermissions.Read, AgileTribePermissions.Read, AgileSquadPermissions.Read,
            AgileChapterPermissions.Read, AgileGuildPermissions.Read];
        (string Verb, string Route, string[] Grants)[] cases =
        [
            ("GET", "api/saphrbulkload/template", sapHr), ("GET", "api/saphr/template", sapHr),
            ("GET", "api/saphrbulkload/runs", sapHr), ("GET", "api/saphr/runs", sapHr),
            ("POST", "api/saphrbulkload/import", sapHr), ("POST", "api/saphr/import", sapHr),
            ("POST", "api/saprolewriteattempts/search", [AccessOperationPermissions.ReadEvidence]),
            ("POST", "api/saprolewriteattempts/{id}", [AccessOperationPermissions.ReadEvidence]),
            ("POST", "api/detectedaccounts/search", [AccountPermissions.Read, .. sapHr]),
            ("POST", "api/detectedidentities/search", [PersonPermissions.Read, .. sapHr]),
            ("POST", "api/detectedtechnicalaccesses/search", [AccessReconciliationPermissions.Read]),
            ("POST", "api/accountdiscoveryexecutions/search", discovery),
            ("POST", "api/accountdiscoveryexecutions/{id}", discovery),
            ("POST", "api/accountdiscoveryobservations/search", discovery),
            ("POST", "api/accountdiscoveryobservations/{id}", discovery),
            ("GET", "api/agile/lookups", agileLookups),
            ("GET", "api/agile/certificationview", [.. agileLookups, CertificationCampaignPermissions.Read,
                PersonPermissions.Read, OrganizationUnitPermissions.Read, PositionPermissions.Read]),
            ("GET", "api/agile/catalog", [.. agileLookups, PersonPermissions.Read, OrganizationUnitPermissions.Read,
                OrganizationUnitTypePermissions.Read, PositionPermissions.Read, CostCenterPermissions.Read, LaborRolePermissions.Read,
                TechnicalPlatformPermissions.Read, BusinessApplicationPermissions.Read, TechnicalRolePermissions.Read,
                TechnicalPermissionPermissions.Read, ConnectorPermissions.Read]),
            ("POST", "api/agile/personroleassignments/{id}/impact",
                [AgileRolePermissions.Read, PersonPermissions.Read, PersonPermissions.SynchronizeAccess])
        ];
        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "operador")], "prueba"));

        foreach (var (verb, route, grants) in cases)
        {
            var endpoint = Assert.Single(endpoints.Where(item => item.RoutePattern.RawText?.TrimStart('/') == route
                && item.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(verb) == true));
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var requirements = endpoint.Metadata.OfType<ResourcePermissionAttribute>()
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>().ToArray();
            Assert.Equal(grants.Order(StringComparer.Ordinal), requirements.Select(r => Assert.Single(r.AnyOf)).Order(StringComparer.Ordinal));

            var allowed = new AuthorizationHandlerContext(requirements, principal, null);
            await new ResourcePermissionHandler(new FixedGrants(grants)).HandleAsync(allowed);
            Assert.True(allowed.HasSucceeded, $"Los permisos propios deben habilitar {verb} {route}.");
            foreach (var revoked in grants)
            {
                var denied = new AuthorizationHandlerContext(requirements, principal, null);
                await new ResourcePermissionHandler(new FixedGrants(grants.Where(grant => grant != revoked).ToArray())).HandleAsync(denied);
                Assert.False(denied.HasSucceeded, $"{verb} {route} exige {revoked}.");
            }
        }
    }

    [Fact]
    public async Task ManualReconciliationAndStubRoutesAreRetiredAndConfigurationReadsParameterMetadata()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(PositionsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        Assert.DoesNotContain(endpoints, endpoint => endpoint.RoutePattern.RawText is
            "api/accesschangetasks/position/{positionId}/prepare" or "api/accesschangetasks/role/{technicalRoleId}/prepare"
            or "api/certificationprocess/run");
        var parameters = Assert.Single(endpoints.Where(endpoint => endpoint.RoutePattern.RawText == "api/systemparameters/search"));
        var requirements = parameters.Metadata.OfType<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
            .OfType<ResourcePermissionRequirement>();
        Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([ConfigurationPermissions.Read]));
    }

    [Theory]
    [InlineData(AccessReconciliationPermissions.Run)]
    [InlineData(CertificationCampaignRunPermissions.GrantExceptions)]
    [InlineData(ConnectorPermissions.ReadRawSnapshots)]
    [InlineData(DashboardPermissions.ReadAdvanced)]
    [InlineData(AccessPolicyExceptionPermissions.ExtendValidity)]
    [InlineData("ReportDefinition.Create")]
    public void HiddenOptionsRemainValidForExistingGrants(string key)
    {
        Assert.True(ResourcePermissionCatalog.IsAssignable(key));
        Assert.DoesNotContain(ResourcePermissionCatalog.RoleEditorOptions, option => option.Key == key);
    }

    [Fact]
    public async Task AnApprovedLegacyReconciliationKeepsItsAuthorityAfterRetirement()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var approved = JsonSerializer.Serialize(new
        {
            requiredApprovalCount = 1,
            requiredResourcePermissionKeys = new[] { "Position.SynchronizeAccess" }
        });
        var unapproved = JsonSerializer.Serialize(new
        {
            requiredApprovalCount = 0,
            requiredResourcePermissionKeys = new[] { "Position.SynchronizeAccess" }
        });
        await ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, approved, null, default);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, unapproved, null, default));
    }

    [Fact]
    public async Task EveryPublishedPositionRouteHasTheResourcePermissionMetadata()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(PositionsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerName
                is "Positions" or "PositionLaborRoles"
                || endpoint.RoutePattern.RawText == "api/organizationtree/positions").ToArray();
        Assert.NotEmpty(endpoints);
        foreach (var endpoint in endpoints)
        {
            var requirements = endpoint.Metadata.OfType<ResourcePermissionAttribute>().SelectMany(x => x.GetRequirements())
                .OfType<ResourcePermissionRequirement>().ToArray();
            Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([PositionPermissions.Read]));
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var route = endpoint.RoutePattern.RawText;
            if (route?.EndsWith("/delete", StringComparison.Ordinal) == true)
                Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([
                    route.StartsWith("api/positions/", StringComparison.Ordinal)
                        ? PositionPermissions.Delete : PositionPermissions.RemoveLaborRole]));
        }
        Assert.Contains(endpoints, endpoint => endpoint.RoutePattern.RawText == "api/positions/search");
        Assert.Contains(endpoints, endpoint => endpoint.RoutePattern.RawText == "api/positions/{id}/delete");
        Assert.Contains(endpoints, endpoint => endpoint.RoutePattern.RawText == "api/positionlaborroles/{id}/delete");
        Assert.Contains(endpoints, endpoint => endpoint.RoutePattern.RawText == "api/organizationtree/positions");
    }

    [Fact]
    public async Task OrganizationTreeUsesNamedReadPermissionsForTechnicalCatalogsAndAgileAssignments()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(OrganizationTreeCatalogController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();
        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        (string Route, string Read)[] cases =
        [
            ("api/organizationtree/technicalroles", TechnicalRolePermissions.Read),
            ("api/organizationtree/technicalpermissions", TechnicalPermissionPermissions.Read),
            ("api/organizationtree/agileassignments", PersonPermissions.Read)
        ];
        foreach (var (route, read) in cases)
        {
            var endpoint = Assert.Single(endpoints.Where(endpoint => endpoint.RoutePattern.RawText == route));
            Assert.DoesNotContain(endpoint.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var permissions = endpoint.Metadata.OfType<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
                .OfType<ResourcePermissionRequirement>().Select(requirement => Assert.Single(requirement.AnyOf));
            Assert.Equal(new[] { OrganizationUnitPermissions.Read, read }.Order(StringComparer.Ordinal),
                permissions.Order(StringComparer.Ordinal));
        }
    }

    [Theory]
    [InlineData("OrganizationUnitTypes", "OrganizationUnitType", "api/organizationunittypes")]
    [InlineData("BusinessProcesses", "BusinessProcess", "api/businessprocesses")]
    [InlineData("CostCenters", "CostCenter", "api/costcenters")]
    public async Task CatalogRoutesSeparateConsultingFromEachMutationIncludingAliases(string controller, string resource, string prefix)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(OrganizationUnitTypesController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();

        var routes = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerName
                == controller).ToArray();
        string Key(string action) => ResourcePermissionCatalog.Key(resource, action);
        string[] save = [Key("UpdateAttributes"), Key("Activate"), Key("Deactivate"), Key("Create")];
        Assert.Contains(routes, route => route.RoutePattern.RawText == prefix + "/{id}/delete");
        Assert.Contains(routes, route => route.RoutePattern.RawText == prefix + "/{id}/update");
        Assert.Contains(routes, route => route.RoutePattern.RawText == prefix + "/search");
        foreach (var route in routes)
        {
            Assert.DoesNotContain(route.Metadata.OfType<IAuthorizeData>(), authorization => !string.IsNullOrEmpty(authorization.Roles));
            var expected = route.Metadata.GetMetadata<ControllerActionDescriptor>()!.ActionName switch
            {
                "Create" => [Key("Create")],
                "Replace" or "Patch" or "ReplaceViaPost" => save,
                "Delete" or "DeleteViaPost" => [Key("Delete")],
                _ => Array.Empty<string>()
            };
            var permissions = route.Metadata.OfType<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
                .OfType<ResourcePermissionRequirement>().ToList();
            var read = Assert.Single(permissions, permission => permission.AnyOf.SequenceEqual([Key("Read")]));
            permissions.Remove(read);
            Assert.Equal(expected, permissions.SelectMany(permission => permission.AnyOf).ToArray());
        }
    }

    [Fact]
    public async Task FormalOrganizationAuthorizesTheSpecificActionAtEachEntry()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(PersonsController).Assembly);
        await using var application = builder.Build();
        application.MapControllers().ApplyResourcePermissions();
        var endpoints = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        (string Route, string Read, string Action)[] cases =
        [
            ("api/organizationtree/admin/nodes", OrganizationUnitPermissions.Read, OrganizationUnitPermissions.Create),
            ("api/laborroles/{id}/delete", LaborRolePermissions.Read, LaborRolePermissions.Delete),
            ("api/persons/{id}/delete", PersonPermissions.Read, PersonPermissions.Delete),
            ("api/personorganizationalassignments/{id}/move", PersonPermissions.Read, PersonPermissions.MoveOrganizationalPosition),
            ("api/personorganizationalassignments/{id}/close", PersonPermissions.Read, PersonPermissions.RemoveOrganizationalAssignment),
            ("api/personadditionallaborroleassignments/{id}/delete", PersonPermissions.Read, PersonPermissions.RemoveAdditionalLaborRole),
            ("api/agile/roles/{id}/model", AgileRolePermissions.Read, AgileRolePermissions.Delete),
            ("api/accounts/{id}/linkperson", AccountPermissions.Read, AccountPermissions.UpdateOwnership),
            ("api/applications/{id}/connectors", BusinessApplicationPermissions.Read, BusinessApplicationPermissions.UpdateConnectors),
            ("api/connectors/{id}/test", ConnectorPermissions.Read, ConnectorPermissions.TestConnection),
            ("api/connectorruns/{runId}/snapshot", ConnectorPermissions.Read, ConnectorPermissions.ReadRawSnapshots),
            ("api/connectorrawsnapshots/search", ConnectorPermissions.Read, ConnectorPermissions.ReadRawSnapshots),
            ("api/accountdiscoveries/runs/{runId}/table", AccountPermissions.Read, AccountPermissions.ReadDiscovery),
            ("api/accountdiscoveries/previews/{jobId}", AccountPermissions.Read, AccountPermissions.PreviewDiscovery),
            ("api/accountdiscoveries/observations/{observationId}/resolutions", AccountPermissions.Read, AccountPermissions.ResolveDiscoveryOwnership),
            ("api/accountpolicies/preview", AccountPermissions.Read, AccountPermissions.EvaluateNamePolicy),
            ("api/technicalconnections/{id}/credentials", TechnicalConnectionPermissions.Read, TechnicalConnectionPermissions.RotateCredentials)
        ];
        foreach (var (route, read, action) in cases)
        {
            Assert.Contains(endpoints, endpoint => endpoint.RoutePattern.RawText == route);
            Assert.Contains(endpoints.Where(endpoint => endpoint.RoutePattern.RawText == route), endpoint =>
            {
                var requirements = endpoint.Metadata.OfType<ResourcePermissionAttribute>()
                    .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>().ToArray();
                return requirements.Any(requirement => requirement.AnyOf.SequenceEqual([read]))
                    && requirements.Any(requirement => requirement.AnyOf.SequenceEqual([action]))
                    && !endpoint.Metadata.OfType<IAuthorizeData>().Any(authorization => !string.IsNullOrEmpty(authorization.Roles));
            });
        }
    }

    [Fact]
    public async Task ScopedOperationPoliciesExposeOnlyTheActionsTheRequesterCanPerform()
    {
        var source = DispatchProxy.Create<IAccessChangeTaskApplicationService, PolicySettingsSource>();
        var updater = new ResourceOperationPoliciesController(new FixedGrants(
            [OrganizationUnitTypePermissions.Read, OrganizationUnitTypePermissions.UpdateAttributes]), source);
        var allowed = Assert.IsType<OkObjectResult>(await updater.Get(nameof(OrganizationUnitType), default));
        var body = JsonSerializer.SerializeToElement(allowed.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var policy = Assert.Single(body.GetProperty("actionPolicies").EnumerateArray());
        Assert.Equal(ExecutionOperationTypes.UpdateAttributes, policy.GetProperty("operationType").GetString());
        Assert.False(policy.TryGetProperty("policyId", out _));
        Assert.False(body.TryGetProperty("currentSysUser", out _));

        var denied = new ResourceOperationPoliciesController(new FixedGrants([OrganizationUnitTypePermissions.UpdateAttributes]), source);
        Assert.IsType<ForbidResult>(await denied.Get(nameof(OrganizationUnitType), default));

        var scheduler = new ResourceOperationPoliciesController(new FixedGrants(
            [PersonPermissions.Read, PersonPermissions.CancelOrganizationalSchedule]), source);
        var cancellation = Assert.IsType<OkObjectResult>(await scheduler.Get(nameof(PersonOrganizationalAssignment), default));
        var cancellationBody = JsonSerializer.SerializeToElement(cancellation.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var cancellationPolicy = Assert.Single(cancellationBody.GetProperty("actionPolicies").EnumerateArray());
        Assert.Equal(nameof(PersonOrganizationalAssignment), cancellationPolicy.GetProperty("entityType").GetString());
        Assert.Equal(ExecutionOperationTypes.Delete, cancellationPolicy.GetProperty("operationType").GetString());
    }

    [Fact]
    public async Task LegacyTreeLookupSuppressesUnownedCatalogsWhileKeepingTheResponseShape()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.AddRange(new OrganizationUnitType { Name = "Unidad", Code = "U" },
            new Position { Name = "Puesto", Code = "P" });
        await db.SaveChangesAsync();

        var service = new OrganizationTreeApplicationService(db, null!, new FixedGrants([OrganizationUnitTypePermissions.Read]));
        var body = JsonSerializer.SerializeToElement((await service.LookupsAsync()).Value);
        Assert.Single(body.GetProperty("unitTypes").EnumerateArray());
        Assert.Empty(body.GetProperty("positions").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, body.GetProperty("units").ValueKind);
    }

    [Fact]
    public async Task CostCenterMembershipRequiresItsOwnGrantBeforeValidatingDestinations()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var center = new CostCenter { PublicId = Guid.NewGuid(), Name = "Centro", Code = "CENTRO", Status = "Active", RowVersion = new byte[8] };
        db.Add(center);
        await db.SaveChangesAsync();
        var permissions = new FixedGrants([CostCenterPermissions.Read, CostCenterPermissions.Create, CostCenterPermissions.UpdateAttributes]);
        var service = new CostCenterApplicationService(db, null!, null!, null!, permissions: permissions);
        var missingDestination = Guid.NewGuid();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateAsync(
            new SaveCostCenterRequest("OTRO", "Otro", null, "Active", [missingDestination])));
        var update = new PutCostCenterRequest
        {
            Code = center.Code, Name = center.Name, Status = center.Status, RowVersion = center.RowVersion,
            PersonIds = [missingDestination]
        };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.UpdateAsync(center.PublicId, update,
            new UpdateIntent(["personIds"], ["personIds"])));
        Assert.Equal(1, await db.CostCenters.CountAsync());
    }

    [Fact]
    public async Task AuthorizationHandlerUsesResourceGrantsWithSameAuthenticatedPrincipal()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, SysRoleCodes.SuperAdministrator)], "prueba"));
        var read = new ResourcePermissionRequirement([PositionPermissions.Read]);
        var write = new ResourcePermissionRequirement([PositionPermissions.UpdateAttributes, PositionPermissions.Activate]);
        var denied = new AuthorizationHandlerContext([read, write], principal, null);
        await new ResourcePermissionHandler(new FixedGrants([PositionPermissions.Read])).HandleAsync(denied);
        Assert.False(denied.HasSucceeded);
        Assert.Same(write, Assert.Single(denied.PendingRequirements));

        var allowed = new AuthorizationHandlerContext([read, write], principal, null);
        await new ResourcePermissionHandler(new FixedGrants([PositionPermissions.Read, PositionPermissions.UpdateAttributes]))
            .HandleAsync(allowed);
        Assert.True(allowed.HasSucceeded);
    }

    [Fact]
    public async Task AQueuedSecurityChangeStillChecksItsSpecificGrantAfterTheGeneralGrantIsRetired()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new SysUser { Username = "solicitante", IsActive = true };
        var role = new SysRole { Code = "GESTOR", Name = "Gestor", IsActive = true };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        var create = new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = SysRolePermissions.Create };
        db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }, create,
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = SysRolePermissions.Read });
        await db.SaveChangesAsync();

        var pending = JsonSerializer.Serialize(new
        {
            requiredResourcePermissionKeys = new[] { LegacySecurityPermissions.RetiredKey, SysRolePermissions.Read, SysRolePermissions.Create },
            requiredApprovalCount = 0
        });
        await ResourcePermissionApprovalGuard.RequireRequesterAsync(db, pending, user.Id, default);
        await ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, pending, user.Id, default);
        db.Remove(create);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, pending, user.Id, default));

        var approved = pending.Replace("\"requiredApprovalCount\":0", "\"requiredApprovalCount\":1", StringComparison.Ordinal);
        await ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, approved, user.Id, default);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            ResourcePermissionApprovalGuard.RequireRequesterAsync(db, """{"requiredResourcePermissionKeys":["SecurityAdministration.ManagePrivilegedAccess"]}""", user.Id, default));
    }

    [Fact]
    public void LegacyRoleSnapshotsOnlyKeepSecurityGrantsThatWereAuthorizedInTheRole()
    {
        Assert.Equal(new[] { SysRolePermissions.Create, SysRolePermissions.Read },
            LegacySecurityPermissions.ProjectRoleGrants([LegacySecurityPermissions.RetiredKey, SysRolePermissions.Create, SysRolePermissions.Read]));
        Assert.Equal(new[] { SysRolePermissions.Read },
            LegacySecurityPermissions.ProjectRoleGrants([SysRolePermissions.Create, SysRolePermissions.Read]));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetiringGeneralSecurityGrantPreservesExistingAccessAndStopsOnSplitRoles()
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = "20261209173000_SchemaChange012" };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var delegated = new SysRole { Code = "DELEGADO", Name = "Delegado", IsActive = true };
        var restricted = new SysRole { Code = "RESTRINGIDO", Name = "Restringido", IsActive = true };
        var user = new SysUser { Username = "restringido", Email = "restringido@example.invalid", IsActive = true };
        db.AddRange(delegated, restricted, user);
        await db.SaveChangesAsync();
        var split = new SysUserRole { SysUserId = user.Id, SysRoleId = delegated.Id };
        db.AddRange(split, new SysUserRole { SysUserId = user.Id, SysRoleId = restricted.Id },
            new SysRoleResourcePermission { SysRoleId = delegated.Id, PermissionKey = LegacySecurityPermissions.RetiredKey },
            new SysRoleResourcePermission { SysRoleId = delegated.Id, PermissionKey = SysRolePermissions.Create },
            new SysRoleResourcePermission { SysRoleId = restricted.Id, PermissionKey = SysGroupPermissions.Delete },
            new SysRoleResourcePermission { SysRoleId = restricted.Id, PermissionKey = SysGroupPermissions.Read });
        await db.SaveChangesAsync();

        var migrator = db.GetService<IMigrator>();
        var blocked = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => migrator.MigrateAsync());
        Assert.Equal(51013, blocked.Number);
        Assert.True(await db.SysRoleResourcePermissions.AnyAsync(grant => grant.PermissionKey == LegacySecurityPermissions.RetiredKey));
        Assert.True(await db.SysRoleResourcePermissions.AnyAsync(grant => grant.PermissionKey == SysGroupPermissions.Delete));

        db.Remove(split);
        await db.SaveChangesAsync();
        await migrator.MigrateAsync();

        Assert.False(await db.SysRoleResourcePermissions.AnyAsync(grant => grant.PermissionKey == LegacySecurityPermissions.RetiredKey));
        Assert.Equal(SysRolePermissions.Create, await db.SysRoleResourcePermissions.Where(grant => grant.SysRoleId == delegated.Id)
            .Select(grant => grant.PermissionKey).SingleAsync());
        Assert.Equal(SysGroupPermissions.Read, await db.SysRoleResourcePermissions.Where(grant => grant.SysRoleId == restricted.Id)
            .Select(grant => grant.PermissionKey).SingleAsync());
        Assert.True(await db.SysUserRoles.AnyAsync(link => link.SysUserId == user.Id && link.SysRoleId == restricted.Id));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void ImplicitPrivilegesHaveVisibleDefaultsAndCanBeGrantedIndependently()
    {
        var super = ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator);
        var iam = ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.IamAdministrator);
        var area = ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.AreaManager);
        var remediator = ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.Remediator);
        string[] sharedAdministration =
        [
            CertificationCampaignPermissions.ReadAcrossCompanies, CertificationCampaignPermissions.ManageAcrossCompanies,
            CertificationCampaignRunPermissions.VerifyOtherVerifiers, CertificationCampaignRunPermissions.AnnotateOtherVerifiers,
            TechnicalConnectionPermissions.UpdateAuthenticationConnection
        ];
        Assert.All(sharedAdministration, key =>
        {
            Assert.True(ResourcePermissionCatalog.IsAssignable(key));
            Assert.Contains(key, super);
            Assert.Contains(key, iam);
            Assert.DoesNotContain(key, area);
        });
        Assert.Contains(CertificationCampaignPermissions.ManageWithinCompany, area);
        Assert.Contains(ConfigurationPermissions.VerifyInstallerConnectivity, super);
        Assert.DoesNotContain(ConfigurationPermissions.VerifyInstallerConnectivity, iam);
        Assert.Contains(AccessOperationPermissions.ReceiveMissingReasonAlerts, remediator);
        Assert.DoesNotContain(AccessOperationPermissions.ReceiveMissingReasonAlerts, super);
    }

    [Fact]
    public void NotificationVisibilityUsesTheSameGrantForCustomAndPredefinedRoles()
    {
        var administrator = new SysRole { Code = SysRoleCodes.SuperAdministrator };
        var custom = new SysRole { Code = "LECTOR_DE_CONECTORES", TaskPermissionKeys = [ConnectorPermissions.Read] };
        Assert.False(NotificationAccessPolicy.CanView([administrator], "connectors"));
        Assert.True(NotificationAccessPolicy.CanView([custom], "connectors"));
        Assert.False(NotificationAccessPolicy.CanView([custom], "report-executions"));
        custom.TaskPermissionKeys = [];
        Assert.False(NotificationAccessPolicy.CanView([custom], "connectors"));
    }

    [Fact]
    public async Task EffectiveAdministratorCanUseCustomRolesWithSplitGrants()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new SysUser { Username = "operador", IsActive = true };
        var super = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Super Administrador", IsActive = true };
        var grantsRole = new SysRole { Code = "GESTOR", Name = "Gestor", IsActive = true };
        var readRole = new SysRole { Code = "LECTOR", Name = "Lector", IsActive = true };
        db.AddRange(user, super, grantsRole, readRole);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = super.Id },
            new SysUserRole { SysUserId = user.Id, SysRoleId = grantsRole.Id },
            new SysUserRole { SysUserId = user.Id, SysRoleId = readRole.Id });
        await db.SaveChangesAsync();
        var session = new EfApplicationDataSession(db);
        Assert.False(await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(session));
        foreach (var key in SecurityAdministrationPermissions.RecoveryGrants)
            db.SysRoleResourcePermissions.Add(new SysRoleResourcePermission
            {
                SysRoleId = key.EndsWith(".Read", StringComparison.Ordinal) ? readRole.Id : grantsRole.Id,
                PermissionKey = key
            });
        await db.SaveChangesAsync();

        Assert.True(await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(session));
        Assert.False(await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(session,
            changedRole: (readRole.Id, false, [])));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IncrementalMigrationPreservesRolesAndDoesNotRestoreRevokedGrants()
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = "20261205182718_SchemaChange005" };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var viewer = new SysRole { Code = "PRUEBA_CONSULTA", Name = "Consulta de prueba" };
        var admin = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador de prueba", IsSystemRole = true };
        db.SysRoles.AddRange(viewer, admin);
        await db.SaveChangesAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync();
        var viewerGrants = await db.SysRoleResourcePermissions.AsNoTracking()
            .Where(grant => grant.SysRoleId == viewer.Id).Select(grant => grant.PermissionKey).ToArrayAsync();
        Assert.Equal(PositionPermissions.Read, Assert.Single(viewerGrants));
        var adminGrants = await db.SysRoleResourcePermissions
            .Where(grant => grant.SysRoleId == admin.Id && grant.PermissionKey.StartsWith("Position.")).ToArrayAsync();
        Assert.Equal(9, adminGrants.Length);
        var crossCompanyGrant = await db.SysRoleResourcePermissions.SingleAsync(grant => grant.SysRoleId == admin.Id
            && grant.PermissionKey == CertificationCampaignPermissions.ReadAcrossCompanies);
        db.Remove(crossCompanyGrant);
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "lector-posicion", IsActive = true, PublicId = Guid.NewGuid() };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = admin.Id });
        await db.SaveChangesAsync();
        var permissionEvaluator = new ResourcePermissionEvaluator(db, new Actor(user.PublicId));
        await permissionEvaluator.RequireAsync([PositionPermissions.Delete], default);
        db.Remove(adminGrants.Single(grant => grant.PermissionKey == PositionPermissions.Delete));
        await db.SaveChangesAsync();
        await migrator.MigrateAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            permissionEvaluator.RequireAsync([PositionPermissions.Delete], default));
        Assert.False(await db.SysRoleResourcePermissions.AnyAsync(grant => grant.SysRoleId == admin.Id
            && grant.PermissionKey == PositionPermissions.Delete));
        Assert.False(await db.SysRoleResourcePermissions.AnyAsync(grant => grant.SysRoleId == admin.Id
            && grant.PermissionKey == CertificationCampaignPermissions.ReadAcrossCompanies));
        Assert.Equal("Consulta de prueba", (await db.SysRoles.AsNoTracking().SingleAsync(role => role.Id == viewer.Id)).Name);
        Assert.False(db.Database.HasPendingModelChanges());
        await db.SysRoles.Where(role => role.Id == viewer.Id).ExecuteDeleteAsync();
        Assert.False(await db.SysRoleResourcePermissions.IgnoreQueryFilters().AnyAsync(grant => grant.SysRoleId == viewer.Id));
    }

    [Fact]
    public async Task UnionsActiveAssignmentsAndRechecksRevocationBeforeMutation()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new SataxisDbContext(options);
        var user = new SysUser { Id = 1, PublicId = Guid.NewGuid(), IsActive = true };
        var read = new SysRole { Id = 2, Code = "DIRECT" };
        var edit = new SysRole { Id = 3, Code = "GROUPED" };
        var group = new SysGroup { Id = 4, GroupSource = SysGroupSources.Internal, IsActive = true };
        db.AddRange(user, read, edit, group,
            new SysUserRole { SysUserId = 1, SysRoleId = 2 },
            new SysUserGroup { SysUserId = 1, SysGroupId = 4, Source = SysGroupSources.Internal },
            new SysGroupRole { SysGroupId = 4, SysRoleId = 3 },
            new SysRoleResourcePermission { SysRoleId = 2, PermissionKey = PositionPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = 3, PermissionKey = PositionPermissions.UpdateAttributes });
        await db.SaveChangesAsync();

        var permissions = new ResourcePermissionEvaluator(db, new Actor(user.PublicId));
        Assert.Equal([PositionPermissions.Read, PositionPermissions.UpdateAttributes],
            await permissions.ReadCurrentAsync(default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            permissions.RequireAsync([PositionPermissions.UpdateAttributes, PositionPermissions.AddLaborRole], default));
        group.IsActive = false;
        await db.SaveChangesAsync();

        await permissions.RequireAsync([PositionPermissions.Read], default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            permissions.RequireAsync([PositionPermissions.UpdateAttributes], default));
    }

    [Fact]
    public async Task WorkWithoutApprovalRequiresCurrentPermissionBeforeFirstApplication()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new SataxisDbContext(options);
        var user = new SysUser { Id = 1, PublicId = Guid.NewGuid(), IsActive = true };
        var role = new SysRole { Id = 2, Code = "POSICIONES" };
        var grant = new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = PositionPermissions.UpdateAttributes };
        var task = new ExecutionQueueItem
        {
            Id = 3, PublicId = Guid.NewGuid(), EntityType = nameof(Position), RequestedBySysUserId = user.Id,
            PayloadJson = JsonSerializer.Serialize(new
            {
                requiredApprovalCount = 0,
                requiredResourcePermissionKeys = new[] { PositionPermissions.UpdateAttributes }
            })
        };
        db.AddRange(user, role, grant, new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }, task);
        await db.SaveChangesAsync();

        await ModelChangeApprovalGate.RequireAsync(db, task.Id, default);
        db.Remove(grant);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ModelChangeApprovalGate.RequireAsync(db, task.Id, default));
        await ModelChangeApprovalGate.RequireAsync(db, task.Id, default, alreadyApplied: true);
    }

    private sealed record Actor(Guid? SysUserPublicId) : ICurrentSysUserService
    {
        public string Username => "prueba";
        public IReadOnlyList<string> Roles => [];
        public string IpAddress => "";
        public string UserAgent => "";
        public string CorrelationId => "";
        public string RequestPath => "";
        public string HttpMethod => "";
    }

    public class PolicySettingsSource : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name == nameof(IAccessChangeTaskApplicationService.GetActionGovernanceSettingsAsync)
            ? Task.FromResult(new ActionGovernanceSettingsDto(false, false, 0,
                [new(nameof(OrganizationUnitType), ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 1, "Active", Guid.NewGuid(), []),
                 new(nameof(OrganizationUnitType), ExecutionOperationTypes.Delete, ActionExecutionModes.Governed, 1, "Active", Guid.NewGuid(), []),
                 new(nameof(Position), ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 1, "Active", Guid.NewGuid(), []),
                 new(nameof(Person), ExecutionOperationTypes.RemoveOrganizationalAssignment, ActionExecutionModes.Governed, 1, "Active", Guid.NewGuid(), [])],
                [], new("lector", "Lector", "", [], [])))
            : throw new NotSupportedException(method?.Name);
    }

    private sealed class FixedGrants(IReadOnlyList<string> keys) : IResourcePermissionEvaluator
    {
        public Task<IReadOnlyList<string>> ReadCurrentAsync(CancellationToken cancellationToken) => Task.FromResult(keys);
        public Task RequireAsync(IEnumerable<string> requestedKeys, CancellationToken cancellationToken) =>
            requestedKeys.All(key => keys.Contains(key, StringComparer.Ordinal)) ? Task.CompletedTask
                : Task.FromException(new UnauthorizedAccessException());
    }
}
