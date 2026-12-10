using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Shared;

internal static class AgileTestDataCatalog
{
    internal const string ApplicationCode = "SATAXIS-TEST-APP-CORE";
    internal const string ConnectorCode = "AD_NOVA";
    private const string ResourcePrefix = "RES-SATAXIS-TEST-CORE-AG-";
    private const string PermissionPrefix = "SATAXIS-TEST-CORE-PERM-AG-";
    private static readonly Definition Scenario = ReadDefinition();

    internal static IReadOnlyList<Role> Roles => Scenario.Roles;
    internal static IReadOnlyList<Access> Accesses { get; } = Scenario.Structures
        .SelectMany(structure => structure.Roles.Select(code =>
            new Access(structure, Scenario.Roles.Single(role => role.Code == code))))
        .ToArray();

    internal sealed record Role(string Code, string Name, string GroupCode, string Criticality);
    internal sealed record Structure(string Type, string Code, string Name, string GroupCode, string[] Roles);
    private sealed record Definition(Role[] Roles, Structure[] Structures);

    internal sealed record Access(Structure Structure, Role Role)
    {
        private string Key => $"{Structure.GroupCode}_{Role.GroupCode}";
        internal string ResourceCode => ResourcePrefix + Key;
        internal string LogicalPermissionCode => PermissionPrefix + Key;
        internal string PermissionCode => "AD - " + LogicalPermissionCode;
        internal string Name => $"AD - Banca Operativa - {Structure.Name} - {Role.Name}";
        internal string GroupName(string suffix) => $"GG_SATAXIS_CORE_AG_{Key}{suffix}";
    }

    internal static TechnicalAccessResource[] CreateResources(
        long technicalConnectionId, string suffix, Func<string, Guid> publicId)
        => Accesses.Select(access => new TechnicalAccessResource
        {
            PublicId = publicId(access.ResourceCode),
            Code = access.ResourceCode,
            TechnicalConnectionId = technicalConnectionId,
            ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = access.GroupName(suffix),
            ExternalReferenceType = "SamAccountName"
        }).ToArray();

    internal static TechnicalPermission[] CreatePermissions(long applicationId, long connectorId,
        IEnumerable<TechnicalAccessResource> resources, Func<string, Guid> publicId)
    {
        var resourceIds = resources.ToDictionary(resource => resource.Code, resource => resource.Id, StringComparer.Ordinal);
        return Accesses.Select(access => new TechnicalPermission
        {
            PublicId = publicId(access.LogicalPermissionCode),
            Code = access.PermissionCode,
            Name = access.Name,
            Description = $"Membresía en Active Directory para {access.Role.Name} en {access.Structure.Name}.",
            BusinessApplicationId = applicationId,
            ConnectorId = connectorId,
            TechnicalAccessResourceId = resourceIds[access.ResourceCode],
            Action = "AdGroupMembership",
            Criticality = "Medium",
            Status = "Active"
        }).ToArray();
    }

    internal static IEnumerable<TechnicalPermissionOperation> CreateOperations(IEnumerable<TechnicalPermission> permissions)
    {
        string[] operations = [TechnicalPermissionOperationTypes.Query, TechnicalPermissionOperationTypes.Grant,
            TechnicalPermissionOperationTypes.Revoke, TechnicalPermissionOperationTypes.Verify, TechnicalPermissionOperationTypes.Rollback];
        return permissions.SelectMany(permission => operations.Select(operation => new TechnicalPermissionOperation
        {
            TechnicalPermissionId = permission.Id,
            OperationType = operation,
            ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector,
            Status = "Active"
        }));
    }

    private static Definition ReadDefinition()
    {
        using var stream = typeof(AgileTestDataCatalog).Assembly.GetManifestResourceStream("SATAxis.TestData.AgileAccessScenario.json")
            ?? throw new InvalidOperationException("No se encontró la definición de accesos Agile del escenario.");
        return JsonSerializer.Deserialize<Definition>(stream)
            ?? throw new InvalidOperationException("La definición de accesos Agile del escenario está vacía.");
    }
}
