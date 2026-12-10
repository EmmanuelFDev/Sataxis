using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class SysUserIdentityProfileSqlTests
{
    [LiveSqlServerFact]
    public async Task ManualProfileRequiresBothFieldsAndLinkedProfileUsesAuthoritativeIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var requester = await RequesterAsync(fixture);
        await using var db = fixture.CreateContext();
        foreach (var input in new[] { Input("manual") with { Email = "" }, Input("manual") with { DisplayName = " " } })
            Assert.Equal(OperationStatus.ValidationError, (await Users(db, requester).CreateSysUserAsync(input)).Status);
        Assert.Empty(await db.SysUsers.Where(x => x.Id != requester.SysUserId).ToListAsync());
        var person = Person("ANA"); db.Add(person); await db.SaveChangesAsync();
        var created = await Users(db, requester).CreateSysUserAsync(Input("ana") with { PersonId = person.PublicId, Email = "correo adulterado", DisplayName = "Nombre adulterado" });
        Assert.Equal(OperationStatus.Success, created.Status);
        Assert.Equal(person.Email, created.Value!.Email);
        Assert.Equal(person.FullName, created.Value.DisplayName);
        var duplicate = await Users(db, requester).CreateSysUserAsync(Input("segunda") with { PersonId = person.PublicId });
        Assert.Equal(OperationStatus.ValidationError, duplicate.Status);
        var missingEmail = Person("SIN-CORREO"); missingEmail.Email = ""; db.Add(missingEmail); await db.SaveChangesAsync();
        Assert.Equal(OperationStatus.ValidationError, (await Users(db, requester).CreateSysUserAsync(Input("incompleta") with { PersonId = missingEmail.PublicId })).Status);
        await using var check = fixture.CreateContext();
        var stored = Assert.Single(await check.SysUsers.Where(x => x.Id != requester.SysUserId).ToListAsync());
        Assert.Equal(person.Email, stored.Email); Assert.Equal(person.FullName, stored.DisplayName);
    }

    [LiveSqlServerFact]
    public async Task LinkingSwitchingAndUnlinkingPreserveTheUserAndReplaceTheWholePersonalProfile()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = Person("PRIMERA"); var second = Person("SEGUNDA"); db.AddRange(first, second); await db.SaveChangesAsync();
        var requester = await LocalModelChangeTestActor.CreateAsync(db);
        var user = (await Users(db, requester).CreateSysUserAsync(Input("manual"))).Value!;
        var publicId = user.Id;
        foreach (var person in new[] { first, second })
        {
            var result = await Users(db, requester).UpdateSysUserAsync(user.Id, Profile(user, person.PublicId));
            Assert.Equal(OperationStatus.Success, result.Status);
            user = result.Value!;
            Assert.Equal(publicId, user.Id); Assert.Equal(person.Email, user.Email); Assert.Equal(person.FullName, user.DisplayName);
        }
        var unlinked = await Users(db, requester).UpdateSysUserAsync(user.Id, Profile(user, null));
        Assert.Equal(OperationStatus.Success, unlinked.Status);
        Assert.Null(unlinked.Value!.PersonId);
        Assert.Equal(user.Email, unlinked.Value.Email); Assert.Equal(user.DisplayName, unlinked.Value.DisplayName);
        var edited = await Users(db, requester).UpdateSysUserAsync(user.Id, new PutSysUserRequest { RowVersion = unlinked.Value.RowVersion,
            SysGroupIds = unlinked.Value.SysGroupIds, SysRoleIds = unlinked.Value.SysRoleIds, SysGroupCollectionVersion = unlinked.Value.SysGroupCollectionVersion, SysRoleCollectionVersion = unlinked.Value.SysRoleCollectionVersion,
            Username = user.Username, Email = "manual.nuevo@example.invalid", DisplayName = "Nombre manual nuevo", PersonId = null, IsActive = true });
        Assert.Equal(OperationStatus.Success, edited.Status);
        Assert.Equal("Nombre manual nuevo", edited.Value!.DisplayName);
        await using var check = fixture.CreateContext();
        Assert.Equal(publicId, (await check.SysUsers.SingleAsync(x => x.Id != requester.SysUserId)).PublicId);
        var changes = await check.ModelChangeRequests.AsNoTracking().ToListAsync();
        Assert.Equal(5, changes.Count);
        Assert.All(changes, x => Assert.Equal(ModelChangeRequestStatuses.Applied, x.Status));
        Assert.Empty(await check.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact]
    public async Task IdentityChangesUpdateBothFieldsAndRejectAStaleUserDraft()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var requester = await RequesterAsync(fixture);
        var person = Person("ACTUALIZADA"); SysUserResponse original;
        await using (var db = fixture.CreateContext())
        {
            db.Add(person); await db.SaveChangesAsync();
            original = (await Users(db, requester).CreateSysUserAsync(Input("vinculada") with { PersonId = person.PublicId })).Value!;
        }
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.Persons.SingleAsync();
            var input = Copy(entity); input.FirstName = "Nombre nuevo"; input.Email = "nuevo@example.invalid";
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, requester).UpdatePersonByInternalIdAsync(entity.Id, input)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var user = await Users(db, requester).GetSysUserAsync(original.Id);
            Assert.Equal("nuevo@example.invalid", user!.Email);
            Assert.Equal("Nombre nuevo Prueba", user.DisplayName);
            Assert.False(original.RowVersion.SequenceEqual(user.RowVersion));
            Assert.Equal(OperationStatus.Conflict, (await Users(db, requester).UpdateSysUserAsync(original.Id, Profile(original, person.PublicId))).Status);
        }
    }

    [LiveSqlServerFact]
    public async Task InvalidOrDuplicateIdentityEmailLeavesBothRecordsUnchanged()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var requester = await RequesterAsync(fixture);
        var person = Person("COLISION");
        await using (var db = fixture.CreateContext())
        {
            db.Add(person); await db.SaveChangesAsync();
            Assert.Equal(OperationStatus.Success, (await Users(db, requester).CreateSysUserAsync(Input("vinculada") with { PersonId = person.PublicId })).Status);
            Assert.Equal(OperationStatus.Success, (await Users(db, requester).CreateSysUserAsync(Input("otra"))).Status);
        }
        foreach (var email in new[] { "", "inválido", "otra@example.invalid" })
        {
            await using (var db = fixture.CreateContext())
            {
                var entity = await db.Persons.SingleAsync(); var input = Copy(entity); input.Email = email; input.FirstName = "No guardar";
                Assert.Equal(UseCaseHttpStatus.BadRequest, (await Tasks(db, requester).UpdatePersonByInternalIdAsync(entity.Id, input)).Status);
            }
            await using var check = fixture.CreateContext();
            Assert.Equal(person.Email, (await check.Persons.SingleAsync()).Email);
            var stored = await check.SysUsers.SingleAsync(x => x.PersonId == person.Id);
            Assert.Equal(person.Email, stored.Email); Assert.Equal(person.FullName, stored.DisplayName);
        }
    }

    [LiveSqlServerFact]
    public async Task BootstrapUserAlsoUsesItsIdentityAndPreservesItsLogin()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var requester = await RequesterAsync(fixture);
        await using var db = fixture.CreateContext();
        var person = Person("ADMIN"); db.Add(person); await db.SaveChangesAsync();
        var user = (await Users(db, requester).CreateSysUserAsync(Input("admin"))).Value!;
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador" }; db.Add(role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = (await db.SysUsers.SingleAsync(x => x.Id != requester.SysUserId)).Id, SysRoleId = role.Id, IsSystemAssignment = true }); await db.SaveChangesAsync();
        user = (await Users(db, requester).GetSysUserAsync(user.Id))!;
        var linked = await Users(db, requester).UpdateSysUserAsync(user.Id, Profile(user, person.PublicId));
        Assert.Equal(OperationStatus.Success, linked.Status);
        Assert.Equal("admin", linked.Value!.Username); Assert.Equal(person.Email, linked.Value.Email); Assert.Equal(person.FullName, linked.Value.DisplayName);
        var forbidden = new PutSysUserRequest { RowVersion = linked.Value.RowVersion, Username = "otro", SysGroupIds = linked.Value.SysGroupIds, SysRoleIds = linked.Value.SysRoleIds, SysGroupCollectionVersion = linked.Value.SysGroupCollectionVersion, SysRoleCollectionVersion = linked.Value.SysRoleCollectionVersion,
            Email = linked.Value.Email, DisplayName = linked.Value.DisplayName, PersonId = person.PublicId, IsActive = true };
        Assert.Equal(OperationStatus.ValidationError, (await Users(db, requester).UpdateSysUserAsync(user.Id, forbidden)).Status);
    }

    [LiveSqlServerFact]
    public async Task GovernedIdentityChangesSynchronizeOnlyWhenTheApprovedSnapshotIsApplied()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var requester = await RequesterAsync(fixture);
        var person = Person("GOBERNADA");
        await using (var db = fixture.CreateContext())
        {
            db.Add(person); await db.SaveChangesAsync();
            Assert.Equal(OperationStatus.Success, (await Users(db, requester).CreateSysUserAsync(Input("gobernada") with { PersonId = person.PublicId })).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.Persons.SingleAsync(); var input = Copy(entity);
            input.EmploymentStatus = "Inactive"; input.FirstName = "Nombre aprobado"; input.Email = "aprobado@example.invalid";
            Assert.Equal(UseCaseHttpStatus.Accepted, (await Tasks(db).UpdatePersonByInternalIdAsync(entity.Id, input,
                operationReason: "Aplicar el perfil aprobado y desactivar el Usuario vinculado", canManageLinkedUser: true)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var user = await db.SysUsers.SingleAsync(x => x.Id != requester.SysUserId); Assert.Equal(person.Email, user.Email);
            var snapshot = await db.Set<AccessChangeEntitySnapshot>().SingleAsync();
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == snapshot.ExecutionQueueItemId);
            queue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db), Tasks(db));
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyPersonStateChangeByInternalIdAsync(person.Id, snapshot.AfterJson, snapshot.ExecutionQueueItemId)).Status);
        }
        await using var check = fixture.CreateContext();
        Assert.Equal("aprobado@example.invalid", (await check.SysUsers.SingleAsync(x => x.Id != requester.SysUserId)).Email);
        Assert.Equal("Nombre aprobado Prueba", (await check.SysUsers.SingleAsync(x => x.Id != requester.SysUserId)).DisplayName);
        Assert.False((await check.SysUsers.SingleAsync(x => x.Id != requester.SysUserId)).IsActive);
    }

    private static async Task<LocalModelChangeTestActor> RequesterAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        return await LocalModelChangeTestActor.CreateAsync(db);
    }

    private static SysUserSecurityAssignmentService Users(SataxisDbContext db, LocalModelChangeTestActor requester)
    {
        var actor = requester.ForSubmission();
        var audit = PartialUpdateSqlFixture.Audit(db);
        return new(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher(), actor,
            new AccessChangeTaskApplicationService(db, actor, audit: audit));
    }

    private static AccessChangeTaskApplicationService Tasks(SataxisDbContext db, LocalModelChangeTestActor? requester = null) =>
        new(db, requester?.ForSubmission() ?? PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db));
    private static SaveSysUserRequest Input(string username) => new(username, username + "@example.invalid", "Nombre manual", SysUserTypes.ExternalAd, true, null);
    private static Person Person(string number) => new() { EmployeeNumber = number, FirstName = number, LastName = "Prueba", Email = number.ToLowerInvariant() + "@example.invalid" };
    private static PutSysUserRequest Profile(SysUserResponse user, Guid? personId) => new() { RowVersion = user.RowVersion, SysGroupIds = user.SysGroupIds, SysRoleIds = user.SysRoleIds, SysGroupCollectionVersion = user.SysGroupCollectionVersion, SysRoleCollectionVersion = user.SysRoleCollectionVersion,
        Username = user.Username, Email = user.Email, DisplayName = user.DisplayName, IsActive = user.IsActive, PersonId = personId };
    private static Person Copy(Person person)
    {
        var copy = new Person(); PersonUpdateSnapshot.Capture(person).ApplyTo(copy); copy.RowVersion = person.RowVersion.ToArray(); return copy;
    }
}
