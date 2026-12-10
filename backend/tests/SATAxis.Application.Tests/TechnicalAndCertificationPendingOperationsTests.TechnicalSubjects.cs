using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalAndCertificationPendingOperationsTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LargeTechnicalScopesReadOnlyRelatedSubjectsWithEligibleTasksBeforeBuildingLabels()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var data = await Seed(setup, "SUBJETOS-TECNICOS");
        var proposal = await Proposal(setup, data.Role, new { TechnicalPermissionIds = Array.Empty<long>() },
            new { TechnicalPermissionIds = new[] { data.Permission.Id } });
        await using var reader = fixture.CreateContext();
        var expected = Assert.Single(await States(reader, data.Application));
        Assert.Contains(expected.PendingOperations, operation => operation.TaskId == proposal.PublicId);
        var resources = Enumerable.Range(1, 6000).Select(index => new TechnicalAccessResource
        { Code = $"SIN-TAREA-{index:D4}", BusinessApplicationId = data.Application.Id, TechnicalConnectionId = data.Connection.Id,
            ExternalReference = "sin-tarea-" + index, ExternalReferenceType = "Text" }).ToArray();
        setup.AddRange(resources); await setup.SaveChangesAsync();
        setup.AddRange(resources.Select((resource, index) => new TechnicalPermission
        { Code = $"SIN-TAREA-{index:D4}", Name = new string('x', 180), BusinessApplicationId = data.Application.Id,
            ConnectorId = data.Connector.Id, TechnicalAccessResourceId = resource.Id, Action = "Read" }));
        await setup.SaveChangesAsync();
        await reader.Database.OpenConnectionAsync();
        var connection = (SqlConnection)reader.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var actual = Assert.Single(await States(reader, data.Application));
        var bytes = (long)connection.RetrieveStatistics()["BytesReceived"]!;
        Assert.True(bytes < 1_000_000, $"Se recibieron {bytes} bytes; no se deben descargar los 6.000 Permisos sin tareas elegibles.");
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
        Assert.Empty(reader.ChangeTracker.Entries());
        Assert.Equal(6001, await reader.TechnicalPermissions.CountAsync());
    }
}
