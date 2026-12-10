using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AssignmentApprovalPreviewRemainsReadOnlyWithoutARegistrationTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (pair, _, _) = await CatalogAsync(db); var person = Existing("VISTA-PREVIA"); db.Add(person); await db.SaveChangesAsync();
        Assert.Null(db.Database.CurrentTransaction);
        var response = await Assignments(db, requester).PreviewAssignmentApprovalAsync(new(person.PublicId, pair.PublicId, true,
            DateTimeOffset.UtcNow.AddDays(1), null, "Consultar aprobadores."), requester.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync()); Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
    }
}
