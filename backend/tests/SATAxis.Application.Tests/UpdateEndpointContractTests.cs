using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

/// <summary>Inspecciona las acciones registradas por MVC, incluidas rutas y atributos heredados; no fuentes de frontend.</summary>
public sealed class UpdateEndpointContractTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    [Fact]
    public async Task EveryPublishedPutAndUpdateAliasUsesAnExplicitVersionedContract()
    {
        await using var app = Application();
        var actions = Actions(app);
        var writes = actions.Where(x => Verbs(x).Contains("PUT") || IsUpdateAlias(x)).ToArray();
        Assert.NotEmpty(writes);
        var invalid = writes.Where(x => !IsBlockedLegacyAction(x)
            && (Body(x) is not { } body || !typeof(PutRequest).IsAssignableFrom(body)))
            .Select(Describe).ToArray();
        Assert.True(invalid.Length == 0, "Ediciones sin contrato PUT propio: " + string.Join("; ", invalid));
    }

    [Fact]
    public async Task EveryPatchHasAnExplicitPutAuthorityAndAliasesKeepTheSameContract()
    {
        await using var app = Application(); var actions = Actions(app);
        var puts = actions.Where(x => Verbs(x).Contains("PUT")).ToArray();
        foreach (var patch in actions.Where(x => Verbs(x).Contains("PATCH")))
        {
            var put = Assert.Single(puts.Where(x => Route(x) == Route(patch)));
            var authority = Body(put); Assert.NotNull(authority);
            Assert.Equal(Authorization(put), Authorization(patch));
            Assert.True(typeof(PutRequest).IsAssignableFrom(authority), Describe(patch));
            var input = Body(patch); Assert.NotNull(input);
            Assert.True(input == typeof(JsonElement)
                || (input.IsGenericType && input.GetGenericTypeDefinition() == typeof(PatchRequest<>)
                    && input.GetGenericArguments()[0] == authority), Describe(patch));
        }
        foreach (var alias in actions.Where(IsUpdateAlias))
        {
            // G16 conserva este comando versionado por conjunto de claves, no un PUT de recurso.
            if (alias.ControllerTypeInfo.AsType() == typeof(EnterpriseConfigurationController)
                && alias.MethodInfo.Name == nameof(EnterpriseConfigurationController.Update)) continue;
            var route = Route(alias)[..^"/update".Length];
            var matches = puts.Where(x => Route(x) == route).ToArray();
            Assert.True(matches.Length == 1, "Alias sin autoridad PUT única: " + Describe(alias));
            var put = matches[0];
            Assert.Equal(Body(put), Body(alias));
            Assert.Equal(Authorization(put), Authorization(alias));
        }
    }

    [Fact]
    public async Task EvidencePackagesAndDeliveryRecordsDoNotPublishUserRoutes()
    {
        await using var app = Application();
        string[] resources = ["api/certificationevidencepackages", "api/certificationevidencepackageitems", "api/notifications"];

        Assert.DoesNotContain(Actions(app), action =>
        {
            var route = action.AttributeRouteInfo?.Template;
            return resources.Any(resource => route == resource || route?.StartsWith(resource + "/", StringComparison.Ordinal) == true);
        });
    }

    [Fact]
    public async Task ReadOnlyResourcesDoNotPublishInheritedEditionRoutes()
    {
        await using var app = Application();
        var readOnly = new[]
        {
            typeof(SoDViolationsController), typeof(TechnicalAccessResourcesController), typeof(AccessDeviationsController),
            typeof(AuditLogsController), typeof(ConnectorRunLogsController), typeof(ExecutionQueueController),
            typeof(ExecutionQueueItemLogsController), typeof(ExecutionQueueItemResourcesController),
            typeof(AccessReconciliationResultsController), typeof(AccessReconciliationRunsController),
            typeof(CertificationCampaignEventsController), typeof(CertificationCampaignRunsController),
            typeof(AccountDiscoveryExecutionsController), typeof(AccountDiscoveryObservationsController),
            typeof(AccountOwnershipResolutionsController),
            typeof(CertificationItemsController), typeof(CertificationItemAnnotationsController),
            typeof(MatrixTemplateFieldsController), typeof(MatrixImportBatchesController), typeof(MatrixImportChangesController),
            typeof(MatrixImportCommitsController), typeof(MatrixImportFilesController), typeof(MatrixImportRowsController),
            typeof(MatrixImportWarningsController)
        };
        Assert.DoesNotContain(Actions(app), x => readOnly.Contains(x.ControllerTypeInfo.AsType())
            // Configuración del Worker no es edición del historial de la cola.
            && Route(x) is not "api/executionqueue/settings" and not "api/executionqueue/settings/update"
            && (Verbs(x).Any(v => v is "PUT" or "PATCH") || IsUpdateAlias(x)));
    }

    [Fact]
    public async Task PutContractsRejectUnmappedMembersAndRequireEveryBusinessValue()
    {
        await using var app = Application();
        var types = Actions(app).Where(x => Verbs(x).Contains("PUT")).Select(Body)
            .OfType<Type>().Where(x => typeof(PutRequest).IsAssignableFrom(x)).Distinct().ToArray();
        Assert.NotEmpty(types);
        var failures = new List<string>();
        foreach (var type in types)
        {
            var info = Json.GetTypeInfo(type);
            if (info.UnmappedMemberHandling != JsonUnmappedMemberHandling.Disallow)
                failures.Add($"{type.Name}: admite propiedades ajenas");
            foreach (var property in info.Properties.Where(x => x.Set is not null && x.Get is not null && !x.IsRequired))
            {
                // Metadata opcional del comando, no atributo de la entidad.
                if (property.Name == "operationReason") continue;
                if (property.AttributeProvider is MemberInfo member
                    && member.GetCustomAttribute<UpdateRequestMetadataAttribute>() is not null) continue;
                // Preparar receptores es una instrucción adicional, no estado de la Cuenta.
                // Omitirla conserva los vínculos; los atributos y deltas completos siguen siendo obligatorios.
                if (type == typeof(SaveAccountModelRequest) && property.Name == "preparation") continue;
                // La acción del Usuario sólo se indica para Baja o eliminación con vínculo.
                if (property.Name == "linkedUserAction" && (type == typeof(PutPersonRequest)
                    || type == typeof(PutPersonProfileRequest))) continue;
                // La fecha en el perfil del árbol se admite para solicitar la Baja y se conserva si se omite.
                if (type == typeof(PutPersonProfileRequest) && property.Name == "terminationDate") continue;
                if (property.Name == "reason" && (type == typeof(PutCertificationCampaignScheduleRequest)
                    || type == typeof(PutConnectorOperationsRequest))) continue;
                // Entrada opcional de reemplazo: omitir credenciales conserva los secretos actuales.
                if (type == typeof(PutTechnicalConnectionRequest) && property.Name == "credentials") continue;
                // La omisión conserva las concesiones actuales del rol.
                if (type == typeof(PutSysRoleRequest) && property.Name == "resourcePermissionKeys") continue;
                // La deserialización de CM exige la colección o su representación singular anterior.
                if (type == typeof(PutActionGovernancePolicyRequest) && property.Name is "operationType" or "operationTypes") continue;
                var required = (property.AttributeProvider as MemberInfo)?.GetCustomAttribute<System.ComponentModel.DataAnnotations.RequiredAttribute>();
                // Required sobre referencias rechaza el null/valor vacío omitido en el modelo MVC;
                // en un tipo valor no evita que la omisión se convierta silenciosamente en false/0.
                if (required is null || property.PropertyType.IsValueType)
                    failures.Add($"{type.Name}.{property.Name}: omisión indistinguible de un valor predeterminado");
            }
        }
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Fact]
    public async Task ExplicitLegacyRejectionsNeverCallPersistenceForPutOrPostAlias()
    {
        // Dependencias nulas: cualquier intento de resolver, guardar o publicar una operación falla.
        var account = new AccountsController(null!, null!, null!, null!);
        Assert.IsType<BadRequestObjectResult>((await account.Update(Guid.NewGuid(), null!, default)).Result);
        Assert.IsType<BadRequestObjectResult>((await account.UpdateViaPost(Guid.NewGuid(), null!, default)).Result);
        var position = new OrganizationUnitPositionsController(null!, null!, null!, null!);
        Assert.IsType<BadRequestObjectResult>((await position.Update(Guid.NewGuid(), null!, default)).Result);
        Assert.IsType<BadRequestObjectResult>((await position.UpdateViaPost(Guid.NewGuid(), null!, default)).Result);
        var assignment = new PersonAdditionalLaborRoleAssignmentsController(null!, null!, null!, null!, null!);
        Assert.IsType<ConflictObjectResult>((await assignment.Update(Guid.NewGuid(), null!, default)).Result);
        Assert.IsType<ConflictObjectResult>((await assignment.UpdateViaPost(Guid.NewGuid(), null!, default)).Result);
    }

    private static WebApplication Application()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(CompaniesController).Assembly.GetName().Name, EnvironmentName = "Testing" });
        builder.Configuration.Sources.Clear();
        builder.Services.AddControllers().AddApplicationPart(typeof(CompaniesController).Assembly);
        return builder.Build();
    }

    [Fact]
    public async Task PublishedUpdateRouteInventoryHasNoDuplicateVerbAndTemplate()
    {
        await using var app = Application();
        var writes = Actions(app).Where(x => Verbs(x).Any(v => v is "PUT" or "PATCH") || IsUpdateAlias(x)).ToArray();
        var entries = writes.SelectMany(action => Verbs(action).Select(verb => new { Verb = verb, Route = Route(action), Action = action })).ToArray();
        var duplicates = entries.GroupBy(x => (x.Verb, x.Route)).Where(x => x.Count() != 1).Select(x => $"{x.Key.Verb} {x.Key.Route}").ToArray();
        Assert.True(duplicates.Length == 0, "Rutas duplicadas: " + string.Join("; ", duplicates));
        foreach (var entry in entries.OrderBy(x => x.Route).ThenBy(x => x.Verb))
            output.WriteLine(Describe(entry.Action));
        output.WriteLine($"Inventario MVC: {entries.Count(x => x.Verb == "PUT")} PUT; {entries.Count(x => x.Verb == "PATCH")} PATCH; {entries.Count(x => x.Verb == "POST")} POST /update.");
    }
    private static ControllerActionDescriptor[] Actions(WebApplication app) => app.Services
        .GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<ControllerActionDescriptor>().ToArray();
    private static IEnumerable<string> Verbs(ControllerActionDescriptor action) => action.ActionConstraints?
        .OfType<HttpMethodActionConstraint>().SelectMany(x => x.HttpMethods) ?? [];
    private static string Route(ControllerActionDescriptor action) => (action.AttributeRouteInfo?.Template ?? "").Trim('/').ToLowerInvariant();
    private static bool IsUpdateAlias(ControllerActionDescriptor action) => Verbs(action).Contains("POST") && Route(action).EndsWith("/update", StringComparison.Ordinal);
    private static Type? Body(ControllerActionDescriptor action) => action.Parameters.SingleOrDefault(x => x.BindingInfo?.BindingSource == BindingSource.Body)?.ParameterType;
    private static string Describe(ControllerActionDescriptor action) => $"{string.Join('/', Verbs(action))} {Route(action)} ({Body(action)?.Name ?? "sin cuerpo"})";
    private static string[] Authorization(ControllerActionDescriptor action)
    {
        Assert.DoesNotContain(action.EndpointMetadata, value => value is IAllowAnonymous);
        var policies = action.EndpointMetadata.OfType<IAuthorizeData>().Select(value =>
            $"{value.Policy}|{string.Join(',', (value.Roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order())}|{value.AuthenticationSchemes}")
            .Distinct().Order().ToArray();
        Assert.NotEmpty(policies);
        return policies;
    }
    private static bool IsBlockedLegacyAction(ControllerActionDescriptor action) =>
        (action.ControllerTypeInfo.AsType() == typeof(AccountsController)
            || action.ControllerTypeInfo.AsType() == typeof(OrganizationUnitPositionsController)
            || action.ControllerTypeInfo.AsType() == typeof(PersonAdditionalLaborRoleAssignmentsController))
        && action.MethodInfo.Name is "Update" or "UpdateViaPost";
}
