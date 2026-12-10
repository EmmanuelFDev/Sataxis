using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(SecurityMatrixVersionStatuses.Draft)]
    [InlineData(SecurityMatrixVersionStatuses.Loaded)]
    [InlineData(SecurityMatrixVersionStatuses.PendingApproval)]
    [InlineData(SecurityMatrixVersionStatuses.Rejected)]
    [InlineData(SecurityMatrixVersionStatuses.Archived)]
    [InlineData(SecurityMatrixVersionStatuses.Approved)]
    [InlineData(SecurityMatrixVersionStatuses.Published)]
    public async Task MatrixReconciliationCannotTurnAnUnpublishedDefinitionIntoEffectiveAccess(string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await SeedAsync(fixture); await using var db = fixture.CreateContext();
        var group = new MatrixGroup { Code = "GRUPO", Name = "Grupo de prueba" };
        db.Add(group); await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "MATRIZ", FirstName = "Persona", LastName = "Matriz" };
        var matrix = new SecurityMatrix { MatrixGroupId = group.Id, Code = "MATRIZ", Name = "Matriz de prueba",
            Status = status == SecurityMatrixVersionStatuses.Published ? SecurityMatrixStatuses.Published : SecurityMatrixStatuses.Draft };
        db.AddRange(person, matrix); await db.SaveChangesAsync();
        var platform = await db.TechnicalPlatforms.SingleAsync(); var connection = await db.TechnicalConnections.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync(); var link = await db.BusinessApplicationConnectors.SingleAsync();
        var account = new Account { Username = "cuenta-ficticia", TechnicalPlatformId = platform.Id, PersonId = person.Id };
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = status };
        db.AddRange(account, version); await db.SaveChangesAsync();
        matrix.CurrentVersionId = version.Id;
        if (status == SecurityMatrixVersionStatuses.Published) matrix.PublishedVersionId = version.Id;
        var accountConnection = new AccountTechnicalConnection { AccountId = account.Id,
            TechnicalConnectionId = connection.Id, ConnectorId = link.ConnectorId };
        db.Add(accountConnection); await db.SaveChangesAsync();
        db.AddRange(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
            BusinessApplicationConnectorId = link.Id, AccountTechnicalConnectionId = accountConnection.Id },
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, AccountId = account.Id,
                PersonId = person.Id, TechnicalPermissionId = permission.Id, ExpectedAccessType = "Required",
                ValidFrom = DateTimeOffset.UtcNow.AddHours(-1), ValidTo = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var request = new RunAccessReconciliationRequest(SecurityMatrixId: matrix.PublicId, SecurityMatrixVersionId: version.PublicId);
        var service = new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db));
        if (status is SecurityMatrixVersionStatuses.Approved or SecurityMatrixVersionStatuses.Published)
        {
            await service.RunAsync(request);
            Assert.Single(await db.AccessReconciliationResults.AsNoTracking().ToArrayAsync());
        }
        else await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(request));
        await using var verify = fixture.CreateContext();
        var sources = await verify.AccountTechnicalPermissionAssignmentSources.AsNoTracking().ToArrayAsync();
        Assert.Equal(status == SecurityMatrixVersionStatuses.Published ? 1 : 0, sources.Length);
        Assert.Equal(status, (await verify.SecurityMatrixVersions.SingleAsync()).Status);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.ApprovalWorkflows.ToArrayAsync());
    }
}
