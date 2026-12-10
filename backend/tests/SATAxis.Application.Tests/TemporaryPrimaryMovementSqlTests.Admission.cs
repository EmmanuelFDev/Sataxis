using System.Text.Json;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task PendingMovementRejectsProfileEditsWithARealHttpConflict(bool tree)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync(); var person = await db.Persons.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).MoveAsync(source.PublicId, new(seed.Target,
            DateTimeOffset.UtcNow.AddDays(2), false, null, Convert.ToBase64String(source.RowVersion), "Movimiento pendiente."))).Status);
        var notices = await db.NotificationOccurrences.CountAsync();
        if (tree)
            await fixture.StartAsync(provider =>
            {
                var scoped = provider.GetRequiredService<SataxisDbContext>();
                return new OrganizationTreePersonProfileController(new PersonProfileApplicationService(scoped, null!,
                    NullLogger<PersonProfileApplicationService>.Instance, new AccessChangeTaskApplicationService(scoped, PartialUpdateSqlFixture.CurrentUser())));
            });
        else
            await fixture.StartAsync(provider =>
            {
                var scoped = provider.GetRequiredService<SataxisDbContext>();
                var tasks = new AccessChangeTaskApplicationService(scoped, PartialUpdateSqlFixture.CurrentUser());
                return new PersonsController(new CrudService<Person>(scoped, PartialUpdateSqlFixture.Audit(scoped)), null!,
                    new PersonPublicBoundaryService(scoped), null!, null!, null!, tasks,
                    new FormalOrganizationLifecycleService(scoped, PartialUpdateSqlFixture.Audit(scoped), null!, tasks), null!, null!);
            });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        object input = tree ? new PutPersonProfileRequest { RowVersion = person.RowVersion, FirstName = person.FirstName,
            LastName = person.LastName, Email = person.Email, EmploymentType = person.EmploymentType, EmploymentStatus = person.EmploymentStatus,
            CompanyId = null, CostCenterId = null, Notes = "Borrador rechazado", OperationReason = "Cambiar Notas." }
            : new { rowVersion = person.RowVersion, operationReason = "Cambiar Notas.", changes = new { notes = "Borrador rechazado" } };
        var route = tree ? $"/api/organizationtree/personprofile/{person.PublicId}" : $"/api/persons/{person.PublicId}";
        var status = await fixture.SendAsync(tree ? HttpMethod.Put : HttpMethod.Patch,
            route, JsonSerializer.Serialize(input, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.True(status == HttpStatusCode.Conflict, fixture.LastResponseBody);
        await using var verify = fixture.CreateContext();
        Assert.Equal(person.RowVersion, (await verify.Persons.SingleAsync()).RowVersion);
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal(notices, await verify.NotificationOccurrences.CountAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public async Task NotesAndMovementCannotBeAdmittedAgainstTheSameIdentity(bool movementFirst, bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var person = await db.Persons.SingleAsync();
        var version = person.RowVersion.ToArray(); var assignmentVersion = source.RowVersion.ToArray();
        var input = new Person { RowVersion = version, EmployeeNumber = person.EmployeeNumber,
            FirstName = person.FirstName, LastName = person.LastName, Email = person.Email,
            DocumentNumber = person.DocumentNumber, EmploymentType = person.EmploymentType,
            EmploymentStatus = person.EmploymentStatus, HireDate = person.HireDate,
            TerminationDate = person.TerminationDate, CompanyId = person.CompanyId, CostCenterId = person.CostCenterId };
        input.Notes = "Notas pendientes sin aplicar";
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        Task<UseCaseResponse> Notes() => tasks.UpdatePersonByInternalIdAsync(person.Id, input,
            requestedProperties: ["notes"], operationReason: "Cambiar Notas de la Identidad.");
        Task<UseCaseResponse> Move() => Service(db).MoveAsync(source.PublicId, new(seed.Target,
            DateTimeOffset.UtcNow.AddDays(2), false, null, Convert.ToBase64String(source.RowVersion), "Trasladar la Identidad."));
        var accepted = movementFirst ? await Move() : await Notes();
        Assert.True((int)accepted.Status < 300, JsonSerializer.Serialize(accepted));
        var task = await db.ExecutionQueueItems.SingleAsync();
        if (legacy) { ModelAdmissionSqlTestEvidence.RemoveAdmission(task); await db.SaveChangesAsync(); }
        var notices = await db.NotificationOccurrences.CountAsync();
        if (movementFirst) await Assert.ThrowsAsync<ResourceVersionConflictException>(Notes);
        else await Assert.ThrowsAsync<ResourceVersionConflictException>(Move);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Single(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.Equal(version, (await db.Persons.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(assignmentVersion, (await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).RowVersion);
    }
}
