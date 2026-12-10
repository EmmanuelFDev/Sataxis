using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TechnicalCatalogPendingTasksSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingCatalogKeepsOlderWorkAndOrdersBeforePagingWithoutChangingSelectors()
    {
        await using var fixture = new PartialUpdateSqlFixture { ApplyPublicIdentifierResponseFilter = true };
        await fixture.InitializeAsync();
        Guid applicationId;
        await using (var db = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "PL", Name = "Plataforma" };
            var application = new BusinessApplication { Code = "AP", Name = "Aplicación" };
            db.AddRange(platform, application);
            await db.SaveChangesAsync();
            applicationId = application.PublicId;
            var connection = new TechnicalConnection { Code = "CN", Name = "Conexión", TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "CO", Name = "Conector", TechnicalConnectionId = connection.Id };
            var resource = new TechnicalAccessResource { Code = "RE", BusinessApplicationId = application.Id,
                TechnicalConnectionId = connection.Id, ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup, ExternalReference = "GRUPO_FICTICIO", ExternalReferenceType = "SamAccountName" };
            db.AddRange(connector, resource);
            await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
            for (var i = 0; i < 12; i++)
            {
                var role = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = $"R{i}", Name = $"Nombre {i:00}", BusinessApplicationId = application.Id, ConnectorId = connector.Id, Status = i == 11 ? "Inactive" : "Active" };
                var permission = new TechnicalPermission { Code = $"P{i}", Name = role.Name, BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership", Status = role.Status };
                db.AddRange(role, permission);
                await db.SaveChangesAsync();
                foreach (var (kind, id, job) in new[] { ("TechnicalRole", role.Id, ExecutionQueueTypes.RoleModelApplication), ("TechnicalPermission", permission.Id, ExecutionQueueTypes.PermissionModelApplication) })
                {
                    if (i == 11) continue;
                    // La tarea más nueva completada no puede ocultar el trabajo previo.
                    var first = Task(kind, id, job, i == 0 ? ExecutionQueueStatuses.Failed : i == 1 ? ExecutionQueueStatuses.Completed : ExecutionQueueStatuses.Queued);
                    db.Add(first);
                    await db.SaveChangesAsync();
                    if (i == 1)
                    {
                        var child = Task("Person", null, ExecutionQueueTypes.AccessModelPersonReconciliation, ExecutionQueueStatuses.Running);
                        child.ParentExecutionQueueItemId = first.Id;
                        db.Add(child);
                    }
                    if (i == 0) db.Add(Task(kind, id, ExecutionQueueTypes.TechnicalCatalogLifecycle, ExecutionQueueStatuses.Queued));
                    await db.SaveChangesAsync();
                    db.Add(Task(kind, id, job, ExecutionQueueStatuses.Completed));
                    await db.SaveChangesAsync();
                }
            }
        }
        var counter = new QueueReadCounter();
        await fixture.StartAsync(provider => new TechnicalAccessCatalogController(new TechnicalAccessCatalogService(provider.GetRequiredService<SataxisDbContext>())), counter);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var kind in new[] { "technicalroles", "technicalpermissions" })
        {
            // Las tareas propias y las relacionadas son proyecciones distintas.
            // Medir el lote propio y el relacionado por separado.
            await using var projectionDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
                .AddInterceptors(counter).Options);
            var entityType = kind == "technicalroles" ? nameof(TechnicalRole) : nameof(TechnicalPermission);
            var ids = kind == "technicalroles"
                ? await projectionDb.TechnicalRoles.AsNoTracking().Select(item => new { item.Id, item.PublicId }).ToDictionaryAsync(item => item.Id, item => item.PublicId)
                : await projectionDb.TechnicalPermissions.AsNoTracking().Select(item => new { item.Id, item.PublicId }).ToDictionaryAsync(item => item.Id, item => item.PublicId);
            counter.Reads = 0;
            counter.Commands.Clear();
            var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(projectionDb, entityType, ids);
            var ownReads = counter.Reads;
            // Elegir claves antes de leer JSON agrega una lectura fija. La cadena
            // debe seguir siendo constante al aumentar entidades, sin ordenar filas anchas.
            Assert.True(ownReads is >= 1 and <= 7, $"Lecturas propias: {ownReads}. SQL:\n" + string.Join("\n---\n", counter.Commands));
            var keyCommands = counter.Commands.Where(sql => sql.Contains("SELECT TOP",StringComparison.OrdinalIgnoreCase)).ToArray();
            Assert.NotEmpty(keyCommands);
            Assert.All(keyCommands,sql => Assert.DoesNotContain(nameof(ExecutionQueueItem.PayloadJson),sql));
            // El reporte usa su corte Snapshot y otra forma SQL de seleccionar
            // claves. Debe conservar exactamente las mismas tareas y su orden.
            using (var reportScope = new ReportReadScope())
            {
                var reportOwn = await GovernedOperationSummaryQuery.LatestByEntityAsync(projectionDb, entityType, ids);
                Assert.Equal(JsonSerializer.Serialize(own), JsonSerializer.Serialize(reportOwn));
                Assert.Empty(projectionDb.ChangeTracker.Entries());
            }
            counter.Reads = 0;
            await GovernedOperationSummaryQuery.LatestByEntityAsync(projectionDb, entityType,
                ids.Take(2).ToDictionary(pair => pair.Key, pair => pair.Value));
            Assert.Equal(ownReads, counter.Reads);
            counter.Reads = 0;
            await EntityPendingOperationSummaryQuery.VisibleAsync(projectionDb, entityType, ids, own, default);
            var relatedReads = counter.Reads;
            // EXISTS evita descargar operaciones sin tareas. Esa consulta ahora
            // también menciona ExecutionQueueItem y el interceptor la cuenta.
            // Comprobar el lote pequeño además del techo: no admitir N+1.
            Assert.InRange(relatedReads, 0, 9);
            var smallerIds = ids.Take(2).ToDictionary(pair => pair.Key, pair => pair.Value);
            counter.Reads = 0;
            await EntityPendingOperationSummaryQuery.VisibleAsync(projectionDb, entityType, smallerIds,
                own.Where(pair => smallerIds.ContainsKey(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value), default);
            Assert.Equal(relatedReads, counter.Reads);
            // Comprobar también la paginación ordinaria de ambas superficies:
            // no debe devolver todo el catálogo ni repetir la primera página.
            foreach (var direction in new[] { "asc", "desc" })
            {
                var query = $"businessApplicationId={applicationId}&includeInactive=true&pageSize=10&sortBy=name&sortDir={direction}";
                var expectedNames = Enumerable.Range(0, 12).Select(i => $"Nombre {i:00}");
                if (direction == "desc") expectedNames = expectedNames.Reverse();
                var selectorFirst = await fixture.Client.GetFromJsonAsync<TechnicalAccessCatalogPage>($"/api/technicalaccesscatalog/{kind}?{query}&page=1");
                var selectorLast = await fixture.Client.GetFromJsonAsync<TechnicalAccessCatalogPage>($"/api/technicalaccesscatalog/{kind}?{query}&page=2");
                Assert.Equal(12, selectorFirst!.Total);
                Assert.Equal(10, selectorFirst.Items.Count);
                Assert.Equal(2, selectorLast!.Items.Count);
                Assert.Equal(expectedNames, selectorFirst.Items.Concat(selectorLast.Items).Select(item => item.Name));

                var tableFirst = await fixture.Client.GetFromJsonAsync<TechnicalAccessTablePage>($"/api/technicalaccesscatalog/{kind}/table?{query}&page=1");
                var tableLast = await fixture.Client.GetFromJsonAsync<TechnicalAccessTablePage>($"/api/technicalaccesscatalog/{kind}/table?{query}&page=2");
                Assert.Equal(12, tableFirst!.Total);
                Assert.Equal(10, tableFirst.Items.Count);
                Assert.Equal(2, tableLast!.Items.Count);
                Assert.Equal(expectedNames, tableFirst.Items.Concat(tableLast.Items).Select(item => item.Access.Name));
            }
            var route = $"/api/technicalaccesscatalog/{kind}/table?businessApplicationId={applicationId}&includeInactive=true&pageSize=10&sortBy=governance";
            foreach (var direction in new[] { "asc", "desc" })
            {
                counter.Reads = 0;
                var firstResponse = await fixture.Client.GetAsync($"{route}&sortDir={direction}&page=1");
                Assert.True(firstResponse.IsSuccessStatusCode, await firstResponse.Content.ReadAsStringAsync());
                var first = await firstResponse.Content.ReadFromJsonAsync<TechnicalAccessTablePage>();
                // Una ventana global de etiquetas y otra de hidratación de la página.
                // El límite por ventana sigue siendo por conjunto, no por fila.
                Assert.InRange(counter.Reads, 1, 2 * (ownReads + relatedReads));
                var last = await fixture.Client.GetFromJsonAsync<TechnicalAccessTablePage>($"{route}&sortDir={direction}&page=2");
                Assert.Equal(12, first!.Total);
                Assert.Equal(10, first.Items.Count);
                Assert.Equal(2, last!.Items.Count);
                var rows = first.Items.Concat(last.Items).ToArray();
                Assert.Equal("Nombre 11", rows[^1].Access.Name); // Vacíos al final en ambas direcciones.
                Assert.Empty(rows[^1].GovernedOperations);
                var failed = Assert.Single(rows.Where(x => x.Access.Name == "Nombre 00"));
                Assert.Equal(2, failed.GovernedOperations.Count);
                Assert.Equal("Failed", failed.GovernedOperations[0].Status);
                Assert.Equal("RequiresAttention", failed.GovernedOperations[0].PresentationState);
                Assert.True(GovernedOperationPresentation.BlocksTechnicalModel(failed.GovernedOperations[0]));
                Assert.Equal(failed.GovernedOperations[0].TaskId, failed.ModelChangeTaskId);
                Assert.All(failed.GovernedOperations, op => Assert.Equal(failed.Access.Id, op.EntityId));
                var children = Assert.Single(rows.Where(x => x.Access.Name == "Nombre 01"));
                Assert.Equal("AppliedWithChildren", Assert.Single(children.GovernedOperations).PresentationState);
                Assert.Equal(1, children.GovernedOperations[0].ChildSummary.Active);
                var expected = direction == "asc"
                    ? Enumerable.Range(2, 9).Select(i => $"Nombre {i:00}").Append("Nombre 01").Append("Nombre 00").Append("Nombre 11")
                    : new[] { "Nombre 00", "Nombre 01" }.Concat(Enumerable.Range(2, 9).Select(i => $"Nombre {i:00}")).Append("Nombre 11");
                Assert.Equal(expected, rows.Select(x => x.Access.Name));
            }
            var clamped = await fixture.Client.GetFromJsonAsync<TechnicalAccessTablePage>($"{route}&page=99");
            Assert.Equal(2, clamped!.Page);
            var filtered = await fixture.Client.GetFromJsonAsync<TechnicalAccessTablePage>($"/api/technicalaccesscatalog/{kind}/table?search=Nombre%2011&includeInactive=false");
            Assert.Empty(filtered!.Items);
            var inactive = await fixture.Client.GetFromJsonAsync<TechnicalAccessTablePage>(
                $"/api/technicalaccesscatalog/{kind}/table?status=Inactive&includeInactive=true&pageSize=10");
            Assert.Equal(1, inactive!.Total);
            Assert.Equal("Nombre 11", Assert.Single(inactive.Items).Access.Name);
            var selector = await fixture.Client.GetStringAsync($"/api/technicalaccesscatalog/{kind}?pageSize=10");
            Assert.DoesNotContain("governedOperations", selector);
            Assert.DoesNotContain("modelChangeTaskId", selector);
            using var json = JsonDocument.Parse(await fixture.Client.GetStringAsync(route));
            Assert.False(json.RootElement.GetProperty("items")[0].GetProperty("access").TryGetProperty("internalId", out _));
            // El filtro público real omite los identificadores nulos, incluso en filas sin tareas.
            using var idleJson = JsonDocument.Parse(await fixture.Client.GetStringAsync(
                $"/api/technicalaccesscatalog/{kind}/table?search=Nombre%2011&includeInactive=true"));
            var idle = Assert.Single(idleJson.RootElement.GetProperty("items").EnumerateArray());
            Assert.False(idle.TryGetProperty("modelChangeTaskId", out _));
            Assert.Empty(idle.GetProperty("governedOperations").EnumerateArray());
            using var pendingJson = JsonDocument.Parse(await fixture.Client.GetStringAsync(
                $"/api/technicalaccesscatalog/{kind}/table?search=Nombre%2000"));
            var pending = Assert.Single(pendingJson.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(pending.GetProperty("governedOperations")[0].GetProperty("taskId").GetGuid(),
                pending.GetProperty("modelChangeTaskId").GetGuid());
        }
        fixture.SetRole(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync("/api/technicalaccesscatalog/technicalroles/table")).StatusCode);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingApplicationOrderingClearsFinalCancelledChildrenWithoutDeletingHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            var apps = Enumerable.Range(0, 2014).Select(i => new BusinessApplication
            {
                Code = $"A{i}", Name = $"Aplicación {i}", Status = i == 2 ? "Inactive" : "Active",
                Criticality = i % 2 == 0 ? "High" : "Low",
                CertificationFrequency = i % 2 == 0 ? "Monthly" : "Daily"
            }).ToArray();
            db.AddRange(apps);
            await db.SaveChangesAsync();
            var cancelled = Task(nameof(BusinessApplication), apps[0].Id, ExecutionQueueTypes.AccessModelReconciliation, ExecutionQueueStatuses.Completed);
            db.AddRange(cancelled, Task(nameof(BusinessApplication), apps[1].Id, ExecutionQueueTypes.TechnicalCatalogLifecycle, ExecutionQueueStatuses.Queued));
            await db.SaveChangesAsync();
            var child = Task("Person", null, ExecutionQueueTypes.AccessModelPersonReconciliation, ExecutionQueueStatuses.Cancelled);
            child.ParentExecutionQueueItemId = cancelled.Id;
            db.Add(child);
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db));
            var first = await service.ListAsync(new PagedRequest { Page = 1, PageSize = 1, SortBy = "governance", SortDir = "asc" });
            Assert.Equal("Aplicación 1", Assert.Single(first.Items).Name);
            var second = await service.ListAsync(new PagedRequest { Page = 1, PageSize = 1, SortBy = "governance", SortDir = "desc" });
            Assert.Equal("Aplicación 1", Assert.Single(second.Items).Name);
            var apps = await db.BusinessApplications.AsNoTracking().ToArrayAsync();
            // Más de una ventana de claves. Las tareas de A1 quedan fuera del
            // filtro, por lo que ambos sentidos conservan Nombre ascendente
            // como desempate canónico de las etiquetas vacías.
            var expected = apps.Where(application => application.Status == "Active" && application.Criticality == "High"
                    && application.CertificationFrequency == "Monthly")
                .OrderBy(application => application.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es"), true))
                .Select(application => application.PublicId).ToArray();
            Assert.Equal(1006, expected.Length);
            var filters = new Dictionary<string, string>
            { ["status"] = "Active", ["criticality"] = "High", ["certificationFrequency"] = "Monthly" };
            foreach (var direction in new[] { "asc", "desc" })
            {
                var request = new PagedRequest(1, 100, "Aplicación", "governance", direction, filters);
                var filteredFirst = await service.ListAsync(request);
                Assert.Equal(expected.Length, filteredFirst.Total);
                Assert.Equal(expected.Take(100), filteredFirst.Items.Select(application => application.PublicId));
                var filteredLast = await service.ListAsync(request with { Page = 999 });
                Assert.Equal(11, filteredLast.Page);
                Assert.Equal(expected.Skip(1000), filteredLast.Items.Select(application => application.PublicId));
                var empty = await service.ListAsync(request with { Search = "sin coincidencias" });
                Assert.Empty(empty.Items);
                Assert.Equal(0, empty.Total);
                Assert.Equal(1, empty.Page);
            }
            Assert.Empty(db.ChangeTracker.Entries());
            var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(BusinessApplication), apps.ToDictionary(x => x.Id, x => x.PublicId), default);
            Assert.False(summaries.ContainsKey(apps.Single(x => x.Code == "A0").Id));
            Assert.Single(await db.ExecutionQueueItems.Where(item => item.Status == ExecutionQueueStatuses.Cancelled).ToArrayAsync());
        }
    }

    private static ExecutionQueueItem Task(string entity, long? id, string job, string status) => new()
    {
        EntityType = entity, EntityId = id, JobType = job, Status = status, OperationType = ExecutionOperationTypes.UpdateAttributes,
        QueueName = ExecutionQueueNames.IamAccess, PayloadJson = "{}", ResultJson = "{}", CorrelationId = Guid.NewGuid().ToString("N")
    };

    private sealed class QueueReadCounter : DbCommandInterceptor
    {
        public int Reads { get; set; }
        public List<string> Commands { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("ExecutionQueueItem", StringComparison.Ordinal)) { Reads++; Commands.Add(command.CommandText); }
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
