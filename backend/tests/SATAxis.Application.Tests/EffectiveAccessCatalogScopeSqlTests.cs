using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EffectiveAccessCatalogScopeSqlTests
{
    private readonly ITestOutputHelper _output;

    public EffectiveAccessCatalogScopeSqlTests(ITestOutputHelper output) => _output = output;

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task PersonCalculationLoadsOnlyRelatedCatalogAndKeepsSourcesInheritanceAndUnknownObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "SCOPE-ACCESS", FirstName = "Persona", LastName = "Acotada", EmploymentStatus = "Active" };
        var platform = new TechnicalPlatform { Code = "SCOPE-PLATFORM", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "SCOPE-APP", Name = "Aplicación de prueba", Status = "Active" };
        var firstLaborRole = new LaborRole { Code = "SCOPE-LABOR-1", Name = "Origen uno" };
        var secondLaborRole = new LaborRole { Code = "SCOPE-LABOR-2", Name = "Origen dos" };
        setup.AddRange(person, platform, application, firstLaborRole, secondLaborRole,
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await setup.SaveChangesAsync();

        var connection = new TechnicalConnection { Code = "SCOPE-CONNECTION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
        var resource = new TechnicalAccessResource { Code = "SCOPE-RESOURCE", TechnicalConnectionId = connection.Id};
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "scope-account" };
        setup.AddRange(connection, account);
        await setup.SaveChangesAsync();
        resource.TechnicalConnectionId = connection.Id;
        setup.TechnicalAccessResources.Add(resource);
        await setup.SaveChangesAsync();
        var connector = new Connector { Code = "SCOPE-CONNECTOR", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        setup.Connectors.Add(connector);
        await setup.SaveChangesAsync();

        var parent = new TechnicalRole { Code = "SCOPE-PARENT", Name = "Rol padre" };
        var child = new TechnicalRole { Code = "SCOPE-CHILD", Name = "Rol hijo" };
        var physicalRole = new TechnicalRole { Code = "SCOPE-PHYSICAL", Name = "Rol físico", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        var roleAndContents = new TechnicalRole { Code = "SCOPE-ROLE-AND-CONTENTS", Name = "Rol y contenidos", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleAndContents };
        var unrelated = new TechnicalRole { Code = "SCOPE-UNRELATED", Name = "Rol ajeno" };
        var permission = new TechnicalPermission { Code = "SCOPE-PERMISSION", Name = "Permiso heredado", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        var unrelatedPermission = new TechnicalPermission { Code = "SCOPE-UNRELATED-PERMISSION", Name = "Permiso ajeno", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        var capability = new TechnicalPermission { Code = "SCOPE-CAPABILITY", Name = "Capacidad del rol físico", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        var directPermission = new TechnicalPermission { Code = "SCOPE-DIRECT", Name = "Permiso directo esperado", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        var combinedPermission = new TechnicalPermission { Code = "SCOPE-COMBINED", Name = "Permiso del rol y contenidos", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        setup.AddRange(parent, child, physicalRole, roleAndContents, unrelated, permission, unrelatedPermission,
            capability, directPermission, combinedPermission);
        await setup.SaveChangesAsync();

        setup.AddRange(
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = firstLaborRole.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = secondLaborRole.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = firstLaborRole.Id, TechnicalRoleId = parent.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = secondLaborRole.Id, TechnicalRoleId = parent.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = firstLaborRole.Id, TechnicalRoleId = physicalRole.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = firstLaborRole.Id, TechnicalRoleId = roleAndContents.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = firstLaborRole.Id, TechnicalPermissionId = directPermission.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = child.Id },
            new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = permission.Id },
            new TechnicalRolePermission { TechnicalRoleId = physicalRole.Id, TechnicalPermissionId = capability.Id },
            new TechnicalRolePermission { TechnicalRoleId = roleAndContents.Id, TechnicalPermissionId = combinedPermission.Id },
            new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = permission.Id,
                ObservedState = TechnicalAccessAssignmentStates.Unknown });
        await setup.SaveChangesAsync();

        var capture = new CatalogQueryCapture();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(capture).Options;
        await using var db = new SataxisDbContext(options);
        var result = (await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
        var parentResult = Assert.Single(result.Roles, x => x.AccessId == parent.Id);
        var childResult = Assert.Single(result.Roles, x => x.AccessId == child.Id);
        var permissionResult = Assert.Single(result.Permissions, x => x.AccessId == permission.Id);
        var capabilityResult = Assert.Single(result.Permissions, x => x.AccessId == capability.Id);
        Assert.True(parentResult.Expected);
        Assert.True(childResult.Expected);
        Assert.True(permissionResult.Expected);
        Assert.False(permissionResult.Observed);
        Assert.Equal("Unknown", parentResult.Classification);
        Assert.Equal("Unknown", permissionResult.Classification);
        Assert.True(capabilityResult.Expected);
        Assert.Equal("Unknown", capabilityResult.Classification);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(2, parentResult.ExpectedOrigins.Count);
        Assert.Equal(2, childResult.ExpectedOrigins.Count);
        Assert.Equal(2, permissionResult.ExpectedOrigins.Count);
        Assert.DoesNotContain(result.Roles, x => x.AccessId == unrelated.Id);
        Assert.DoesNotContain(result.Permissions, x => x.AccessId == unrelatedPermission.Id);
        await using var workspaceDb = fixture.CreateContext();
        var workspaceResponse = await new PersonWorkspaceQueryService(workspaceDb, new EffectiveAccessCalculationService(workspaceDb))
            .GetAccessSummaryAsync(person.PublicId);
        var workspace = JsonSerializer.SerializeToElement(workspaceResponse.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var expectedRoleRows = workspace.GetProperty("effectiveAccess").GetProperty("roles").EnumerateArray().ToArray();
        foreach (var expectedRole in expectedRoleRows.Where(row =>
                     row.GetProperty("id").GetGuid() == parent.PublicId || row.GetProperty("id").GetGuid() == child.PublicId))
        {
            Assert.Equal("LogicalContainer", expectedRole.GetProperty("materializationMode").GetString());
            var targets = expectedRole.GetProperty("physicalTargets").EnumerateArray().ToArray();
            Assert.Single(targets);
            Assert.Equal("TechnicalPermission", targets[0].GetProperty("accessType").GetString());
            Assert.Equal(permission.PublicId, targets[0].GetProperty("id").GetGuid());
        }
        Assert.Equal(0, workspace.GetProperty("totals").GetProperty("missing").GetInt32());
        var physicalRoleRow = Assert.Single(expectedRoleRows, row => row.GetProperty("id").GetGuid() == physicalRole.PublicId);
        var physicalRoleTarget = Assert.Single(physicalRoleRow.GetProperty("physicalTargets").EnumerateArray());
        Assert.Equal("TechnicalRole", physicalRoleTarget.GetProperty("accessType").GetString());
        Assert.Equal(physicalRole.PublicId, physicalRoleTarget.GetProperty("id").GetGuid());
        var combinedRoleRow = Assert.Single(expectedRoleRows, row => row.GetProperty("id").GetGuid() == roleAndContents.PublicId);
        var combinedTargets = combinedRoleRow.GetProperty("physicalTargets").EnumerateArray().ToArray();
        Assert.Equal(2, combinedTargets.Length);
        Assert.Contains(combinedTargets, target => target.GetProperty("accessType").GetString() == "TechnicalRole"
            && target.GetProperty("id").GetGuid() == roleAndContents.PublicId);
        Assert.Contains(combinedTargets, target => target.GetProperty("accessType").GetString() == "TechnicalPermission"
            && target.GetProperty("id").GetGuid() == combinedPermission.PublicId);
        var expectedPermissions = workspace.GetProperty("effectiveAccess").GetProperty("permissions").EnumerateArray().ToArray();
        var derivedCapability = Assert.Single(expectedPermissions, row => row.GetProperty("id").GetGuid() == capability.PublicId);
        Assert.Empty(derivedCapability.GetProperty("physicalTargets").EnumerateArray());
        var directPermissionRow = Assert.Single(expectedPermissions, row => row.GetProperty("id").GetGuid() == directPermission.PublicId);
        Assert.Equal(directPermission.PublicId, Assert.Single(directPermissionRow.GetProperty("physicalTargets").EnumerateArray())
            .GetProperty("id").GetGuid());
        var combinedPermissionRow = Assert.Single(expectedPermissions, row => row.GetProperty("id").GetGuid() == combinedPermission.PublicId);
        Assert.Equal(combinedPermission.PublicId,
            Assert.Single(combinedPermissionRow.GetProperty("physicalTargets").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.NotEmpty(capture.CatalogSelects);
        Assert.All(capture.CatalogSelects, sql => Assert.Contains("[Id] IN", sql, StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(capture.CompositionSelects);
        Assert.All(capture.CompositionSelects, sql => Assert.Contains("[ReceivingTechnicalRoleId] IN", sql, StringComparison.OrdinalIgnoreCase));

        var warmCapture = new CatalogQueryCapture();
        var warmOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(warmCapture).Options;
        await using var warmDb = new SataxisDbContext(warmOptions);
        var baselineAllocatedBefore = GC.GetTotalAllocatedBytes(true);
        var stopwatch = Stopwatch.StartNew();
        var warmResult = (await new EffectiveAccessCalculationService(warmDb)
            .CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
        stopwatch.Stop();
        var baselineMilliseconds = stopwatch.ElapsedMilliseconds;
        var baselineAllocatedBytes = GC.GetTotalAllocatedBytes(true) - baselineAllocatedBefore;
        Assert.Equal(result.Roles.Select(x => x.AccessId), warmResult.Roles.Select(x => x.AccessId));
        Assert.Equal(result.Permissions.Select(x => x.AccessId), warmResult.Permissions.Select(x => x.AccessId));

        setup.AddRange(Enumerable.Range(0, 1000).Select(index => new TechnicalRole
        {
            Code = $"SCOPE-DECOY-ROLE-{index:D4}", Name = $"Rol ajeno {index}"
        }));
        setup.AddRange(Enumerable.Range(0, 1000).Select(index => new TechnicalPermission
        {
            Code = $"SCOPE-DECOY-PERM-{index:D4}", Name = $"Permiso ajeno {index}", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id
        }));
        await setup.SaveChangesAsync();

        var largeCapture = new CatalogQueryCapture();
        var largeOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(largeCapture).Options;
        await using var largeDb = new SataxisDbContext(largeOptions);
        var largeAllocatedBefore = GC.GetTotalAllocatedBytes(true);
        stopwatch.Restart();
        var largeResult = (await new EffectiveAccessCalculationService(largeDb)
            .CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
        stopwatch.Stop();
        var largeAllocatedBytes = GC.GetTotalAllocatedBytes(true) - largeAllocatedBefore;
        _output.WriteLine($"Catálogo base (caliente): {baselineMilliseconds} ms, {warmCapture.CommandCount} consultas; "
            + $"catálogo +2.000 ajenos: {stopwatch.ElapsedMilliseconds} ms, {largeCapture.CommandCount} consultas.");
        _output.WriteLine($"Asignaciones de proceso durante el cálculo: base {baselineAllocatedBytes:N0} bytes; "
            + $"catálogo +2.000 ajenos {largeAllocatedBytes:N0} bytes. Muestra diagnóstica, sin aislamiento de otros hilos.");
        Assert.Equal(result.Roles.Select(x => x.AccessId), largeResult.Roles.Select(x => x.AccessId));
        Assert.Equal(result.Permissions.Select(x => x.AccessId), largeResult.Permissions.Select(x => x.AccessId));
        Assert.Equal(warmCapture.CommandCount, largeCapture.CommandCount);
        Assert.All(largeCapture.CatalogSelects, sql => Assert.Contains("[Id] IN", sql, StringComparison.OrdinalIgnoreCase));
        Assert.All(largeCapture.CompositionSelects, sql => Assert.Contains("[ReceivingTechnicalRoleId] IN", sql, StringComparison.OrdinalIgnoreCase));

        // La selección de raíces del reporte conserva todos los datos de sus
        // orígenes; los descendientes se resuelven después una vez por conjunto.
        var roots = (await new EffectiveAccessCalculationService(db)
            .CalculateRootsForReportAsync(person.Id, DateTimeOffset.UtcNow, CancellationToken.None))!;
        var fullSignature = result.Roles.SelectMany(access => access.ExpectedOrigins
                .Where(origin => !origin.ParentTechnicalRoleId.HasValue)
                .Select(origin => $"R:{access.AccessId}:{JsonSerializer.Serialize(origin)}"))
            .Concat(result.Permissions.SelectMany(access => access.ExpectedOrigins
                .Where(origin => !origin.ParentTechnicalRoleId.HasValue)
                .Select(origin => $"P:{access.AccessId}:{JsonSerializer.Serialize(origin)}")))
            .Order(StringComparer.Ordinal).ToArray();
        var rootSignature = roots.SelectMany(access => access.ExpectedOrigins
                .Where(origin => !origin.ParentTechnicalRoleId.HasValue)
                .Select(origin => $"{(access.IsRole ? "R" : "P")}:{access.AccessId}:{JsonSerializer.Serialize(origin)}"))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(fullSignature, rootSignature);
        await ReportRootKeyParity.AssertAsync(new EffectiveAccessCalculationService(db),
            [person.Id, long.MaxValue], DateTimeOffset.UtcNow);
    }

    private sealed class CatalogQueryCapture : DbCommandInterceptor
    {
        public int CommandCount { get; private set; }
        public List<string> CatalogSelects { get; } = [];
        public List<string> CompositionSelects { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            CommandCount++;
            if (command.CommandText.Contains("FROM [sataxis].[TechnicalRole]", StringComparison.OrdinalIgnoreCase)
                || command.CommandText.Contains("FROM [sataxis].[TechnicalPermission]", StringComparison.OrdinalIgnoreCase))
                CatalogSelects.Add(command.CommandText);
            if (command.CommandText.Contains("[ReceivingTechnicalRoleId]", StringComparison.OrdinalIgnoreCase))
                CompositionSelects.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
