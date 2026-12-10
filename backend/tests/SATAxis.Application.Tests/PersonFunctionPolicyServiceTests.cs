using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.PersonFunctions;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

// Complemento de lógica y contratos. Atomicidad, FK y concurrencia se prueban en PersonFunctionPolicySqlTests.
public sealed class PersonFunctionPolicyServiceTests
{
    [Fact]
    public async Task PreviewReadsPublicIdsDoesNotWriteAndDefaultsToExclusive()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "PF-1", FirstName = "Persona", LastName = "Prueba" };
        db.Add(person);
        await db.SaveChangesAsync();
        var policy = new PersonFunctionPolicyService(db);
        Assert.False(await policy.GetAllowMultipleAsync());
        var result = await policy.PreviewDraftAsync(new("TechnicalPlatform", null, null,
            new Dictionary<string, Guid?> { ["TechnicalOwner"] = person.PublicId, ["FunctionalOwner"] = person.PublicId }));
        Assert.Equal(1, result.TotalConflicts);
        Assert.Contains("Persona Prueba", result.Messages.Single());
        Assert.DoesNotContain(db.ChangeTracker.Entries(), x => x.State != EntityState.Unchanged);
        Assert.Equal(0, await db.TechnicalPlatforms.CountAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => policy.PreviewDraftAsync(new("TechnicalPlatform", null, null,
            new Dictionary<string, Guid?> { ["TechnicalOwner"] = Guid.NewGuid() })));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewIncludesParentAuthoritiesAndAgileAssignments(bool allowMultiple)
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "PF-2", FirstName = "Persona", LastName = "Jerarquía" };
        var tribe = new AgileTribe { Code = "PF-TR", Name = "Tribu" };
        var role = new AgileRole { Code = "PF-ROL", Name = "Rol" };
        db.AddRange(person, tribe, role);
        await db.SaveChangesAsync();
        db.Add(new PersonAgileRoleAssignment { PersonId = person.Id, TribeId = tribe.Id, StructureType = "Tribe", AgileRoleId = role.Id, Status = "Pendiente de aprobación" });
        db.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = allowMultiple ? "true" : "false" });
        await db.SaveChangesAsync();
        var result = await new PersonFunctionPolicyService(db).PreviewDraftAsync(new("AgileSquad", null, tribe.PublicId,
            new Dictionary<string, Guid?> { ["ProductOwner"] = person.PublicId }));
        Assert.Equal(allowMultiple ? 0 : 1, result.TotalConflicts);
    }

    [Fact]
    public async Task DraftReplacesCurrentOwnersAtomicallyInsteadOfMergingOldFields()
    {
        await using var db = CreateDatabase();
        var first = new Person { EmployeeNumber = "PF-A" };
        var second = new Person { EmployeeNumber = "PF-B" };
        db.AddRange(first, second);
        await db.SaveChangesAsync();
        var platform = new TechnicalPlatform { Code = "PF-T", Name = "Plataforma", TechnicalOwnerPersonId = first.Id, FunctionalOwnerPersonId = second.Id };
        db.Add(platform);
        await db.SaveChangesAsync();
        var policy = new PersonFunctionPolicyService(db);
        var result = await policy.PreviewDraftAsync(new("TechnicalPlatform", platform.PublicId, null,
            new Dictionary<string, Guid?> { ["TechnicalOwner"] = second.PublicId, ["FunctionalOwner"] = first.PublicId }));
        Assert.Equal(0, result.TotalConflicts);
        db.ChangeTracker.Clear();
        Assert.Equal(first.Id, (await db.TechnicalPlatforms.SingleAsync()).TechnicalOwnerPersonId);
    }

    [Fact]
    public async Task PendingAuthorityReservesThePersonUntilTheTaskIsCancelled()
    {
        await using var db = CreateDatabase();
        var first = new Person { EmployeeNumber = "PF-SNAPSHOT" };
        var tribe = new AgileTribe { Code = "PF-ST", Name = "Tribu" };
        var role = new AgileRole { Code = "PF-SR", Name = "Rol" };
        var queue = new ExecutionQueueItem { Status = "Pending" };
        db.AddRange(first, tribe, role, queue);
        await db.SaveChangesAsync();
        var squad = new AgileSquad { Code = "PF-SQ", Name = "Squad", TribeId = tribe.Id };
        db.Add(squad);
        await db.SaveChangesAsync();
        var snapshot = new AccessChangeEntitySnapshot
        {
            EntityType = "AgileTribe", EntityId = tribe.Id, ExecutionQueueItemId = queue.Id,
            BeforeJson = "{}", AfterJson = JsonSerializer.Serialize(new { Name = "Tribu propuesta", OwnerPersonId = first.Id, Status = "Activo" })
        };
        db.Add(snapshot);
        await db.SaveChangesAsync();
        var assignment = new PersonAgileRoleAssignment { PersonId = first.Id, SquadId = squad.Id, StructureType = "Squad", AgileRoleId = role.Id, Status = "Pendiente de ejecución" };
        db.Add(assignment);
        var conflict = await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
        Assert.Contains(queue.PublicId.ToString(), conflict.Message);
        db.Entry(assignment).State = EntityState.Detached;
        queue.Status = "Cancelled";
        await db.SaveChangesAsync();
        db.Add(assignment);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Single(await db.PersonAgileRoleAssignments.ToListAsync());
    }

    [Fact]
    public async Task FormalHierarchyMovementChecksDescendantsInBothDirections()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "PF-OU" };
        db.Add(person);
        await db.SaveChangesAsync();
        var first = new OrganizationUnit { Code = "PF-O1", Name = "Primera", ResponsiblePersonId = person.Id };
        var second = new OrganizationUnit { Code = "PF-O2", Name = "Segunda", ResponsiblePersonId = person.Id };
        db.AddRange(first, second);
        await db.SaveChangesAsync();
        var policy = new PersonFunctionPolicyService(db);
        foreach (var (child, parent) in new[] { (first, second), (second, first) })
        {
            var result = await policy.PreviewDraftAsync(new("OrganizationUnit", child.PublicId, parent.PublicId,
                new Dictionary<string, Guid?> { ["Responsible"] = person.PublicId }));
            Assert.Equal(1, result.TotalConflicts);
        }
    }

    [Fact]
    public void PublicPolicyReadIsAuthenticatedAndPreviewsRequireTheirResourcePermissions()
    {
        var controller = typeof(PersonFunctionPoliciesController);
        Assert.Single(controller.GetCustomAttributes(typeof(AuthorizeAttribute), true));

        static ResourcePermissionRequirement[] Requirements(Type controller, string action) =>
            controller.GetMethod(action)!.GetCustomAttributes(typeof(ResourcePermissionAttribute), true)
                .Cast<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
                .OfType<ResourcePermissionRequirement>().ToArray();

        var exclusive = Requirements(controller, nameof(PersonFunctionPoliciesController.PreviewExclusive));
        Assert.Equal(2, exclusive.Length);
        Assert.Contains(exclusive, requirement => requirement.AnyOf.SequenceEqual([ConfigurationPermissions.Read]));
        Assert.Contains(exclusive, requirement => requirement.AnyOf.SequenceEqual([ConfigurationPermissions.ManageGovernance]));

        var draft = Assert.Single(Requirements(controller, nameof(PersonFunctionPoliciesController.PreviewDraft)));
        Assert.Equal(new[] { OrganizationUnitPermissions.Read, BusinessApplicationPermissions.Read, TechnicalPlatformPermissions.Read,
            AgileTribePermissions.Read, AgileSquadPermissions.Read, AgileChapterPermissions.Read, AgileGuildPermissions.Read }, draft.AnyOf);
    }

    [Theory]
    [InlineData("AgileSquad", "ProductOwner", "TechnicalLead")]
    [InlineData("AgileSquad", "ProductOwner", "FunctionalOwner")]
    [InlineData("AgileSquad", "TechnicalLead", "FunctionalOwner")]
    [InlineData("TechnicalPlatform", "TechnicalOwner", "FunctionalOwner")]
    [InlineData("TechnicalPlatform", "TechnicalOwner", "SecurityOwner")]
    [InlineData("TechnicalPlatform", "FunctionalOwner", "SecurityOwner")]
    [InlineData("BusinessApplication", "TechnicalOwner", "FunctionalOwner")]
    public async Task EveryPairOfAuthoritySlotsUsesTheSameGlobalPolicy(string entityType, string firstField, string secondField)
    {
        await using var db = CreateDatabase();
        var first = new Person { EmployeeNumber = "PAIR-1" };
        var second = new Person { EmployeeNumber = "PAIR-2" };
        var tribe = new AgileTribe { Code = "PAIR-TRIBE", Name = "Tribu" };
        var parameter = new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "false" };
        db.AddRange(first, second, tribe, parameter);
        await db.SaveChangesAsync();
        var policy = new PersonFunctionPolicyService(db);
        var draft = new PersonFunctionDraftRequest(entityType, null, entityType == "AgileSquad" ? tribe.PublicId : null,
            new Dictionary<string, Guid?> { [firstField] = first.PublicId, [secondField] = first.PublicId });
        Assert.Equal(1, (await policy.PreviewDraftAsync(draft)).TotalConflicts);
        var distinctPeople = draft with { Functions = new Dictionary<string, Guid?> { [firstField] = first.PublicId, [secondField] = second.PublicId } };
        Assert.Equal(0, (await policy.PreviewDraftAsync(distinctPeople)).TotalConflicts);
        parameter.Value = "true";
        await db.SaveChangesAsync();
        Assert.Equal(0, (await policy.PreviewDraftAsync(draft)).TotalConflicts);
    }

    [Fact]
    public async Task AnInactiveEntityCannotBypassThePolicyWhenItIsActivated()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "INACTIVE-OWNER" };
        db.Add(person);
        await db.SaveChangesAsync();
        var platform = new TechnicalPlatform
        {
            Code = "INACTIVE-PLATFORM", Name = "Plataforma", Status = "Inactive",
            TechnicalOwnerPersonId = person.Id, SecurityOwnerPersonId = person.Id
        };
        db.Add(platform);
        await db.SaveChangesAsync();
        platform.Status = "Active";
        await Assert.ThrowsAsync<PersonFunctionConflictException>(() => db.SaveChangesAsync());
        Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
        db.ChangeTracker.Clear();
        Assert.Equal("Inactive", (await db.TechnicalPlatforms.SingleAsync()).Status);
    }

    private static SataxisDbContext CreateDatabase() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("PersonFunctionPolicyLogic_" + Guid.NewGuid().ToString("N")).Options);
}
