using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Default;

public sealed partial class DefaultTestDataSet
{
    private async Task SeedDocumentedLocalScenarioAsync(
        TestDataManifest manifest,
        Connector connector,
        IReadOnlyDictionary<string, LaborRole> laborRoleByCode,
        IReadOnlyList<Account> personAccounts,
        DateTimeOffset loadedAt,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken
    )
    {
        await progress.ReportAsync(new TestDataProgressUpdate(
            90,
            90,
            100,
            "Incorporando las aplicaciones y permisos documentados de la instalación local"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);

        var applicationDefinitions = new[]
        {
            new DocumentedApplicationDefinition("452-Intranet", "452-Intranet"),
            new DocumentedApplicationDefinition("516-Gestar", "516-Gestar"),
            new DocumentedApplicationDefinition("523-Factoring", "523-Factoring"),
            new DocumentedApplicationDefinition("570-TM", "570-TM"),
            new DocumentedApplicationDefinition("629-Tarjetas Web", "629-Tarjetas Web"),
            new DocumentedApplicationDefinition("639-Mundo Bancor", "639-Mundo Bancor"),
            new DocumentedApplicationDefinition("723-Tablero de Control Cliente Unico", "723-Tablero de Control Cliente Unico"),
            new DocumentedApplicationDefinition("754-MERCAP-Unitrade Web Sucursales", "754-MERCAP-Unitrade Web Sucursales"),
            new DocumentedApplicationDefinition("760-Débito Directo", "760-Débito Directo"),
            new DocumentedApplicationDefinition("811-Workplace", "811-Workplace"),
            new DocumentedApplicationDefinition("812-I-Sol", "812-I-Sol"),
            new DocumentedApplicationDefinition("AD_EMPRESARIAL", "AD Empresarial"),
            new DocumentedApplicationDefinition("Internet", "Internet")
        };
        var applications = applicationDefinitions.Select(definition => new BusinessApplication
        {
            PublicId = TestDataPublicIds.For<BusinessApplication>(definition.Code),
            Code = definition.Code,
            Name = definition.Name,
            Criticality = "Medium",
            Status = "Active",
            CertificationFrequency = "OnDemand"
        }).ToList();
        await AddAndTrackAsync(manifest, applications, cancellationToken);
        var applicationByCode = applications.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var application in applications)
        {
            await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, new BusinessApplicationConnector
            {
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
            }, cancellationToken);
        }

