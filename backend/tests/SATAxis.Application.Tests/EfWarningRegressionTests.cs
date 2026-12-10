using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class EfWarningRegressionTests
{
    [Fact]
    public async Task WorkerStartupModelAndCompatibilityQueryDoNotEmitKnownEfWarnings()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("ef-warning-regression-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings
                .Ignore(InMemoryEventId.TransactionIgnoredWarning)
                .Throw(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)
                .Throw(CoreEventId.RowLimitingOperationWithoutOrderByWarning))
            .Options;

        await using var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
            Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
            Parameter("ExecutionQueueEnabledQueues", "iam-access"),
            Parameter("ExecutionQueuePaused", "false"));
        await db.SaveChangesAsync();

        var settings = await new ExecutionQueueService(db).GetSettingsAsync();

        Assert.False(settings.Paused);
        Assert.NotNull(db.Model.FindEntityType(typeof(AccessChangeEntitySnapshot))?.GetQueryFilter());
        Assert.NotNull(db.Model.FindEntityType(typeof(AgileStructureRoleTechnicalPermission))?.GetQueryFilter());
        Assert.NotNull(db.Model.FindEntityType(typeof(AgileStructureRoleTechnicalRole))?.GetQueryFilter());
        Assert.NotNull(db.Model.FindEntityType(typeof(TechnicalRolePermission))?.GetQueryFilter());
        Assert.NotNull(db.Model.FindEntityType(typeof(TechnicalRoleComposition))?.GetQueryFilter());
    }

    private static SystemParameter Parameter(string key, string value)
    {
        return new SystemParameter
        {
            Key = key,
            Value = value,
            ValueType = "String",
            Group = "Worker",
            IsEditable = true,
            Description = key
        };
    }
}
