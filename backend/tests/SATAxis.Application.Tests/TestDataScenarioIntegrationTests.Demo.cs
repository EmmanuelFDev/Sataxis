using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.TestData.Sets.Demo;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task DemoCopiesDefaultDefinitionsAndRelationsWithOwnIdsAndCodeDestinations()
    {
        await using var original = await TestFixture.CreateAsync();
        await using var copy = await TestFixture.CreateAsync(includeDemo: true);
        var protector = new ConfigurationSecretProtector(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva" }).Build());
        var protectedAuthentication = protector.Protect("credencial-ficticia-exclusiva-de-esta-regresion");
        var profiles = new[]
        {
            ("TestDataDirectoryConnectionProtected", "ActiveDirectoryLdap", "baseDn", "OU=SATAxis_PR1,DC=nova,DC=com,DC=ar"),
            ("TestDataSqlConnectionProtected", "SqlServer", "sqlDatabase", "BancoFederalGestionComercial_PR1"),
            ("TestDataSatControlStageConnectionProtected", "SqlServer", "sqlDatabase", "SATCS_PR1"),
            ("TestDataSoftwareSecurityConnectionProtected", "SqlServer", "sqlDatabase", "SoftwareSecurity_PR1")
        };
        var originalProfiles = new Dictionary<string, string>();
        foreach (var (key, type, destinationKey, destination) in profiles)
        {
            var value = protector.Protect(JsonSerializer.Serialize(new
            {
                Type = type,
                ConfigurationJson = JsonSerializer.Serialize(new Dictionary<string, string>
                { [destinationKey] = destination, ["username"] = "autenticacion-ficticia", ["legacySearchFilter"] = "nombre_pr1" }),
                Parameters = new[]
                {
                    new { Key = "password", Value = protectedAuthentication, ValueType = "Protected", IsSensitive = true, Description = "Credencial ficticia" },
                    new { Key = destinationKey, Value = destination, ValueType = "String", IsSensitive = false, Description = "Destino del default" }
                }
            }));
            originalProfiles[key] = value;
            copy.Db.SystemParameters.Add(new SystemParameter { Key = key, Value = value, ValueType = "Protected", IsSensitive = true });
        }
        await copy.Db.SaveChangesAsync();
        var loaded = await Task.WhenAll(original.TestData.LoadAsync("Default para comparación aislada"),
            copy.TestData.LoadAsync("Demo para comparación aislada", setIdentifier: " demo "));
        Assert.Equal("Demo", loaded[1].SetIdentifier);
        Assert.True(loaded[1].IsLoaded);
        Assert.Equal(loaded[0].People, loaded[1].People);
        Assert.Equal(loaded[0].BusinessApplications, loaded[1].BusinessApplications);
        Assert.Equal(loaded[0].Permissions, loaded[1].Permissions);
        Assert.Equal(loaded[0].Roles, loaded[1].Roles);
        foreach (var (db, branchPrefix) in new[]
        {
            (original.Db, "SUCURSAL_PR1_SUCURSAL"),
            (copy.Db, "SUCURSAL_SUCURSAL")
        })
        {
            var contextualRoles = await db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                .Where(link => link.OrganizationUnitPosition!.OrganizationUnit!.Code.StartsWith(branchPrefix)
                    && link.LaborRole!.Code.StartsWith("RLAB_SUC_"))
                .Select(link => new
                {
                    UnitCode = link.OrganizationUnitPosition!.OrganizationUnit!.Code,
                    PositionCode = link.OrganizationUnitPosition.Position!.Code,
                    LaborRoleCode = link.LaborRole!.Code
                }).ToArrayAsync();
            Assert.Equal(TestDataScenarioPolicy.BranchCount * 6, contextualRoles.Length);
            Assert.All(contextualRoles, link => Assert.Equal(
                "RLAB_SUC_" + link.UnitCode[branchPrefix.Length..], link.LaborRoleCode));
            Assert.All(contextualRoles.GroupBy(link => (link.UnitCode, link.PositionCode)),
                group => Assert.Single(group));
        }
        foreach (var (db, isDemo) in new[] { (original.Db, false), (copy.Db, true) })
        {
            var approverRole = await db.SysRoles.AsNoTracking()
                .SingleAsync(role => role.Code == TestDataScenarioPolicy.IndependentAccessApproverRoleCode);
            AssertChangeApproverPermissions(approverRole);
            await AssertChangeApproverGroupsAsync(db, approverRole, isDemo);
            await AssertCriticalGroupCatalogAsync(db, isDemo);
            foreach (var (group, name) in new[]
            {
                ("Squad1_LiderTecnico", "AD - Squad 1 - Lider Técnico"),
                ("Squad1_AnalistaFuncional", "AD - Squad 1 - Analista Funcional")
            })
            {
                var permission = await db.TechnicalPermissions.AsNoTracking()
                    .Include(x => x.BusinessApplication).Include(x => x.Connector)
                    .Include(x => x.TechnicalAccessResource)
                    .SingleAsync(x => x.Code == "AD - " + group);
                Assert.Equal(name, permission.Name);
                Assert.Equal("AD_EMPRESARIAL", permission.BusinessApplication!.Code);
                Assert.Equal("AD_NOVA", permission.Connector!.Code);
                Assert.Equal("SamAccountName", permission.TechnicalAccessResource!.ExternalReferenceType);
                Assert.Equal(isDemo ? group : group + "_PR1", permission.TechnicalAccessResource.ExternalReference);
            }
            foreach (var code in new[] { "AD - 629_TarjetasWeb", "AD - Factoring_Superoper" })
            {
                var criticality = await db.TechnicalPermissions.AsNoTracking()
                    .Where(permission => permission.Code == code)
                    .Select(permission => permission.Criticality).SingleAsync();
                Assert.Equal("Critical", criticality);
            }
            var revoke = await db.TechnicalPermissionOperations.AsNoTracking()
                .SingleAsync(operation => operation.TechnicalPermission!.Code == "SATCS_USUARIO_NORMAL"
                    && operation.OperationType == TechnicalPermissionOperationTypes.Revoke);
            Assert.Equal(TechnicalPermissionExecutionModes.Automatic, revoke.ExecutionMode);
        }
        // Demo recibió perfiles ficticios protegidos; esa diferencia técnica
        // debe explicarse íntegramente por los parámetros de autenticación añadidos.
        Assert.Equal(await copy.Db.TechnicalConnectionParameters.CountAsync() - await original.Db.TechnicalConnectionParameters.CountAsync(),
            loaded[1].TotalRecords - loaded[0].TotalRecords);
        using var defaultManifest = JsonDocument.Parse((await original.Db.SystemParameters.SingleAsync(parameter => parameter.Key == "DemoDataManifest")).Value);
        using var demoManifest = JsonDocument.Parse((await copy.Db.SystemParameters.SingleAsync(parameter => parameter.Key == "TestData.Demo.Manifest")).Value);
        var defaultCounts = defaultManifest.RootElement.GetProperty("Entities").EnumerateObject()
            .Where(property => property.Name != nameof(TechnicalConnectionParameter)).Select(property => (property.Name, property.Value.GetArrayLength())).OrderBy(entry => entry.Name).ToArray();
        var demoCounts = demoManifest.RootElement.GetProperty("Entities").EnumerateObject()
            .Where(property => property.Name != nameof(TechnicalConnectionParameter)).Select(property => (property.Name, property.Value.GetArrayLength())).OrderBy(entry => entry.Name).ToArray();
        Assert.Equal(defaultCounts, demoCounts);
        Assert.Equal(194, loaded[1].People);
        Assert.Equal(517, await copy.Db.Accounts.CountAsync());
        Assert.Equal(await CopyDefinitionRowsAsync(original.Db), await CopyDefinitionRowsAsync(copy.Db));
        Assert.Empty((await CopyManagedPublicIdsAsync(original.Db)).Intersect(await CopyManagedPublicIdsAsync(copy.Db)));
        Assert.False((await new SATAxis.Infrastructure.TestData.Sets.Default.DefaultTestDataSet(
            copy.Db, null!, null!, null!, null!, null!).GetStatusAsync()).HasManagedRecords);
        Assert.Equal("Demo", (await copy.TestData.GetStatusAsync()).SetIdentifier);
        Assert.Equal(new[] { "default", "Demo" }, copy.TestData.GetSets().Select(set => set.Identifier));
        foreach (var (key, value) in originalProfiles)
            Assert.Equal(value, (await copy.Db.SystemParameters.SingleAsync(parameter => parameter.Key == key)).Value);
        var destinations = new Dictionary<string, (string Key, string Value)>
        {
            ["AD_NOVA_CONNECTION"] = ("baseDn", "OU=SATAxis,DC=nova,DC=com,DC=ar"),
            ["SATAXIS-TEST-CONN-COMM-SQL-CONNECTION"] = ("sqlDatabase", "BancoFederalGestionComercial"),
            ["SQL_SAT_CONTROL_STAGE_CONNECTION"] = ("sqlDatabase", "SATCS"),
            ["SQL_SW_SECURITY"] = ("sqlDatabase", "SoftwareSecurity")
        };
        foreach (var connection in await copy.Db.TechnicalConnections.ToArrayAsync())
        {
            using var configuration = JsonDocument.Parse(connection.ConfigurationJson);
            if (connection.Type == TechnicalConnectionTypes.SapRoles)
            {
                Assert.Equal("128.128.10.69", configuration.RootElement.GetProperty("host").GetString());
                Assert.Equal("000", configuration.RootElement.GetProperty("client").GetString());
                Assert.False(await copy.Db.TechnicalConnectionParameters.AnyAsync(parameter =>
                    parameter.TechnicalConnectionId == connection.Id));
                continue;
            }
            if (connection.Type == TechnicalConnectionTypes.TestData)
            {
                // InMemory conserva conectores TestData para AD/Comercial. No
                // transportar autenticación de una plataforma real a ese modo.
                Assert.False(await copy.Db.TechnicalConnectionParameters.AnyAsync(parameter =>
                    parameter.TechnicalConnectionId == connection.Id && parameter.Key == "password"));
                continue;
            }
            var destination = destinations[connection.Code];
            Assert.Equal(destination.Value, configuration.RootElement.GetProperty(destination.Key).GetString());
            Assert.False(configuration.RootElement.TryGetProperty("legacySearchFilter", out _));
            var credential = await copy.Db.TechnicalConnectionParameters.SingleAsync(parameter =>
                parameter.TechnicalConnectionId == connection.Id && parameter.Key == "password");
            Assert.True(credential.IsSensitive);
            Assert.True(protector.IsProtected(credential.Value));
            Assert.Equal(protectedAuthentication, credential.Value);
        }
        Assert.False(await copy.Db.TechnicalConnectionParameters.AnyAsync(parameter =>
            parameter.Key == "baseDn" || parameter.Key == "sqlDatabase"));
        var manual = await copy.Db.AccountTechnicalPermissionAssignments.Include(assignment => assignment.Account)
            .SingleAsync(assignment => assignment.Account!.Username == "lbenitezsql");
        Assert.NotNull(manual.ApplicationConnectorAccountRecipientId);
        await AssertSeedHasNoSyntheticPhysicalObservationsAsync(copy);
        Assert.Equal(loaded[1].TotalRecords, (await copy.TestData.LoadAsync("Idempotencia de Demo", setIdentifier: "Demo")).TotalRecords);
    }

    private static async Task<string[]> CopyDefinitionRowsAsync(SataxisDbContext db)
    {
        var rows = new List<string>();
        rows.AddRange(await db.Persons.Select(person => "Persona|" + person.EmployeeNumber + "|" + person.FirstName + "|" + person.LastName + "|" + person.EmploymentStatus).ToArrayAsync());
        rows.AddRange(await db.Accounts.Select(account => "Cuenta|" + account.TechnicalPlatform!.Code + "|" + account.Username + "|" + account.Person!.EmployeeNumber + "|" + account.Domain + "|" + account.IsMainAccount).ToArrayAsync());
        rows.AddRange(await db.TechnicalPermissions.Select(permission => "Permiso|" + permission.Code + "|" + permission.Name + "|" + permission.BusinessApplication!.Code + "|" + permission.TechnicalAccessResource!.ExternalReference).ToArrayAsync());
        rows.AddRange(await db.TechnicalRoles.Select(role => "Rol técnico|" + role.Code + "|" + role.Name).ToArrayAsync());
        rows.AddRange(await db.LaborRoles.Select(role => "Rol laboral|" + role.Code + "|" + role.Name).ToArrayAsync());
        rows.AddRange(await db.BusinessApplications.Select(application => "Aplicación|" + application.Code + "|" + application.Name).ToArrayAsync());
        rows.AddRange(await db.OrganizationUnitPositions.Select(pair => "Unidad/Puesto|" + pair.OrganizationUnit!.Code + "|" + pair.Position!.Code).ToArrayAsync());
        rows.AddRange(await db.OrganizationUnitPositionLaborRoles.Select(link => "Rol de Unidad/Puesto|" + link.OrganizationUnitPosition!.OrganizationUnit!.Code + "|" + link.OrganizationUnitPosition.Position!.Code + "|" + link.LaborRole!.Code).ToArrayAsync());
        rows.AddRange(await db.PersonOrganizationalAssignments.Select(assignment => "Puesto Persona|" + assignment.Person!.EmployeeNumber + "|" + assignment.OrganizationUnitPosition!.OrganizationUnit!.Code + "|" + assignment.OrganizationUnitPosition.Position!.Code + "|" + assignment.IsPrimary).ToArrayAsync());
        rows.AddRange(await db.TechnicalRolePermissions.Select(link => "Composición|" + link.TechnicalRole!.Code + "|" + link.TechnicalPermission!.Code).ToArrayAsync());
        rows.AddRange(await db.LaborRoleTechnicalRoleRequirements.Select(link => "Requisito Rol|" + link.LaborRole!.Code + "|" + link.TechnicalRole!.Code).ToArrayAsync());
        rows.AddRange(await db.LaborRoleTechnicalPermissionRequirements.Select(link => "Requisito Permiso|" + link.LaborRole!.Code + "|" + link.TechnicalPermission!.Code).ToArrayAsync());
        rows.AddRange(await db.ApplicationConnectorAccountRecipients.Select(recipient => "Receptor|" + recipient.AccountTechnicalConnection!.Account!.Person!.EmployeeNumber + "|" + recipient.AccountTechnicalConnection.Account.Username + "|" + recipient.BusinessApplicationConnector!.BusinessApplication!.Code + "|" + recipient.BusinessApplicationConnector.Connector!.Code).ToArrayAsync());
        return rows.Select(row => Regex.Replace(Regex.Replace(row, "_pr1", "", RegexOptions.IgnoreCase), "pr1_", "", RegexOptions.IgnoreCase)).Order(StringComparer.Ordinal).ToArray();
    }

    private static async Task<HashSet<Guid>> CopyManagedPublicIdsAsync(SataxisDbContext db)
    {
        var ids = new HashSet<Guid>();
        ids.UnionWith(await db.Persons.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.Accounts.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.BusinessApplications.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.TechnicalPermissions.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.TechnicalAccessResources.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.TechnicalRoles.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.LaborRoles.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.Connectors.Select(entity => entity.PublicId).ToArrayAsync());
        ids.UnionWith(await db.TechnicalConnections.Select(entity => entity.PublicId).ToArrayAsync());
        return ids;
    }
}
