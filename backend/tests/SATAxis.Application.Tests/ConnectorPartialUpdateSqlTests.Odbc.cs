using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [Fact]
    public void OdbcCredentialVariablesUseTheConfiguredAttributeNamesWithoutInjectingOptions()
    {
        const string password = "secreto;Database=otro}";
        var config = new Dictionary<string, string>
        {
            ["username"] = "cuenta",
            ["password"] = password,
            ["odbcConnectionString"] = "DSN=MiOrigen;UserID={{username}};LoginSecret={{password}};Database=aplicacion;"
        };

        var actual = OdbcConnectorTransport.BuildConnectionString(config);
        Assert.Equal("cuenta", actual["UserID"]);
        Assert.Equal(password, actual["LoginSecret"]);
        Assert.Equal("aplicacion", actual["Database"]);
        Assert.False(actual.ContainsKey("UID"));
        Assert.False(actual.ContainsKey("PWD"));
        Assert.DoesNotContain(password, config["odbcConnectionString"]);

        config["odbcConnectionString"] = "DSN=MiOrigen;UserID={{username}};";
        Assert.False(OdbcConnectorTransport.BuildConnectionString(config).ContainsKey("PWD"));

        config.Remove("username");
        config["odbcConnectionString"] = "DSN=MiOrigen;UID=usuario-fijo;PWD={{password}};";
        actual = OdbcConnectorTransport.BuildConnectionString(config);
        Assert.Equal("usuario-fijo", actual["UID"]);
        Assert.Equal(password, actual["PWD"]);
        config.Remove("password");
        Assert.Throws<InvalidOperationException>(() => OdbcConnectorTransport.BuildConnectionString(config));
    }

    [Theory]
    [InlineData("DSN=MiOrigen;Server={{password}};")]
    [InlineData("DSN=MiOrigen;PWD=prefijo{{password}};")]
    [InlineData("DSN=MiOrigen;UID={{username}};PWD={{variableDesconocida}};")]
    [InlineData("DSN=MiOrigen;{{username}}=cuenta;")]
    [InlineData("DSN=MiOrigen;PWD={{password}};PWD=literal;")]
    [InlineData("DSN=MiOrigen;PWD={{password}};LoginSecret={{password}};")]
    [InlineData("DSN=MiOrigen;LoginSecret={{password}};SaveFile=local.dsn;")]
    public void OdbcCredentialVariablesRejectStructuralAndAmbiguousTemplates(string template)
    {
        var config = new Dictionary<string, string>
        {
            ["username"] = "cuenta",
            ["password"] = "secreto-ficticio",
            ["odbcConnectionString"] = template
        };
        var error = Assert.Throws<InvalidOperationException>(() => OdbcConnectorTransport.BuildConnectionString(config));
        Assert.DoesNotContain(config["password"], error.Message);
    }

    [Fact]
    public void OdbcPlainChainIgnoresCredentialFieldsAndKeepsLegacyDefinitionsWorking()
    {
        var config = new Dictionary<string, string>
        {
            ["username"] = "cuenta",
            ["password"] = "secreto-ficticio",
            ["odbcConnectionString"] = "DSN=MiOrigen;"
        };
        var plain = OdbcConnectorTransport.BuildConnectionString(config);
        Assert.False(plain.ContainsKey("UID"));
        Assert.False(plain.ContainsKey("PWD"));

        config["odbcAuthentication"] = "UserPassword";
        var legacy = OdbcConnectorTransport.BuildConnectionString(config);
        Assert.Equal("cuenta", legacy["UID"]);
        Assert.Equal("secreto-ficticio", legacy["PWD"]);
    }

    [Fact]
    public void OdbcCommonFieldsComposeTheDestinationAndIgnoreAnInactiveChain()
    {
        var config = new Dictionary<string, string>
        {
            ["odbcConnectionMode"] = "Fields",
            ["odbcDriver"] = "Mi controlador ODBC",
            ["odbcServer"] = "localhost",
            ["odbcPort"] = "5432",
            ["odbcDatabase"] = "aplicacion",
            ["odbcConnectionString"] = "DSN=OtroOrigen;"
        };
        var actual = OdbcConnectorTransport.BuildConnectionString(config);
        Assert.Equal("Mi controlador ODBC", actual.Driver);
        Assert.Empty(actual.Dsn);
        Assert.Equal("localhost", actual["Server"]);
        Assert.Equal("5432", actual["Port"]);
        Assert.Equal("aplicacion", actual["Database"]);
        var original = AccountIdentitySourceConfiguration.Project(config, TechnicalConnectionTypes.GenericOdbc, includeSource: false);
        Assert.DoesNotContain("OtroOrigen", string.Join(";", original.Values));
        config["odbcDatabase"] = "otraAplicacion";
        Assert.NotEqual(original["odbcdatabase"],
            AccountIdentitySourceConfiguration.Project(config, TechnicalConnectionTypes.GenericOdbc, includeSource: false)["odbcdatabase"]);

        config["odbcDsn"] = "OrigenLocal";
        Assert.Throws<InvalidOperationException>(() => OdbcConnectorTransport.BuildConnectionString(config));
        config.Remove("odbcDriver");
        Assert.Equal("OrigenLocal", OdbcConnectorTransport.BuildConnectionString(config).Dsn);
        config["odbcPort"] = "65536";
        Assert.Throws<InvalidOperationException>(() => OdbcConnectorTransport.BuildConnectionString(config));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OdbcHttpCreateAndRotateUseTheProtectedCredentialContract()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(TechnicalConnection), 0);
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PL-ODBC", Name = "Plataforma ODBC de prueba", Type = TechnicalConnectionTypes.GenericOdbc };
        db.Add(platform);
        await db.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var apiDb = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(apiDb, PartialUpdateSqlFixture.Audit(apiDb)),
                null!, GovernedConnections(apiDb), Lifecycle(apiDb));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        const string route = "/api/technicalconnections";
        const string first = "DSN=FixtureODBC;UID=cuenta-ficticia;PWD=secreto-ficticio-inicial;";
        const string rotated = "Driver={ODBC Driver 17 for SQL Server};Server=ficticio.invalid;Database=aplicacion;PWD=secreto-ficticio-rotado;";
        string Create(string candidate) => JsonSerializer.Serialize(new
        {
            code = "CON-ODBC-PRUEBA", name = "Conexión de prueba", type = TechnicalConnectionTypes.GenericOdbc,
            technicalPlatformId = platform.PublicId, status = "Active",
            operationReason = "Alta ODBC de prueba.",
            credentials = new Dictionary<string, string> { [OdbcConnectorTransport.ConnectionStringKey] = candidate }
        });
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route + "/create", Create(first)));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route + "/create",
            Create("DSN=FixtureODBC;Driver={ODBC Driver 17 for SQL Server};")));
        Assert.Empty(await db.TechnicalConnections.ToArrayAsync());
        var created = await fixture.SendAsync(HttpMethod.Post, route + "/create", Create(first));
        Assert.True(created == HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.DoesNotContain("secreto-ficticio-inicial", fixture.LastResponseBody);
        Assert.NotNull(JsonNode.Parse(fixture.LastResponseBody)!["governedTask"]);
        Assert.Empty(await db.TechnicalConnectionParameters.AsNoTracking().ToArrayAsync());
        await ApplyQueuedProposalAsync();
        var connection = await db.TechnicalConnections.AsNoTracking().SingleAsync();
        Assert.False(connection.CreationPending);
        var detail = $"{route}/{connection.PublicId}";
        var put = await ConnectionPutAsync(fixture, connection.PublicId);
        var originalVersion = put["rowVersion"]!.GetValue<string>();
        put["name"] = "Nombre actualizado";
        put["operationReason"] = "Editar la conexión de prueba.";
        var updated = await fixture.SendAsync(HttpMethod.Put, detail, put.ToJsonString());
        Assert.True(updated == HttpStatusCode.OK, fixture.LastResponseBody);
        await ApplyQueuedProposalAsync();
        var currentVersion = (await ConnectionPutAsync(fixture, connection.PublicId))["rowVersion"]!.GetValue<string>();
        var patch = JsonNode.Parse(Patch(currentVersion, new() { ["description"] = "Edición sin rotación" }))!;
        patch["operationReason"] = "Editar la descripción de prueba.";
        var patched = await fixture.SendAsync(HttpMethod.Patch, detail, patch.ToJsonString());
        Assert.True(patched == HttpStatusCode.OK, fixture.LastResponseBody);
        await ApplyQueuedProposalAsync();

        async Task<HttpStatusCode> RotateAsync(string version, string value)
            => await fixture.SendAsync(HttpMethod.Post, detail + "/credentials", new JsonObject
            {
                ["rowVersion"] = version,
                ["operationReason"] = "Rotar la credencial de prueba.",
                ["values"] = new JsonObject { [OdbcConnectorTransport.ConnectionStringKey] = value }
            }.ToJsonString());
        currentVersion = (await ConnectionPutAsync(fixture, connection.PublicId))["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.BadRequest, await RotateAsync(currentVersion, "[CONFIGURED]"));
        Assert.Equal(HttpStatusCode.BadRequest, await RotateAsync(currentVersion, ""));
        Assert.Equal(first, new SecretProtector().Unprotect((await db.TechnicalConnectionParameters.AsNoTracking().SingleAsync()).Value));
        Assert.Equal(HttpStatusCode.Conflict, await RotateAsync(originalVersion, rotated));
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await RotateAsync(currentVersion, rotated));
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var rotatedResponse = await RotateAsync(currentVersion, rotated);
        Assert.True(rotatedResponse == HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.DoesNotContain("secreto-ficticio-rotado", fixture.LastResponseBody);
        await ApplyQueuedProposalAsync(versionToPreserve: currentVersion);

        var stored = await db.TechnicalConnectionParameters.AsNoTracking().SingleAsync();
        Assert.True(stored.IsSensitive);
        Assert.Equal(rotated, new SecretProtector().Unprotect(stored.Value));
        var publicState = JsonSerializer.Serialize(await Connections(db).GetOperationalListAsync(1, 20));
        var audit = JsonSerializer.Serialize(await db.AuditLogs.AsNoTracking().ToListAsync());
        Assert.DoesNotContain("secreto-ficticio", stored.Value + publicState + audit);
        var publicProposals = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Select(x => x.BeforeJson + x.AfterJson + x.ChangeReferenceNamesJson).ToArrayAsync();
        Assert.NotEmpty(publicProposals);
        Assert.All(publicProposals, proposal => Assert.DoesNotContain("secreto-ficticio", proposal));

        currentVersion = (await ConnectionPutAsync(fixture, connection.PublicId))["rowVersion"]!.GetValue<string>();
        const string splitPassword = "secreto-ficticio;UID=otro";
        string ConfigureSplit(string? password, string candidate) => JsonSerializer.Serialize(new
        {
            rowVersion = currentVersion,
            operationReason = "Configurar cuenta técnica de prueba.",
            changes = new
            {
                configuration = new { odbcAuthentication = "UserPassword", username = "cuenta-ficticia" },
                credentials = password is null
                    ? new Dictionary<string, string> { [OdbcConnectorTransport.ConnectionStringKey] = candidate }
                    : new Dictionary<string, string> { [OdbcConnectorTransport.ConnectionStringKey] = candidate, ["password"] = password }
            }
        });
        const string splitConnection = "DSN=FixtureODBC;Trusted_Connection=No;";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, detail, ConfigureSplit(null, splitConnection)));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, detail, ConfigureSplit(splitPassword, rotated)));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, detail,
            ConfigureSplit(splitPassword, "DSN=FixtureODBC;Trusted_Connection=Yes;")));
        var separated = await fixture.SendAsync(HttpMethod.Patch, detail, ConfigureSplit(splitPassword, splitConnection));
        Assert.True(separated == HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.DoesNotContain(splitPassword, fixture.LastResponseBody);
        await ApplyQueuedProposalAsync();

        var savedOptions = await ConnectionPutAsync(fixture, connection.PublicId);
        Assert.Equal("UserPassword", savedOptions["configuration"]?["odbcAuthentication"]?.GetValue<string>());
        Assert.Equal("cuenta-ficticia", savedOptions["configuration"]?["username"]?.GetValue<string>());
        var savedSecrets = await db.TechnicalConnectionParameters.AsNoTracking().ToDictionaryAsync(row => row.Key);
        Assert.Equal(splitConnection, new SecretProtector().Unprotect(savedSecrets[OdbcConnectorTransport.ConnectionStringKey].Value));
        Assert.True(savedSecrets["password"].IsSensitive);
        Assert.Equal(splitPassword, new SecretProtector().Unprotect(savedSecrets["password"].Value));
        Assert.DoesNotContain(splitPassword, savedSecrets["password"].Value + savedOptions.ToJsonString()
            + JsonSerializer.Serialize(await db.AuditLogs.AsNoTracking().ToListAsync()));

        var splitCreate = JsonNode.Parse(Create(splitConnection))!.AsObject();
        splitCreate["code"] = "CON-ODBC-CUENTA-TECNICA";
        splitCreate.Remove("credentials");
        splitCreate["configurationJson"] = JsonSerializer.Serialize(new
        {
            odbcConnectionMode = "Fields", odbcDsn = "FixtureODBC",
            odbcAuthentication = "UserPassword", username = "cuenta-alta",
            password = splitPassword
        });
        var createdWithSplit = await fixture.SendAsync(HttpMethod.Post, route + "/create", splitCreate.ToJsonString());
        Assert.True(createdWithSplit == HttpStatusCode.OK, fixture.LastResponseBody);
        await ApplyQueuedProposalAsync();
        var newConnection = await db.TechnicalConnections.AsNoTracking().SingleAsync(row => row.Code == "CON-ODBC-CUENTA-TECNICA");
        Assert.DoesNotContain(splitPassword, newConnection.ConfigurationJson);
        var newPassword = await db.TechnicalConnectionParameters.AsNoTracking()
            .SingleAsync(row => row.TechnicalConnectionId == newConnection.Id && row.Key == "password");
        Assert.True(newPassword.IsSensitive);
        Assert.Equal(splitPassword, new SecretProtector().Unprotect(newPassword.Value));
        Assert.False(await db.TechnicalConnectionParameters.AsNoTracking()
            .AnyAsync(row => row.TechnicalConnectionId == newConnection.Id && row.Key == "odbcConnectionString"));

        const string manualTemplate = "DSN=FixtureODBC;UserID={{username}};LoginSecret={{password}};";
        var useTemplate = JsonSerializer.Serialize(new
        {
            rowVersion = (await ConnectionPutAsync(fixture, newConnection.PublicId))["rowVersion"]!.GetValue<string>(),
            operationReason = "Usar nombres propios del controlador.",
            changes = new
            {
                configuration = new { odbcConnectionMode = "ConnectionString", odbcDsn = (string?)null, odbcAuthentication = (string?)null },
                credentials = new { odbcConnectionString = manualTemplate }
            }
        });
        var editedTemplate = await fixture.SendAsync(HttpMethod.Patch, $"{route}/{newConnection.PublicId}", useTemplate);
        Assert.True(editedTemplate == HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.DoesNotContain(splitPassword, fixture.LastResponseBody);
        await ApplyQueuedProposalAsync();
        var manualOptions = await ConnectionPutAsync(fixture, newConnection.PublicId);
        Assert.Null(manualOptions["configuration"]?["odbcAuthentication"]);
        Assert.Null(manualOptions["configuration"]?["odbcDsn"]);
        var templateSecrets = await db.TechnicalConnectionParameters.AsNoTracking()
            .Where(row => row.TechnicalConnectionId == newConnection.Id).ToDictionaryAsync(row => row.Key);
        Assert.Equal(manualTemplate, new SecretProtector().Unprotect(templateSecrets["odbcConnectionString"].Value));
        Assert.Equal(splitPassword, new SecretProtector().Unprotect(templateSecrets["password"].Value));

        async Task ApplyQueuedProposalAsync(string? versionToPreserve = null)
        {
            var publicId = JsonNode.Parse(fixture.LastResponseBody)!["governedTask"]?["id"]?.GetValue<Guid>();
            if (!publicId.HasValue) return;
            await using var workerDb = fixture.CreateContext();
            var task = await workerDb.ExecutionQueueItems.SingleAsync(value => value.PublicId == publicId);
            task.Status = ExecutionQueueStatuses.Running;
            await workerDb.SaveChangesAsync();
            if (versionToPreserve is not null)
            {
                await using (var failingDb = fixture.CreateContext())
                    await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        Connections(failingDb, new FailingAudit()).ApplyModelChangeByInternalTaskIdAsync(task.Id));

                var unchanged = await workerDb.TechnicalConnectionParameters.AsNoTracking().SingleAsync();
                Assert.Equal(first, new SecretProtector().Unprotect(unchanged.Value));
                var version = (await workerDb.TechnicalConnections.AsNoTracking().SingleAsync()).RowVersion;
                Assert.Equal(versionToPreserve, Convert.ToBase64String(version));
            }
            await ApplyTechnicalModelAsync(workerDb, false, task.Id);
            await workerDb.Entry(task).ReloadAsync();
            task.Status = ExecutionQueueStatuses.Completed;
            await workerDb.SaveChangesAsync();
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OdbcConnectorHttpRequiresCustomAccountQueriesAndCommands()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
        connection.Type = TechnicalConnectionTypes.GenericOdbc;
        await db.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var apiDb = provider.GetRequiredService<SataxisDbContext>();
            return new ConnectorsOperationalController(Connectors(apiDb), Lifecycle(apiDb));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var mechanismId = Guid.NewGuid();
        string Payload(string source, string kind, bool includeCommand = true) => JsonSerializer.Serialize(new
        {
            code = "ODBC-CUSTOM-HTTP",
            name = "Conector ODBC de prueba",
            technicalConnectionId = connection.PublicId,
            readOnlyMode = true,
            operationalConfigurationJson = JsonSerializer.Serialize(new
            {
                accountSource = source,
                lookupByNameCommandTemplate = "SELECT N'1' AS ExternalAccountId, @UserName AS ResolvedAccountName",
                lookupByExternalIdCommandTemplate = "SELECT @ExternalAccountId AS ExternalAccountId, N'cuenta' AS ResolvedAccountName",
                mechanisms = new[]
                {
                    new
                    {
                        id = mechanismId, name = "Accesos", kind,
                        table = "Asignaciones", accountColumn = "Cuenta", accessColumn = "Permiso",
                        accessQuery = "SELECT N'cuenta' AS UserName, N'1' AS ExternalAccountId, N'Acceso' AS AccessCode",
                        scopedAccessQuery = "SELECT N'cuenta' AS UserName, N'1' AS ExternalAccountId, N'Acceso' AS AccessCode "
                            + "WHERE N'1' IN ({{SATAxisExternalAccountIdParameters}})",
                        operations = includeCommand ? new[] { new { operationType = "Query", commandTemplate = "SELECT 1" } } : []
                    }
                }
            })
        });

        const string route = "/api/connectors/create";
        foreach (var invalid in new[] { Payload("Native", "SqlCustomCommand"), Payload("SqlTable", "SqlCustomCommand"),
                     Payload("Custom", "SqlEntitlementTable"), Payload("Custom", "SqlCustomCommand", includeCommand: false) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route, invalid));
            Assert.False(await db.Connectors.AsNoTracking().AnyAsync(x => x.Code == "ODBC-CUSTOM-HTTP"));
        }

        var created = await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route, Payload("Custom", "SqlCustomCommand"));
        Assert.True(created == HttpStatusCode.OK, fixture.LastResponseBody);
        var connector = await db.Connectors.AsNoTracking().SingleAsync(x => x.Code == "ODBC-CUSTOM-HTTP");
        Assert.Equal("SqlCustomCommand", Assert.Single(ConnectorAccessMechanisms.Read(connector)).Kind);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OdbcSeparateCredentialsOpenSqlServerAndFreezeTheDestination()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var sql = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        var username = $"SATAxisOdbcTest_{Guid.NewGuid():N}";
        var password = $"Az4!{Guid.NewGuid():N};UID=otro}}";
        var destination = $"Driver={{ODBC Driver 17 for SQL Server}};Server={sql.DataSource};Database={sql.InitialCatalog};TrustServerCertificate=Yes;"
            + "UID={{username}};PWD={{password}};";
        var protector = new SecretProtector();
        var platform = new TechnicalPlatform { Code = "ODBC-DESTINO", Name = "Plataforma de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "ODBC-DESTINO", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.GenericOdbc,
            ConfigurationJson = JsonSerializer.Serialize(new { username })
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "ODBC-DESTINO", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        db.Add(connector);
        await db.SaveChangesAsync();
        db.AddRange(
            new TechnicalConnectionParameter { TechnicalConnectionId = connection.Id, Key = "odbcConnectionString", Value = protector.Protect(destination), IsSensitive = true },
            new TechnicalConnectionParameter { TechnicalConnectionId = connection.Id, Key = "password", Value = protector.Protect(password), IsSensitive = true });
        await db.SaveChangesAsync();

        await using var sqlConnection = new SqlConnection(sql.ConnectionString);
        await sqlConnection.OpenAsync();
        await ExecuteAsync($"CREATE LOGIN [{username}] WITH PASSWORD=N'{password}';");
        try
        {
            await ExecuteAsync($"CREATE USER [{username}] FOR LOGIN [{username}];");
            var frozen = await OdbcOperationDestination.FreezeAsync(db, protector, connector, ("{}", ""), default);
            Assert.NotEmpty(OdbcOperationDestination.ReadFingerprint(frozen.Json)!);
            Assert.DoesNotContain(password, frozen.Json);
            Assert.DoesNotContain(username, frozen.Json);
            connection.ConfigurationJson = JsonSerializer.Serialize(new
            {
                odbcConnectionMode = "Fields", odbcDriver = "ODBC Driver 17 for SQL Server",
                odbcServer = sql.DataSource, odbcDatabase = sql.InitialCatalog, odbcAuthentication = "UserPassword", username
            });
            await db.SaveChangesAsync();
            var fromFields = await OdbcOperationDestination.FreezeAsync(db, protector, connector, ("{}", ""), default);
            Assert.Equal(frozen.Hash, fromFields.Hash);
        }
        finally
        {
            await ExecuteAsync($"""
                DECLARE @close nvarchar(max) = N'';
                SELECT @close += N'KILL ' + CONVERT(varchar(10), session_id) + N';'
                FROM sys.dm_exec_sessions WHERE original_login_name = N'{username}' AND session_id <> @@SPID;
                EXEC sys.sp_executesql @close;
                DROP USER IF EXISTS [{username}];
                DROP LOGIN [{username}];
                """);
        }

        async Task ExecuteAsync(string statement)
        {
            await using var command = new SqlCommand(statement, sqlConnection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
