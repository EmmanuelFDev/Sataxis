using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountGovernedStateTests
{
    private static readonly InMemoryDatabaseRoot DatabaseRoot = new();

    [Fact]
    public async Task VisibleStateQueryOnlyReturnsRequestedAccounts()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var requested = new Account
        {
            TechnicalPlatformId = platform.Id,
            Username = "requested",
            NormalizedUsername = "REQUESTED",
            Status = "Active"
        };
        var outsidePage = new Account
        {
            TechnicalPlatformId = platform.Id,
            Username = "outside",
            NormalizedUsername = "OUTSIDE",
            Status = "Active"
        };
        db.AddRange(requested, outsidePage);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(
            PendingTask(ModelActionExecutionPolicies.AccountEntityType, requested.Id),
            PendingTask(ModelActionExecutionPolicies.AccountEntityType, outsidePage.Id));
        await db.SaveChangesAsync();

        var states = await new AccessCatalogPublicBoundaryService(db)
            .GetAccountGovernedStatesAsync([requested.PublicId]);

        var state = Assert.Single(states);
        Assert.Equal(requested.PublicId, state.EntityId);
        Assert.Equal("Active", state.Status);
        Assert.True(Assert.Single(state.GovernedOperations).IsPending);
    }

    [Fact]
    public async Task VisibleStateQueryReturnsEffectiveFieldsWithoutGovernedOperations()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var account = new Account
        {
            TechnicalPlatformId = platform.Id,
            Username = "effective-state",
            NormalizedUsername = "EFFECTIVE-STATE",
            Status = "Inactive"
        };
        db.Add(account);
        await db.SaveChangesAsync();

        var states = await new AccessCatalogPublicBoundaryService(db)
            .GetAccountGovernedStatesAsync([account.PublicId]);

        var state = Assert.Single(states);
        Assert.Equal(account.PublicId, state.EntityId);
        Assert.Equal("Inactive", state.Status);
        Assert.False(state.IsDeleted);
        Assert.Empty(state.GovernedOperations);
    }

    [Fact]
    public async Task DetailBatchesAccountAndConnectionStateAndKeepsActiveChildrenVisible()
    {
        await using var db = CreateDatabase();
        var person = new Person
        {
            EmployeeNumber = "100",
            FirstName = "Ana",
            LastName = "Prueba",
            Email = "ana@example.test",
            EmploymentStatus = "Active"
        };
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        db.AddRange(person, platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "CONNECTION",
            Name = "Conexión",
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "ana",
            NormalizedUsername = "ANA",
            Status = "Active"
        };
        db.AddRange(technicalConnection, account);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR",
            Name = "Conector",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var accountConnection = new AccountTechnicalConnection
        {
            AccountId = account.Id,
            ConnectorId = connector.Id,
            TechnicalConnectionId = technicalConnection.Id,
            ExternalAccountId = "external-ana",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution
        };
        db.Add(accountConnection);
        await db.SaveChangesAsync();
        var accountTask = PendingTask(
            ModelActionExecutionPolicies.AccountEntityType,
            account.Id,
            ExecutionOperationTypes.UpdateAttributes);
        accountTask.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        var connectionTask = PendingTask(
            ModelActionExecutionPolicies.AccountTechnicalConnectionEntityType,
            accountConnection.Id,
            ExecutionOperationTypes.Reconcile);
        connectionTask.Status = ExecutionQueueStatuses.Completed;
        db.AddRange(accountTask, connectionTask);
        await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = connectionTask.Id,
            EntityType = "AccessReconciliation",
            EntityId = accountConnection.Id,
            OperationType = ExecutionOperationTypes.Reconcile,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            Status = ExecutionQueueStatuses.Running
        });
        await db.SaveChangesAsync();

        var boundary = new AccessCatalogPublicBoundaryService(db);
        var detail = Assert.IsType<AccountGovernedDetailStateDto>(
            await boundary.GetAccountGovernedDetailAsync(account.PublicId));
        var personDetails = Assert.IsAssignableFrom<IReadOnlyList<AccountGovernedDetailStateDto>>(
            await boundary.GetPersonAccountGovernedDetailsAsync(person.PublicId));

        Assert.Equal(accountTask.PublicId, Assert.Single(detail.Account.GovernedOperations).TaskId);
        Assert.True(detail.Account.OwnershipChangePending);
        Assert.Equal(accountTask.PublicId, detail.Account.OwnershipChangeTaskId);
        var connectionState = Assert.Single(detail.TechnicalConnections);
        Assert.Equal(technicalConnection.PublicId, connectionState.TechnicalConnectionId);
        Assert.Equal(connector.PublicId, connectionState.ConnectorId);
        Assert.Equal("external-ana", connectionState.ExternalAccountId);
        var operation = Assert.Single(connectionState.GovernedOperations);
        Assert.Equal("AppliedWithChildren", operation.PresentationState);
        Assert.Equal(1, operation.ChildSummary.Active);
        var personDetail = Assert.Single(personDetails);
        Assert.Equal(detail.Account.Id, personDetail.Account.Id);
        Assert.Equal(
            Assert.Single(detail.TechnicalConnections).TechnicalConnectionId,
            Assert.Single(personDetail.TechnicalConnections).TechnicalConnectionId);
    }

    private static ExecutionQueueItem PendingTask(
        string entityType,
        long entityId,
        string operationType = ExecutionOperationTypes.Delete) => new()
    {
        EntityType = entityType,
        EntityId = entityId,
        OperationType = operationType,
        JobType = ExecutionQueueTypes.AccessModelReconciliation,
        Status = ExecutionQueueStatuses.Paused
    };

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), DatabaseRoot)
            .Options;
        return new SataxisDbContext(options);
    }
}
