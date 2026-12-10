using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using SATAxis.Api.Controllers;
using SATAxis.Api.OpenApi;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Lookups;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PublicIdentifierContractTests
{
    [Fact]
    public void SeventeenCorrectedEndpointsSerializeOnlyPublicOrContextualIdentifiers()
    {
        var endpoints = new (string Route, Type ResponseType)[]
        {
            ("GET /api/connectormanagement/technicalplatforms/{technicalPlatformId}/connectors", typeof(ConnectorPublicResponse)),
            ("GET /api/connectormanagement/connectors/{connectorId}/runs", typeof(ConnectorRunPublicResponse)),
            ("GET /api/connectormanagement/runs/{runId}/logs", typeof(ConnectorRunLogPublicResponse)),
            ("GET /api/connectors/{id}/runs", typeof(ConnectorRunPublicResponse)),
            ("GET /api/connectorruns/{runId}", typeof(ConnectorRunPublicResponse)),
            ("GET /api/connectorruns/{runId}/logs", typeof(ConnectorRunLogPublicResponse)),
            ("GET /api/connectorruns/{runId}/snapshot", typeof(ConnectorRawSnapshotPublicResponse)),
            ("GET /api/accessreconciliation/runs", typeof(AccessReconciliationRunPublicResponse)),
            ("GET /api/accessreconciliation/runs/{id}", typeof(AccessReconciliationRunPublicResponse)),
            ("GET /api/accessreconciliation/runs/{id}/results", typeof(AccessReconciliationResultPublicResponse)),
            ("GET /api/certificationcampaigns/{id}/items", typeof(CertificationItemPublicResponse)),
            ("GET /api/certificationcampaigns/{id}/events", typeof(CertificationCampaignEventPublicResponse)),
            ("GET /api/certificationitems/{id}", typeof(CertificationItemPublicResponse)),
            ("GET /api/certificationworkbench/accessdeviations", typeof(AccessDeviationResponse)),
            ("GET /api/legacydisabled/matriximports/{id}", typeof(MatrixImportSummaryDto)),
            ("GET /api/legacydisabled/matriximports/{id}/warnings", typeof(MatrixImportWarningPublicResponse)),
            ("GET /api/legacydisabled/matriximports/{id}/changes", typeof(MatrixImportChangePublicResponse))
        };

        Assert.Equal(17, endpoints.Length);
        Assert.Equal(17, endpoints.Select(endpoint => endpoint.Route).Distinct(StringComparer.Ordinal).Count());

        foreach (var endpoint in endpoints)
        {
            var numericIdentifierProperties = endpoint.ResponseType.GetProperties()
                .Where(property => IsIdentifierName(property.Name) && IsNumericType(property.PropertyType))
                .Select(property => property.Name)
                .ToArray();
            Assert.True(
                numericIdentifierProperties.Length == 0,
                $"{endpoint.Route} expone identificadores numéricos en {endpoint.ResponseType.Name}: {string.Join(", ", numericIdentifierProperties)}.");

            var serialized = JsonSerializer.SerializeToElement(CreatePublicContractSample(endpoint.ResponseType));
            AssertNoNumericIdentifierValues(serialized, endpoint.Route);
        }
    }

    [Fact]
    public void CorrectedControllersUsePublicDtosInsteadOfPersistedEntities()
    {
        var root = FindRepositoryRoot();
        var connectorManagement = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "ConnectorManagementController.cs");
        var operationalControllerSources = BackendSourceGroupReader.ReadOperationalControllerSources(root);
        var connectorConsole = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "ConnectorConsoleApplicationService.cs");
        var workbenchProjection = Read(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Operations",
            "CertificationWorkbenchPublicProjectionService.cs"
        );
        var services = BackendSourceGroupReader.ReadInfrastructureServiceSources(root);

        Assert.Contains("new ConnectorPublicResponse", connectorManagement, StringComparison.Ordinal);
        Assert.Contains("ConnectorRunPublicResponse ToResponse", connectorManagement, StringComparison.Ordinal);
        Assert.Contains("new ConnectorRunLogPublicResponse", connectorManagement, StringComparison.Ordinal);
        Assert.Contains("ConnectorRunPublicResponse", connectorConsole, StringComparison.Ordinal);
        Assert.Contains("GetPublicRunsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicRunAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicResultsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicItemsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicCampaignEventsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicItemAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetSummaryAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicWarningsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("GetPublicChangesAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.Contains("ProjectPublicAccessDeviations", workbenchProjection, StringComparison.Ordinal);
        Assert.DoesNotContain("GetPublicErrorsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("downloaderrors", operationalControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("Ok(await _service.GetWarningsAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("Ok(await _service.GetChangesAsync", operationalControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("version.Id, version.PublicId", services, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetiringGlobalWorkbenchItemsPreservesScopedCertificationRoutes()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(CertificationWorkbenchController).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.Configuration.Sources.Clear();
        builder.Services.AddControllers().AddApplicationPart(typeof(CertificationWorkbenchController).Assembly);
        await using var app = builder.Build();
        var routes = app.Services.GetRequiredService<IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<ControllerActionDescriptor>()
            .Select(action => (action.AttributeRouteInfo?.Template ?? "").Trim('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain("api/certificationworkbench/items", routes);
        Assert.DoesNotContain("api/certification-workbench/items", routes);
        Assert.Contains("api/certificationworkbench/accessdeviations", routes);
        Assert.Contains("api/certificationcampaigns/{id}/items", routes);
        Assert.Contains("api/certificationitems/{id}", routes);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void FrontendEntityBoundariesAcceptOnlyPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var api = Read(root, "frontend", "src", "services", "api.ts");
        var picker = Read(root, "frontend", "src", "features", "catalog", "TechnicalAccessPicker.tsx");
        var responsibleMapper = Read(root, "frontend", "src", "features", "responsibles", "domain", "mappers", "responsibleMapper.ts");
        var queryKeys = Read(root, "frontend", "src", "shared", "constants", "queryKeys.ts");

        Assert.Contains("id: EntityId", api, StringComparison.Ordinal);
        Assert.DoesNotContain("id: string | number", api, StringComparison.Ordinal);
        Assert.Contains("fixedApplicationId?: EntityId | null", picker, StringComparison.Ordinal);
        Assert.Contains("fixedConnectorId?: EntityId | null", picker, StringComparison.Ordinal);
        Assert.DoesNotContain("fixedApplicationId?: string | number", picker, StringComparison.Ordinal);
        Assert.Contains("dto.id ?? dto.personId", responsibleMapper, StringComparison.Ordinal);
        Assert.DoesNotContain("String(dto.id)", responsibleMapper, StringComparison.Ordinal);
        Assert.DoesNotContain("dto.publicId", responsibleMapper, StringComparison.Ordinal);
        Assert.Contains("item: (id: EntityId)", queryKeys, StringComparison.Ordinal);
        Assert.DoesNotContain("detail: (id: string | number)", queryKeys, StringComparison.Ordinal);
    }

    [Fact]
    public void DynamicBodiesRejectNumericEntityIdentifiersRecursively()
    {
        var exception = Assert.Throws<DynamicEntityQueryException>(() =>
            PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(JsonSerializer.Deserialize<JsonElement>(
                """{"scope":{"personIds":["30000000-0000-4000-8000-000000000001",42]},"page":2}""")));

        Assert.Equal("PUBLIC_IDENTIFIER_INVALID", exception.Code);
        Assert.Equal("scope.personIds", exception.Field);
        Assert.Equal(400, exception.StatusCode);
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(JsonSerializer.Deserialize<JsonElement>(
            """{"personId":"30000000-0000-4000-8000-000000000001","page":2,"pageSize":50}"""));
    }

    [Fact]
    public void DynamicBodiesAllowNumericTaxIdentifiers()
    {
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(
            JsonSerializer.Deserialize<JsonElement>("""{"name":"Empresa","taxId":"30712345678"}"""));
    }

    [Fact]
    public void LegacyCertificationScopeNoLongerReadsNumericIdentifiers()
    {
        var root = FindRepositoryRoot();
        var service = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs");

        Assert.DoesNotContain("ReadLongs", service, StringComparison.Ordinal);
        Assert.Contains("PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(root);", service, StringComparison.Ordinal);
    }

    [Fact]
    public void CertificationPublicProjectionRemovesNumericIdentifiersRecursively()
    {
        var publicId = Guid.Parse("30000000-0000-4000-8000-000000000001");
        var projected = PublicIdentifierResponseProjection.Project(new
        {
            runId = publicId,
            person = new { personId = 42L, personPublicId = publicId, employeeNumber = "E-42" },
            snapshot = new { technicalRoleIds = new long[] { 7, 8 }, code = "ROL" },
            annotationNumber = 3
        });

        Assert.Equal(publicId, projected.GetProperty("runId").GetGuid());
        Assert.False(projected.GetProperty("person").TryGetProperty("personId", out _));
        Assert.Equal(publicId, projected.GetProperty("person").GetProperty("personPublicId").GetGuid());
        Assert.False(projected.GetProperty("snapshot").TryGetProperty("technicalRoleIds", out _));
        Assert.Equal("ROL", projected.GetProperty("snapshot").GetProperty("code").GetString());
        Assert.Equal(3, projected.GetProperty("annotationNumber").GetInt32());
    }

    [Fact]
    public void PublicProjectionPreservesEmptyPublicIdentifierCollections()
    {
        var projected = PublicIdentifierResponseProjection.Project(new
        {
            technicalRoleIds = Array.Empty<Guid>(),
            connectorIds = Array.Empty<Guid>(),
            internalIds = Array.Empty<long>()
        });

        Assert.Empty(projected.GetProperty("technicalRoleIds").EnumerateArray());
        Assert.Empty(projected.GetProperty("connectorIds").EnumerateArray());
        Assert.Empty(projected.GetProperty("internalIds").EnumerateArray());
    }

    [Fact]
    public void ExecutionQueueInternalIdentifierParametersAreExplicit()
    {
        var numericIdentifierParameters = typeof(IExecutionQueueService)
            .GetMethods()
            .SelectMany(method => method.GetParameters())
            .Where(parameter => parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?))
            .Where(parameter => parameter.Name?.EndsWith("Id", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();

        Assert.All(numericIdentifierParameters, parameter =>
            Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AccessRemediationInternalIdentifierParametersAreExplicit()
    {
        var numericIdentifierParameters = typeof(IAccessRemediationTaskService)
            .GetMethods()
            .SelectMany(method => method.GetParameters())
            .Where(parameter => parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?))
            .Where(parameter => parameter.Name?.EndsWith("Id", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();

        Assert.All(numericIdentifierParameters, parameter =>
            Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AccessImpactInternalOperationsAreExplicit()
    {
        var internalMethods = typeof(IAccessImpactService)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long)
                || parameter.ParameterType == typeof(long?)
                || parameter.ParameterType == typeof(IReadOnlyList<long>)))
            .ToArray();

        Assert.All(internalMethods, method =>
            Assert.True(method.Name.Contains("ByInternalId", StringComparison.Ordinal)
                || method.Name.Contains("ByInternalTaskId", StringComparison.Ordinal),
                $"{method.Name} debe identificar expresamente el ID interno de entidad o de tarea."));
        Assert.All(
            internalMethods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.Name?.EndsWith("Id", StringComparison.OrdinalIgnoreCase) == true),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CertificationInternalOperationsAreExplicit()
    {
        var numericIdentifierMethods = typeof(ICertificationService)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)))
            .ToArray();

        Assert.All(numericIdentifierMethods, method =>
            Assert.Contains("ByInternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            numericIdentifierMethods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.Name?.EndsWith("Id", StringComparison.OrdinalIgnoreCase) == true),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExternalAccountResolutionUsesAnExplicitInternalBoundary()
    {
        var method = Assert.Single(typeof(IExternalAccountResolutionTestService).GetMethods());
        var identifier = Assert.Single(method.GetParameters().Where(parameter =>
            parameter.ParameterType == typeof(long)));

        Assert.Contains("ByInternalId", method.Name, StringComparison.Ordinal);
        Assert.StartsWith("internal", identifier.Name!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FormalOrganizationRelationshipDeletionUsesAnExplicitInternalBoundary()
    {
        var methods = typeof(IFormalOrganizationRelationshipLifecycleService).GetMethods();
        var save = Assert.Single(methods.Where(x => x.Name == nameof(IFormalOrganizationRelationshipLifecycleService.SavePositionLaborRoleAsync)));
        Assert.Equal(typeof(Guid?), save.GetParameters()[0].ParameterType);
        Assert.DoesNotContain(save.GetParameters(), x => x.ParameterType == typeof(long) || x.ParameterType == typeof(long?));

        Assert.NotEmpty(methods);
        Assert.All(methods.Where(x => x != save), method =>
        {
            var identifier = method.GetParameters().First(parameter =>
                parameter.ParameterType == typeof(long));
            Assert.Contains("ByInternalId", method.Name, StringComparison.Ordinal);
            Assert.StartsWith("internal", identifier.Name!, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void AccessImpactPopulationQueriesUseExplicitInternalBoundaries()
    {
        var methods = typeof(IAccessImpactPopulationQuery).GetMethods();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.Contains("ByInternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            methods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(long)),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TechnicalAccessCatalogNumericOperationsUseExplicitInternalBoundaries()
    {
        var internalMethods = typeof(ITechnicalAccessCatalogService)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long)
                || parameter.ParameterType == typeof(long?)
                || parameter.ParameterType == typeof(IReadOnlyCollection<long>)))
            .ToArray();

        Assert.NotEmpty(internalMethods);
        Assert.All(internalMethods, method =>
            Assert.Contains("InternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            internalMethods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(long)
                                    || parameter.ParameterType == typeof(long?)
                                    || parameter.ParameterType == typeof(IReadOnlyCollection<long>)),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AccessChangeTaskNumericOperationsUseExplicitInternalBoundaries()
    {
        var methods = typeof(IAccessChangeTaskApplicationService)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)))
            .ToArray();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.Contains("ByInternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            methods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ApplicationConnectorAccountRecipientNumericOperationsUseExplicitInternalBoundaries()
    {
        var interfaceMethods = typeof(IApplicationConnectorAccountRecipientAccessService)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)))
            .ToArray();
        var concreteMethods = typeof(ApplicationConnectorAccountRecipientAccessService)
            .GetMethods()
            .Where(method => method.DeclaringType == typeof(ApplicationConnectorAccountRecipientAccessService))
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)))
            .ToArray();

        Assert.NotEmpty(interfaceMethods);
        Assert.NotEmpty(concreteMethods);
        Assert.All(interfaceMethods.Concat(concreteMethods), method =>
            Assert.Contains("InternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            interfaceMethods.Concat(concreteMethods)
                .SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EnterpriseLookupNumericOperationsUseExplicitInternalBoundaries()
    {
        var methods = typeof(IEnterpriseLookupService)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long)
                || parameter.ParameterType == typeof(long?)
                || parameter.ParameterType == typeof(IReadOnlyCollection<long>)))
            .ToArray();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.Contains("InternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            methods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(long)
                    || parameter.ParameterType == typeof(long?)
                    || parameter.ParameterType == typeof(IReadOnlyCollection<long>)),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GenericCrudNumericOperationsUseExplicitInternalBoundaries()
    {
        var methods = typeof(ICrudService<Company>)
            .GetMethods()
            .Where(method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)))
            .ToArray();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.Contains("ByInternalId", method.Name, StringComparison.Ordinal));
        Assert.All(
            methods.SelectMany(method => method.GetParameters())
                .Where(parameter => parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(long?)),
            parameter => Assert.StartsWith("internal", parameter.Name!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExecutionQueuePublicSerializationUsesGuidAndSanitizesInternalIdentifiers()
    {
        var publicId = Guid.Parse("10000000-0000-4000-8000-000000000042");
        var taskId = Guid.Parse("20000000-0000-4000-8000-000000000003");
        var deviationId = Guid.Parse("30000000-0000-4000-8000-000000000004");
        var reconciliation = new PolicyAccessReconciliationResult(publicId, "Persona visible", "TasksReused", "Se reutilizó la tarea.",
            1, 0, 1, 0, "NotChecked", [new(taskId, "Acceso visible", "Revoke", "PendingApproval", false)], [],
            [new(deviationId, "CTA-REC-11-3-SIN", AccessDeviationTypes.MissingRecipientAccount, AccessDeviationStatuses.Open)]);
        var constructor = Assert.Single(typeof(ExecutionQueueItemDto).GetConstructors());
        var arguments = constructor.GetParameters().Select(parameter =>
        {
            if (string.Equals(parameter.Name, "Id", StringComparison.OrdinalIgnoreCase)) return (object)42L;
            if (string.Equals(parameter.Name, "PublicId", StringComparison.OrdinalIgnoreCase)) return publicId;
            if (string.Equals(parameter.Name, "PayloadJson", StringComparison.OrdinalIgnoreCase)) return "{\"entityId\":42,\"personId\":\"20000000-0000-4000-8000-000000000001\"}";
            if (string.Equals(parameter.Name, "ProgressMessage", StringComparison.OrdinalIgnoreCase)) return "En espera del trabajo #42 por la Persona #79, el Conector #12 y AccessRemediationTask #342.";
            if (string.Equals(parameter.Name, "ResultJson", StringComparison.OrdinalIgnoreCase))
                return JsonSerializer.Serialize(new { internalId = 42, personId = 79, status = "Completed", reconciliation,
                    policyAccessReconciliationCheckpoint = new { PersonScopes = new Dictionary<long, object> { [79] = new { TechnicalPermissionIds = new[] { 342L } } } },
                    reconciliationScopes = new Dictionary<long, object> { [79] = new { Count = 1 } },
                    details = new { message = "AccessRemediationTask #342", total = 342,
                        beforeJson = JsonSerializer.Serialize(new { entityId = 342, personId = publicId }) } });
            if (string.Equals(parameter.Name, "ErrorMessage", StringComparison.OrdinalIgnoreCase)) return "Falló la tarea #42.";
            if (parameter.ParameterType == typeof(string)) return string.Empty;
            if (Nullable.GetUnderlyingType(parameter.ParameterType) is not null) return null;
            return Activator.CreateInstance(parameter.ParameterType);
        }).ToArray();
        var item = Assert.IsType<ExecutionQueueItemDto>(constructor.Invoke(arguments));

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var root = json.RootElement;
        Assert.Equal(publicId, root.GetProperty("id").GetGuid());
        Assert.False(root.TryGetProperty("publicId", out _));
        Assert.False(root.TryGetProperty("entityId", out _));
        using var payload = JsonDocument.Parse(root.GetProperty("payloadJson").GetString()!);
        Assert.False(payload.RootElement.TryGetProperty("entityId", out _));
        Assert.Equal("20000000-0000-4000-8000-000000000001", payload.RootElement.GetProperty("personId").GetString());
        using var result = JsonDocument.Parse(root.GetProperty("resultJson").GetString()!);
        Assert.False(result.RootElement.TryGetProperty("internalId", out _));
        Assert.Equal("Completed", result.RootElement.GetProperty("status").GetString());
        Assert.False(result.RootElement.TryGetProperty("policyAccessReconciliationCheckpoint", out _));
        Assert.False(result.RootElement.TryGetProperty("reconciliationScopes", out _));
        Assert.Contains("\"79\"", item.ResultJson); // La copia interna ejecutable permanece intacta.
        Assert.False(result.RootElement.TryGetProperty("personId", out _));
        var visibleReconciliation = result.RootElement.GetProperty("reconciliation");
        Assert.Equal(publicId, visibleReconciliation.GetProperty("PersonId").GetGuid());
        Assert.Equal(taskId, visibleReconciliation.GetProperty("Tasks")[0].GetProperty("TaskId").GetGuid());
        Assert.Equal(deviationId, visibleReconciliation.GetProperty("Deviations")[0].GetProperty("DeviationId").GetGuid());
        Assert.Equal("CTA-REC-11-3-SIN", visibleReconciliation.GetProperty("Deviations")[0].GetProperty("DeviationNumber").GetString());
        Assert.Equal("NotChecked", visibleReconciliation.GetProperty("PhysicalCoverage").GetString());
        Assert.Equal(1, visibleReconciliation.GetProperty("ReusedTasks").GetInt32());
        Assert.Equal("tarea de cambio de acceso", result.RootElement.GetProperty("details").GetProperty("message").GetString());
        Assert.Equal(342, result.RootElement.GetProperty("details").GetProperty("total").GetInt32());
        using var nestedSnapshot = JsonDocument.Parse(result.RootElement.GetProperty("details").GetProperty("beforeJson").GetString()!);
        Assert.False(nestedSnapshot.RootElement.TryGetProperty("entityId", out _));
        Assert.Equal(publicId, nestedSnapshot.RootElement.GetProperty("personId").GetGuid());
        Assert.DoesNotContain("#342", root.GetProperty("progressMessage").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("#42", root.GetProperty("progressMessage").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("#79", root.GetProperty("progressMessage").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("#12", root.GetProperty("progressMessage").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("#42", root.GetProperty("errorMessage").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ApprovedManifestMatchesEveryPersistedEntity()
    {
        var root = FindRepositoryRoot();
        var context = Read(root, "backend", "src", "SATAxis.Infrastructure", "Data", "SataxisDbContext.cs");
        var manifestRows = ReadManifestRows(root);
        var dbSets = Regex.Matches(context, @"public\s+DbSet<(?<entity>[A-Za-z0-9_]+)>\s+(?<dbset>[A-Za-z0-9_]+)")
            .Select(match => new PersistedEntity(match.Groups["entity"].Value, match.Groups["dbset"].Value))
            .ToArray();

        Assert.Equal(128, manifestRows.Length);
        Assert.Equal(128, dbSets.Length);
        Assert.Equal(71, manifestRows.Count(row => row.HasPublicId));
        Assert.Equal(57, manifestRows.Count(row => !row.HasPublicId));
        AssertManifestDecision(manifestRows, "ModelChangeRequest", true);
        AssertManifestDecision(manifestRows, "ModelChangeSnapshot", false);
        AssertManifestDecision(manifestRows, "ModelChangeAttempt", false);
        Assert.Equal(manifestRows.Length, manifestRows.Select(row => row.Entity).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            dbSets.OrderBy(row => row.Entity).Select(row => $"{row.Entity}:{row.DbSet}"),
            manifestRows.OrderBy(row => row.Entity).Select(row => $"{row.Entity}:{row.DbSet}"));

        AssertManifestDecision(manifestRows, "SysUser", true);
        AssertManifestDecision(manifestRows, "SysRole", true);
        AssertManifestDecision(manifestRows, "SysGroup", true);
        AssertManifestDecision(manifestRows, "SysUserRole", false);
        AssertManifestDecision(manifestRows, "SysUserGroup", false);
        AssertManifestDecision(manifestRows, "SysGroupRole", false);
        AssertManifestDecision(manifestRows, "AccessRemediationTaskOrigin", false);
        AssertManifestDecision(manifestRows, "BusinessProcess", true);
        AssertManifestDecision(manifestRows, "PersonOrganizationalMovement", true);
        AssertManifestDecision(manifestRows, nameof(PersonAccessExclusion), true);
        AssertManifestDecision(manifestRows, "AgileTribeBusinessProcess", false);
        AssertManifestDecision(manifestRows, "BusinessApplicationBusinessProcess", false);
        AssertManifestDecision(manifestRows, nameof(AccessDeviationCase), true);
        AssertManifestDecision(manifestRows, nameof(AccessDeviationDetection), true);
        AssertManifestDecision(manifestRows, nameof(SapRoleWriteAttempt), true);
        AssertManifestDecision(manifestRows, nameof(ApprovalWorkflow), true);
        AssertManifestDecision(manifestRows, nameof(ApprovalWorkflowDecision), true);
        AssertManifestDecision(manifestRows, nameof(NotificationOccurrence), true);
        AssertManifestDecision(manifestRows, nameof(NotificationFollowUp), false);
        AssertManifestDecision(manifestRows, nameof(UserNotification), true);
        AssertManifestDecision(manifestRows, nameof(NotificationBulkOperation), true);

        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"manifiesto-identificadores-{Guid.NewGuid():N}").Options);
        Assert.Equal(
            db.Model.GetEntityTypes().Where(entity => !entity.IsOwned())
                .Select(entity => entity.ClrType.Name).OrderBy(name => name, StringComparer.Ordinal),
            manifestRows.Select(row => row.Entity).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void EntityHierarchyAndEfModelMatchApprovedPublicIdentifierDecisions()
    {
        var root = FindRepositoryRoot();
        var manifestRows = ReadManifestRows(root);
        var domainAssembly = typeof(BaseEntity).Assembly;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"public-identifier-contract-{Guid.NewGuid():N}")
            .Options;
        using var db = new SataxisDbContext(options);

        Assert.Null(typeof(BaseEntity).GetProperty(nameof(PublicEntity.PublicId)));
        Assert.Null(typeof(BaseEntity).GetProperty("NumericId"));
        Assert.Null(typeof(BaseEntity).GetProperty("NumericIdValue"));

        var mismatches = new List<string>();

        foreach (var row in manifestRows)
        {
            var clrType = domainAssembly.GetTypes().SingleOrDefault(type => type.Name == row.Entity);
            if (clrType is null)
            {
                mismatches.Add($"No se encontró el tipo CLR {row.Entity}.");
                continue;
            }
            if (row.HasPublicId != typeof(PublicEntity).IsAssignableFrom(clrType))
                mismatches.Add($"La jerarquía CLR de {row.Entity} no coincide con el manifiesto de PublicId.");

            var entityType = db.Model.FindEntityType(clrType);
            if (entityType is null)
            {
                mismatches.Add($"No se encontró {row.Entity} en el modelo EF.");
                continue;
            }
            var publicIdProperty = entityType.FindProperty(nameof(PublicEntity.PublicId));
            if (row.HasPublicId != (publicIdProperty is not null))
                mismatches.Add($"El modelo EF de {row.Entity} no coincide con el manifiesto de PublicId.");

            if (row.HasPublicId)
            {
                if (!entityType.GetIndexes().Any(index =>
                    index.IsUnique
                    && index.Properties.Select(property => property.Name)
                        .SequenceEqual(new[] { nameof(PublicEntity.PublicId) })))
                    mismatches.Add($"{row.Entity} no tiene el índice único requerido sobre PublicId.");
            }
            else if (entityType.GetIndexes().Any(index =>
                         index.Properties.Any(property => property.Name == nameof(PublicEntity.PublicId))))
            {
                mismatches.Add($"{row.Entity} conserva un índice indebido sobre PublicId.");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    [Fact]
    public void GenericCrudEntitiesDoNotSerializeNumericIdentifiers()
    {
        var root = FindRepositoryRoot();
        var controllerDirectory = Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers");
        var publicCrudEntityNames = Directory.EnumerateFiles(controllerDirectory, "*.cs", SearchOption.TopDirectoryOnly)
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @":\s*(?:Dynamic)?CrudController<(?<entity>[A-Za-z0-9_]+)(?:,[^>]*)?>")
                .Select(match => match.Groups["entity"].Value))
            .ToHashSet(StringComparer.Ordinal);

        var leaks = typeof(PublicEntity).Assembly.GetTypes()
            .Where(type => publicCrudEntityNames.Contains(type.Name))
            .SelectMany(type => type.GetProperties().Select(property => new { Type = type, Property = property }))
            .Where(item => item.Property.Name.EndsWith("Id", StringComparison.Ordinal))
            .Where(item => item.Property.PropertyType == typeof(long) || item.Property.PropertyType == typeof(long?))
            .Where(item => !Attribute.IsDefined(
                item.Property,
                typeof(System.Text.Json.Serialization.JsonIgnoreAttribute),
                inherit: true))
            .Select(item => $"{item.Type.Name}.{item.Property.Name}")
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.True(leaks.Length == 0, $"Se encontraron identificadores numéricos serializables en CRUD públicos:{Environment.NewLine}{string.Join(Environment.NewLine, leaks)}");

        var crudControllerSources = BackendSourceGroupReader.ReadCrudControllerSources(root);
        Assert.Contains("LaborRolesController : DynamicReadOnlyPublicDtoController<LaborRole, LaborRoleResponse, LaborRoleDynamicQueryDto>", crudControllerSources, StringComparison.Ordinal);
        Assert.Contains("AccountTechnicalPermissionAssignmentsController : DynamicReadOnlyPublicDtoController<AccountTechnicalPermissionAssignment, AccountTechnicalPermissionAssignmentResponse, AccountTechnicalPermissionAssignmentDynamicQueryDto>", crudControllerSources, StringComparison.Ordinal);
        Assert.Contains("AccountTechnicalRoleAssignmentsController : DynamicReadOnlyPublicDtoController<AccountTechnicalRoleAssignment, AccountTechnicalRoleAssignmentResponse, AccountTechnicalRoleAssignmentDynamicQueryDto>", crudControllerSources, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitTypesController : DynamicPublicDtoCrudController<OrganizationUnitType, OrganizationUnitTypeResponse, SaveOrganizationUnitTypeRequest, OrganizationUnitTypeDynamicQueryDto>", crudControllerSources, StringComparison.Ordinal);
        Assert.Contains("TechnicalRolesController : DynamicPublicDtoCrudController<TechnicalRole, TechnicalRoleResponse, SaveTechnicalRoleRequest, TechnicalRoleDynamicQueryDto>", crudControllerSources, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionsController : DynamicPublicDtoCrudController<TechnicalPermission, TechnicalPermissionResponse, SaveTechnicalPermissionRequest, TechnicalPermissionDynamicQueryDto>", crudControllerSources, StringComparison.Ordinal);

        var reportControllers = BackendSourceGroupReader.ReadOperationalControllerSources(root);
        Assert.Contains("AccessPolicyExceptionsController : DynamicPublicDtoCrudController<AccessPolicyException, AccessPolicyExceptionResponse, SaveAccessPolicyExceptionRequest, AccessPolicyExceptionDynamicQueryDto>", reportControllers, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/revoke\")]", reportControllers, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.RevokeAsync(id, request.OperationReason", reportControllers, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.ValidateMutationAsync(current.PublicId", reportControllers, StringComparison.Ordinal);
        Assert.Contains("SoDViolationsController : DynamicPublicDtoCrudController<SoDViolation, SoDViolationResponse, SaveSoDViolationRequest, SoDViolationDynamicQueryDto>", reportControllers, StringComparison.Ordinal);
        Assert.DoesNotContain("CrudController<ReportRun>", reportControllers, StringComparison.Ordinal);
        Assert.DoesNotContain("api/reportruns", reportControllers, StringComparison.Ordinal);
        Assert.Contains("Ok(ToPublicRun(run, canReadContent))", reportControllers, StringComparison.Ordinal);
        Assert.DoesNotContain("? Ok(x) : NotFound()", reportControllers[reportControllers.IndexOf("public sealed class ReportsController", StringComparison.Ordinal)..reportControllers.IndexOf("[Route(\"api/scheduledjobs\")]", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void AuthenticationUsesOnlyTheSysUserPublicIdentifier()
    {
        var root = FindRepositoryRoot();
        var tokenFactory = Read(root, "backend", "src", "SATAxis.Api", "Security", "JwtTokenFactory.cs");
        var currentUser = Read(root, "backend", "src", "SATAxis.Api", "Security", "CurrentSysUserService.cs");

        Assert.Contains("ClaimTypes.NameIdentifier, user.PublicId.ToString()", tokenFactory, StringComparison.Ordinal);
        Assert.DoesNotContain("ClaimTypes.NameIdentifier, user.Id.ToString()", tokenFactory, StringComparison.Ordinal);
        Assert.Contains("Guid.TryParse(value", currentUser, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void SysRoleBoundaryUsesOneGuidIdentifierAndExplicitDtos()
    {
        var root = FindRepositoryRoot();
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources(root);
        var service = BackendSourceGroupReader.ReadSysSecurityAdministrationServices(root);
        var model = Read(root, "frontend", "src", "features", "sysroles", "sysRolesModel.ts");
        var start = controllers.IndexOf("public sealed class SysRolesController", StringComparison.Ordinal);
        var end = controllers.IndexOf("[Route(\"api/positionlaborroles\")]", start, StringComparison.Ordinal);

        Assert.True(start >= 0 && end > start, "No se pudo aislar SysRolesController.");

        var controller = controllers[start..end];
        Assert.Contains("[HttpGet(\"{id}\")]", controller, StringComparison.Ordinal);
        Assert.Matches(@"Get\s*\(\s*Guid\s+id\b", controller);
        Assert.DoesNotContain("{id:long}", controller, StringComparison.Ordinal);
        Assert.Contains("SysRoleResponse", controller, StringComparison.Ordinal);
        Assert.Contains("SaveSysRoleRequest", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("ActionResult<SysRole>", controller, StringComparison.Ordinal);
        Assert.Contains("x.PublicId == id", service, StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", model, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Record<string, unknown>", model, StringComparison.Ordinal);
        Assert.DoesNotContain("sysRoleId", model, StringComparison.Ordinal);
        Assert.Contains("id: EntityId", model, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void SysUserAndSysGroupBoundariesUsePublicIdentifiersIncludingRelations()
    {
        var root = FindRepositoryRoot();
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources(root);
        var contracts = string.Concat(
            Read(root, "backend", "src", "SATAxis.Application", "Operations", "SysUserResponse.cs"),
            Read(root, "backend", "src", "SATAxis.Application", "Operations", "SaveSysUserRequest.cs"),
            Read(root, "backend", "src", "SATAxis.Application", "Operations", "SysGroupResponse.cs"),
            Read(root, "backend", "src", "SATAxis.Application", "Operations", "SaveSysGroupRequest.cs")
        );
        var service = BackendSourceGroupReader.ReadSysSecurityAdministrationServices(root);
        var types = Read(root, "frontend", "src", "features", "sysusers", "domain", "sysUserTypes.ts");
        var repository = Read(root, "frontend", "src", "features", "sysusers", "api", "sysUsersRepository.ts");
        var presentation = Read(root, "frontend", "src", "features", "sysusers", "domain", "sysUserPresentation.ts");

        var usersStart = controllers.IndexOf("public sealed class SysUsersController", StringComparison.Ordinal);
        var usersEnd = controllers.IndexOf("public sealed record SyncSysUserGroupsRequest", usersStart, StringComparison.Ordinal);
        var groupsStart = controllers.IndexOf("public sealed class SysGroupsController", StringComparison.Ordinal);
        var groupsEnd = controllers.IndexOf("public sealed record SyncSysGroupRolesRequest", groupsStart, StringComparison.Ordinal);

        Assert.True(usersStart >= 0 && usersEnd > usersStart, "No se pudo aislar SysUsersController.");
        Assert.True(groupsStart >= 0 && groupsEnd > groupsStart, "No se pudo aislar SysGroupsController.");

        var usersController = controllers[usersStart..usersEnd];
        var groupsController = controllers[groupsStart..groupsEnd];
        Assert.DoesNotContain("{id:long}", usersController, StringComparison.Ordinal);
        Assert.DoesNotContain("{id:long}", groupsController, StringComparison.Ordinal);
        Assert.Matches(@"Get\s*\(\s*Guid\s+id\b", usersController);
        Assert.Matches(@"Get\s*\(\s*Guid\s+id\b", groupsController);
        Assert.Equal(typeof(IReadOnlyCollection<Guid>), typeof(SATAxis.Application.Operations.SaveSysUserRequest)
            .GetProperty(nameof(SATAxis.Application.Operations.SaveSysUserRequest.SysGroupIds))!.PropertyType);
        Assert.Equal(typeof(IReadOnlyCollection<Guid>), typeof(SATAxis.Application.Operations.SaveSysUserRequest)
            .GetProperty(nameof(SATAxis.Application.Operations.SaveSysUserRequest.SysRoleIds))!.PropertyType);
        Assert.Matches(@"GetSysRoles\s*\(\s*Guid\s+id\b", usersController);
        Assert.Matches(@"SyncSysRoles\s*\(\s*Guid\s+id\b", usersController);
        Assert.DoesNotContain("SysUserExternalAccessGroupsController", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("SysGroupRolesController", controllers, StringComparison.Ordinal);
        Assert.Contains("SysUserResponse", contracts, StringComparison.Ordinal);
        Assert.Contains("SaveSysUserRequest", contracts, StringComparison.Ordinal);
        Assert.Contains("SysGroupResponse", contracts, StringComparison.Ordinal);
        Assert.Contains("SaveSysGroupRequest", contracts, StringComparison.Ordinal);
        Assert.Contains("group.PublicId", service, StringComparison.Ordinal);
        Assert.Contains("requested.Contains(x.PublicId)", service, StringComparison.Ordinal);
        Assert.Contains("id: EntityId", types, StringComparison.Ordinal);
        Assert.Contains("personId: EntityId | null", types, StringComparison.Ordinal);
        Assert.DoesNotContain("Record<string, unknown>", types, StringComparison.Ordinal);
        Assert.DoesNotContain("internalId", presentation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sysGroupIds: EntityId[]", repository, StringComparison.Ordinal);
        Assert.Contains("sysRoleIds: EntityId[]", repository, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void AgileExpirationPolicyBoundaryUsesOnlyPublicSourceIdentifiers()
    {
        var root = FindRepositoryRoot();
        var controller = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "AccessChangeTasksController.cs");
        var policyContract = Read(root, "backend", "src", "SATAxis.Application", "Operations", "AgileExpirationPolicyDto.cs");
        var serviceContract = Read(root, "backend", "src", "SATAxis.Application", "Operations", "IAgileExpirationService.cs");
        var types = Read(root, "frontend", "src", "features", "system-settings", "agileExpirationPolicyTypes.ts");
        var selector = Read(root, "frontend", "src", "features", "system-settings", "components", "AgileExpirationSourceSelector.tsx");

        Assert.Contains("agileexpirationpolicies/{sourceType}/{sourceId}", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("agileexpirationpolicies/{sourceType}/{sourceId:long}", controller, StringComparison.Ordinal);
        Assert.Contains("Guid? SourceId", policyContract, StringComparison.Ordinal);
        Assert.Contains("Guid? sourceId", serviceContract, StringComparison.Ordinal);
        Assert.Contains("sourceId: EntityId | null", types, StringComparison.Ordinal);
        Assert.Contains("id: EntityId", types, StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", selector, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessGovernancePolicyEffectiveBoundaryUsesPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var controller = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "AccessGovernancePoliciesController.cs");
        var contracts = Read(root, "backend", "src", "SATAxis.Application", "Operations", "EffectiveAccessGovernancePolicyDto.cs");

        Assert.Contains("effective/technicalroles/{technicalRoleId}", controller, StringComparison.Ordinal);
        Assert.Contains("effective/technicalpermissions/{technicalPermissionId}", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("effective/technicalroles/{technicalRoleId:long}", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("effective/technicalpermissions/{technicalPermissionId:long}", controller, StringComparison.Ordinal);
        Assert.Contains("IReadOnlyList<Guid> PolicyIds", contracts, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void EnterpriseAndTechnicalAccessLookupBoundariesDoNotExposeNumericIdentifiers()
    {
        var root = FindRepositoryRoot();
        var contracts = Read(root, "backend", "src", "SATAxis.Application", "Lookups", "EnterpriseLookupItem.cs");
        var technicalAccessContracts = Read(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "LaborRoles",
            "TechnicalAccessCatalogItem.cs"
        );
        var picker = Read(root, "frontend", "src", "features", "catalog", "EnterpriseLookupPicker.tsx");

        Assert.Contains("Guid Id", contracts, StringComparison.Ordinal);
        Assert.Contains("Guid? ParentId", contracts, StringComparison.Ordinal);
        Assert.Contains("[property: JsonIgnore] long InternalId", contracts, StringComparison.Ordinal);
        Assert.Contains("[property: JsonIgnore] long InternalId", technicalAccessContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("NumericId", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("NumericId", technicalAccessContracts, StringComparison.Ordinal);
        Assert.Contains("ids: EntityId[]", picker, StringComparison.Ordinal);
        Assert.Contains("export type EntityId = string;", Read(root, "frontend", "src", "shared", "entityId.ts"), StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", picker, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("parentNumericId", picker, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PublicResponseModelsExposeOnlyCanonicalIdProperty()
    {
        var responseTypes = new[]
        {
            typeof(CertificationHierarchyPersonView),
            typeof(EffectiveTechnicalAccess),
            typeof(EnterpriseLookupItem),
            typeof(TechnicalAccessCatalogItem),
            typeof(TechnicalRoleModelReadModel),
            typeof(TechnicalPermissionModelReadModel)
        };

        foreach (var responseType in responseTypes)
        {
            Assert.NotNull(responseType.GetProperty("Id"));
            Assert.Null(responseType.GetProperty("PublicId"));
        }
    }

    [Fact]
    public void OpenApiSchemaExposesLegacyPublicIdOnlyAsCanonicalId()
    {
        var publicIdentifierSchema = new OpenApiSchema { Type = "string", Format = "uuid" };
        var contextualIdentifierSchema = new OpenApiSchema { Type = "string", Format = "uuid" };
        var schema = new OpenApiSchema
        {
            Type = "object",
            Properties = new Dictionary<string, OpenApiSchema>
            {
                ["id"] = new() { Type = "integer", Format = "int64" },
                ["publicId"] = publicIdentifierSchema,
                ["personPublicId"] = contextualIdentifierSchema
            },
            Required = new HashSet<string> { "id", "publicId", "personPublicId" }
        };

        new PublicIdentifierOpenApiSchemaFilter().Apply(schema, null!);

        Assert.Same(publicIdentifierSchema, schema.Properties["id"]);
        Assert.DoesNotContain("publicId", schema.Properties.Keys);
        Assert.Same(contextualIdentifierSchema, schema.Properties["personPublicId"]);
        Assert.Contains("id", schema.Required);
        Assert.DoesNotContain("publicId", schema.Required);
        Assert.Contains("personPublicId", schema.Required);
    }

    [Fact]
    public void OpenApiCanonicalIdSchemaWinsOverLegacyAlias()
    {
        var canonicalIdentifierSchema = new OpenApiSchema { Type = "string", Format = "uuid" };
        var schema = new OpenApiSchema
        {
            Type = "object",
            Properties = new Dictionary<string, OpenApiSchema>
            {
                ["id"] = canonicalIdentifierSchema,
                ["publicId"] = new() { Type = "string", Format = "uuid" }
            },
            Required = new HashSet<string> { "publicId" }
        };

        new PublicIdentifierOpenApiSchemaFilter().Apply(schema, null!);

        Assert.Same(canonicalIdentifierSchema, schema.Properties["id"]);
        Assert.DoesNotContain("publicId", schema.Properties.Keys);
        Assert.Contains("id", schema.Required);
        Assert.DoesNotContain("publicId", schema.Required);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void FrontendDoesNotReadOrDeclareLegacyPublicIdEntityProperty()
    {
        var sourceRoot = Path.Combine(FindRepositoryRoot(), "frontend", "src");
        var sourceFiles = Directory.EnumerateFiles(sourceRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase));
        var memberAccess = new Regex(@"\??\.(?:publicId|PublicId)\b", RegexOptions.CultureInvariant);
        var propertyDeclaration = new Regex(@"^\s*publicId\??\s*:", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        foreach (var sourceFile in sourceFiles)
        {
            var source = File.ReadAllText(sourceFile);
            Assert.DoesNotMatch(memberAccess, source);
            Assert.DoesNotMatch(propertyDeclaration, source);
        }
    }

    [Fact]
    public void EmbeddedOperationalJsonUsesCanonicalIdProperty()
    {
        var root = FindRepositoryRoot();
        var accessChanges = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs");
        var accessImpact = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");

        Assert.DoesNotContain("[\"publicId\"]", accessChanges, StringComparison.Ordinal);
        Assert.DoesNotContain("publicId = task.PublicId", accessImpact, StringComparison.Ordinal);
        Assert.DoesNotContain("person = new { person.Id, person.PublicId }", accessImpact, StringComparison.Ordinal);
        Assert.Contains("person = new { id = person.PublicId }", accessImpact, StringComparison.Ordinal);
    }

    [Fact]
    public void OrganizationDirectoryBoundaryUsesOnlyPublicIdentifiers()
    {
        var getUnits = typeof(IOrganizationDirectoryQueryService).GetMethod(nameof(IOrganizationDirectoryQueryService.GetUnitsAsync));
        Assert.NotNull(getUnits);
        Assert.Equal(
            typeof(Task<IReadOnlyList<OrganizationUnitDirectoryItem>>),
            getUnits.ReturnType);

        var identifierProperties = typeof(OrganizationUnitDirectoryItem)
            .GetProperties()
            .Where(property => property.Name.EndsWith("Id", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(identifierProperties);
        Assert.All(identifierProperties, property =>
            Assert.True(
                property.PropertyType == typeof(Guid) || property.PropertyType == typeof(Guid?),
                $"{property.Name} debe ser Guid público y no {property.PropertyType.Name}."));
    }

    [Fact]
    public void TechnicalAccessCatalogFiltersAcceptOnlyPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var controller = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "TechnicalAccessCatalogController.cs");
        var contracts = Read(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "LaborRoles",
            "ITechnicalAccessCatalogService.cs"
        );

        Assert.Contains("[FromQuery] Guid? businessApplicationId", controller, StringComparison.Ordinal);
        Assert.Contains("[FromQuery] Guid? connectorId", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("ParseIdentifier", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("internalBusinessApplicationId = null", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("internalConnectorId = null", contracts, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void GenericCrudControllerPublishesOnlyEntitiesWithPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var controller = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "CrudController.cs");
        var crudControllerSources = BackendSourceGroupReader.ReadCrudControllerSources(root);
        var operationalControllerSources = BackendSourceGroupReader.ReadOperationalControllerSources(root);
        var resourceConfigs = Read(root, "frontend", "src", "features", "admin", "resourceConfigs.ts");

        Assert.Contains("where TEntity : PublicEntity", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("where TEntity : BaseEntity", controller, StringComparison.Ordinal);
        Assert.Contains("new { id = created.PublicId }", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("created is PublicEntity", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("long id", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("[NonAction]", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("CrudController<SystemParameter>", crudControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("api/systemparameters", crudControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("CrudController<AccessRemediationEvidence>", operationalControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("api/accessremediationevidences", operationalControllerSources, StringComparison.Ordinal);
        Assert.DoesNotContain("resource: 'systemparameters'", resourceConfigs, StringComparison.Ordinal);
        Assert.DoesNotContain("resource: 'accessremediationevidences'", resourceConfigs, StringComparison.Ordinal);

        var observedPermissionsStart = crudControllerSources.IndexOf("public sealed class AccountTechnicalPermissionAssignmentsController", StringComparison.Ordinal);
        var observedRolesStart = crudControllerSources.IndexOf("public sealed class AccountTechnicalRoleAssignmentsController", StringComparison.Ordinal);
        var observedRolesEnd = crudControllerSources.IndexOf("[Route(\"api/personorganizationalassignments\")]", observedRolesStart, StringComparison.Ordinal);
        Assert.True(observedPermissionsStart >= 0 && observedRolesStart > observedPermissionsStart && observedRolesEnd > observedRolesStart);

        foreach (var observedController in new[]
                 {
                     crudControllerSources[observedPermissionsStart..observedRolesStart],
                     crudControllerSources[observedRolesStart..observedRolesEnd]
        })
        {
            Assert.Contains("ReadOnlyPublicDtoController<", observedController, StringComparison.Ordinal);
            Assert.DoesNotContain("[HttpPost", observedController, StringComparison.Ordinal);
            Assert.DoesNotContain("[HttpPut", observedController, StringComparison.Ordinal);
            Assert.DoesNotContain("[HttpDelete", observedController, StringComparison.Ordinal);
            Assert.DoesNotContain("long id", observedController, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PublicGuidRoutesUseModelBindingAndRejectEmptyIdentifiersInSpanish()
    {
        var root = FindRepositoryRoot();
        var controllersDirectory = Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers");
        var constrainedRoutes = Directory.EnumerateFiles(controllersDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(":guid}", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();
        var program = Read(root, "backend", "src", "SATAxis.Api", "Program.cs");
        var validationFilter = Read(root, "backend", "src", "SATAxis.Api", "Validation", "FluentValidationActionFilter.cs");

        Assert.Empty(constrainedRoutes);
        Assert.Contains("InvalidModelStateResponseFactory", program, StringComparison.Ordinal);
        Assert.Contains("El identificador público no es válido.", program, StringComparison.Ordinal);
        Assert.Contains("publicId == Guid.Empty", validationFilter, StringComparison.Ordinal);
        Assert.Contains("El identificador público no puede ser un GUID vacío.", validationFilter, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenApiRemovesNumericIdentifiersButKeepsPublicAndOperationalFields()
    {
        var schema = new Microsoft.OpenApi.Models.OpenApiSchema
        {
            Properties = new Dictionary<string, Microsoft.OpenApi.Models.OpenApiSchema>
            {
                ["id"] = new() { Type = "integer", Format = "int64" },
                ["personId"] = new() { Type = "integer", Format = "int64" },
                ["personPublicId"] = new() { Type = "string", Format = "uuid" },
                ["correlationId"] = new() { Type = "string" },
                ["annotationNumber"] = new() { Type = "integer", Format = "int32" }
            }
        };

        new SATAxis.Api.OpenApi.PublicIdentifierOpenApiSchemaFilter().Apply(schema, null!);

        Assert.DoesNotContain("id", schema.Properties.Keys);
        Assert.DoesNotContain("personId", schema.Properties.Keys);
        Assert.Contains("personPublicId", schema.Properties.Keys);
        Assert.Contains("correlationId", schema.Properties.Keys);
        Assert.Contains("annotationNumber", schema.Properties.Keys);
    }

    [Fact]
    public void SharedIdentifierResolverAcceptsOnlyPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var resolver = BackendSourceGroupReader.ReadInfrastructureServiceSources(root);

        Assert.Contains("Guid? publicId", resolver, StringComparison.Ordinal);
        Assert.Contains("Guid publicId", resolver, StringComparison.Ordinal);
        Assert.DoesNotContain("long? numericId", resolver, StringComparison.Ordinal);
        Assert.DoesNotContain("long numericId", resolver, StringComparison.Ordinal);
        Assert.DoesNotContain("where TEntity : BaseEntity", resolver, StringComparison.Ordinal);
        Assert.Contains("campaignInternalId", resolver, StringComparison.Ordinal);
        Assert.Contains("runInternalId", resolver, StringComparison.Ordinal);
        Assert.DoesNotContain("campaignNumericId", resolver, StringComparison.Ordinal);
        Assert.DoesNotContain("runNumericId", resolver, StringComparison.Ordinal);
    }

    [Fact]
    public void InternalOperationSnapshotsUseExplicitInternalIdentifierNames()
    {
        var root = FindRepositoryRoot();
        var connectorContracts = Read(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "Operations",
            "ConnectorOperationConfigurationModel.cs"
        );
        var technicalAccessContracts = string.Concat(
            Read(
                root,
                "backend",
                "src",
                "SATAxis.Application",
                "TechnicalAccess",
                "TechnicalRoleOperationModel.cs"
            ),
            Read(
                root,
                "backend",
                "src",
                "SATAxis.Application",
                "TechnicalAccess",
                "TechnicalPermissionOperationModel.cs"
            )
        );
        var snapshots = Read(root, "backend", "src", "SATAxis.Application", "Operations", "AccessChangeSnapshotJson.cs");
        var application = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs");

        Assert.Contains("[property: JsonIgnore] long? InternalId", connectorContracts, StringComparison.Ordinal);
        Assert.Contains("[property: JsonIgnore] long? InternalId", technicalAccessContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("NumericId", connectorContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("NumericId", technicalAccessContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("NumericId", snapshots, StringComparison.Ordinal);
        Assert.Contains("ReadNullableLong(operationJson, \"InternalId\"", application, StringComparison.Ordinal);
        Assert.Contains("ReadNullableLong(resourceJson, \"InternalId\"", application, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileReadModelsAndSnapshotsUseExplicitInternalIdentifierNames()
    {
        var root = FindRepositoryRoot();
        var agile = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AgileEnterpriseService.cs");
        var impact = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");

        Assert.DoesNotContain("NumericId", agile, StringComparison.Ordinal);
        Assert.Contains("InternalId = model.InternalId", agile, StringComparison.Ordinal);
        Assert.Contains("ReadSnapshotLong(proposed, \"InternalId\"", impact, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void SharedFrontendCacheUtilitiesAcceptOnlyPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var cache = Read(root, "frontend", "src", "shared", "utils", "domainCachePatch.ts");
        var patchHook = Read(root, "frontend", "src", "shared", "hooks", "usePatchDomainCache.ts");
        var invalidationHook = Read(root, "frontend", "src", "shared", "hooks", "useInvalidateDomain.ts");

        Assert.Contains("ItemMatcher<T> | EntityId", cache, StringComparison.Ordinal);
        Assert.Contains("idToRemove: EntityId", cache, StringComparison.Ordinal);
        Assert.Contains("const itemId = item.id;", cache, StringComparison.Ordinal);
        Assert.DoesNotContain("item.publicId", cache, StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", cache, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("item._id", cache, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ItemMatcher<T> | EntityId", patchHook, StringComparison.Ordinal);
        Assert.Contains("idToRemove: EntityId", patchHook, StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", invalidationHook, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void TechnicalRoleOwnsPermissionCompositionAndPermissionEditorIsReadOnly()
    {
        var root = FindRepositoryRoot();
        var contracts = string.Concat(
            Read(
                root,
                "backend",
                "src",
                "SATAxis.Application",
                "TechnicalAccess",
                "TechnicalPermissionModelReadModel.cs"
            ),
            Read(
                root,
                "backend",
                "src",
                "SATAxis.Application",
                "TechnicalAccess",
                "SaveTechnicalPermissionModelRequest.cs"
            )
        );
        var service = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.cs");
        var hook = Read(root, "frontend", "src", "features", "business-applications", "hooks", "useApplicationTechnicalPermissions.ts");
        var model = Read(root, "frontend", "src", "features", "business-applications", "domain", "applicationTechnicalPermissionModel.ts");

        Assert.Contains("IReadOnlyList<Guid> TechnicalRoleIds", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("IReadOnlyList<Guid>? TechnicalRoleIds", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("SyncPermissionRolesAsync", service, StringComparison.Ordinal);
        Assert.Contains("technicalRoleIds", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalRoleIds: draft.roleIds", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("api.create<AnyRecord>('technicalrolepermissions'", hook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("api.update<AnyRecord>('technicalrolepermissions'", hook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("api.remove('technicalrolepermissions'", hook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("numericId", hook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("numberId", hook, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id: permission?.id ? String(permission.id) : undefined", model, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void BusinessApplicationBoundaryUsesPublicIdentifiersForItsWholeDetail()
    {
        var root = FindRepositoryRoot();
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources(root);
        var technicalAccessController = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "TechnicalAccessModelsController.cs");
        var contracts = Read(root, "backend", "src", "SATAxis.Application", "Operations", "SaveBusinessApplicationRequest.cs");
        var repository = Read(root, "frontend", "src", "features", "business-applications", "api", "businessApplicationRepository.ts");
        var records = Read(root, "frontend", "src", "features", "business-applications", "domain", "businessApplicationRecords.ts");
        var applicationId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var platformId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var personId = Guid.Parse("30000000-0000-0000-0000-000000000003");
        var serialized = JsonSerializer.Serialize(new BusinessApplication
        {
            PublicId = applicationId,
            TechnicalPlatformPublicIds = [platformId],
            FunctionalOwnerPersonId = 92,
            FunctionalOwnerPersonPublicId = personId
        });
        using var serializedDocument = JsonDocument.Parse(serialized);

        Assert.Contains("SaveBusinessApplicationRequest", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("TechnicalPlatformIds", contracts, StringComparison.Ordinal);
        Assert.Contains("{id}/connectors/{connectorId}", controllers, StringComparison.Ordinal);
        Assert.Contains("{id}/effectiveaccess", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("api/businessapplicationconnectors", controllers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("api/businessapplicationtechnicalplatforms", controllers, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("applications/{id}", technicalAccessController, StringComparison.Ordinal);
        Assert.Contains("/api/technicalaccessmodels/applications/${businessApplicationId}", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("businessapplicationtechnicalplatforms", repository, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("api.list<AnyRecord>('technicalrolepermissions'", repository, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("numberId", records, StringComparison.Ordinal);
        Assert.Equal(
            platformId,
            serializedDocument.RootElement.GetProperty("technicalPlatformIds")[0].GetGuid());
        Assert.Equal(
            personId,
            serializedDocument.RootElement.GetProperty("functionalOwnerPersonId").GetGuid());
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void AccessRemediationOperationalBoundaryUsesPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var controller = BackendSourceGroupReader.ReadOperationalControllerSources(root);
        var operationalRow = Read(root, "backend", "src", "SATAxis.Application", "Operations", "AccessRemediationOperationalRow.cs");
        var model = Read(root, "frontend", "src", "features", "access-change-tasks", "domain", "accessRemediationTask.types.ts");
        var hook = Read(root, "frontend", "src", "features", "access-change-tasks", "hooks", "useAccessRemediationTaskActions.ts");

        var start = controller.IndexOf("public sealed class AccessRemediationTasksController", StringComparison.Ordinal);
        var end = controller.IndexOf("[Route(\"", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "No se pudo aislar AccessRemediationTasksController.");
        var remediationController = controller[start..end];

        Assert.Contains("{id}/assign/{responsibleSysUserId}", remediationController, StringComparison.Ordinal);
        Assert.Contains("{id}/queue", remediationController, StringComparison.Ordinal);
        Assert.DoesNotContain("{id:long}", remediationController, StringComparison.Ordinal);
        Assert.DoesNotContain("CrudController<AccessRemediationTask>", remediationController, StringComparison.Ordinal);
        Assert.DoesNotContain("long NumericId", operationalRow, StringComparison.Ordinal);
        Assert.Contains("Guid? ExecutionQueueItemId", operationalRow, StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", model, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("task.numericId", hook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Number(actionForm.responsibleSysUserId)", hook, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessImpactHttpBoundariesProjectOnlyPublicIdentifiers()
    {
        Assert.Equal(typeof(Guid?), typeof(AccessImpactOperationResponse).GetProperty(nameof(AccessImpactOperationResponse.TechnicalRoleId))!.PropertyType);
        Assert.Equal(typeof(Guid?), typeof(AccessImpactOperationResponse).GetProperty(nameof(AccessImpactOperationResponse.AccountId))!.PropertyType);
        Assert.Equal(typeof(Guid?), typeof(AccessImpactOperationResponse).GetProperty(nameof(AccessImpactOperationResponse.ConnectorId))!.PropertyType);
        Assert.Equal(typeof(Guid?), typeof(AccessImpactOperationResponse).GetProperty(nameof(AccessImpactOperationResponse.AccessRemediationTaskId))!.PropertyType);
        Assert.DoesNotContain(typeof(AccessImpactOperationResponse).GetProperties(), property => property.PropertyType == typeof(long) || property.PropertyType == typeof(long?));

        var root = FindRepositoryRoot();
        var persons = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "PersonsController.cs");
        var agile = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "AgileGovernanceController.cs");
        var crudControllerSources = BackendSourceGroupReader.ReadCrudControllerSources(root);
        Assert.Contains("_accessCatalogBoundary.ToResponseAsync(result, cancellationToken)", persons, StringComparison.Ordinal);
        Assert.Contains("_accessCatalogBoundary.ToResponseAsync(result, cancellationToken)", agile, StringComparison.Ordinal);
        Assert.Contains("_accessCatalogBoundary.ToResponseAsync(result, cancellationToken)", crudControllerSources, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccessImpactBoundaryMapsPublicIdsAndRemovesInternalDetailIds()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"access-impact-public-boundary-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var role = new TechnicalRole { PublicId = Guid.NewGuid(), Code = "ROL", Name = "Rol" };
        var account = new Account { PublicId = Guid.NewGuid(), Username = "usuario" };
        var platform = new TechnicalPlatform { Id = 2001, PublicId = Guid.NewGuid(), Code = "PLAT", Name = "Plataforma" };
        var technicalConnection = new TechnicalConnection
        {
            Id = 2002,
            PublicId = Guid.NewGuid(),
            Code = "CONNECTION",
            Name = "Conexión",
            TechnicalPlatformId = 2001
        };
        var connector = new Connector
        {
            Id = 2003,
            PublicId = Guid.NewGuid(),
            Code = "CON",
            Name = "Conector",
            TechnicalConnectionId = 2002
        };
        var task = new AccessRemediationTask { PublicId = Guid.NewGuid() };
        db.AddRange(role, account, platform, technicalConnection, connector, task);
        await db.SaveChangesAsync();

        var internalResult = new AccessImpactResultDto(
            true,
            "Correcto",
            new[]
            {
                new AccessImpactOperationDto(
                    "GrantTechnicalRole", role.Id, role.Code, role.Name, account.Id, account.Username,
                    connector.Id, connector.Code, "Direct", true, true, true, false, "Completed", "Correcto",
                    string.Empty, task.Id, string.Empty)
            },
            new Dictionary<string, object?>
            {
                ["personId"] = 123L,
                ["generatedTasks"] = 1,
                ["nested"] = new Dictionary<string, object?> { ["accountId"] = account.Id, ["status"] = "Completed" }
            }, new PolicyAccessReconciliationResult(Guid.NewGuid(), "Persona de prueba", "TasksReused",
                "Se conservó la tarea existente sin afirmar convergencia.", 1, 0, 1, 0, "NotChecked",
                [new PolicyAccessReconciliationTaskReference(task.PublicId, role.Name, "Grant", "PendingApproval", false)], [], []));

        var response = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(internalResult);
        var operation = Assert.Single(response.Operations);
        Assert.Equal(role.PublicId, operation.TechnicalRoleId);
        Assert.Equal(account.PublicId, operation.AccountId);
        Assert.Equal(connector.PublicId, operation.ConnectorId);
        Assert.Equal(task.PublicId, operation.AccessRemediationTaskId);
        Assert.Equal(internalResult.Reconciliation, response.Reconciliation);
        Assert.Equal(task.PublicId, Assert.Single(response.Reconciliation!.Tasks).TaskId);
        Assert.DoesNotContain("personId", response.Details.Keys);
        Assert.Equal(1L, response.Details["generatedTasks"]);
        var nested = Assert.IsType<Dictionary<string, object?>>(response.Details["nested"]);
        Assert.DoesNotContain("accountId", nested.Keys);
        Assert.Equal("Completed", nested["status"]);
    }

    [Fact]
    public void ScheduledQueueRunningItemsReferenceJobsByPublicId()
    {
        Assert.Equal(typeof(Guid), typeof(ScheduledRunningItemDto).GetProperty(nameof(ScheduledRunningItemDto.Id))!.PropertyType);
        Assert.Equal(typeof(Guid?), typeof(ScheduledRunningItemDto).GetProperty(nameof(ScheduledRunningItemDto.ScheduledJobId))!.PropertyType);
        Assert.DoesNotContain(typeof(ScheduledRunningItemDto).GetProperties(), property => property.PropertyType == typeof(long) || property.PropertyType == typeof(long?));
    }

    [Fact]
    public void DemoDataStatusReferencesQueueItemsByPublicId()
    {
        var property = typeof(DemoDataStatusDto).GetProperty(nameof(DemoDataStatusDto.ExecutionQueueItemId));

        Assert.NotNull(property);
        Assert.Equal(typeof(Guid?), property.PropertyType);
    }

    [Fact]
    public void InternalOperationalDtoIdentifiersAreExplicitAndNotSerializable()
    {
        var types = new[]
        {
            typeof(EnqueueExecutionRequest),
            typeof(ExecutionQueueLeaseLostException),
            typeof(AutomatedRemediationResultDto),
            typeof(AccessImpactOperationDto)
        };
        var numericIdentifiers = types
            .SelectMany(type => type.GetProperties())
            .Where(property => property.PropertyType == typeof(long) || property.PropertyType == typeof(long?))
            .ToArray();

        Assert.All(numericIdentifiers, property =>
        {
            Assert.StartsWith("Internal", property.Name, StringComparison.Ordinal);
            Assert.NotNull(property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true).SingleOrDefault());
        });
    }

    [Fact]
    public void ExecutiveDashboardBoundaryUsesOnlyPublicIdentifiers()
    {
        var root = FindRepositoryRoot();
        var service = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "ExecutiveDashboardQueryService.cs");

        Assert.DoesNotContain("numericId", service, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("campaign.PublicId", service, StringComparison.Ordinal);
        Assert.Contains("item.PublicId", service, StringComparison.Ordinal);
        Assert.Contains("deviation.PublicId", service, StringComparison.Ordinal);
        Assert.Contains("connector.PublicId", service, StringComparison.Ordinal);
        Assert.Contains("platform.PublicId", service, StringComparison.Ordinal);
        Assert.Contains("job.PublicId", service, StringComparison.Ordinal);
    }

    [Fact]
    public void CertificationReadsHidePublicIdentifiersFromOtherCompanies()
    {
        var root = FindRepositoryRoot();
        var campaignService = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs");
        var legacyService = BackendSourceGroupReader.ReadInfrastructureServiceSources(root);

        Assert.Contains("var campaign = await FindAccessibleCampaignAsync(campaignId, cancellationToken);", campaignService, StringComparison.Ordinal);
        Assert.Contains("where !run.IsDeleted && (administrator || campaign.CompanyId == actorCompanyId)", campaignService, StringComparison.Ordinal);
        Assert.Contains(
            "ResolveItemAsync(itemId, useTracking: false, cancellationToken)",
            legacyService,
            StringComparison.Ordinal);
        Assert.Contains("&& (administrator || campaign.CompanyId == actorCompanyId)", legacyService, StringComparison.Ordinal);
    }

    private static object CreatePublicContractSample(Type type)
    {
        var constructor = Assert.Single(type.GetConstructors());
        var arguments = constructor.GetParameters().Select(parameter =>
        {
            var parameterType = parameter.ParameterType;
            if (Nullable.GetUnderlyingType(parameterType) is not null) return null;
            if (parameterType == typeof(Guid)) return Guid.Parse("30000000-0000-4000-8000-000000000001");
            if (parameterType == typeof(string)) return "valor";
            if (parameterType == typeof(DateTimeOffset)) return DateTimeOffset.Parse("2026-08-24T12:00:00Z");
            if (parameterType == typeof(DateTime)) return DateTime.Parse("2026-08-24T12:00:00Z");
            if (parameterType == typeof(byte[])) return Array.Empty<byte>();
            if (parameterType.IsGenericType
                && parameterType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
            {
                return Array.CreateInstance(parameterType.GetGenericArguments()[0], 0);
            }
            if (parameterType.IsValueType) return Activator.CreateInstance(parameterType);
            throw new InvalidOperationException($"No se pudo construir una muestra pública para {type.Name}.{parameter.Name}.");
        }).ToArray();
        return constructor.Invoke(arguments);
    }

    private static void AssertNoNumericIdentifierValues(
        JsonElement element,
        string path
    )
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var propertyPath = $"{path}.{property.Name}";
                Assert.False(
                    IsIdentifierName(property.Name) && property.Value.ValueKind == JsonValueKind.Number,
                    $"{propertyPath} serializó un identificador numérico.");
                AssertNoNumericIdentifierValues(property.Value, propertyPath);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                AssertNoNumericIdentifierValues(item, $"{path}[{index}]");
                index++;
            }
        }
    }

    private static bool IsIdentifierName(string name)
    {
        return name.Equals("id", StringComparison.OrdinalIgnoreCase)
           || name.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
           || name.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNumericType(Type type)
    {
        var candidate = Nullable.GetUnderlyingType(type) ?? type;
        return candidate == typeof(byte)
               || candidate == typeof(short)
               || candidate == typeof(int)
               || candidate == typeof(long)
               || candidate == typeof(sbyte)
               || candidate == typeof(ushort)
               || candidate == typeof(uint)
               || candidate == typeof(ulong);
    }

    private static void AssertManifestDecision(
        IEnumerable<ManifestRow> rows,
        string entity,
        bool expected
    )
    {
        Assert.Equal(expected, Assert.Single(rows, row => row.Entity == entity).HasPublicId);
    }

    private static ManifestRow[] ReadManifestRows(string root)
    {
        var document = Read(root, "docs", "refactor-identificadores-publicos-e-internos.md");
        var manifestStart = document.IndexOf("### 16.2 Seguridad y administración interna", StringComparison.Ordinal);
        var manifestEnd = document.IndexOf("### 16.11 Inventario de contratos y consumidores actuales", StringComparison.Ordinal);
        Assert.True(manifestStart >= 0 && manifestEnd > manifestStart, "El manifiesto aprobado no pudo localizarse en la documentación.");
        return Regex.Matches(
                document[manifestStart..manifestEnd],
                @"^\| `(?<entity>[A-Za-z0-9_]+)` \| `(?<dbset>[A-Za-z0-9_]+)` \| [^|]+ \| [^|]+ \| [^|]+ \| [^|]+ \| [^|]+ \| (?<publicId>Sí|No) \|",
                RegexOptions.Multiline)
            .Select(match => new ManifestRow(match.Groups["entity"].Value, match.Groups["dbset"].Value, match.Groups["publicId"].Value == "Sí"))
            .ToArray();
    }

    private static string Read(
        string root,
        params string[] parts
    )
    {
        return File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }

    private sealed record ManifestRow(
        string Entity,
        string DbSet,
        bool HasPublicId
    );
    private sealed record PersistedEntity(
        string Entity,
        string DbSet
    );
}
