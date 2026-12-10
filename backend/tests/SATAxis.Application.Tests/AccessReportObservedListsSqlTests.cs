using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessReportObservedListsSqlTests
{
    [Fact]
    public async Task AccessReportFiltersBoundCalculationAndKeepCompletePaginationAndExports()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var person = new Person
        {
            EmployeeNumber = "FILTER-FOCUS", FirstName = "Persona buscada", Email = "focus@example.invalid"
        };
        var platform = new TechnicalPlatform { Code = "FILTER-PLATFORM", Name = "Plataforma filtrada" };
        var accountTypes = new[] { "Named", "Technical", "Service" };
        var typeLabels = new[] { "Personal", "Técnica", "Servicio" };
        var accounts = accountTypes.Select((type, index) => new Account
        {
            Username = $"foco-{index + 1}", AccountType = type, IsPrivileged = index == 2
        }).ToArray();
        await using (var setup = fixture.CreateContext())
        {
            setup.AddRange(person, platform, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await setup.SaveChangesAsync();
            foreach (var account in accounts)
            {
                account.PersonId = person.Id;
                account.TechnicalPlatformId = platform.Id;
            }
            setup.Accounts.AddRange(accounts);
            setup.Accounts.Add(new Account { TechnicalPlatformId = platform.Id, Username = "huerfana-buscada" });
            await setup.SaveChangesAsync();
        }
        var counter = new QueryCounter();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(counter).Options;
        string Filters(string needle) => JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["persona"] = needle, ["selectedColumns"] = "persona,cuenta,tipo,tecnica,huerfana,privilegiada", ["reportTimeZone"] = "UTC"
        });
        var request = new ReportQueryRequest("ACCESS_BY_PERSON", FiltersJson: Filters(person.FirstName),
            Page: 2, PageSize: 1, SortBy: "cuenta", SortDir: "asc");
        await using (var firstRead = new SataxisDbContext(options))
        {
            var first = await new ReportService(firstRead).QueryAsync(request);
            Assert.Equal(3, first.Total);
            Assert.Equal(accounts[1].Username, Assert.Single(first.Items)["cuenta"]);
        }
        var firstQueryCount = counter.Count;
        await using (var setup = fixture.CreateContext())
        {
            var unrelated = Enumerable.Range(1, 25).Select(index => new Person
            {
                EmployeeNumber = $"FILTER-OTHER-{index}", FirstName = $"Persona ajena {index}"
            }).ToArray();
            setup.Persons.AddRange(unrelated);
            await setup.SaveChangesAsync();
            setup.Accounts.AddRange(unrelated.Select(item => new Account
            {
                PersonId = item.Id, TechnicalPlatformId = platform.Id, Username = $"ajena-{item.EmployeeNumber}"
            }));
            await setup.SaveChangesAsync();
        }
        counter.Count = 0;
        await using (var secondRead = new SataxisDbContext(options))
        {
            var second = await new ReportService(secondRead).QueryAsync(request);
            Assert.Equal(firstQueryCount, counter.Count);
            Assert.Equal(3, second.Total);
            Assert.Equal("3", second.Kpis["Cuentas"]);
            Assert.Equal(accounts[1].Username, Assert.Single(second.Items)["cuenta"]);
        }
        foreach (var code in new[] { "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
        {
            await using var read = fixture.CreateContext();
            using var artifacts = new TemporaryArtifacts();
            var service = new ReportService(read, artifactStore: artifacts.Store);
            foreach (var needle in new[] { person.FirstName, person.EmployeeNumber, person.Email })
            {
                var matches = await service.QueryAsync(new(code, FiltersJson: Filters(needle)));
                Assert.Equal(accounts.Select(x => x.Username), matches.Items.Select(x => x["cuenta"]));
                for (var index = 0; index < accounts.Length; index++)
                {
                    var row = Assert.Single(matches.Items, x => x["cuenta"] == accounts[index].Username);
                    Assert.Equal(typeLabels[index], row["tipo"]);
                    Assert.Equal(index == 0 ? "No técnica" : "Técnica", row["tecnica"]);
                    Assert.Equal("Vinculada", row["huerfana"]);
                    Assert.Equal(index == 2 ? "Privilegiada" : "Sin privilegio", row["privilegiada"]);
                }
            }
            var byUsername = await service.QueryAsync(new(code, FiltersJson: Filters(accounts[1].Username)));
            Assert.Equal(accounts[1].Username, Assert.Single(byUsername.Items)["cuenta"]);
            var orphan = await service.QueryAsync(new(code, FiltersJson: Filters("huerfana-buscada")));
            var orphanRow = Assert.Single(orphan.Items);
            Assert.Equal("huerfana-buscada", orphanRow["cuenta"]);
            Assert.Equal("Huérfana", orphanRow["huerfana"]);
            var absent = await service.QueryAsync(new(code, FiltersJson: Filters("persona-sin-coincidencias")));
            Assert.Empty(absent.Items);
            Assert.Equal(0, absent.Total);
            var publicScope = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["person_public_id"] = person.PublicId.ToString(), ["technical_platform_public_id"] = platform.PublicId.ToString(),
                ["selectedColumns"] = "cuenta"
            });
            var byPublicIds = await service.QueryAsync(new(code, FiltersJson: publicScope));
            Assert.Equal(accounts.Select(x => x.Username), byPublicIds.Items.Select(x => x["cuenta"]));
            foreach (var scopeKey in new[] { "person_public_id", "technical_platform_public_id", "applicationId" })
            {
                var unknownScope = JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    [scopeKey] = Guid.NewGuid().ToString(), ["persona"] = person.FirstName, ["selectedColumns"] = "cuenta"
                });
                var unknown = await service.QueryAsync(new(code, FiltersJson: unknownScope));
                Assert.Equal(0, unknown.Total);
                Assert.Empty(unknown.Items);
            }
            var generated = await service.GenerateAsync(new(code, "CSV", FiltersJson: Filters(person.FirstName)));
            Assert.Equal("Completed", generated.Status);
            await using var persisted = fixture.CreateContext();
            var reference = await persisted.ReportRuns.AsNoTracking().Where(x => x.PublicId == generated.Id)
                .Select(x => x.Content).SingleAsync();
            var csv = await artifacts.ReadAsync(reference);
            Assert.All(accounts, account => Assert.Contains(account.Username, csv, StringComparison.Ordinal));
            Assert.DoesNotContain("ajena-", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("huerfana-buscada", csv, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AccessReportKeepsAllObservedValuesAndFiltersByCanonicalApplicationId()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "ACCESS-LISTS", FirstName = "Persona de listas" };
        var platform = new TechnicalPlatform { Code = "ACCESS-LISTS", Name = "Plataforma de listas" };
        var app = new BusinessApplication { Code = "ACCESS-APP", Name = "Aplicación seleccionada" };
        var otherApp = new BusinessApplication { Code = "OTHER-APP", Name = "Otra aplicación" };
        db.AddRange(person, platform, app, otherApp, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "ACCESS-CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta-seleccionada" };
        var otherAccount = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "otra-cuenta" };
        db.AddRange(connection, account, otherAccount);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "ACCESS-CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "ACCESS-RESOURCE", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
        var otherApplicationConnector = new BusinessApplicationConnector { BusinessApplicationId = otherApp.Id, ConnectorId = connector.Id };
        var identity = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id };
        var otherIdentity = new AccountTechnicalConnection { AccountId = otherAccount.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id };
        db.AddRange(applicationConnector, otherApplicationConnector, identity, otherIdentity);
        await db.SaveChangesAsync();
        db.AddRange(
            new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = applicationConnector.Id, AccountTechnicalConnectionId = identity.Id },
            new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = otherApplicationConnector.Id, AccountTechnicalConnectionId = otherIdentity.Id });
        var roles = Enumerable.Range(1, 16).Select(index => new TechnicalRole
        {
            Code = $"ROLE-{index}", Name = $"Rol {index:D2}", ConnectorId = connector.Id, BusinessApplicationId = app.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
        }).ToArray();
        var permissions = Enumerable.Range(1, 16).Select(index => new TechnicalPermission
        {
            Code = $"PERMISSION-{index}", Name = $"Permiso {index:D2}", ConnectorId = connector.Id,
            BusinessApplicationId = app.Id, TechnicalAccessResourceId = resource.Id
        }).ToArray();
        db.TechnicalRoles.AddRange(roles);
        db.TechnicalPermissions.AddRange(permissions);
        await db.SaveChangesAsync();
        for (var index = 0; index < roles.Length; index++)
        {
            db.AddRange(
                new AccountTechnicalRoleAssignment { AccountId = account.Id, TechnicalRoleId = roles[index].Id, ObservedState = TechnicalAccessAssignmentStates.Present },
                new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = permissions[index].Id, ObservedState = TechnicalAccessAssignmentStates.Present },
                new TechnicalRolePermission { TechnicalRoleId = roles[index].Id, TechnicalPermissionId = permissions[index].Id });
        }
        var otherRole = new TechnicalRole
        {
            Code = "OTHER-ROLE", Name = "Rol de otra aplicación", ConnectorId = connector.Id,
            BusinessApplicationId = otherApp.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement
        };
        db.TechnicalRoles.Add(otherRole);
        await db.SaveChangesAsync();
        db.AccountTechnicalRoleAssignments.Add(new AccountTechnicalRoleAssignment
        {
            AccountId = account.Id, TechnicalRoleId = otherRole.Id, ObservedState = TechnicalAccessAssignmentStates.Present
        });
        await db.SaveChangesAsync();
        var filters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["applicationId"] = app.PublicId.ToString(),
            ["selectedColumns"] = "cuenta,aplicacion,roles_esperados,permisos_esperados,roles_observados,permisos_observados,comparacion_accesos,estado_evidencia"
        });
        foreach (var code in new[] { "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
        {
            using var artifacts = new TemporaryArtifacts();
            var service = new ReportService(db, artifactStore: artifacts.Store);
            var result = await service.QueryAsync(new(code, FiltersJson: filters));
            var row = Assert.Single(result.Items);
            Assert.Equal(1, result.Total);
            Assert.Equal(account.Username, row["cuenta"]);
            Assert.Equal(app.Name, row["aplicacion"]);
            Assert.Equal(roles.Select(x => x.Name), row["roles_observados"].Split(", "));
            // El mismo Permiso directo y heredado se presenta una sola vez.
            Assert.Equal(permissions.Select(x => x.Name), row["permisos_observados"].Split(", "));
            Assert.Equal("—", row["roles_esperados"]);
            Assert.Equal("—", row["permisos_esperados"]);
            Assert.Equal("Sin evidencia suficiente", row["comparacion_accesos"]);
            Assert.DoesNotContain(result.AvailableColumns, x => x.Key is "roles" or "permisos");
            Assert.DoesNotContain(result.Columns, x => x.Key.StartsWith("__", StringComparison.Ordinal));
            Assert.DoesNotContain(result.AvailableColumns, x => x.Key.StartsWith("__", StringComparison.Ordinal));
            var generated = await service.GenerateAsync(new(code, "CSV", FiltersJson: filters));
            Assert.Equal("Completed", generated.Status);
            var reference = await db.ReportRuns.AsNoTracking().Where(x => x.PublicId == generated.Id).Select(x => x.Content).SingleAsync();
            var csv = await artifacts.ReadAsync(reference);
            Assert.Contains(string.Join(", ", roles.Select(x => x.Name)), csv, StringComparison.Ordinal);
            Assert.Contains(string.Join(", ", permissions.Select(x => x.Name)), csv, StringComparison.Ordinal);
            Assert.DoesNotContain(otherAccount.Username, csv, StringComparison.Ordinal);
            Assert.DoesNotContain(otherRole.Name, csv, StringComparison.Ordinal);
            Assert.DoesNotContain("__application_ids", csv, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AccessReportsCalculateCurrentModelWithoutCertificationAndKeepRecipientAndEvidenceBoundaries()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "ACCESS-CURRENT", FirstName = "Modelo vigente", EmploymentStatus = "Active" };
        var platform = new TechnicalPlatform { Code = "CURRENT-PLATFORM", Name = "Plataforma vigente" };
        var app = new BusinessApplication { Code = "CURRENT-APP", Name = "Aplicación vigente" };
        var unitType = new OrganizationUnitType { Code = "CURRENT-UNIT-TYPE", Name = "Tipo de Unidad" };
        var position = new Position { Code = "CURRENT-POSITION", Name = "Posición" };
        var laborRole = new LaborRole { Code = "CURRENT-LABOR", Name = "Rol Laboral" };
        db.AddRange(person, platform, app, unitType, position, laborRole,
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        Assert.True(unitType.Id > 0);
        var unit = new OrganizationUnit
        {
            Code = "CURRENT-UNIT", Name = "Unidad", OrganizationUnitTypeId = unitType.Id
        };
        db.OrganizationUnits.Add(unit);
        await db.SaveChangesAsync();
        Assert.True(unit.Id > 0);
        var connection = new TechnicalConnection { Code = "CURRENT-CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "receptora", CreatedAt = now.AddDays(-2) };
        var sibling = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "hermana", CreatedAt = now.AddDays(-1) };
        var unitPosition = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.AddRange(connection, account, sibling, unitPosition);
        await db.SaveChangesAsync();
        // CreatedAt pertenece a la auditoría del alta. Preparar el período histórico
        // después de insertar, conservando las FK y el comportamiento real del contexto.
        await db.Accounts.Where(x => x.Id == account.Id).ExecuteUpdateAsync(setters =>
            setters.SetProperty(x => x.CreatedAt, now.AddDays(-2)));
        await db.Accounts.Where(x => x.Id == sibling.Id).ExecuteUpdateAsync(setters =>
            setters.SetProperty(x => x.CreatedAt, now.AddDays(-1)));
        Assert.Equal(now.AddDays(-2), await db.Accounts.AsNoTracking().Where(x => x.Id == account.Id)
            .Select(x => x.CreatedAt).SingleAsync());
        Assert.Equal(now.AddDays(-1), await db.Accounts.AsNoTracking().Where(x => x.Id == sibling.Id)
            .Select(x => x.CreatedAt).SingleAsync());
        var connector = new Connector { Code = "CURRENT-CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "CURRENT-RESOURCE", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var role = new TechnicalRole
        {
            Code = "CURRENT-ROLE", Name = "Rol esperado", BusinessApplicationId = app.Id, ConnectorId = connector.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
        };
        var permission = new TechnicalPermission
        {
            Code = "CURRENT-PERMISSION", Name = "Permiso esperado", BusinessApplicationId = app.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id
        };
        var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
        var identity = new AccountTechnicalConnection
        {
            AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution
        };
        db.AddRange(role, permission, applicationConnector, identity);
        await db.SaveChangesAsync();
        var recipient = new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id, BusinessApplicationConnectorId = applicationConnector.Id, AccountTechnicalConnectionId = identity.Id
        };
        var formal = new PersonOrganizationalAssignment
        {
            PersonId = person.Id, OrganizationUnitPositionId = unitPosition.Id, ValidFrom = now.AddDays(-3)
        };
        db.AddRange(recipient, formal,
            new PositionLaborRole { PositionId = position.Id, LaborRoleId = laborRole.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = role.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();
        const string columns = "cuenta,roles_esperados,permisos_esperados,roles_observados,permisos_observados,comparacion_accesos,estado_evidencia,esperado_calculado_al,evidencia_desde,evidencia_fecha";
        var filters = JsonSerializer.Serialize(new Dictionary<string, string> { ["selectedColumns"] = columns });
        foreach (var code in new[] { "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
        {
            var result = await new ReportService(db).QueryAsync(new(code, FiltersJson: filters));
            Assert.Equal(2, result.Total);
            var row = Assert.Single(result.Items, x => x["cuenta"] == account.Username);
            Assert.Equal(role.Name, row["roles_esperados"]);
            Assert.Equal(permission.Name, row["permisos_esperados"]);
            Assert.Equal("—", row["roles_observados"]);
            Assert.Equal("Sin evidencia suficiente", row["comparacion_accesos"]);
            Assert.NotEqual("—", row["esperado_calculado_al"]);
            var siblingRow = Assert.Single(result.Items, x => x["cuenta"] == sibling.Username);
            Assert.Equal("—", siblingRow["roles_esperados"]);
            Assert.Equal("—", siblingRow["permisos_esperados"]);
            // Excluir por fecha a la receptora no debe inventar otra fila sin Cuenta.
            var dateFiltered = await new ReportService(db).QueryAsync(new(code, DateFrom: now.AddHours(-36), FiltersJson: filters));
            Assert.Equal(sibling.Username, Assert.Single(dateFiltered.Items)["cuenta"]);
            foreach (var filterKey in new[] { "comparacion_accesos", "field_comparacion_accesos", "column_comparacion_accesos" })
            {
                var missingFilters = JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["selectedColumns"] = columns, [filterKey] = "Missing"
                });
                var missing = await new ReportService(db).QueryAsync(new(code, FiltersJson: missingFilters));
                Assert.Equal(0, missing.Total);
                Assert.Empty(missing.Items);
            }
        }
        Assert.Empty(await db.CertificationItems.ToArrayAsync());
        var observedRole = new AccountTechnicalRoleAssignment
        {
            AccountId = account.Id, TechnicalRoleId = role.Id, ObservedState = TechnicalAccessAssignmentStates.Present,
            LastObservedAt = now.AddHours(-2)
        };
        var absentPermission = new AccountTechnicalPermissionAssignment
        {
            AccountId = account.Id, TechnicalPermissionId = permission.Id, ObservedState = TechnicalAccessAssignmentStates.Absent,
            LastObservedAt = now.AddHours(-1)
        };
        db.AddRange(observedRole, absentPermission);
        await db.SaveChangesAsync();
        var insufficient = await new ReportService(db).QueryAsync(new("ACCESS_BY_PERSON", FiltersJson: filters));
        Assert.Equal("Sin evidencia suficiente", Assert.Single(insufficient.Items, x => x["cuenta"] == account.Username)["comparacion_accesos"]);
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        await db.SaveChangesAsync();
        var confirmed = await new ReportService(db).QueryAsync(new("ACCESS_BY_PERSON", FiltersJson: filters));
        var confirmedRow = Assert.Single(confirmed.Items, x => x["cuenta"] == account.Username);
        Assert.Equal("Faltantes", confirmedRow["comparacion_accesos"]);
        Assert.Equal("Disponible", confirmedRow["estado_evidencia"]);
        Assert.Equal(now.AddHours(-2).ToString("yyyy-MM-dd HH:mm:ss zzz"), confirmedRow["evidencia_desde"]);
        Assert.Equal(now.AddHours(-1).ToString("yyyy-MM-dd HH:mm:ss zzz"), confirmedRow["evidencia_fecha"]);
        foreach (var code in new[] { "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
        {
            var missingFilters = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["selectedColumns"] = columns, ["comparacion_accesos"] = "Missing"
            });
            var service = new ReportService(db);
            var missing = await service.QueryAsync(new(code, FiltersJson: missingFilters));
            Assert.Equal(1, missing.Total);
            Assert.Equal(account.Username, Assert.Single(missing.Items)["cuenta"]);
            var generated = await service.GenerateAsync(new(code, "JSON", FiltersJson: missingFilters));
            Assert.Equal("Completed", generated.Status);
            await using var persisted = fixture.CreateContext();
            var content = await persisted.ReportRuns.AsNoTracking().Where(x => x.PublicId == generated.Id)
                .Select(x => x.Content).SingleAsync();
            using var exported = JsonDocument.Parse(content);
            Assert.Equal(1, exported.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(account.Username, Assert.Single(exported.RootElement.GetProperty("rows").EnumerateArray()).GetProperty("cuenta").GetString());
            // Un faltante confirmado sigue siendo tal aunque otro acceso no tenga evidencia.
            observedRole.ObservedState = TechnicalAccessAssignmentStates.Unknown;
            await db.SaveChangesAsync();
            var partial = await service.QueryAsync(new(code, FiltersJson: missingFilters));
            var partialRow = Assert.Single(partial.Items);
            Assert.Equal(account.Username, partialRow["cuenta"]);
            Assert.Equal("Incompleta", partialRow["estado_evidencia"]);
            observedRole.ObservedState = TechnicalAccessAssignmentStates.Present;
            await db.SaveChangesAsync();
        }
        // La exclusión cambia el esperado. La Cuenta conserva su observación hasta que ejecute el Worker.
        absentPermission.ObservedState = TechnicalAccessAssignmentStates.Present;
        await db.SaveChangesAsync();
        var editor = new PersonAccessExclusionService(db, PartialUpdateSqlFixture.Audit(db));
        var context = new PersonAccessExclusionRequest(person.PublicId, "Position", formal.PublicId);
        var preview = await editor.PreviewAsync(context, default);
        var selection = new AccessExclusionSelection([new("TechnicalPermission", permission.PublicId)], "Segregación de funciones", preview.Version);
        var changeId = await editor.SaveAsync(context with { Selection = selection }, default);
        Assert.NotNull(changeId);
        const string exportColumns = "cuenta,roles_esperados,permisos_esperados,roles_observados,permisos_observados,comparacion_accesos";
        var exportFilters = JsonSerializer.Serialize(new Dictionary<string, string> { ["selectedColumns"] = exportColumns, ["sortBy"] = "cuenta", ["sortDir"] = "asc" });
        using (var artifacts = new TemporaryArtifacts())
        {
            var reportService = new ReportService(db, artifactStore: artifacts.Store);
            foreach (var code in new[] { "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
            {
                var view = await reportService.QueryAsync(new(code, FiltersJson: exportFilters, SortBy: "cuenta", SortDir: "asc"));
                Assert.Equal(2, view.Total);
                var excludedRow = Assert.Single(view.Items, x => x["cuenta"] == account.Username);
                Assert.Equal(role.Name, excludedRow["roles_esperados"]);
                Assert.Equal("—", excludedRow["permisos_esperados"]);
                Assert.Equal(permission.Name, excludedRow["permisos_observados"]);
                Assert.Equal("Excedentes", excludedRow["comparacion_accesos"]);
                var expected = view.Items.Select(row => exportColumns.Split(',').Select(column => row[column]).ToArray()).ToArray();
                foreach (var format in new[] { "CSV", "EXCEL" })
                {
                    var output = await reportService.GenerateAsync(new(code, format, FiltersJson: exportFilters));
                    var run = await db.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == output.Id);
                    Assert.True(output.Status == "Completed", run.Error);
                    if (format == "CSV")
                    {
                        var lines = (await artifacts.ReadAsync(run.Content)).Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                        Assert.Equal(expected.Select(values => string.Join(";", values.Select(v => $"\"{v.Replace("\"", "\"\"")}\""))), lines.Skip(1));
                    }
                    else
                    {
                        var workbook = await new ReportWorkbookPreviewService(artifacts.Store).ReadAsync(run, 1, 1, 100);
                        Assert.Equal(expected, workbook.Rows.Skip(1).Select(row => row.ToArray()).ToArray());
                    }
                }
            }
        }
        // La vigencia cambia el esperado sin certificación y sin reutilizar DesiredState.
        // Completar la continuación del fixture de lectura antes de restablecer el modelo.
        var change = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == changeId);
        change.Status = ExecutionQueueStatuses.Completed;
        change.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var marked = await editor.PreviewAsync(context, default);
        await editor.SaveAsync(context with { Selection = new([], "Restituir el modelo del escenario", marked.Version) }, default);
        absentPermission.ObservedState = TechnicalAccessAssignmentStates.Absent;
        formal.ValidTo = now.AddMinutes(-1);
        await db.SaveChangesAsync();
        var expired = await new ReportService(db).QueryAsync(new("ACCESS_BY_PERSON", FiltersJson: filters));
        var expiredRow = Assert.Single(expired.Items, x => x["cuenta"] == account.Username);
        Assert.Equal("—", expiredRow["roles_esperados"]);
        Assert.Equal("—", expiredRow["permisos_esperados"]);
        Assert.Equal(role.Name, expiredRow["roles_observados"]);
        Assert.Equal("Excedentes", expiredRow["comparacion_accesos"]);
        formal.ValidTo = null;
        recipient.IsDeleted = true;
        await db.SaveChangesAsync();
        var unresolved = await new ReportService(db).QueryAsync(new("ACCESS_BY_PERSON", FiltersJson: filters));
        var unresolvedRow = Assert.Single(unresolved.Items, x => x["cuenta"] == "Sin Cuenta receptora activa");
        Assert.Equal(role.Name, unresolvedRow["roles_esperados"]);
        Assert.Equal(permission.Name, unresolvedRow["permisos_esperados"]);
        Assert.Equal("Sin evidencia suficiente", unresolvedRow["comparacion_accesos"]);
        Assert.Equal("2", unresolved.Kpis["Cuentas"]);
        // Cambiar la receptora no traslada una autorización directa de su Cuenta original.
        var siblingIdentity = new AccountTechnicalConnection
        {
            AccountId = sibling.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        };
        var directSource = new AccountTechnicalRoleAssignmentSource
        {
            AccountTechnicalRoleAssignmentId = observedRole.Id, SourceName = "Autorización directa",
            ValidFrom = now.AddDays(-1)
        };
        db.AddRange(siblingIdentity, directSource);
        await db.SaveChangesAsync();
        formal.ValidTo = now.AddMinutes(-1);
        recipient.IsDeleted = false;
        recipient.AccountTechnicalConnectionId = siblingIdentity.Id;
        await db.SaveChangesAsync();
        var direct = await new ReportService(db).QueryAsync(new("ACCESS_BY_PERSON", FiltersJson: filters));
        Assert.Equal("—", Assert.Single(direct.Items, x => x["cuenta"] == sibling.Username)["roles_esperados"]);
        var directUnresolved = Assert.Single(direct.Items, x => x["cuenta"] == "Sin Cuenta receptora activa");
        Assert.Equal(role.Name, directUnresolved["roles_esperados"]);
        Assert.Equal("—", directUnresolved["permisos_esperados"]);
        directSource.ValidUntil = now.AddMinutes(-1);
        await db.SaveChangesAsync();
        var directExpired = await new ReportService(db).QueryAsync(new("ACCESS_BY_PERSON", FiltersJson: filters));
        Assert.Equal(2, directExpired.Total);
        Assert.All(directExpired.Items, row => Assert.Equal("—", row["roles_esperados"]));
        Assert.Empty(await db.CertificationItems.ToArrayAsync());

        // Tres ventanas de Personas comparten la misma raíz. Resolver el grafo
        // una vez no debe perder necesidades sin Cuenta ni contaminar otra lectura.
        var windowPeople = Enumerable.Range(1, 201).Select(index => new Person
        {
            EmployeeNumber = $"ACCESS-WINDOW-{index:D3}", FirstName = $"Ventana compartida {index:D3}"
        }).ToArray();
        db.Persons.AddRange(windowPeople);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.AddRange(windowPeople.Select(item => new PersonOrganizationalAssignment
        {
            PersonId = item.Id, OrganizationUnitPositionId = unitPosition.Id, ValidFrom = now.AddDays(-3)
        }));
        await db.SaveChangesAsync();
        var windowFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["selectedColumns"] = columns, ["persona"] = "Ventana compartida"
        });
        var graphReads = new GraphReadCounter();
        var windowOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(graphReads).Options;
        await using (var windowRead = new SataxisDbContext(windowOptions))
        {
            var page = await new ReportService(windowRead).QueryAsync(new("ACCESS_BY_PERSON",
                FiltersJson: windowFilters, Page: 2, PageSize: 100));
            Assert.Equal(201, page.Total);
            Assert.Equal(100, page.Items.Count);
            Assert.All(page.Items, row =>
            {
                Assert.Equal("Sin Cuenta receptora activa", row["cuenta"]);
                Assert.Equal(role.Name, row["roles_esperados"]);
                Assert.Equal(permission.Name, row["permisos_esperados"]);
            });
            Assert.Equal(1, graphReads.Count);
        }
        role.Status = "Inactive";
        await db.SaveChangesAsync();
        await using (var nextRead = fixture.CreateContext())
        {
            var page = await new ReportService(nextRead).QueryAsync(new("ACCESS_BY_PERSON",
                FiltersJson: windowFilters, PageSize: 200));
            Assert.Equal(201, page.Total);
            Assert.All(page.Items, row => Assert.Equal("—", row["roles_esperados"]));
            Assert.All(page.Items, row => Assert.Equal(permission.Name, row["permisos_esperados"]));
        }
    }

    private sealed class TemporaryArtifacts : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sataxis-current-access-tests", Guid.NewGuid().ToString("N"));
        internal ReportArtifactStore Store { get; }
        internal TemporaryArtifacts() => Store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = _root }).Build());
        internal async Task<string> ReadAsync(string reference)
        {
            await using var stream = await Store.OpenReadAsync(reference); using var reader = new StreamReader(stream!);
            return await reader.ReadToEndAsync();
        }
        public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
    }

    private sealed class GraphReadCounter : DbCommandInterceptor
    {
        internal int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM [sataxis].[TechnicalRoleOperation]", StringComparison.Ordinal)) Count++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