        var permissionDefinitions = new[]
        {
            new DocumentedPermissionDefinition("452_Intranet", "452_Intranet", "452-Intranet"),
            new DocumentedPermissionDefinition("Rol_Gerente", "Rol_Gerente", "516-Gestar"),
            new DocumentedPermissionDefinition("Rol_Gerente_Zonal", "Rol_Gerente_Zonal", "516-Gestar"),
            new DocumentedPermissionDefinition("Factoring_Superoper", "Factoring_Superoper", "523-Factoring", Criticality: "Critical"),
            new DocumentedPermissionDefinition("Factoring_Asistoper", "Factoring_Asistoper", "523-Factoring"),
            new DocumentedPermissionDefinition("TRNL_PCGERE", "TRNL_PCGERE", "570-TM"),
            new DocumentedPermissionDefinition("TRNL_POAOSR", "TRNL_POAOSR", "570-TM"),
            new DocumentedPermissionDefinition("TRNL_PTCAJE", "TRNL_PTCAJE", "570-TM"),
            new DocumentedPermissionDefinition("TRNN_POAOSR", "TRNN_POAOSR", "570-TM"),
            new DocumentedPermissionDefinition("TRNN_PCGERE", "TRNN_PCGERE", "570-TM"),
            new DocumentedPermissionDefinition("TRNN_PTCAJE", "TRNN_PTCAJE", "570-TM"),
            new DocumentedPermissionDefinition("629_TarjetasWeb", "629_TarjetasWeb", "629-Tarjetas Web", Criticality: "Critical"),
            new DocumentedPermissionDefinition("639_MundoBancor", "639_MundoBancor", "639-Mundo Bancor"),
            new DocumentedPermissionDefinition("723_TableroDeControl", "723_TableroDeControl", "723-Tablero de Control Cliente Unico"),
            new DocumentedPermissionDefinition("754SUC_reportes", "754SUC_reportes", "754-MERCAP-Unitrade Web Sucursales"),
            new DocumentedPermissionDefinition("754SUC_trading", "754SUC_trading", "754-MERCAP-Unitrade Web Sucursales"),
            new DocumentedPermissionDefinition("754SUC_autorizador", "754SUC_autorizador", "754-MERCAP-Unitrade Web Sucursales"),
            new DocumentedPermissionDefinition("760_Debito_Directo", "760_Debito_Directo", "760-Débito Directo"),
            new DocumentedPermissionDefinition("811_Workplace_ADSync", "811_Workplace_ADSync", "811-Workplace"),
            new DocumentedPermissionDefinition("812_ISol", "812_ISol", "812-I-Sol"),
            new DocumentedPermissionDefinition("GrupoGenerico1", "Grupo Generico 1", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("GrupoGenerico2", "Grupo Generico 2", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("Squad1_LiderTecnico", "Squad 1 - Lider Técnico", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("Squad1_AnalistaFuncional", "Squad 1 - Analista Funcional", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_1", "Sucursal 1", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_2", "Sucursal 2", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_3", "Sucursal 3", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_4", "Sucursal 4", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_5", "Sucursal 5", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_6", "Sucursal 6", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_7", "Sucursal 7", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_8", "Sucursal 8", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_9", "Sucursal 9", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_10", "Sucursal 10", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("SUCURSAL_11", "Sucursal 11", "AD_EMPRESARIAL"),
            new DocumentedPermissionDefinition("Navegacion_Estandar", "Navegacion_Estandar", "Internet")
        };
        var technicalAccessResources = permissionDefinitions.Select(definition => new TechnicalAccessResource
        {
            PublicId = TestDataPublicIds.For<TechnicalAccessResource>(
                definition.ApplicationCode,
                $"RES-PR1_{definition.Code}"),
            Code = $"RES-{definition.Code}",
            TechnicalConnectionId = connector.TechnicalConnectionId,
            BusinessApplicationId = null,
            ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = definition.ExternalReference,
            ExternalReferenceType = "SamAccountName",
        }).ToList();
        await AddAndTrackAsync(manifest, technicalAccessResources, cancellationToken);

        var permissions = permissionDefinitions.Select((definition, index) => new TechnicalPermission
        {
            // La clave inicial conserva el PublicId aunque cambie el código visible.
            PublicId = TestDataPublicIds.For<TechnicalPermission>(definition.ApplicationCode, $"PR1_{definition.Code}"),
            Code = TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + definition.Code,
            Name = TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + definition.Name,
            BusinessApplicationId = applicationByCode[definition.ApplicationCode].Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = technicalAccessResources[index].Id,
            Action = "AdGroupMembership",
            Criticality = definition.Criticality,
            Status = "Active"
        }).ToList();
        await AddAndTrackAsync(manifest, permissions, cancellationToken);
        var permissionExecutionMode = connector.SupportsRemediation
            ? TechnicalPermissionExecutionModes.InheritConnector
            : TechnicalPermissionExecutionModes.Unavailable;
        var permissionOperations = permissions.SelectMany(permission => new[]
        {
            new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Query, ExecutionMode = permissionExecutionMode, Status = "Active" },
            new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Grant, ExecutionMode = permissionExecutionMode, Status = "Active" },
            new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Revoke, ExecutionMode = permissionExecutionMode, Status = "Active" },
            new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Verify, ExecutionMode = permissionExecutionMode, Status = "Active" },
            new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Rollback, ExecutionMode = permissionExecutionMode, Status = "Active" }
        }).ToList();
        await AddAndTrackAsync(manifest, permissionOperations, cancellationToken);

        var permissionByCode = permissions.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        var permissionCodesByLaborRole = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["RLAB_GERENTE_SUCURSAL"] =
            [
                "452_Intranet", "TRNN_PCGERE", "TRNL_PCGERE", "629_TarjetasWeb",
                "723_TableroDeControl", "Factoring_Asistoper", "Navegacion_Estandar",
                "754SUC_reportes", "754SUC_trading", "754SUC_autorizador",
                "639_MundoBancor", "811_Workplace_ADSync"
            ],
            ["RLAB_CAJERO"] =
            [
                "TRNN_PTCAJE", "TRNL_PTCAJE", "452_Intranet", "754SUC_reportes",
                "760_Debito_Directo", "629_TarjetasWeb", "811_Workplace_ADSync",
                "Navegacion_Estandar"
            ],
            ["RLAB_ASISTENTE_OPERATIVO"] =
            [
                "TRNN_POAOSR", "TRNL_POAOSR", "452_Intranet", "629_TarjetasWeb",
                "723_TableroDeControl", "754SUC_reportes", "811_Workplace_ADSync",
                "Factoring_Superoper", "Navegacion_Estandar"
            ],
            ["RLAB_GERENTE_ZONAL"] =
            [
                "452_Intranet", "Rol_Gerente_Zonal", "Navegacion_Estandar",
                "639_MundoBancor"
            ],
            ["RLAB_LIDER_SUCURSALES"] =
            [
                "452_Intranet", "Navegacion_Estandar", "Rol_Gerente",
                "629_TarjetasWeb", "812_ISol"
            ]
        };
        for (var branchNumber = 1; branchNumber <= TestDataScenarioPolicy.BranchCount; branchNumber++)
        {
            permissionCodesByLaborRole[$"RLAB_SUC_{branchNumber}"] = [$"SUCURSAL_{branchNumber}"];
        }

        var documentedRequirements = permissionCodesByLaborRole
            .SelectMany(pair => pair.Value.Select(permissionCode => new LaborRoleTechnicalPermissionRequirement
            {
                LaborRoleId = laborRoleByCode[pair.Key].Id,
                TechnicalPermissionId = permissionByCode[TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + permissionCode].Id
            }))
            .ToList();
        await AddAndTrackAsync(manifest, documentedRequirements, cancellationToken);

        var accountIds = personAccounts.Select(account => account.Id).ToArray();
        var accountTechnicalConnections = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .Where(link => !link.IsDeleted && link.ConnectorId == connector.Id && accountIds.Contains(link.AccountId))
            .ToListAsync(cancellationToken);
        var linkedAccountIds = accountTechnicalConnections.Select(link => link.AccountId).ToHashSet();
        var missingConnections = personAccounts.Where(account => !linkedAccountIds.Contains(account.Id))
            .Select(account => new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ConnectorId = connector.Id,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "TestData"
            }).ToList();
        await AddAndTrackAsync(manifest, missingConnections, cancellationToken);
    }

    private sealed record DocumentedApplicationDefinition(
        string Code,
        string Name
    );

    private sealed record DocumentedPermissionDefinition(
        string Code,
        string Name,
        string ApplicationCode,
        string? ExternalReferenceOverride = null,
        string Criticality = "Medium"
    )
    {
        public string ExternalReference => ExternalReferenceOverride ?? (Code + "_PR1");
    }
}
