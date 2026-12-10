using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PhysicalDriftModelSqlTests
{
    [Theory]
    [InlineData("default", "Invoke-SATAxisTestPhysicalDrift.ps1")]
    [InlineData("Demo", "Invoke-SATAxisDemoPhysicalDrift.ps1")]
    public async Task FixedPlansRepairModelAtomicallyAndRemainReadOnlyWhenValidating(string set, string entry)
    {
        if (!OperatingSystem.IsWindows()) return;
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "scripts", "utilities", "development", entry)))
            repository = repository.Parent;
        Assert.NotNull(repository);
        var scripts = Path.Combine(repository.FullName, "scripts", "utilities", "development");
        var helper = Quote(Path.Combine(scripts, "Set-SATAxisPhysicalDriftModel.ps1"));
        var loadPlan = $$"""
            . '{{helper}}'
            $tokens=$null; $errors=$null
            $ast=[Management.Automation.Language.Parser]::ParseFile('{{Quote(Path.Combine(scripts, entry))}}',[ref]$tokens,[ref]$errors)
            if ($errors) { throw 'No se pudo leer la definición fija.' }
            $assignment=$ast.Find({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -eq 'changes'},$true)
            $changes=@($assignment.Right.FindAll({param($n) $n -is [Management.Automation.Language.HashtableAst]},$true) | ForEach-Object { $_.SafeGetValue() })
            $changes+=@(Get-SATAxisSapDriftModelChanges -SetIdentifier '{{set}}')
            """;
        var definition = await RunPowerShell(repository.FullName, loadPlan + "\nConvertTo-Json -InputObject $changes -Depth 5 -Compress");
        Assert.True(definition.ExitCode == 0, definition.Error);
        var cases = JsonSerializer.Deserialize<DriftCase[]>(definition.Output)!;
        Assert.Equal(38, cases.Length); // 22 AD/SQL + 4 Personas por 4 recursos SAP.
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var application = new BusinessApplication { Code = "SATAXIS-TEST-APP-COMM", Name = "Aplicación de prueba" };
        var laborRole = new LaborRole { Code = "SHARED-DRIFT", Name = "Rol compartido de prueba" };
        db.AddRange(application, laborRole);
        var connectors = new Dictionary<string, Connector>();
        foreach (var code in new[] { "AD_NOVA", "SATAXIS-TEST-CONN-COMM-SQL", "SQL_SAT_CONTROL_STAGE", "SAP" })
        {
            var platform = new TechnicalPlatform { Code = code, Name = code };
            db.Add(platform);
            await db.SaveChangesAsync();
            var technicalConnection = new TechnicalConnection { Code = code, Name = code, TechnicalPlatformId = platform.Id };
            db.Add(technicalConnection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = code, Name = code, TechnicalConnectionId = technicalConnection.Id,
                OperationalConfigurationJson = code == "AD_NOVA" ? JsonSerializer.Serialize(new { baseDn = set == "default" ? "OU=SATAxis_PR1,DC=nova,DC=com,DC=ar" : "OU=SATAxis,DC=nova,DC=com,DC=ar" }) : "{}" };
            connectors.Add(code, connector);
            db.Add(connector);
        }
        var people = cases.DistinctBy(x => x.EmployeeNumber).ToDictionary(x => x.EmployeeNumber,
            x => new Person { EmployeeNumber = x.EmployeeNumber,
                FirstName = x.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT" ? "Carlos" : "Persona" + x.EmployeeNumber,
                LastName = x.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT" ? "Rojas" : "Apellido" + x.EmployeeNumber,
                Email = x.EmployeeNumber + "@example.invalid" });
        db.AddRange(people.Values);
        await db.SaveChangesAsync();
        var accounts = new Dictionary<(string, string), Account>();
        foreach (var item in cases.DistinctBy(x => (x.EmployeeNumber, x.Connector)))
        {
            var code = item.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT" ? "AD_NOVA" : item.Connector;
            var account = new Account { PersonId = people[item.EmployeeNumber].Id,
                Username = item.Username, TechnicalPlatformId = connectors[code].TechnicalConnection.TechnicalPlatformId };
            accounts.Add((item.EmployeeNumber, item.Connector), account);
            db.Add(account);
            await db.SaveChangesAsync();
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connectors[code].Id,
                TechnicalConnectionId = connectors[code].TechnicalConnectionId });
        }
        var authorizedPerson = new Person
        {
            EmployeeNumber = "SATAXIS-TEST-0999", FirstName = "Persona", LastName = "Autorizada",
            Email = "persona-autorizada@example.invalid"
        };
        db.Add(authorizedPerson);
        await db.SaveChangesAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = authorizedPerson.Id, LaborRoleId = laborRole.Id });
        var permissions = new Dictionary<(string, string), TechnicalPermission>();
        foreach (var item in cases)
        {
            if (item.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT") continue;
            var resources = item.Kind == "SAT_CHANGE_PROFILE" ? new[] { item.BeforeProfile.ToString(), item.AfterProfile.ToString() }
                : item.Connector == "SATAXIS-TEST-CONN-COMM-SQL" ? new[] { item.Resource!, set == "default" ? "SATAXIS_COMM_READ_PR1" : "SATAXIS_COMM_READ" }
                : new[] { item.Resource! };
            foreach (var resource in resources)
            {
                if (resource == "SAP_BC_SPOOL_ADMIN" || permissions.ContainsKey((item.Connector, resource))) continue;
                var connector = connectors[item.Connector];
                var accessResource = new TechnicalAccessResource { Code = item.Connector + resource,
                    TechnicalConnectionId = connector.TechnicalConnectionId, ExternalReference = resource,
                    ResourceType = "Object", ExternalReferenceType = "SqlEntitlementTable" };
                db.Add(accessResource);
                await db.SaveChangesAsync();
                var permission = new TechnicalPermission { Code = item.Connector + resource, Name = resource,
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = accessResource.Id,
                    Action = "SqlEntitlementTable" };
                permissions.Add((item.Connector, resource), permission);
                db.Add(permission);
                await db.SaveChangesAsync();
                db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
            }
        }
        var inherited = new TechnicalRole { Code = "INHERITED-DRIFT", Name = "Herencia de prueba", MaterializationMode = "LogicalContainer" };
        db.Add(inherited);
        await db.SaveChangesAsync();
        db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = inherited.Id });
        foreach (var permission in permissions.Values) db.Add(new TechnicalRolePermission { TechnicalRoleId = inherited.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();
        foreach (var item in cases.Where(x => x.Kind is "AD_ADD_CATALOG_GROUP" or "COMM_ADD_CATALOG_PERMISSION"))
        {
            // Reproduce el error original: Ignacio no tiene ninguna fila Absent.
            if (item.EmployeeNumber == "SATAXIS-TEST-0116") continue;
            var assignment = new AccountTechnicalPermissionAssignment { AccountId = accounts[(item.EmployeeNumber, item.Connector)].Id,
                TechnicalPermissionId = permissions[(item.Connector, item.Resource!)].Id, DesiredState = "Present", ObservedState = "Present",
                LastObservedAt = DateTimeOffset.UtcNow.AddDays(-1), EvidenceReference = "evidencia-previa" };
            db.Add(assignment);
            await db.SaveChangesAsync();
            db.Add(new AccountTechnicalPermissionAssignmentSource { AccountTechnicalPermissionAssignmentId = assignment.Id,
                SourceCategory = "Justification", SourceType = "Manual", SourceReference = "otra-fuente", SourceName = "Autorización anterior",
                ValidFrom = DateTimeOffset.UtcNow.AddDays(-2), Status = "Active" });
        }
        var extra = cases.Single(x => x.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT");
        var extraAccount = new Account { PersonId = people[extra.EmployeeNumber].Id, Username = extra.Resource!,
            TechnicalPlatformId = connectors[extra.Connector].TechnicalConnection.TechnicalPlatformId };
        db.Add(extraAccount);
        await db.SaveChangesAsync();
        var extraConnection = new AccountTechnicalConnection { AccountId = extraAccount.Id,
            ConnectorId = connectors[extra.Connector].Id, TechnicalConnectionId = connectors[extra.Connector].TechnicalConnectionId };
        db.Add(extraConnection);
        await db.SaveChangesAsync();
        var evidence = await db.AccountTechnicalPermissionAssignments.AsNoTracking().Select(x => new { x.Id, x.ObservedState, x.LastObservedAt, x.EvidenceReference }).ToArrayAsync();
        var connection = Quote(db.Database.GetConnectionString()!);
        var prepare = loadPlan + $$"""

            $connection=New-Object System.Data.SqlClient.SqlConnection('{{connection}}')
            try { $connection.Open(); Set-SATAxisPhysicalDriftModel -Connection $connection -SetIdentifier '{{set}}' -Changes $changes VALIDATION }
            finally { $connection.Dispose() }
            """;
        async Task<string> Version() => (await db.Database.SqlQueryRaw<string>("SELECT CONVERT(varchar(30),@@DBTS,1) AS Value").ToArrayAsync()).Single();
        var original = await Version();
        var pending = await RunPowerShell(repository.FullName, prepare.Replace("VALIDATION", "-SoloValidar"));
        Assert.NotEqual(0, pending.ExitCode);
        Assert.Equal(original, await Version());
        // Un fallo posterior revierte también la preparación de catálogos.
        var broken = prepare.Replace("-Changes $changes VALIDATION", "-Changes ($changes + @{Kind='AD_REMOVE_GROUP';Connector='AD_NOVA';EmployeeNumber='SATAXIS-TEST-0116';Username='" + cases.First(x => x.EmployeeNumber == "SATAXIS-TEST-0116").Username + "';Resource='NO_EXISTE'})");
        Assert.NotEqual(0, (await RunPowerShell(repository.FullName, broken)).ExitCode);
        Assert.False(await db.Accounts.AsNoTracking().Where(x => x.Id == extraAccount.Id).Select(x => x.IsDeleted).SingleAsync());
        Assert.Equal(permissions.Count, await db.LaborRoleTechnicalPermissionRequirements.CountAsync());
        var applied = await RunPowerShell(repository.FullName, prepare.Replace("VALIDATION", ""));
        Assert.True(applied.ExitCode == 0, applied.Error + applied.Output);
        async Task<string[]> Snapshot()
        {
            var rows = new List<string>();
            foreach (var table in new[] { "Person", "Account", "AccountTechnicalConnection", "Connector", "BusinessApplication", "TechnicalPermission", "TechnicalAccessResource", "TechnicalRole", "LaborRoleTechnicalPermissionRequirement", "AccountTechnicalPermissionAssignment", "AccountTechnicalPermissionAssignmentSource", "AccessPolicyException" })
            {
                // Identificadores de una lista fija, nunca entrada del usuario.
                var query = "SELECT CONCAT('" + table + "/',Id,'/',CONVERT(varchar(30),RowVersion,1)) AS Value FROM sataxis.[" + table + "]";
                rows.AddRange(await db.Database.SqlQueryRaw<string>(query).ToArrayAsync());
            }
            return rows.ToArray();
        }
        var preparedSnapshot = await Snapshot();
        foreach (var readOnly in new[] { true, false })
        {
            var again = await RunPowerShell(repository.FullName, prepare.Replace("VALIDATION", readOnly ? "-SoloValidar" : ""));
            Assert.True(again.ExitCode == 0, again.Error + again.Output);
            Assert.Equal(preparedSnapshot, await Snapshot());
        }
        foreach (var previous in evidence)
            Assert.Equal(previous, await db.AccountTechnicalPermissionAssignments.AsNoTracking().Where(x => x.Id == previous.Id)
                .Select(x => new { x.Id, x.ObservedState, x.LastObservedAt, x.EvidenceReference }).SingleAsync());
        var calculator = new EffectiveAccessCalculationService(db);
        var retainedAccess = (await calculator.CalculateAsync(authorizedPerson.Id, DateTimeOffset.UtcNow))!;
        var excess = cases.First(x => x.Kind == "AD_ADD_CATALOG_GROUP");
        var excessPermissionId = permissions[(excess.Connector, excess.Resource!)].Id;
        Assert.Contains(retainedAccess.Permissions, access => access.AccessId == excessPermissionId && access.Expected);
        Assert.True(await db.LaborRoleTechnicalPermissionRequirements.AnyAsync(x =>
            x.LaborRoleId == laborRole.Id && x.TechnicalPermissionId == excessPermissionId && !x.IsDeleted));
        Assert.True(await db.TechnicalRolePermissions.AnyAsync(x =>
            x.TechnicalRoleId == inherited.Id && x.TechnicalPermissionId == excessPermissionId));
        var calculated = new Dictionary<string, SATAxis.Application.TechnicalAccess.EffectiveAccessCalculation>();
        foreach (var person in people.Values)
            calculated.Add(person.EmployeeNumber, (await calculator.CalculateAsync(person.Id, DateTimeOffset.UtcNow))!);
        foreach (var item in cases.Where(x => !x.Kind.Contains("UNCATALOGUED")))
        {
            var result = calculated[item.EmployeeNumber];
            var expected = item.Kind is "AD_REMOVE_GROUP" or "COMM_REMOVE_PERMISSION" or "SAP_EXPECTED_ROLE";
            var resource = item.Kind == "SAT_CHANGE_PROFILE" ? item.BeforeProfile.ToString() : item.Resource!;
            var permissionId = permissions.GetValueOrDefault((item.Connector, resource))?.Id;
            if (permissionId.HasValue)
                Assert.Equal(item.Kind == "SAT_CHANGE_PROFILE" || expected,
                    result.Permissions.Any(x => x.AccessId == permissionId.Value && x.Expected));
            if (item.Kind == "SAT_CHANGE_PROFILE")
                Assert.DoesNotContain(result.Permissions, x => x.AccessId == permissions[(item.Connector, item.AfterProfile.ToString())].Id && x.Expected);
        }
        Assert.False(await db.Accounts.AsNoTracking().AnyAsync(x => x.Id == extraAccount.Id && !x.IsDeleted));
        Assert.False(await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking().AnyAsync(x => x.Id == extraConnection.Id && !x.IsDeleted));
        Assert.False(await db.TechnicalAccessResources.AsNoTracking().AnyAsync(x => !x.IsDeleted && x.ExternalReference.Contains("UNCATALOGUED")));
        // No se fabricó observación para los faltantes ni se tocó la historia.
        var previousAssignmentIds = evidence.Select(e => e.Id).ToArray();
        Assert.All(await db.AccountTechnicalPermissionAssignments.AsNoTracking().Where(x => !previousAssignmentIds.Contains(x.Id)).ToArrayAsync(),
            x => Assert.Equal("Unknown", x.ObservedState));

        // Ejecutar las funciones físicas originales sobre SQL aislado. Incluye
        // permisos vencidos y perfil SAT distinto del anterior y del objetivo.
        await db.Database.ExecuteSqlRawAsync("CREATE SCHEMA seguridad");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE seguridad.AccesosUsuarios(
                PublicId uniqueidentifier NOT NULL,UserName nvarchar(100) NOT NULL,ApplicationCode nvarchar(100) NOT NULL,
                PermissionCode nvarchar(100) NOT NULL,Status nvarchar(20) NOT NULL,ValidFrom datetimeoffset NOT NULL,
                ValidTo datetimeoffset NULL,UpdatedAt datetimeoffset NOT NULL,UpdatedBy nvarchar(100) NOT NULL,
                CorrelationId uniqueidentifier NOT NULL,EvidenceJson nvarchar(max) NOT NULL);
            CREATE TABLE dbo.SatUsr(SatUsr_LogNT nvarchar(100) NOT NULL,SeguridadRol_ID int NOT NULL);
            """);
        foreach (var item in cases.Where(x => x.Connector == "SATAXIS-TEST-CONN-COMM-SQL"))
        {
            var username = item.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT" ? item.Resource! : item.Username;
            var permission = item.Kind == "COMM_ADD_UNCATALOGUED_ACCOUNT" ? "OTRO_PERMISO" : item.Resource!;
            var emptyJson = "{}";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT seguridad.AccesosUsuarios VALUES(NEWID(),{username},N'SATAXIS-TEST-APP-COMM',{permission},N'Active',
                    DATEADD(day,-2,SYSUTCDATETIME()),DATEADD(day,-1,SYSUTCDATETIME()),SYSUTCDATETIME(),N'Prueba',NEWID(),{emptyJson})
                """);
        }
        foreach (var item in cases.Where(x => x.Kind == "SAT_CHANGE_PROFILE"))
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.SatUsr VALUES({item.Username},99)");
        var physical = loadPlan + $$"""

            foreach ($f in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)) {
                . ([scriptblock]::Create($f.Extent.Text))
            }
            $connection=New-Object System.Data.SqlClient.SqlConnection('{{connection}}')
            try {
                $connection.Open()
                foreach ($pass in @(1,2)) {
                    $transaction=$connection.BeginTransaction()
                    try {
                        foreach ($change in $changes | Where-Object { $_.Connector -in @('SATAXIS-TEST-CONN-COMM-SQL','SQL_SAT_CONTROL_STAGE') }) {
                            $changed=if ($change.Connector -eq 'SQL_SAT_CONTROL_STAGE') { Ensure-Sat $connection $transaction $change } else { Ensure-Commercial $connection $transaction $change }
                            if ($pass -eq 2 -and $changed) { throw 'La segunda ejecución cambió un objetivo ya preparado.' }
                        }
                        $transaction.Commit()
                    }
                    catch { $transaction.Rollback(); throw }
                    finally { $transaction.Dispose() }
                    foreach ($change in $changes | Where-Object { $_.Connector -in @('SATAXIS-TEST-CONN-COMM-SQL','SQL_SAT_CONTROL_STAGE') }) {
                        if (-not (Test-FixedState $connection $connection $null '' $change @{})) { throw "No se preparó el objetivo físico: $($change.EmployeeNumber)." }
                    }
                }
            }
            finally { $connection.Dispose() }
            """;
        var physicalResult = await RunPowerShell(repository.FullName, physical);
        Assert.True(physicalResult.ExitCode == 0, physicalResult.Error + physicalResult.Output);
    }

    private static string Quote(string value) => value.Replace("'", "''");

    private static async Task<(int ExitCode, string Output, string Error)> RunPowerShell(string repository, string body)
    {
        var directory = Path.Combine(repository, "artifacts", "tests", "PhysicalDrift-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "Run.ps1");
        try
        {
            await File.WriteAllTextAsync(path, "$ErrorActionPreference='Stop'\n[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false)\n" + body, new UTF8Encoding(true));
            using var process = new Process { StartInfo = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 } };
            foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path }) process.StartInfo.ArgumentList.Add(argument);
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(deadline.Token); }
            catch { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); throw; }
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            var parent = Path.GetFullPath(Path.Combine(repository, "artifacts", "tests")) + Path.DirectorySeparatorChar;
            Assert.StartsWith(parent + "PhysicalDrift-", Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed record DriftCase(string Kind, string Connector, string EmployeeNumber, string Username, string? Resource, int BeforeProfile, int AfterProfile);
}
