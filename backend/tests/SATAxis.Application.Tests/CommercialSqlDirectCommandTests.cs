using SATAxis.Infrastructure.TestData.Sets.Default;
using System.Data;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CommercialSqlDirectCommandTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectGrantAndRevokePreserveAuditAndSerializeConcurrentGrants()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString()!;
        var method = typeof(DefaultTestDataSet).GetMethod("EnterpriseSqlAccessMechanism", BindingFlags.Static | BindingFlags.NonPublic);
        var mechanism = Assert.IsType<ConnectorAccessMechanismConfiguration>(method!.Invoke(null, ["Automatic"]));
        Assert.Empty(mechanism.StatusColumn);
        Assert.Empty(mechanism.ActiveValue);
        Assert.Empty(mechanism.RevokedValue);
        Assert.Contains("Status IN", mechanism.AccessQuery, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Status IN", mechanism.ScopedAccessQuery, StringComparison.OrdinalIgnoreCase);
        var grant = mechanism.Operations.Single(x => x.OperationType == "Grant").CommandTemplate!;
        var revoke = mechanism.Operations.Single(x => x.OperationType == "Revoke").CommandTemplate!;
        Assert.DoesNotContain("EXEC seguridad.", grant, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EXEC seguridad.", revoke, StringComparison.OrdinalIgnoreCase);

        await using (var setup = new SqlConnection(connectionString))
        {
            await setup.OpenAsync();
            await using (var schema = new SqlCommand("CREATE SCHEMA seguridad", setup))
                await schema.ExecuteNonQueryAsync();
            await using var create = new SqlCommand("""
                CREATE TABLE seguridad.AccesosUsuarios (
                    Id bigint IDENTITY PRIMARY KEY,
                    UserName nvarchar(256) NOT NULL,
                    ApplicationCode nvarchar(128) NOT NULL,
                    PermissionCode nvarchar(180) NOT NULL,
                    Status nvarchar(32) NOT NULL,
                    ValidFrom datetime2(3) NOT NULL,
                    ValidTo datetime2(3) NULL,
                    UpdatedAt datetime2(3) NOT NULL,
                    UpdatedBy nvarchar(128) NOT NULL,
                    CorrelationId uniqueidentifier NULL,
                    EvidenceJson nvarchar(max) NOT NULL,
                    RowVersion rowversion,
                    CONSTRAINT UX_AccesosUsuarios UNIQUE (UserName, ApplicationCode, PermissionCode),
                    CONSTRAINT CK_AccesosUsuarios_EvidenceJson CHECK (ISJSON(EvidenceJson) = 1)
                );
                INSERT seguridad.AccesosUsuarios
                    (UserName, ApplicationCode, PermissionCode, Status, ValidFrom, UpdatedAt, UpdatedBy, EvidenceJson)
                VALUES (N'cuenta', N'COMM', N'OTRO', N'Active', SYSUTCDATETIME(), SYSUTCDATETIME(), N'Prueba', N'{}');
                """, setup);
            await create.ExecuteNonQueryAsync();
        }

        var correlationId = Guid.NewGuid();
        await using var first = new SqlConnection(connectionString);
        await using var second = new SqlConnection(connectionString);
        await first.OpenAsync();
        await second.OpenAsync();
        await using var firstTransaction = (SqlTransaction)await first.BeginTransactionAsync(IsolationLevel.Serializable);
        await ExecuteAsync(first, firstTransaction, grant, correlationId);
        await using var secondTransaction = (SqlTransaction)await second.BeginTransactionAsync(IsolationLevel.Serializable);
        var overlappingGrant = ExecuteAsync(second, secondTransaction, grant, correlationId);
        await Task.Delay(200);
        Assert.False(overlappingGrant.IsCompleted);
        await firstTransaction.CommitAsync();
        await overlappingGrant;
        await secondTransaction.CommitAsync();

        await using (var verify = new SqlConnection(connectionString))
        {
            await verify.OpenAsync();
            Assert.Equal(1, await CountAsync(verify, "LEER"));
            Assert.Equal(1, await CountAsync(verify, "OTRO"));
            await using var state = new SqlCommand("SELECT Status, ValidTo, UpdatedBy, CorrelationId, JSON_VALUE(EvidenceJson, '$.operation') FROM seguridad.AccesosUsuarios WHERE UserName=N'cuenta' AND ApplicationCode=N'COMM' AND PermissionCode=N'LEER'", verify);
            await using var row = await state.ExecuteReaderAsync();
            Assert.True(await row.ReadAsync());
            Assert.Equal("Active", row.GetString(0));
            Assert.True(row.IsDBNull(1));
            Assert.Equal("SATAxisWorker", row.GetString(2));
            Assert.Equal(correlationId, row.GetGuid(3));
            Assert.Equal("Grant", row.GetString(4));
        }

        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await ExecuteAsync(connection, transaction, revoke, correlationId);
            await transaction.CommitAsync();
        }
        await using (var verify = new SqlConnection(connectionString))
        {
            await verify.OpenAsync();
            await using var state = new SqlCommand("SELECT Status, ValidTo, JSON_VALUE(EvidenceJson, '$.operation') FROM seguridad.AccesosUsuarios WHERE UserName=N'cuenta' AND ApplicationCode=N'COMM' AND PermissionCode=N'LEER'", verify);
            await using var row = await state.ExecuteReaderAsync();
            Assert.True(await row.ReadAsync());
            Assert.Equal("Revoked", row.GetString(0));
            Assert.False(row.IsDBNull(1));
            Assert.Equal("Revoke", row.GetString(2));
        }

        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await using (var age = new SqlCommand("UPDATE seguridad.AccesosUsuarios SET ValidFrom='20000101' WHERE UserName=N'cuenta' AND ApplicationCode=N'COMM' AND PermissionCode=N'LEER'", connection, transaction))
                await age.ExecuteNonQueryAsync();
            await ExecuteAsync(connection, transaction, grant, correlationId);
            await transaction.CommitAsync();
        }
        await using (var verify = new SqlConnection(connectionString))
        {
            await verify.OpenAsync();
            await using var state = new SqlCommand("SELECT Status, ValidFrom, ValidTo, JSON_VALUE(EvidenceJson, '$.operation') FROM seguridad.AccesosUsuarios WHERE UserName=N'cuenta' AND ApplicationCode=N'COMM' AND PermissionCode=N'LEER'", verify);
            await using (var row = await state.ExecuteReaderAsync())
            {
                Assert.True(await row.ReadAsync());
                Assert.Equal("Active", row.GetString(0));
                Assert.True(row.GetDateTime(1).Year > 2000);
                Assert.True(row.IsDBNull(2));
                Assert.Equal("Grant", row.GetString(3));
            }
            Assert.Equal(1, await CountAsync(verify, "OTRO"));
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction transaction, string sql, Guid correlationId)
    {
        await using var command = new SqlCommand(sql, connection, transaction);
        AccessImpactService.AddSqlParameters(command,
            new Dictionary<string, string> { ["resolvedAccountName"] = "cuenta", ["resourceExternalReference"] = "LEER", ["correlationId"] = correlationId.ToString(),
                ["externalApplicationIdentifier"] = "COMM", ["applicationIdentifierType"] = "Text" },
            "cuenta", "LEER", "CODIGO-INTERNO-DIFERENTE");
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountAsync(SqlConnection connection, string permission)
    {
        if (connection.State != ConnectionState.Open) await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM seguridad.AccesosUsuarios WHERE UserName=N'cuenta' AND ApplicationCode=N'COMM' AND PermissionCode=@PermissionCode", connection);
        command.Parameters.Add(new SqlParameter("@PermissionCode", SqlDbType.NVarChar, 180) { Value = permission });
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
