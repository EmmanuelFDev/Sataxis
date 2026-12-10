using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task CatalogListIncludesOnlyNavigablePrimaryResources()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var person = new Person { EmployeeNumber = "RECURSO-LISTA", FirstName = "Ana", LastName = "García" };
        db.Add(person);
        await db.SaveChangesAsync();

        var operationId = Guid.NewGuid();
        var occurrence = new NotificationOccurrence
        {
            SourceType = CatalogModelNotice.SourceType,
            SourceId = operationId,
            ResourceType = nameof(Person),
            ResourceId = person.PublicId,
            Reference = person.FullName,
            Kind = CatalogModelNotice.Kind,
            EventKey = CatalogModelNotice.Key(operationId),
            Title = $"Identidad «{person.FullName}» actualizada",
            Summary = "Cambio aplicado.",
            Severity = "Success",
            PermissionModule = "access-change-tasks"
        };
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default);
        await db.SaveChangesAsync();

        var center = Center(db, user);
        var listed = Assert.Single((await center.ListAsync(new(), false, default)).Items);
        Assert.Equal(person.PublicId, listed.Event!.PrimaryResource!.Id);
        Assert.Equal("person", listed.Event.PrimaryResource.Kind);

        person = await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id);
        person.IsDeleted = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        listed = Assert.Single((await center.ListAsync(new(), false, default)).Items);
        Assert.Null(listed.Event!.PrimaryResource);
    }
}
