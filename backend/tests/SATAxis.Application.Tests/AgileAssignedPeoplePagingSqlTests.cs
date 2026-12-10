using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Agile;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AgileAssignedPeoplePagingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task BucketsCountTheWholeScopeBeforePagingAndKeepCanonicalRowsAndPendingWork()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var people = Enumerable.Range(1, 139).Select(i => new Person
        { EmployeeNumber = $"PAG-{i:D3}", FirstName = "Persona", LastName = $"{i:D3}" }).ToArray();
        var guild = new AgileGuild { Code = "PAG-G1", Name = "Guild uno", Status = "Activo" };
        var otherGuild = new AgileGuild { Code = "PAG-G2", Name = "Guild dos", Status = "Activo" };
        var role = new AgileRole { Code = "PAG-R1", Name = "Rol principal", Status = "Activo" };
        var inactiveRole = new AgileRole { Code = "PAG-R2", Name = "Rol inactivo", Status = "Inactivo" };
        var otherRole = new AgileRole { Code = "PAG-R3", Name = "Otro Rol", Status = "Activo" };
        setup.AddRange(people); setup.AddRange(guild, otherGuild, role, inactiveRole, otherRole);
        await setup.SaveChangesAsync();
        setup.AddRange(Configuration(guild.Id, role.Id), Configuration(otherGuild.Id, role.Id),
            Configuration(guild.Id, inactiveRole.Id), Configuration(guild.Id, otherRole.Id));
        var assignments = people.Take(137).Select((person, index) => new PersonAgileRoleAssignment
        {
            PersonId = person.Id, StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id,
            StartDate = index < 101 ? now.AddDays(-10) : index < 119 ? now.AddDays(10) : now.AddDays(-20),
            EndDate = index >= 119 ? now.AddDays(-10) : null,
        }).ToArray();
        setup.AddRange(assignments);
        setup.AddRange(new PersonAgileRoleAssignment { PersonId = people[137].Id, StructureType = "Guild", GuildId = guild.Id,
                AgileRoleId = inactiveRole.Id, StartDate = now.AddDays(-10) },
            new PersonAgileRoleAssignment { PersonId = people[138].Id, StructureType = "Guild", GuildId = otherGuild.Id,
                AgileRoleId = role.Id, StartDate = now.AddDays(-10) });
        await setup.SaveChangesAsync();
        var pending = Pending(assignments[136].Id, ExecutionQueueStatuses.Paused);
        var removal = Pending(assignments[133].Id, ExecutionQueueStatuses.Queued);
        var cancelled = Pending(assignments[134].Id, ExecutionQueueStatuses.Cancelled);
        var rejected = Pending(assignments[135].Id, ExecutionQueueStatuses.Rejected);
        setup.AddRange(pending, removal, cancelled, rejected); await setup.SaveChangesAsync();
        foreach (var (assignment, task) in new[] { (assignments[133], removal), (assignments[134], cancelled), (assignments[135], rejected) })
        { assignment.RemovalRequestedAt = now.AddHours(-1); assignment.ExecutionQueueItemId = task.Id; }
        await setup.SaveChangesAsync();

        await using var db = fixture.CreateContext();
        var service = new AgileEnterpriseService(db, null!);
        var first = await Page(service, guild.PublicId, "current", 1);
        Assert.Equal(new PersonAgileAssignmentBucketCounts(103, 18, 17), first.Counts);
        Assert.Equal(103, first.Total); Assert.Equal(100, first.Items.Count);
        Assert.Equal(now.AddDays(10), first.NextValidityBoundary);
        var last = await Page(service, guild.PublicId, "current", 999);
        Assert.Equal(2, last.Page); Assert.Equal(3, last.Items.Count);
        Assert.Equal(103, first.Items.Concat(last.Items).Select(item => item.Id).Distinct().Count());
        var legacy = new List<PersonAgileRoleAssignmentItem>();
        for (var page = 1; legacy.Count < 138; page++)
            legacy.AddRange((await service.SearchPersonAgileRoleAssignmentsAsync(null, "Guild", guild.PublicId, null,
                page, 100, sortBy: "person", sortDir: "desc")).Items);
        var all = new List<PersonAgileRoleAssignmentItem>();
        for (var page = 1; all.Count < 138; page++) all.AddRange((await Page(service, guild.PublicId, "all", page)).Items);
        Assert.Equal(JsonSerializer.Serialize(legacy), JsonSerializer.Serialize(all));
        foreach (var sort in new[] { "", "person", "agileRole", "structure", "validFrom", "validTo", "removalRequestedAt",
                     "removalFailedAt", "derivedTechnicalPermissionCount", "unexpectedTechnicalPermissionCount", "sodConflictCount", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var oldRows = new List<PersonAgileRoleAssignmentItem>();
            var newRows = new List<PersonAgileRoleAssignmentItem>();
            for (var number = 1; number <= 2; number++)
            {
                oldRows.AddRange((await service.SearchPersonAgileRoleAssignmentsAsync(null, "Guild", guild.PublicId, null,
                    number, 100, sortBy: sort, sortDir: direction)).Items);
                var bounded = await service.SearchPersonAgileRoleAssignmentsTableAsync(new()
                { StructureType = "Guild", StructureId = guild.PublicId, Bucket = "all", Page = number, PageSize = 100,
                    SortBy = sort, SortDir = direction });
                Assert.Equal(138, bounded.Total);
                Assert.Equal(first.Counts, bounded.Counts);
                newRows.AddRange(bounded.Items);
            }
            Assert.Equal(JsonSerializer.Serialize(oldRows), JsonSerializer.Serialize(newRows));
        }
        Assert.Equal(legacy.Where(item => Classify(item, now) == "current").Select(item => item.Id),
            first.Items.Concat(last.Items).Select(item => item.Id));
        foreach (var bucket in new[] { "scheduled", "history" })
        {
            var result = await Page(service, guild.PublicId, bucket, 1);
            Assert.Equal(first.Counts, result.Counts);
            Assert.Equal(legacy.Where(item => Classify(item, now) == bucket).Select(item => item.Id), result.Items.Select(item => item.Id));
        }
        var filtered = await service.SearchPersonAgileRoleAssignmentsTableAsync(new()
        { StructureType = "Guild", StructureId = guild.PublicId, Search = "PAG-137", Bucket = "current" });
        Assert.Equal(1, filtered.Total); Assert.Equal(new PersonAgileAssignmentBucketCounts(1, 0, 0), filtered.Counts);
        Assert.Equal(assignments[136].PublicId, Assert.Single(filtered.Items).Id);
        var byRole = await service.SearchPersonAgileRoleAssignmentsTableAsync(new() { AgileRoleId = role.PublicId });
        Assert.Equal(new PersonAgileAssignmentBucketCounts(104, 18, 16), byRole.Counts);
        var unknown = await Page(service, Guid.NewGuid(), "all", 1);
        Assert.Empty(unknown.Items); Assert.Equal(0, unknown.Counts.Total);
        Assert.Empty(db.ChangeTracker.Entries());

        var overlapping = new SavePersonAgileRoleAssignmentRequest(people[0].PublicId, "Guild", guild.PublicId,
            otherRole.PublicId, "Permanente", now, null, null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ValidatePersonAgileRoleAssignmentAvailabilityAsync(overlapping));
        var parameter = new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" };
        setup.Add(parameter); await setup.SaveChangesAsync();
        await service.ValidatePersonAgileRoleAssignmentAvailabilityAsync(overlapping);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ValidatePersonAgileRoleAssignmentAvailabilityAsync(
            overlapping with { AgileRoleId = role.PublicId }));
        // El fin es exclusivo: una asignación histórica no bloquea un alta desde ese límite.
        await service.ValidatePersonAgileRoleAssignmentAvailabilityAsync(overlapping with
        { PersonId = people[119].PublicId, AgileRoleId = role.PublicId, ValidFrom = now.AddDays(-10) });
        using var cancelledRead = new CancellationTokenSource(); cancelledRead.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SearchPersonAgileRoleAssignmentsTableAsync(
            new() { StructureType = "Guild", StructureId = guild.PublicId }, cancelledRead.Token));

        await fixture.StartAsync<AgileEnterpriseController>(provider =>
            new(new AgileEnterpriseService(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>(), null!)));
        var route = $"/api/agile/personroleassignments/table?structureType=Guild&structureId={guild.PublicId}";
        using var anonymous = await fixture.Client.GetAsync(route); Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        fixture.SetRole(SysRoleCodes.ReadOnlyUser);
        using var readable = await fixture.Client.GetAsync(route); Assert.Equal(HttpStatusCode.OK, readable.StatusCode);
        using var noWrite = await fixture.Client.PostAsJsonAsync("/api/agile/personroleassignments/availability", overlapping);
        Assert.Equal(HttpStatusCode.Forbidden, noWrite.StatusCode);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        using var available = await fixture.Client.PostAsJsonAsync("/api/agile/personroleassignments/availability", overlapping);
        Assert.Equal(HttpStatusCode.NoContent, available.StatusCode);
        using var invalid = await fixture.Client.GetAsync(route + "&pageSize=101"); Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var unscoped = await fixture.Client.GetAsync("/api/agile/personroleassignments/table");
        Assert.Equal(HttpStatusCode.BadRequest, unscoped.StatusCode);
        fixture.SetRole("SinAcceso");
        using var forbidden = await fixture.Client.GetAsync(route); Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public void TableRequestRejectsUnscopedOrInvalidQueries()
    {
        foreach (var request in new[] { new PersonAgileAssignmentTableRequest(), new() { PersonId = Guid.Empty },
            new() { StructureId = Guid.NewGuid() }, new() { AgileRoleId = Guid.NewGuid(), Bucket = "otra" },
            new() { AgileRoleId = Guid.NewGuid(), PageSize = 101 }, new() { AgileRoleId = Guid.NewGuid(), Page = 0 },
            new() { AgileRoleId = Guid.NewGuid(), Search = new string('x', 401) },
            new() { AgileRoleId = Guid.NewGuid(), SortDir = "otro" } })
            Assert.False(Validator.TryValidateObject(request, new(request), [], true));
        var valid = new PersonAgileAssignmentTableRequest { AgileRoleId = Guid.NewGuid() };
        Assert.True(Validator.TryValidateObject(valid, new(valid), [], true));
    }

    private static Task<PersonAgileAssignmentTablePage> Page(AgileEnterpriseService service, Guid guild, string bucket, int page)
        => service.SearchPersonAgileRoleAssignmentsTableAsync(new()
        { StructureType = "Guild", StructureId = guild, Bucket = bucket, Page = page, PageSize = 100, SortBy = "person", SortDir = "desc" });
    private static AgileStructureRoleConfiguration Configuration(long guild, long role) => new()
        { StructureType = "Guild", GuildId = guild, AgileRoleId = role, Status = "Activo" };
    private static ExecutionQueueItem Pending(long id, string status) => new()
    {
        EntityType = nameof(PersonAgileRoleAssignment), EntityId = id, Status = status,
        JobType = ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval, OperationType = ExecutionOperationTypes.Delete,
        ResultJson = "{\"approved\":false,\"requiredApprovalCount\":1,\"approvalCount\":0}",
    };
    private static string Classify(PersonAgileRoleAssignmentItem item, DateTimeOffset now)
    {
        if (item.GovernedOperations.Any(operation => operation.BlocksEntityOperations)
            || item.RemovalRequestedAt.HasValue && !item.RemovalCompletedAt.HasValue
            && item.ExecutionQueueItemStatus is not ("Cancelled" or "Rejected")) return "current";
        if (item.EffectiveValidity is not { HasOverlap: true } period || period.ValidTo <= now) return "history";
        return period.ValidFrom > now ? "scheduled" : "current";
    }
}
