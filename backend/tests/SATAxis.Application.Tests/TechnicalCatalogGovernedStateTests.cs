using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalCatalogGovernedStateTests
{
    private static readonly InMemoryDatabaseRoot DatabaseRoot = new();

    [Fact]
    public async Task ConnectorAndConnectionStatesAreBatchedAndDoNotExposeConfiguration()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();

        var connections = Enumerable.Range(1, 121).Select(index => new TechnicalConnection
        {
            Code = $"CONNECTION-{index:000}",
            Name = $"Conexión {index:000}",
            TechnicalPlatformId = platform.Id,
            Status = "Active",
            ConfigurationJson = JsonSerializer.Serialize(new { host = "servidor", password = "no-exponer" })
        }).ToArray();
        db.TechnicalConnections.AddRange(connections);
        await db.SaveChangesAsync();
        var connectors = connections.Select((connection, index) => new Connector
        {
            Code = $"CONNECTOR-{index + 1:000}",
            Name = $"Conector {index + 1:000}",
            TechnicalConnectionId = connection.Id,
            Status = "Active",
            OperationalConfigurationJson = JsonSerializer.Serialize(new { query = "select", token = "no-exponer" })
        }).ToArray();
        db.Connectors.AddRange(connectors);
        await db.SaveChangesAsync();

        var connectionTasks = connections.Select(connection => TaskFor(
            ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            connection.Id)).ToArray();
        var connectorTasks = connectors.Select(connector => TaskFor(
            ModelActionExecutionPolicies.ConnectorEntityType,
            connector.Id)).ToArray();
        db.ExecutionQueueItems.AddRange(connectionTasks);
        db.ExecutionQueueItems.AddRange(connectorTasks);
        await db.SaveChangesAsync();

        var connectionStates = await new TechnicalConnectionConsoleApplicationService(db, null!, null!)
            .GetGovernedStatesAsync();
        var connectorStates = await new ConnectorConsoleApplicationService(db, null!, null!, null!)
            .GetGovernedStatesAsync();

        Assert.Equal(121, connectionStates.Count);
        Assert.Equal(121, connectorStates.Count);
        Assert.All(connectionStates.Concat(connectorStates), state =>
        {
            var operation = Assert.Single(state.GovernedOperations);
            Assert.True(operation.IsPending);
            Assert.False(state.IsDeleted);
        });
        var serialized = JsonSerializer.Serialize(connectionStates.Concat(connectorStates));
        Assert.DoesNotContain("no-exponer", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfigurationJson", serialized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GovernedStateKeepsFallbackWhileChildIsActiveAndReportsAppliedDeletion()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "CONNECTION",
            Name = "Conexión",
            TechnicalPlatformId = platform.Id,
            Status = "Inactive"
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR",
            Name = "Conector",
            TechnicalConnectionId = connection.Id,
            Status = "Inactive"
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var parent = TaskFor(ModelActionExecutionPolicies.ConnectorEntityType, connector.Id);
        parent.Status = ExecutionQueueStatuses.Completed;
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = parent.Id,
            EntityType = "AccessReconciliation",
            EntityId = connector.Id,
            OperationType = ExecutionOperationTypes.Reconcile,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            Status = ExecutionQueueStatuses.Running
        });
        connector.IsDeleted = true;
        await db.SaveChangesAsync();

        var state = Assert.Single(await new ConnectorConsoleApplicationService(db, null!, null!, null!)
            .GetGovernedStatesAsync());

        Assert.True(state.IsDeleted);
        var operation = Assert.Single(state.GovernedOperations);
        Assert.False(operation.IsPending);
        Assert.Equal(1, operation.ChildSummary.Active);
        Assert.Equal("AppliedWithChildren", operation.PresentationState);
    }

    private static ExecutionQueueItem TaskFor(string entityType, long entityId) => new()
    {
        EntityType = entityType,
        EntityId = entityId,
        OperationType = ExecutionOperationTypes.Delete,
        JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle,
        Status = ExecutionQueueStatuses.Paused
    };

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), DatabaseRoot)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }
}
