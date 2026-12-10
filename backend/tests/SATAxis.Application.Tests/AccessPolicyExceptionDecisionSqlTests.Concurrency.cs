using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class AccessPolicyExceptionDecisionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExceptionEditWaitsForTheRevocationRegistrationAndPreservesItsSingleProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var owner = fixture.CreateContext();
        var user = new SysUser { Username = "solicita", Email = "solicita@example.invalid", DisplayName = "Solicitante", IsActive = true };
        owner.AddRange(user, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await owner.SaveChangesAsync();
        var entity = new AccessPolicyException { Status = "Active", Justification = "Conservar", ExpiresAt = DateTimeOffset.UtcNow.AddDays(5), ApprovedBySysUserId = user.Id };
        owner.Add(entity); await owner.SaveChangesAsync(); var version = entity.RowVersion.ToArray();
        await using var competing = fixture.CreateContext(); await competing.Database.OpenConnectionAsync();
        await using var session = competing.Database.GetDbConnection().CreateCommand(); session.CommandText = "SELECT @@SPID";
        var sessionId = Convert.ToInt32(await session.ExecuteScalarAsync());
        Task<UseCaseResponse>? edit = null;
        try
        {
            await SataxisEfTransaction.ExecuteAsync(owner, async ct =>
            {
                Assert.Equal(UseCaseHttpStatus.Created, (await Service(owner, user).RevokeAsync(entity.PublicId, "Revocación en curso", ct)).Status);
                edit = Service(competing, user).SaveAsync(entity.PublicId, new AccessPolicyException
                    { Justification = "Edición competidora", ExpiresAt = entity.ExpiresAt, RowVersion = version });
                await using var observer = fixture.CreateContext(); await observer.Database.OpenConnectionAsync();
                await using var wait = observer.Database.GetDbConnection().CreateCommand();
                wait.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id=@session AND blocking_session_id>0 AND wait_resource LIKE 'APPLICATION:%'";
                var parameter = wait.CreateParameter(); parameter.ParameterName = "@session"; parameter.DbType = DbType.Int32; parameter.Value = sessionId; wait.Parameters.Add(parameter);
                var deadline = DateTime.UtcNow.AddSeconds(5); var blocked = false;
                while (DateTime.UtcNow < deadline && !edit.IsCompleted)
                {
                    if (Convert.ToInt32(await wait.ExecuteScalarAsync()) > 0) { blocked = true; break; }
                    await Task.Delay(20);
                }
                Assert.True(blocked, "La edición debe esperar el bloqueo SQL de registro antes de leer la definición.");
            }, isolationLevel: IsolationLevel.Serializable);
        }
        catch
        {
            if (edit is not null) await edit; throw;
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await edit!).Status);
        await using var verify = fixture.CreateContext(); var saved = await verify.AccessPolicyExceptions.SingleAsync();
        Assert.Equal("Conservar", saved.Justification); Assert.Equal("Active", saved.Status); Assert.Equal(version, saved.RowVersion);
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
