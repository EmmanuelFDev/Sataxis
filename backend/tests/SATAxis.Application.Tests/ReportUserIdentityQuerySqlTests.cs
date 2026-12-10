using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ReportUserIdentityQuerySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task IdentityCriteriaKeepHistoricalActorsAndDeduplicateWithoutSendingEmptyLookupLists()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "ACTOR-HIST", FirstName = "Ana", LastName = "Pérez", IsDeleted = true };
        seed.Add(person); await seed.SaveChangesAsync();
        var historical = new SysUser { Username = "historico", Email = "hist@example.test", PersonId = person.Id, IsDeleted = true };
        var byPublicId = new SysUser { Username = "por-id-publico", Email = "public@example.test", DisplayName = "Alias sin Persona" };
        var byUsername = new SysUser { Username = "por-nombre", Email = "name@example.test" };
        var outside = new SysUser { Username = "fuera", Email = "outside@example.test" };
        seed.AddRange(historical, byPublicId, byUsername, outside); await seed.SaveChangesAsync();
        var recorder = new LookupRecorder();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(recorder).Options);
        for (var criteria = 1; criteria <= 7; criteria++)
        {
            recorder.Parameters.Clear();
            var useInternal = (criteria & 1) != 0; var usePublic = (criteria & 2) != 0; var useNames = (criteria & 4) != 0;
            var result = await ReportUserPresentation.ReadAsync(db,
                internalIds: useInternal ? [historical.Id, historical.Id, null, long.MaxValue] : [],
                publicIds: usePublic ? [historical.PublicId, byPublicId.PublicId, Guid.NewGuid()] : [],
                usernames: useNames ? [historical.Username, byUsername.Username, "no-existe", " "] : []);
            var expected = new List<Guid> { historical.PublicId };
            if (usePublic) expected.Add(byPublicId.PublicId);
            if (useNames) expected.Add(byUsername.PublicId);
            Assert.Equal(expected.Order(), result.Select(actor => actor.Id).Order());
            Assert.Equal("Ana Pérez", Assert.Single(result, actor => actor.Id == historical.PublicId).PersonName);
            Assert.Equal("historico\nAna Pérez", ReportUserPresentation.Format(historical.Username,
                Assert.Single(result, actor => actor.Id == historical.PublicId).PersonName));
            if (usePublic)
            {
                var actor = Assert.Single(result, item => item.Id == byPublicId.PublicId);
                Assert.Empty(actor.PersonName); Assert.Equal("por-id-publico", ReportUserPresentation.Format(actor.Username, actor.PersonName));
            }
            Assert.Single(recorder.Parameters);
            Assert.DoesNotContain(recorder.Parameters[0], value => Equals(value, "[]"));
        }
        recorder.Parameters.Clear();
        Assert.Empty(await ReportUserPresentation.ReadAsync(db, usernames: [" "]));
        Assert.Empty(recorder.Parameters);
    }

    private sealed class LookupRecorder : DbCommandInterceptor
    {
        internal List<object?[]> Parameters { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Parameters.Add(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToArray());
            return ValueTask.FromResult(result);
        }
    }
}
