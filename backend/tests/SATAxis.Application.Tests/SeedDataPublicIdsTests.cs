using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SeedDataPublicIdsTests
{
    [Fact]
    public async Task BaseCatalogAndBootstrapAdminAreDeterministicIdempotentAndDoNotBackfillExistingRows()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("seed-public-ids-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SATAxis:SeedPassword"] = "AdminTest123!",
                ["SATAxis:SeedAdmin:Username"] = "admin",
                ["SATAxis:SeedAdmin:Email"] = "admin@example.invalid",
                ["SATAxis:SeedAdmin:DisplayName"] = "Administrador"
            })
            .Build();
        var passwordHasher = new Pbkdf2PasswordHasher();

        await SeedData.InitializeAsync(db, passwordHasher, configuration, NullLogger.Instance);

        var roles = await db.SysRoles.AsNoTracking().ToArrayAsync();
        var groups = await db.SysGroups.AsNoTracking().ToArrayAsync();
        var admin = await db.SysUsers.AsNoTracking().SingleAsync(user => user.Username == "admin");
        Assert.All(groups, group => Assert.Equal(SysGroupSources.Internal, group.GroupSource));
        Assert.All(groups, group => Assert.Empty(group.ExternalAccountName));
        Assert.Equal("false", (await db.SystemParameters.SingleAsync(row => row.Key == "ActiveDirectoryAuthentication")).Value);
        Assert.Empty((await db.SystemParameters.SingleAsync(row => row.Key == "ExternalDirectoryTechnicalConnectionId")).Value);
        Assert.Equal("false", (await db.SystemParameters.SingleAsync(row => row.Key == "ExternalDirectoryAutoProvisionUsers")).Value);
        Assert.All(roles, role => Assert.Equal(TestDataPublicIds.For<SysRole>(role.Code), role.PublicId));
        Assert.All(groups, group => Assert.Equal(TestDataPublicIds.For<SysGroup>(group.Code), group.PublicId));
        Assert.Equal(TestDataPublicIds.For<SysUser>("admin"), admin.PublicId);
        var dispatchParameters = await db.SystemParameters.AsNoTracking()
            .Where(parameter => parameter.Key == WorkerDispatchParameterKeys.TechnicalAccessChange
                                || parameter.Key == WorkerDispatchParameterKeys.AccessModelChange)
            .ToDictionaryAsync(parameter => parameter.Key, parameter => parameter.Value);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval,
            dispatchParameters[WorkerDispatchParameterKeys.TechnicalAccessChange]);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval,
            dispatchParameters[WorkerDispatchParameterKeys.AccessModelChange]);
        Assert.Equal(
            roles.Length + groups.Length + 1,
            roles.Select(role => role.PublicId)
                .Concat(groups.Select(group => group.PublicId))
                .Append(admin.PublicId)
                .Distinct()
                .Count());

        var roleIds = roles.ToDictionary(role => role.Code, role => role.PublicId, StringComparer.OrdinalIgnoreCase);
        var groupIds = groups.ToDictionary(group => group.Code, group => group.PublicId, StringComparer.OrdinalIgnoreCase);
        var existingDispatch = await db.SystemParameters.SingleAsync(
            parameter => parameter.Key == WorkerDispatchParameterKeys.TechnicalAccessChange);
        existingDispatch.Value = WorkerDispatchModes.Manual;
        await db.SaveChangesAsync();
        await SeedData.InitializeAsync(db, passwordHasher, configuration, NullLogger.Instance);

        Assert.Equal(roleIds.Count, await db.SysRoles.CountAsync());
        Assert.Equal(groupIds.Count, await db.SysGroups.CountAsync());
        Assert.Equal(roleIds, await db.SysRoles.AsNoTracking().ToDictionaryAsync(role => role.Code, role => role.PublicId));
        Assert.Equal(groupIds, await db.SysGroups.AsNoTracking().ToDictionaryAsync(group => group.Code, group => group.PublicId));
        Assert.Equal(TestDataPublicIds.For<SysUser>("admin"),
            await db.SysUsers.AsNoTracking().Where(user => user.Username == "admin").Select(user => user.PublicId).SingleAsync());
        Assert.Equal(WorkerDispatchModes.Manual,
            await db.SystemParameters.AsNoTracking()
                .Where(parameter => parameter.Key == WorkerDispatchParameterKeys.TechnicalAccessChange)
                .Select(parameter => parameter.Value)
                .SingleAsync());

        var existingRole = await db.SysRoles.SingleAsync(role => role.Code == "CERTIFIER");
        var existingGroup = await db.SysGroups.SingleAsync(group => group.Code == "SATAXIS_CERTIFIERS");
        var existingAdmin = await db.SysUsers.SingleAsync(user => user.Username == "admin");
        var retainedRolePublicId = Guid.NewGuid();
        var retainedGroupPublicId = Guid.NewGuid();
        var retainedAdminPublicId = Guid.NewGuid();
        existingRole.PublicId = retainedRolePublicId;
        existingGroup.PublicId = retainedGroupPublicId;
        existingAdmin.PublicId = retainedAdminPublicId;
        await db.SaveChangesAsync();

        await SeedData.InitializeAsync(db, passwordHasher, configuration, NullLogger.Instance);

        Assert.Equal(retainedRolePublicId, existingRole.PublicId);
        Assert.Equal(retainedGroupPublicId, existingGroup.PublicId);
        Assert.Equal(retainedAdminPublicId, existingAdmin.PublicId);
    }
}
