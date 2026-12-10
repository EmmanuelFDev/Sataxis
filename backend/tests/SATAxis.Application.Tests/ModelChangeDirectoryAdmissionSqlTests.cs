using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ModelChangeDirectoryAdmissionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, true)] [InlineData(true, false)] [InlineData(false, false)]
    public async Task DirectorySelectionOnlyConflictsWhenTheFrozenConnectionSelectionChanges(bool initiallySelected, bool selectPending)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = await ExternalDirectoryTechnicalConnectionTests.Connection(db);
        var second = await ExternalDirectoryTechnicalConnectionTests.Connection(db);
        var third = await ExternalDirectoryTechnicalConnectionTests.Connection(db);
        var configuration = ExternalDirectoryTechnicalConnectionTests.Configuration(db, new ExternalDirectoryTechnicalConnectionTests.Probe());
        async Task Select(Guid id) => await configuration.UpdateAsync(new()
        {
            RowVersion = (await configuration.GetSnapshotAsync()).RowVersion,
            Values = new Dictionary<string, string?> { [ExternalDirectoryConfiguration.ConnectionKey] = id.ToString() }
        });
        var original = initiallySelected ? first.PublicId : second.PublicId;
        await Select(original);
        db.ActionGovernancePolicies.Add(new() { Code = "CONEXION-ADMISION", Name = "Editar Conexión",
            EntityType = nameof(TechnicalConnection), OperationType = ExecutionOperationTypes.UpdateAttributes,
            ExecutionMode = ActionExecutionModes.Governed, Status = "Active", RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var maintenance = new TechnicalConnectionConsoleApplicationService(db, new ExternalDirectoryTechnicalConnectionTests.Protector(),
            new ExternalDirectoryTechnicalConnectionTests.Audit(), PartialUpdateSqlFixture.CurrentUser(),
            new ExternalDirectoryTechnicalConnectionTests.Probe(), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()));
        var saved = await maintenance.UpdateAsync(first.PublicId, new()
        {
            RowVersion = first.RowVersion, Code = first.Code, Name = "Conexión propuesta", Type = first.Type,
            TechnicalPlatformId = await db.TechnicalPlatforms.Where(x => x.Id == first.TechnicalPlatformId).Select(x => x.PublicId).SingleAsync(),
            Status = first.Status, Description = first.Description,
            Configuration = TechnicalConnectionUpdateConfiguration.Project(first.Type, first.ConfigurationJson)
        });
        Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        var target = selectPending ? first.PublicId : third.PublicId;
        if (initiallySelected || selectPending)
        {
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Select(target));
            Assert.Equal(original, (await ExternalDirectoryConfiguration.ReadStateAsync(db, default)).ConnectionId);
        }
        else
        {
            await Select(target);
            Assert.Equal(target, (await ExternalDirectoryConfiguration.ReadStateAsync(db, default)).ConnectionId);
        }
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
