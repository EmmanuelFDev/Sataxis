using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SysSecurityPublicIdentifierTests
{
    private static SysUserSecurityAssignmentService CreateLocalUsers(SataxisDbContext db, LocalModelChangeTestActor actor, IAuditWriter audit)
    {
        var current = actor.ForSubmission();
        return new(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher(), current,
            new AccessChangeTaskApplicationService(db, current, audit: audit));
    }

    private static SysSecurityCatalogService CreateLocalCatalog(SataxisDbContext db, LocalModelChangeTestActor actor, IAuditWriter audit)
        => new(new EfApplicationDataSession(db), audit,
            new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit));

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysUserMembershipsTranslatePublicIdsAndListAssignedRoles()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var person = new Person { EmployeeNumber = "P-001", FirstName = "Ana", LastName = "Prueba", Email = "ana@example.invalid" };
        var group = new SysGroup { Code = "GRUPO_PRUEBA", Name = "Grupo prueba", IsActive = true };
        var role = new SysRole { Code = "ROLE_USUARIO_PRUEBA", Name = "Rol usuario prueba", IsActive = true };
        var unrelatedRole = new SysRole { Code = "ROLE_NO_ASIGNADO", Name = "Rol no asignado", IsActive = true };
        db.AddRange(person, group, role, unrelatedRole);
        await db.SaveChangesAsync();

        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), new NullAuditWriter(), new Pbkdf2PasswordHasher());
        SysUserSecurityAssignmentService Writer() => CreateLocalUsers(db, actor, new NullAuditWriter());
        var created = await Writer().CreateSysUserAsync(
            new SaveSysUserRequest("ana", "ana@example.invalid", "Ana Prueba", SysUserTypes.Internal, true, person.PublicId, "Contraseña-de-prueba-123!", "Contraseña-de-prueba-123!"));

        Assert.Equal(OperationStatus.Success, created.Status);
        Assert.NotNull(created.Value);
        Assert.NotEqual(Guid.Empty, created.Value.Id);
        Assert.Equal(person.PublicId, created.Value.PersonId);

        // El proveedor InMemory no genera rowversion como SQL Server.
        (await db.SysUsers.SingleAsync(x => x.PublicId == created.Value.Id)).RowVersion = new byte[8];
        await db.SaveChangesAsync();
        var synchronized = await Writer().SyncSysGroupsAsync(created.Value.Id, new[] { group.PublicId }, (await service.GetSysGroupsAsync(created.Value.Id)).Value!.CollectionVersion);

        Assert.True(synchronized.Status == OperationStatus.Success, synchronized.Error);
        var state = Assert.Single(synchronized.Value!.Items);
        Assert.Equal(group.PublicId, state.Id);
        Assert.True(state.Assigned);

        var synchronizedRoles = await Writer().SyncSysRolesAsync(created.Value.Id, new[] { role.PublicId }, (await service.GetSysRolesAsync(created.Value.Id)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.Success, synchronizedRoles.Status);
        var roleState = Assert.Single(synchronizedRoles.Value!.Items.Where(item => item.Assigned));
        Assert.Equal(role.PublicId, roleState.Id);

        var persistedUser = await db.SysUsers.SingleAsync(x => x.PublicId == created.Value.Id);
        var persistedMembership = await db.SysUserGroups.SingleAsync();
        Assert.Equal(person.Id, persistedUser.PersonId);
        Assert.Equal(persistedUser.Id, persistedMembership.SysUserId);
        Assert.Equal(group.Id, persistedMembership.SysGroupId);

        var search = await service.SearchSysUsersAsync(new SecurityCatalogSearchRequest(1, 20, "Ana", "displayName", "asc", true));
        var searchedUser = Assert.Single(search.Items);
        Assert.Equal(created.Value.Id, searchedUser.Id);
        var assignedRole = Assert.Single(searchedUser.AssignedRoles);
        Assert.Equal(role.PublicId, assignedRole.Id);
        Assert.Equal(role.Code, assignedRole.Code);
        Assert.Equal(role.Name, assignedRole.Name);

        var matchingRoleFilter = await service.SearchSysUsersAsync(
            new SecurityCatalogSearchRequest(1, 20, null, "displayName", "asc", true, [role.PublicId]));
        Assert.Equal(created.Value.Id, Assert.Single(matchingRoleFilter.Items).Id);

        var unrelatedRoleFilter = await service.SearchSysUsersAsync(
            new SecurityCatalogSearchRequest(1, 20, null, "displayName", "asc", true, [unrelatedRole.PublicId]));
        Assert.Empty(unrelatedRoleFilter.Items);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysGroupAndRoleMembershipTranslatePublicIdsToInternalKeys()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var role = new SysRole { Code = "ROLE_TEST", Name = "Rol prueba", IsActive = true };
        db.SysRoles.Add(role);
        await db.SaveChangesAsync();

        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), new NullAuditWriter());
        SysSecurityCatalogService Writer() => CreateLocalCatalog(db, actor, new NullAuditWriter());
        var created = await Writer().CreateGroupAsync(new SaveSysGroupRequest(
            "GROUP_TEST",
            "Grupo prueba",
            "Descripción",
            SysGroupSources.Internal,
            "",
            true));

        Assert.Equal(OperationStatus.Success, created.Status);
        Assert.NotNull(created.Value);
        Assert.NotEqual(Guid.Empty, created.Value.Id);

        var synchronized = await Writer().SyncGroupRolesAsync(created.Value.Id, new[] { role.PublicId }, (await service.GetGroupRolesAsync(created.Value.Id)).Value!.CollectionVersion);

        Assert.True(synchronized.Status == OperationStatus.Success, synchronized.Error);
        var state = Assert.Single(synchronized.Value!.Items);
        Assert.Equal(role.PublicId, state.Id);
        Assert.True(state.Assigned);

        var persistedGroup = await db.SysGroups.SingleAsync(x => x.PublicId == created.Value.Id);
        var persistedAssignment = await db.SysGroupRoles.SingleAsync();
        Assert.Equal(persistedGroup.Id, persistedAssignment.SysGroupId);
        Assert.Equal(role.Id, persistedAssignment.SysRoleId);

        var fetched = await service.GetGroupAsync(created.Value.Id);
        Assert.Equal(created.Value.Id, fetched?.Id);
        Assert.Equal(persistedGroup.CreatedAt, created.Value.CreatedAt);
        Assert.Equal(persistedGroup.CreatedAt, fetched?.CreatedAt);
        Assert.Equal(persistedGroup.UpdatedAt, fetched?.UpdatedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysUserGroupSyncDeletesOnlyInternalMembershipsPhysically()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var user = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var internalGroup = new SysGroup { Code = "INTERNAL", Name = "Interno", IsActive = true };
        var externalGroup = new SysGroup { Code = "EXTERNAL", Name = "Externo", IsActive = true, GroupSource = SysGroupSources.ActiveDirectory };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        db.AddRange(user, internalGroup, externalGroup, superAdministrator);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = user.Id, SysRoleId = superAdministrator.Id, IsSystemAssignment = true },
            new SysUserGroup { SysUserId = user.Id, SysGroupId = internalGroup.Id, Source = SysGroupSources.Internal },
            new SysUserGroup { SysUserId = user.Id, SysGroupId = externalGroup.Id, Source = SysGroupSources.ActiveDirectory });
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher());
        SysUserSecurityAssignmentService Writer() => CreateLocalUsers(db, actor, audit);

        var result = await Writer().SyncSysGroupsAsync(user.PublicId, Array.Empty<Guid>(), (await service.GetSysGroupsAsync(user.PublicId)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.Success, result.Status);
        var persisted = await db.SysUserGroups.IgnoreQueryFilters().ToListAsync();
        Assert.Single(persisted);
        Assert.Equal(externalGroup.Id, persisted[0].SysGroupId);
        Assert.DoesNotContain(result.Value!.Items, x => x.Id == externalGroup.PublicId);
        Assert.All(result.Value.Items, x => Assert.Equal(SysGroupSources.Internal, x.GroupSource));
        Assert.Contains(audit.Events, x => x.Action == "Delete" && x.EntityType == nameof(SysUserGroup));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysGroupRoleSyncDeletesCustomAssignmentsAndProtectsSystemAssignments()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var admin = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var group = new SysGroup { Code = "GROUP", Name = "Grupo", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        var readOnly = new SysRole { Code = SysRoleCodes.ReadOnlyUser, Name = "Consulta", IsActive = true, IsSystemRole = true };
        var custom = new SysRole { Code = "CUSTOM", Name = "Personalizado", IsActive = true };
        db.AddRange(admin, group, superAdministrator, readOnly, custom);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = admin.Id, SysRoleId = superAdministrator.Id, IsSystemAssignment = true },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = readOnly.Id, IsSystemAssignment = true },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = custom.Id });
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), audit);
        SysSecurityCatalogService Writer() => CreateLocalCatalog(db, actor, audit);

        var removedCustom = await Writer().SyncGroupRolesAsync(group.PublicId, new[] { readOnly.PublicId }, (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion);
        var protectedResult = await Writer().SyncGroupRolesAsync(group.PublicId, Array.Empty<Guid>(), (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.Success, removedCustom.Status);
        Assert.Equal(OperationStatus.ValidationError, protectedResult.Status);
        var persisted = await db.SysGroupRoles.IgnoreQueryFilters().ToListAsync();
        Assert.Single(persisted);
        Assert.True(persisted[0].IsSystemAssignment);
        Assert.Contains(audit.Events, x => x.Action == "Delete" && x.EntityType == nameof(SysGroupRole));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysUserRoleSyncDeletesCustomAssignmentsAndProtectsBootstrap()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var user = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        var custom = new SysRole { Code = "CUSTOM", Name = "Personalizado", IsActive = true };
        db.AddRange(user, superAdministrator, custom);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = user.Id, SysRoleId = superAdministrator.Id, IsSystemAssignment = true },
            new SysUserRole { SysUserId = user.Id, SysRoleId = custom.Id });
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher());
        SysUserSecurityAssignmentService Writer() => CreateLocalUsers(db, actor, audit);

        var removedCustom = await Writer().SyncSysRolesAsync(user.PublicId, new[] { superAdministrator.PublicId }, (await service.GetSysRolesAsync(user.PublicId)).Value!.CollectionVersion);
        var protectedResult = await Writer().SyncSysRolesAsync(user.PublicId, Array.Empty<Guid>(), (await service.GetSysRolesAsync(user.PublicId)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.Success, removedCustom.Status);
        Assert.Equal(OperationStatus.ValidationError, protectedResult.Status);
        var persisted = await db.SysUserRoles.IgnoreQueryFilters().ToListAsync();
        Assert.Single(persisted);
        Assert.True(persisted[0].IsSystemAssignment);
        Assert.Contains(audit.Events, x => x.Action == "Delete" && x.EntityType == nameof(SysUserRole));
    }

    [Fact]
    public async Task SysGroupRoleSyncBlocksRemovingLastEffectiveAdministrator()
    {
        await using var db = CreateDatabase();
        var user = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var group = new SysGroup { Code = "ADMINS", Name = "Administradores", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        db.AddRange(user, group, superAdministrator);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = superAdministrator.Id });
        await db.SaveChangesAsync();
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), new NullAuditWriter());

        var result = await service.SyncGroupRolesAsync(group.PublicId, Array.Empty<Guid>(), (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.ValidationError, result.Status);
        Assert.Single(await db.SysGroupRoles.ToListAsync());
    }

    [Fact]
    public async Task SysUserRoleSyncBlocksRemovingLastEffectiveAdministrator()
    {
        await using var db = CreateDatabase();
        var user = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        db.AddRange(user, superAdministrator);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = superAdministrator.Id });
        await db.SaveChangesAsync();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), new NullAuditWriter(), new Pbkdf2PasswordHasher());

        var result = await service.SyncSysRolesAsync(user.PublicId, Array.Empty<Guid>(), (await service.GetSysRolesAsync(user.PublicId)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.ValidationError, result.Status);
        Assert.Single(await db.SysUserRoles.ToListAsync());
    }

    [Fact]
    public async Task SysUserGroupSyncBlocksRemovingLastEffectiveAdministrator()
    {
        await using var db = CreateDatabase();
        var user = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var group = new SysGroup { Code = "ADMINS", Name = "Administradores", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        db.AddRange(user, group, superAdministrator);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = superAdministrator.Id });
        await db.SaveChangesAsync();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), new NullAuditWriter(), new Pbkdf2PasswordHasher());

        var result = await service.SyncSysGroupsAsync(user.PublicId, Array.Empty<Guid>(), (await service.GetSysGroupsAsync(user.PublicId)).Value!.CollectionVersion);

        Assert.Equal(OperationStatus.ValidationError, result.Status);
        Assert.Single(await db.SysUserGroups.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysUserDeleteIsLogicalPreservesStateAndRelationsAndProtectsBootstrap()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var bootstrap = new SysUser { RowVersion = new byte[8], Username = "bootstrap", Email = "bootstrap@example.invalid", DisplayName = "Bootstrap", IsActive = true };
        var target = new SysUser { RowVersion = new byte[8], Username = "target", Email = "target@example.invalid", DisplayName = "Target", IsActive = true };
        var group = new SysGroup { Code = "USERS", Name = "Usuarios", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        var customRole = new SysRole { Code = "CUSTOM", Name = "Personalizado", IsActive = true };
        db.AddRange(bootstrap, target, group, superAdministrator, customRole);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = bootstrap.Id, SysRoleId = superAdministrator.Id, IsSystemAssignment = true },
            new SysUserRole { SysUserId = target.Id, SysRoleId = customRole.Id },
            new SysUserGroup { SysUserId = target.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal });
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher());
        SysUserSecurityAssignmentService Writer() => CreateLocalUsers(db, actor, audit);
        var selfService = CreateLocalUsers(db, new LocalModelChangeTestActor(target), audit);

        var selfDelete = await selfService.DeleteSysUserAsync(target.PublicId);
        var deleted = await Writer().DeleteSysUserAsync(target.PublicId);
        var bootstrapDelete = await Writer().DeleteSysUserAsync(bootstrap.PublicId);

        Assert.Equal(UseCaseHttpStatus.Conflict, selfDelete.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, deleted.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, bootstrapDelete.Status);
        var persisted = await db.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Id == target.Id);
        Assert.True(persisted.IsDeleted);
        Assert.True(persisted.IsActive);
        Assert.Single(await db.SysUserRoles.Where(x => x.SysUserId == target.Id).ToListAsync());
        Assert.Single(await db.SysUserGroups.Where(x => x.SysUserId == target.Id).ToListAsync());
        Assert.DoesNotContain((await service.SearchSysUsersAsync(new SecurityCatalogSearchRequest(1, 20, null, null, null, null))).Items, x => x.Id == target.PublicId);
        Assert.Contains(audit.Events, x => x.Action == "Delete" && x.EntityType == nameof(SysUser));
    }

    [Fact]
    public async Task SysUserDeactivationBlocksRemovingTheLastEffectiveAdministrator()
    {
        await using var db = CreateDatabase();
        var user = new SysUser { Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true, RowVersion = new byte[8] };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        db.AddRange(user, superAdministrator);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = superAdministrator.Id });
        await db.SaveChangesAsync();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), new NullAuditWriter(), new Pbkdf2PasswordHasher());

        var original = (await service.GetSysUserAsync(user.PublicId))!;
        var result = await service.UpdateSysUserAsync(user.PublicId, new PutSysUserRequest {
            RowVersion = user.RowVersion, Username = user.Username, Email = user.Email, DisplayName = user.DisplayName, IsActive = false, PersonId = null,
            SysGroupIds = original.SysGroupIds, SysRoleIds = original.SysRoleIds,
            SysGroupCollectionVersion = original.SysGroupCollectionVersion, SysRoleCollectionVersion = original.SysRoleCollectionVersion });

        Assert.Equal(OperationStatus.ValidationError, result.Status);
        Assert.True((await db.SysUsers.SingleAsync()).IsActive);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysGroupDeleteIsLogicalPreservesStateAndRelationsAndProtectsSeedGroups()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var admin = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var member = new SysUser { RowVersion = new byte[8], Username = "member", Email = "member@example.invalid", DisplayName = "Miembro", IsActive = true };
        var customGroup = new SysGroup { Code = "CUSTOM_GROUP", Name = "Personalizado", IsActive = true };
        var seedGroup = new SysGroup { Code = "SEED_GROUP", Name = "Seed", IsActive = true };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        var customRole = new SysRole { Code = "CUSTOM_ROLE", Name = "Personalizado", IsActive = true };
        db.AddRange(admin, member, customGroup, seedGroup, superAdministrator, customRole);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = admin.Id, SysRoleId = superAdministrator.Id, IsSystemAssignment = true },
            new SysUserGroup { SysUserId = member.Id, SysGroupId = customGroup.Id, Source = SysGroupSources.Internal },
            new SysGroupRole { SysGroupId = customGroup.Id, SysRoleId = customRole.Id },
            new SysGroupRole { SysGroupId = seedGroup.Id, SysRoleId = customRole.Id, IsSystemAssignment = true });
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), audit);
        SysSecurityCatalogService Writer() => CreateLocalCatalog(db, actor, audit);

        var deleted = await Writer().DeleteGroupAsync(customGroup.PublicId);
        var seedDelete = await Writer().DeleteGroupAsync(seedGroup.PublicId);

        Assert.Equal(UseCaseHttpStatus.Ok, deleted.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, seedDelete.Status);
        var persisted = await db.SysGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == customGroup.Id);
        Assert.True(persisted.IsDeleted);
        Assert.True(persisted.IsActive);
        Assert.Single(await db.SysUserGroups.Where(x => x.SysGroupId == customGroup.Id).ToListAsync());
        Assert.Single(await db.SysGroupRoles.Where(x => x.SysGroupId == customGroup.Id).ToListAsync());
        Assert.DoesNotContain((await service.SearchGroupsAsync(new SecurityCatalogSearchRequest(1, 20, null, null, null, null))).Items, x => x.Id == customGroup.PublicId);
        Assert.Contains(audit.Events, x => x.Action == "Delete" && x.EntityType == nameof(SysGroup));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SysRoleDeleteIsLogicalPreservesStateAndAssignmentsAndProtectsSystemRoles()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var user = new SysUser { RowVersion = new byte[8], Username = "admin", Email = "admin@example.invalid", DisplayName = "Administrador", IsActive = true };
        var systemRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        var customRole = new SysRole { Code = "CUSTOM_ROLE", Name = "Personalizado", IsActive = true };
        db.AddRange(user, systemRole, customRole);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = user.Id, SysRoleId = systemRole.Id, IsSystemAssignment = true },
            new SysUserRole { SysUserId = user.Id, SysRoleId = customRole.Id });
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), audit);
        SysSecurityCatalogService Writer() => CreateLocalCatalog(db, actor, audit);

        var deleted = await Writer().DeleteRoleAsync(customRole.PublicId);
        var systemDelete = await Writer().DeleteRoleAsync(systemRole.PublicId);

        Assert.Equal(UseCaseHttpStatus.Ok, deleted.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, systemDelete.Status);
        var persisted = await db.SysRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == customRole.Id);
        Assert.True(persisted.IsDeleted);
        Assert.True(persisted.IsActive);
        Assert.Single(await db.SysUserRoles.Where(x => x.SysRoleId == customRole.Id).ToListAsync());
        var listed = await service.SearchRolesAsync(new SecurityCatalogSearchRequest(1, 20, null, null, null, null));
        Assert.DoesNotContain(listed.Value!.Items, x => x.Id == customRole.PublicId);
        Assert.Contains(audit.Events, x => x.Action == "Delete" && x.EntityType == nameof(SysRole));
    }

    [Fact]
    public async Task ProtectedRoleAndGroupCodesAndSuperAdministratorStateCannotBeChanged()
    {
        await using var db = CreateDatabase();
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true, RowVersion = new byte[8] };
        var group = new SysGroup { Code = "SEED_GROUP", Name = "Seed", IsActive = true, RowVersion = new byte[8] };
        db.AddRange(role, group);
        await db.SaveChangesAsync();
        db.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id, IsSystemAssignment = true });
        await db.SaveChangesAsync();
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), new NullAuditWriter());

        var originalGroup = (await service.GetGroupAsync(group.PublicId))!;
        var originalRole = (await service.GetRoleAsync(role.PublicId))!;
        var renamedRole = await service.UpdateRoleAsync(role.PublicId, new PutSysRoleRequest { RowVersion = role.RowVersion, Code = "RENAMED", Name = role.Name, IsActive = true,
            SysUserIds = originalRole.SysUserIds, SysGroupIds = originalRole.SysGroupIds, SysUserCollectionVersion = originalRole.SysUserCollectionVersion, SysGroupCollectionVersion = originalRole.SysGroupCollectionVersion });
        var deactivatedRole = await service.UpdateRoleAsync(role.PublicId, new PutSysRoleRequest { RowVersion = role.RowVersion, Code = role.Code, Name = role.Name, IsActive = false,
            SysUserIds = originalRole.SysUserIds, SysGroupIds = originalRole.SysGroupIds, SysUserCollectionVersion = originalRole.SysUserCollectionVersion, SysGroupCollectionVersion = originalRole.SysGroupCollectionVersion });
        var renamedGroup = await service.UpdateGroupAsync(group.PublicId, new PutSysGroupRequest {
            RowVersion = group.RowVersion, Code = "RENAMED", Name = group.Name, GroupSource = SysGroupSources.Internal, IsActive = true,
            SysRoleIds = originalGroup.SysRoleIds, SysRoleCollectionVersion = originalGroup.SysRoleCollectionVersion,
            SysUserIds = originalGroup.SysUserIds, SysUserCollectionVersion = originalGroup.SysUserCollectionVersion });

        Assert.Equal(OperationStatus.ValidationError, renamedRole.Status);
        Assert.Equal(OperationStatus.ValidationError, deactivatedRole.Status);
        Assert.Equal(OperationStatus.ValidationError, renamedGroup.Status);
        Assert.Contains("protegido", renamedRole.Error);
        Assert.Contains("permanecer activo", deactivatedRole.Error);
        Assert.Contains("protegido", renamedGroup.Error);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("sys-security-public-identifiers-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(
                Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        foreach (var definition in ModelActionExecutionPolicies.Defaults.Where(x => x.EntityType is nameof(SysGroup) or nameof(SysRole) or nameof(SysUser)))
            db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "DIRECT_" + definition.EntityType + definition.OperationType,
                Name = "Operación directa explícita del fixture", EntityType = definition.EntityType, OperationType = definition.OperationType,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        db.SaveChanges();
        return db;
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }

    private sealed class TestCurrentSysUserService(Guid sysUserPublicId) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = sysUserPublicId;
        public string Username => "test";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => string.Empty;
        public string UserAgent => string.Empty;
        public string CorrelationId => string.Empty;
        public string RequestPath => string.Empty;
        public string HttpMethod => string.Empty;
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public List<(string Action, string EntityType)> Events { get; } = new();

        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            Events.Add((action, targetEntityType));
            return Task.CompletedTask;
        }
    }
}
