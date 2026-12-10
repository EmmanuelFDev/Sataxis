using Microsoft.Data.SqlClient;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

// Sólo acredita metadatos del repositorio externo. No usa SataxisDbContext ni simula persistencia IAM.
public sealed class SqlIdentityContinuityTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlRepositoryProofSurvivesAnAddressAliasButRejectsAnotherDatabase()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await using var first = new ExternalRepository(); await first.CreateAsync(deadline.Token);
        await using var second = new ExternalRepository(); await second.CreateAsync(deadline.Token);
        var original = await first.ProofAsync("localhost", deadline.Token);
        Assert.NotEqual("{}", original);
        var alias = await first.ProofAsync(".", deadline.Token);
        var different = await second.ProofAsync("localhost", deadline.Token);
        var identity = new AccountTechnicalConnection { ExternalAccountId = "1", ExternalAccountIdType = "SqlTableKey",
            ResolutionStatus = "Verified", ResolutionEvidenceJson = original };
        Assert.True(AccountIdentityContinuity.CanRevalidate(identity, "1", "SqlTableKey", alias));
        Assert.False(AccountIdentityContinuity.CanRevalidate(identity, "1", "SqlTableKey", different));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlProofIsUnavailableForQueriesWhoseRepositoryCannotBeEstablished()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await using var repository = new ExternalRepository(); await repository.CreateAsync(deadline.Token);
        await using var connection = new SqlConnection(repository.ConnectionString("localhost"));
        await connection.OpenAsync(deadline.Token);
        Assert.Equal("{}", await AccountIdentityContinuity.ReadSqlProofAsync(connection,
            new Dictionary<string, string> { ["accountSource"] = "Custom" }, deadline.Token));
        Assert.Equal("{}", await AccountIdentityContinuity.ReadSqlProofAsync(connection,
            new Dictionary<string, string> { ["accountSource"] = "SqlTable", ["accountTable"] = "NoExiste" }, deadline.Token));
    }

    private sealed class ExternalRepository : IAsyncDisposable
    {
        private const string Prefix = "SATAxisIdentityProofTest_";
        private readonly string _name = Prefix + Guid.NewGuid().ToString("N");
        private bool _created;
        internal string ConnectionString(string server, bool master = false) => new SqlConnectionStringBuilder
        { DataSource = server, InitialCatalog = master ? "master" : _name, IntegratedSecurity = true,
            Encrypt = false, TrustServerCertificate = true, Pooling = false, ConnectTimeout = 2 }.ConnectionString;
        internal async Task CreateAsync(CancellationToken token)
        {
            await ExecuteAsync($"CREATE DATABASE [{_name}];", true, token); _created = true;
            await ExecuteAsync("CREATE TABLE dbo.Users (Id int NOT NULL PRIMARY KEY, UserName nvarchar(40)); INSERT dbo.Users VALUES(1,N'cuenta');", false, token);
        }
        internal async Task<string> ProofAsync(string server, CancellationToken token)
        {
            await using var connection = new SqlConnection(ConnectionString(server)); await connection.OpenAsync(token);
            return await AccountIdentityContinuity.ReadSqlProofAsync(connection,
                new Dictionary<string, string> { ["accountSource"] = "SqlTable", ["accountTable"] = "Users" }, token);
        }
        private async Task ExecuteAsync(string sql, bool master, CancellationToken token)
        {
            await using var connection = new SqlConnection(ConnectionString("localhost", master)); await connection.OpenAsync(token);
            await using var command = new SqlCommand(sql, connection) { CommandTimeout = 3 };
            await command.ExecuteNonQueryAsync(token);
        }
        public async ValueTask DisposeAsync()
        {
            if (!_created) return;
            if (!_name.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(_name[Prefix.Length..], "N", out _))
                throw new InvalidOperationException("Nombre de base temporal no válido; no se eliminó ninguna base.");
            await ExecuteAsync($"ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}];", true, CancellationToken.None);
        }
    }
}
