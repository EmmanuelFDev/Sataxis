using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class SystemParameterLifecycleTests
{
    [Fact]
    public void InternalParameterHasOnlyAuditActorForeignKeysAndReservesOneActiveRowPerKey()
    {
        using var db = CreateDbContext();
        var entity = db.Model.FindEntityType(typeof(SystemParameter))!;

        var actorForeignKeys = entity.GetForeignKeys()
            .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(SysUser))
            .ToList();
        Assert.Equal(3, actorForeignKeys.Count);
        Assert.All(actorForeignKeys, foreignKey =>
        {
            Assert.False(foreignKey.IsRequired);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
            var propertyName = Assert.Single(foreignKey.Properties).Name;
            Assert.Contains(entity.GetIndexes(), index =>
                index.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName })
                && string.IsNullOrWhiteSpace(index.GetFilter()));
        });
        Assert.Empty(entity.GetNavigations());
        Assert.Null(entity.FindProperty("PublicId"));
        Assert.NotNull(entity.FindProperty(nameof(SystemParameter.IsDeleted)));
        Assert.NotNull(entity.GetQueryFilter());
        Assert.Equal(256, entity.FindProperty(nameof(SystemParameter.Key))!.GetMaxLength());

        var activeKeyIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(SystemParameter.Key) }));
        Assert.True(activeKeyIndex.IsUnique);
        Assert.Equal("[IsDeleted] = 0", activeKeyIndex.GetFilter());
    }

    [Fact]
    public void PublicSurfaceOnlyReadsOrUpdatesKnownValuesAndHasNoGovernedDelete()
    {
        var methods = typeof(EnterpriseConfigurationController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.DoesNotContain(methods, method => method.GetCustomAttributes()
            .Any(attribute => attribute is HttpDeleteAttribute or HttpPutAttribute or HttpPatchAttribute));
        Assert.DoesNotContain(methods, method => method.GetCustomAttributes<HttpPostAttribute>()
            .Any(attribute => (attribute.Template ?? string.Empty)
                .Contains("parameter", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(methods, method =>
            method.Name.Contains("Restore", StringComparison.OrdinalIgnoreCase));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SystemParameter), ExecutionOperationTypes.Delete));
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"system-parameter-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, new TestCurrentSysUserService());
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public long? SysUserId => 43;
        public string Username => "prueba-parametros-sistema";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "system-parameter-lifecycle-test";
        public string RequestPath => "/tests/system-parameter-lifecycle";
        public string HttpMethod => "POST";
    }
}
