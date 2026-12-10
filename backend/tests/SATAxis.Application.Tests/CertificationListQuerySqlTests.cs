using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationListQuerySqlTests
{
    [LiveSqlServerFact]
    public async Task ListKeepsCanonicalSummaryForLargeMalformedAndRepeatedJsonAndGlobalCounts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var at = DateTimeOffset.Parse("2037-02-03T12:00:00Z");
        var large = new string('x', 200_000);
        var documents = new[]
        {
            ("{\"executionMode\":\"ScheduleOnce\",\"payload\":\""+large+"\"}", "{\"AccessDeviations\":7,\"payload\":\""+large+"\"}"),
            ("{incorrecto", "{incorrecto"),
            ("{\"executionMode\":\"recurring\"}", "{\"accessDeviations\":3}"),
            ("{\"ExecutionMode\":\"Recurring\"}", "{\"ACCESSDEVIATIONS\":2}"),
            ("{\"executionMode\":\"RunNow\",\"executionMode\":\"ScheduleOnce\"}", "{\"AccessDeviations\":\"incorrecto\",\"accessDeviations\":2}"),
            ("{\"executionMode\":null}", "{\"AccessDeviations\":1.5}"),
            ("{\"executionMode \":\"Recurring\"}", "{\"AccessDeviations \":7}"),
            ("{}", "{\"AcceſsDeviations\":8}"),
            ("{}", "{\"AccessDeviations\":9,\"título\":\"histórico\"}"),
            ("{\"executionMode\":\"Recurring\",\"deep\":"+new string('[',65)+"0"+new string(']',65)+"}",
             "{\"AccessDeviations\":7,\"deep\":"+new string('[',65)+"0"+new string(']',65)+"}"),
            ("{\"executionMode\":\"Recurring\",\"nota\":\"ñ😀\\uD800\"}",
             "{\"AccessDeviations\":9,\"nota\":\"Á😀\\uDFFF\"}"),
            ("{\"executionMode\":\"Recurring\",\"nota\":\"a\0b\"}", "")
        };
        var campaign = new CertificationCampaign { Code = "QUERY-73", Name = "Campaña Ágil" };
        var expected = new List<CertificationCampaignRunSummary>();
        await using (var setup = fixture.CreateContext())
        {
            setup.Add(campaign);
            await setup.SaveChangesAsync();
            for (var index = 0; index < documents.Length; index++)
            {
                var run = new CertificationCampaignRun
                {
                    CertificationCampaignId = campaign.Id, RunNumber = "QUERY-73-"+index,
                    StartedAt = at.AddSeconds(index), Status = CertificationCampaignRunStatuses.PendingVerification,
                    ScopeSnapshotJson = documents[index].Item1, SummaryJson = documents[index].Item2,
                    EvaluatedCount = 3, NotEvaluableCount = 2
                };
                setup.Add(run);
                await setup.SaveChangesAsync();
                for (var sequence = 1; sequence <= index; sequence++)
                    setup.Add(new CertificationItem
                    {
                        CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                        SequenceNumber = sequence, CanonicalAccessKey = index+"-"+sequence,
                        AccessKind = CertificationAccessKinds.TechnicalPermission,
                        AccessComparisonResult = CertificationAccessComparisonResults.Compliant
                    });
                await setup.SaveChangesAsync();
                expected.Add(CertificationRunSummaryProjector.Project(run, campaign.PublicId, campaign.Name,
                    index, 0, index, campaign.Code));
            }
            foreach (var suffix in new[] { "A", "B" })
            {
                var failed = new CertificationCampaign { Code = "NO-RESULT-"+suffix, Name = "Sin resultado "+suffix };
                setup.Add(failed);
                await setup.SaveChangesAsync();
                setup.Add(new CertificationCampaignRun { CertificationCampaignId = failed.Id,
                    RunNumber = "FAILED-"+suffix, StartedAt = at, Status = CertificationCampaignRunStatuses.Failed });
            }
            await setup.SaveChangesAsync();
        }
        var transport = new RunListPayloadProbe();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(transport).Options;
        await using var db = new SataxisDbContext(options);
        var service = Service(db);
        var page = await service.ListRunsAsync(at.AddMinutes(-1), at.AddMinutes(1), pageSize: 200,
            sortBy: "startedAt", sortDir: "asc");
        Assert.Equal(expected.Count+2, page.TotalCount);
        Assert.Equal(2, page.CampaignsWithoutCurrentResultCount);
        foreach (var baseline in expected)
            Assert.Equal(JsonSerializer.Serialize(baseline),
                JsonSerializer.Serialize(Assert.Single(page.Items, row => row.Id == baseline.Id)));
        for (var number = 1; number <= expected.Count; number++)
        {
            var sorted = await service.ListRunsAsync(at.AddMinutes(-1), at.AddMinutes(1), page: number,
                pageSize: 1, search: "Campaña Agil", sortBy: "compliantCount", sortDir: "desc");
            Assert.Equal(expected.Count, sorted.TotalCount);
            Assert.Equal(expected[^number].Id, Assert.Single(sorted.Items).Id);
        }
        var empty = await service.ListRunsAsync(at.AddMinutes(-1), at.AddMinutes(1), page: int.MaxValue);
        Assert.Empty(empty.Items);
        Assert.Equal(expected.Count+2, empty.TotalCount);
        Assert.True(transport.CompressedResponses > 0);

        var company = new Company { Code = "VISIBLE-73", Name = "Empresa visible" };
        var otherCompany = new Company { Code = "FOREIGN-73", Name = "Otra Empresa" };
        db.AddRange(company, otherCompany);
        await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "READER-73", FirstName = "Lector", LastName = "Empresa", CompanyId = company.Id };
        db.Add(person);
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "reader-73", PersonId = person.Id, IsActive = true };
        var foreign = new CertificationCampaign { Code = "FOREIGN-73", Name = "Campaña ajena", CompanyId = otherCompany.Id };
        db.AddRange(user, foreign);
        await db.SaveChangesAsync();
        var foreignRun = new CertificationCampaignRun { CertificationCampaignId = foreign.Id,
            RunNumber = "FOREIGN-73", StartedAt = at, Status = CertificationCampaignRunStatuses.Verified };
        db.Add(foreignRun);
        await db.SaveChangesAsync();
        db.Add(new CertificationItem { CertificationCampaignId = foreign.Id, CertificationCampaignRunId = foreignRun.Id,
            SequenceNumber = 1, CanonicalAccessKey = "FOREIGN-73", AccessKind = CertificationAccessKinds.TechnicalPermission,
            AccessComparisonResult = CertificationAccessComparisonResults.Missing });
        await db.SaveChangesAsync();
        await db.CertificationCampaigns.Where(entity => entity.Id == campaign.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(entity => entity.CompanyId, (long?)company.Id)
                .SetProperty(entity => entity.IsDeleted, true));
        var scoped = await Service(db, new Actor { SysUserPublicId = user.PublicId, Roles = [] })
            .ListRunsAsync(at.AddMinutes(-1), at.AddMinutes(1), pageSize: 200);
        Assert.Equal(expected.Count, scoped.TotalCount);
        Assert.Equal(expected.Select(row => row.Id).Order(), scoped.Items.Select(row => row.Id).Order());
        Assert.All(scoped.Items, row => Assert.True(row.CampaignDeleted));
        Assert.Equal(0, scoped.VerifiedCount);
        Assert.Equal(0, scoped.CampaignsWithoutCurrentResultCount);
        Assert.Equal(0, scoped.CurrentDeviationCount);
        Assert.Equal(0, scoped.PeriodDeviationCount);
        var administrator = await Service(db).ListRunsAsync(at.AddMinutes(-1), at.AddMinutes(1), pageSize: 200);
        Assert.Equal(expected.Count+3, administrator.TotalCount);
        Assert.Equal(1, administrator.CurrentDeviationCount);
        Assert.Equal(1, administrator.PeriodDeviationCount);
        var noCompany = await Service(db, new Actor { Roles = [] })
            .ListRunsAsync(at.AddMinutes(-1), at.AddMinutes(1));
        Assert.Empty(noCompany.Items);
        Assert.Equal(0, noCompany.TotalCount);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListRunsAsync(cancellationToken: canceled.Token));
    }

    private sealed class RunListPayloadProbe : DbCommandInterceptor
    {
        internal int CompressedResponses { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SATAxis:CertificationRunList73", StringComparison.Ordinal))
            {
                Assert.Contains("COMPRESS(", command.CommandText, StringComparison.Ordinal);
                Assert.Equal(typeof(byte[]), result.GetFieldType(result.GetOrdinal("ScopeSnapshotGzip")));
                Assert.Equal(typeof(byte[]), result.GetFieldType(result.GetOrdinal("SummaryGzip")));
                CompressedResponses++;
            }
            return ValueTask.FromResult(result);
        }
    }

    [LiveSqlServerFact]
    public async Task LogPagePreservesGlobalOrderFiltersBodiesAndSnapshotDuringDeletion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var at = DateTimeOffset.Parse("2037-02-03T12:00:00Z");
        var logs = new List<ExecutionQueueItemLog>();
        await using (var setup = fixture.CreateContext())
        {
            var queues = new[]
            {
                new ExecutionQueueItem { QueueName = "Z", Status = "Running", LockedByWorkerName = "Z" },
                new ExecutionQueueItem { QueueName = "A", Status = "Completed", LockedByWorkerName = "A" },
                new ExecutionQueueItem { QueueName = "D", IsDeleted = true }
            };
            setup.AddRange(queues);
            await setup.SaveChangesAsync();
            for (var index = 0; index < 12; index++)
            {
                var log = new ExecutionQueueItemLog
                {
                    ExecutionQueueItemId = queues[index%3].Id, Timestamp = at.AddSeconds(index/2),
                    Level = index == 11 ? "Debug" : index%2 == 0 ? "Information" : "Warning",
                    Message = "Mensaje "+index.ToString("D2"),
                    DetailsJson = JsonSerializer.Serialize(new { description = new string('x', 20_000), index })
                };
                setup.Add(log);
                logs.Add(log);
            }
            await setup.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new ExecutionQueueService(db);
            foreach (var field in new[] { "timestamp", "level", "queueName", "message", "status", "lockedByWorkerName" })
            foreach (var direction in new[] { "asc", "desc" })
            {
                var collected = new List<long>();
                for (var number = 1; number <= 4; number++)
                {
                    var page = await service.LogsByInternalIdAsync(new PagedRequest(number, 3, SortBy: field, SortDir: direction));
                    Assert.Equal(11, page.Total);
                    foreach (var row in page.Items)
                    {
                        var original = Assert.Single(logs, log => log.Id == row.InternalId);
                        Assert.Equal(original.Message, row.Message);
                        Assert.Equal(original.DetailsJson, row.DetailsJson);
                        Assert.NotNull(row.LockedByWorkerName);
                        Assert.NotNull(row.CorrelationId);
                        if (logs.IndexOf(original)%3 == 2)
                        {
                            Assert.Empty(row.LockedByWorkerName);
                            Assert.Empty(row.CorrelationId);
                        }
                    }
                    collected.AddRange(page.Items.Select(row => row.InternalId));
                }
                string Key(ExecutionQueueItemLog log) => field switch
                {
                    "level" => log.Level, "message" => log.Message,
                    "timestamp" => log.Timestamp.ToString("O"),
                    _ => (logs.IndexOf(log)%3) switch { 0 => field == "status" ? "Running" : "Z", 1 => field == "status" ? "Completed" : "A", _ => "" }
                };
                var visible = logs.Where(log => log.Level != "Debug");
                var expected = direction == "asc"
                    ? visible.OrderBy(Key, StringComparer.Ordinal).ThenBy(log => log.Id)
                    : visible.OrderByDescending(Key, StringComparer.Ordinal).ThenByDescending(log => log.Id);
                Assert.Equal(expected.Select(log => log.Id), collected);
            }
            var filtered = await service.LogsByInternalIdAsync(new PagedRequest(1, 3, "Mensaje 00"), from: at, to: at);
            Assert.Equal(logs[0].Id, Assert.Single(filtered.Items).InternalId);
        }
        var victim = logs[0];
        var interceptor = new DeleteAfterLogKeys(async () =>
        {
            await using var writer = fixture.CreateContext();
            await writer.ExecutionQueueItemLogs.Where(log => log.Id == victim.Id).ExecuteDeleteAsync();
        });
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interceptor).Options;
        await using var concurrent = new SataxisDbContext(options);
        var snapshot = await new ExecutionQueueService(concurrent).LogsByInternalIdAsync(new PagedRequest(1, 1, SortBy: "timestamp", SortDir: "asc"));
        Assert.True(interceptor.Fired);
        Assert.Equal(victim.Id, Assert.Single(snapshot.Items).InternalId);
        Assert.Equal(victim.DetailsJson, snapshot.Items[0].DetailsJson);

        var weakerVictim = logs[1];
        var weakInterceptor = new DeleteBeforeLogBodies(async () =>
        {
            await using var writer = fixture.CreateContext();
            await writer.ExecutionQueueItemLogs.Where(log => log.Id == weakerVictim.Id).ExecuteDeleteAsync();
        });
        var weakOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(weakInterceptor).Options;
        await using var weak = new SataxisDbContext(weakOptions);
        await weak.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await weak.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            var changed = await new ExecutionQueueService(weak)
                .LogsByInternalIdAsync(new PagedRequest(1, 1, SortBy: "timestamp", SortDir: "asc"));
            Assert.True(weakInterceptor.Fired);
            Assert.Empty(changed.Items);
            Assert.Equal(10, changed.Total);
            Assert.Same(transaction, weak.Database.CurrentTransaction);
            Assert.Equal(IsolationLevel.ReadCommitted, transaction.GetDbTransaction().IsolationLevel);
        });
    }

    private sealed class DeleteBeforeLogBodies(Func<Task> delete) : DbCommandInterceptor
    {
        private bool _keysRead;
        public bool Fired { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("ExecutionQueueItemLog") && command.CommandText.Contains("OFFSET"))
                _keysRead = true;
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_keysRead && !Fired && command.CommandText.Contains("ExecutionQueueItemLog") && !command.CommandText.Contains("OFFSET"))
            {
                Fired = true;
                await delete();
            }
            return result;
        }
    }

    private static CertificationCampaignApplicationService Service(SataxisDbContext db, ICurrentSysUserService? actor = null)
        => new(db, null!, null!, null!, null!, actor ?? new Actor());

    private sealed class Actor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; init; }
        public string Username => "prueba-listados";
        public IReadOnlyList<string> Roles { get; init; } = [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "";
        public string UserAgent => "";
        public string CorrelationId => "";
        public string RequestPath => "";
        public string HttpMethod => "GET";
    }

    private sealed class DeleteAfterLogKeys(Func<Task> delete) : DbCommandInterceptor
    {
        public bool Fired { get; private set; }
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (!Fired && command.CommandText.Contains("ExecutionQueueItemLog") && command.CommandText.Contains("OFFSET"))
            {
                Fired = true;
                await delete();
            }
            return result;
        }
    }
}
