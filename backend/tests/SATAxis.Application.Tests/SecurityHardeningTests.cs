using SATAxis.Infrastructure.Operations;
using SATAxis.Application.Connectors;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SecurityHardeningTests
{
    [Fact]
    public void PasswordHasher_RoundTripAndLegacyCompatibility_AreSupported()
    {
        var hasher = new Pbkdf2PasswordHasher();
        const string password = "A-strong-sataxis-password!";

        var current = hasher.HashPassword(password);
        Assert.StartsWith("PBKDF2-SHA256.600000.", current, StringComparison.Ordinal);
        Assert.True(hasher.VerifyPassword(password, current));
        Assert.False(hasher.VerifyPassword("incorrect", current));

        var salt = RandomNumberGenerator.GetBytes(16);
        var legacyHash = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        var legacy = $"PBKDF2-SHA256.100000.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(legacyHash)}";
        Assert.True(hasher.VerifyPassword(password, legacy));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("PBKDF2-SHA256.99999.AA==.AA==")]
    [InlineData("PBKDF2-SHA256.2000001.AA==.AA==")]
    [InlineData("PBKDF2-SHA256.600000.%%%invalid%%%.AA==")]
    [InlineData("PBKDF2-SHA256.600000.AA==.%%%invalid%%")]
    public void PasswordHasher_MalformedOrExpensiveHashes_FailClosed(string storedHash)
    {
        var hasher = new Pbkdf2PasswordHasher();
        Assert.False(hasher.VerifyPassword("password", storedHash));
    }

    [Fact]
    public async Task CrudService_CreateAndUpdate_DoNotBindProtectedBaseFields()
    {
        var databaseName = "crud-security-" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        await using var db = new SataxisDbContext(options, new TestCurrentSysUserService());
        await db.Database.EnsureCreatedAsync();
        var crud = new CrudService<Company>(db, new NullAuditWriter());

        var attackerPublicId = Guid.NewGuid();
        var created = await crud.CreateAsync(new Company
        {
            Id = 918273,
            PublicId = attackerPublicId,
            Code = "SEC",
            Name = "Security",
            CreatedAt = DateTimeOffset.Parse("2000-01-01T00:00:00Z"),
            CreatedBySysUserId = 999,
            UpdatedAt = DateTimeOffset.Parse("2001-01-01T00:00:00Z"),
            DeletedAt = DateTimeOffset.Parse("2002-01-01T00:00:00Z"),
            IsDeleted = true,
            RowVersion = new byte[] { 1, 2, 3 }
        });

        Assert.True(created.Id > 0);
        Assert.NotEqual(918273, created.Id);
        Assert.NotEqual(attackerPublicId, created.PublicId);
        Assert.False(created.IsDeleted);
        Assert.Null(created.DeletedAt);
        Assert.Null(created.DeletedBySysUserId);
        Assert.Equal(321, created.CreatedBySysUserId);
        Assert.NotEqual(DateTimeOffset.Parse("2000-01-01T00:00:00Z"), created.CreatedAt);

        var originalId = created.Id;
        var originalPublicId = created.PublicId;
        var originalCreatedAt = created.CreatedAt;
        var originalCreatedBySysUserId = created.CreatedBySysUserId;
        var originalRowVersion = created.RowVersion.ToArray();

        // RowVersion es una precondición, no un campo editable. Una versión
        // inventada rechaza toda la escritura; SQL real cubre la carrera concurrente.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => crud.UpdateByInternalIdAsync(originalId, new Company
        {
            Code = "NO-APLICAR",
            Name = "No debe persistirse",
            RowVersion = new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 }
        }));
        Assert.Equal("SEC", created.Code);
        Assert.Equal(originalRowVersion, created.RowVersion);

        // El frontend envía un DTO parcial sin Id. El model binder crea Id = 0;
        // la ruta debe seguir siendo la única autoridad de la clave primaria.
        var updated = await crud.UpdateByInternalIdAsync(originalId, new Company
        {
            Id = 0,
            PublicId = Guid.NewGuid(),
            Code = "SEC-UPDATED",
            Name = "Security updated",
            CreatedAt = DateTimeOffset.Parse("1990-01-01T00:00:00Z"),
            CreatedBySysUserId = 555,
            DeletedAt = DateTimeOffset.UtcNow,
            DeletedBySysUserId = 777,
            IsDeleted = true,
            RowVersion = originalRowVersion.ToArray()
        });

        Assert.NotNull(updated);
        Assert.Equal(originalId, updated!.Id);
        Assert.Equal(originalPublicId, updated.PublicId);
        Assert.Equal(originalCreatedAt, updated.CreatedAt);
        Assert.Equal(originalCreatedBySysUserId, updated.CreatedBySysUserId);
        Assert.Equal(321, updated.UpdatedBySysUserId);
        Assert.False(updated.IsDeleted);
        Assert.Null(updated.DeletedAt);
        Assert.Null(updated.DeletedBySysUserId);
        Assert.Equal("SEC-UPDATED", updated.Code);
        Assert.Equal(originalRowVersion, updated.RowVersion);

        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task CrudService_UpdateSysUser_PreservesAuthenticationStateAndDirectoryIdentity()
    {
        var databaseName = "crud-sysuser-security-" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        await using var db = new SataxisDbContext(options, new TestCurrentSysUserService());
        await db.Database.EnsureCreatedAsync();

        var lastLoginAt = DateTimeOffset.Parse("2026-08-16T10:00:00Z");
        var lastDirectorySyncAt = DateTimeOffset.Parse("2026-08-16T11:00:00Z");
        var lockedUntil = DateTimeOffset.Parse("2026-08-18T10:00:00Z");
        var user = new SysUser
        {
            Username = "admin",
            Email = "admin@nova.com.ar",
            DisplayName = "Administrador",
            PasswordHash = "PBKDF2-SHA256.600000.preserved-hash",
            PasswordMetadata = "PBKDF2-SHA256",
            UserType = SysUserTypes.Internal,
            AuthenticationSource = SysAuthenticationSources.Internal,
            ExternalObjectId = "preserved-object-id",
            ExternalDistinguishedName = "CN=admin,DC=nova,DC=com,DC=ar",
            ExternalSecurityIdentifier = "S-1-5-21-preserved",
            AllowLocalPasswordFallback = true,
            IsActive = true,
            LastLoginAt = lastLoginAt,
            LastDirectorySyncAt = lastDirectorySyncAt,
            MustChangePassword = true,
            FailedLoginAttempts = 3,
            LockedUntil = lockedUntil
        };
        db.Set<SysUser>().Add(user);
        await db.SaveChangesAsync();

        var crud = new CrudService<SysUser>(db, new NullAuditWriter());
        var updated = await crud.UpdateByInternalIdAsync(user.Id, new SysUser
        {
            Username = "admin-editado",
            Email = "admin-editado@nova.com.ar",
            DisplayName = "Administrador editado",
            PasswordHash = string.Empty,
            PasswordMetadata = string.Empty,
            UserType = SysUserTypes.Internal,
            AuthenticationSource = SysAuthenticationSources.Internal,
            ExternalObjectId = string.Empty,
            ExternalDistinguishedName = string.Empty,
            ExternalSecurityIdentifier = string.Empty,
            AllowLocalPasswordFallback = false,
            IsActive = false,
            LastLoginAt = null,
            LastDirectorySyncAt = null,
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            LockedUntil = null,
            PersonId = 42
        });

        Assert.NotNull(updated);
        Assert.Equal("admin-editado", updated!.Username);
        Assert.Equal("admin-editado@nova.com.ar", updated.Email);
        Assert.Equal("Administrador editado", updated.DisplayName);
        Assert.False(updated.IsActive);
        Assert.Equal(42L, updated.PersonId);
        Assert.Equal("PBKDF2-SHA256.600000.preserved-hash", updated.PasswordHash);
        Assert.Equal("PBKDF2-SHA256", updated.PasswordMetadata);
        Assert.Equal("preserved-object-id", updated.ExternalObjectId);
        Assert.Equal("CN=admin,DC=nova,DC=com,DC=ar", updated.ExternalDistinguishedName);
        Assert.Equal("S-1-5-21-preserved", updated.ExternalSecurityIdentifier);
        Assert.True(updated.AllowLocalPasswordFallback);
        Assert.Equal(lastLoginAt, updated.LastLoginAt);
        Assert.Equal(lastDirectorySyncAt, updated.LastDirectorySyncAt);
        Assert.True(updated.MustChangePassword);
        Assert.Equal(3, updated.FailedLoginAttempts);
        Assert.Equal(lockedUntil, updated.LockedUntil);

        await db.Database.EnsureDeletedAsync();
    }


    [Fact]
    public void SensitiveDomainFields_AreNotSerializedOrBoundFromJson()
    {
        var user = new SysUser
        {
            Username = "security-admin",
            PasswordHash = "PBKDF2-SHA256.600000.secret-hash",
            PasswordMetadata = "sensitive-metadata"
        };
        var userJson = JsonSerializer.Serialize(user);
        Assert.DoesNotContain("secret-hash", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("sensitive-metadata", userJson, StringComparison.Ordinal);
        Assert.DoesNotContain("passwordHash", userJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordMetadata", userJson, StringComparison.OrdinalIgnoreCase);

        var rebound = JsonSerializer.Deserialize<SysUser>("""
            {"username":"security-admin","passwordHash":"attacker-hash","passwordMetadata":"attacker-metadata"}
            """);
        Assert.NotNull(rebound);
        Assert.Equal(string.Empty, rebound!.PasswordHash);
        Assert.Equal(string.Empty, rebound.PasswordMetadata);

        var technicalConnection = new TechnicalConnection
        {
            Code = "SEC-TECH-CONN",
            Name = "Secure technical connection",
            ConfigurationJson = "{\"password\":\"must-not-leak\"}"
        };
        var technicalConnectionJson = JsonSerializer.Serialize(technicalConnection);
        Assert.DoesNotContain("must-not-leak", technicalConnectionJson, StringComparison.Ordinal);
        Assert.DoesNotContain("configurationJson", technicalConnectionJson, StringComparison.OrdinalIgnoreCase);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalConnectionConsoleProtectsSecretsAndReturnsOnlyConfigurationState()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new ActionGovernancePolicy
        {
            Code = "SEC-CONNECTION-CREATE-DIRECT", Name = "Alta inmediata para verificar la protección de secretos",
            EntityType = nameof(TechnicalConnection), OperationType = ExecutionOperationTypes.Create,
            Status = GovernancePolicyStatuses.Active, ExecutionMode = ActionExecutionModes.Immediate
        });
        var technicalPlatform = new TechnicalPlatform
        {
            Code = "SEC-SYS",
            Name = "Security test technical platform",
            Type = "Directory",
            Status = "Active"
        };
        db.TechnicalPlatforms.Add(technicalPlatform);
        await db.SaveChangesAsync();

        const string password = "Connector-Password-That-Must-Never-Leak!";
        const string connectionString = "Server=security-sql;Database=Security;SysUser Id=svc;Password=SqlSecret!;";
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            code = "SEC-CONN",
            name = "Secure connector",
            type = "ActiveDirectoryLdap",
            technicalPlatformId = technicalPlatform.PublicId,
            status = "Active",
            configurationJson = JsonSerializer.Serialize(new
            {
                host = "ad.security.local",
                port = "636",
                baseDn = "DC=security,DC=local",
                username = "svc-sataxis",
                password,
                connectionString
            })
        }));

        var service = new TechnicalConnectionConsoleApplicationService(db, new TestSecretProtector(), PartialUpdateSqlFixture.Audit(db));
        var result = await service.CreateAsync(document.RootElement.Clone());
        Assert.Equal(SATAxis.Application.Operations.UseCaseHttpStatus.Ok, result.Status);

        var technicalConnection = await db.TechnicalConnections.AsNoTracking().SingleAsync();
        Assert.DoesNotContain(password, technicalConnection.ConfigurationJson, StringComparison.Ordinal);
        Assert.DoesNotContain(connectionString, technicalConnection.ConfigurationJson, StringComparison.Ordinal);
        Assert.DoesNotContain("password", technicalConnection.ConfigurationJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("connectionString", technicalConnection.ConfigurationJson, StringComparison.OrdinalIgnoreCase);

        var secrets = await db.TechnicalConnectionParameters.AsNoTracking().Where(x => x.IsSensitive).ToListAsync();
        Assert.NotEmpty(secrets);
        Assert.All(secrets, row => Assert.StartsWith("protected:", row.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(secrets, row => row.Value.Contains(password, StringComparison.Ordinal));
        Assert.DoesNotContain(secrets, row => row.Value.Contains("SqlSecret", StringComparison.Ordinal));

        var responseJson = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain(password, responseJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SqlSecret", responseJson, StringComparison.Ordinal);
        Assert.Contains("secretState", responseJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("password", responseJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("connectionString", responseJson, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("BindPASSWORD")]
    [InlineData("clientSecret")]
    [InlineData("accessToken")]
    [InlineData("apiKey")]
    [InlineData("sqlConnectionString")]
    [InlineData("dsn")]
    [InlineData("pwd")]
    [InlineData("privateKey")]
    public async Task TechnicalConnectionListDoesNotExposeInlineSecretsOrMutateStoredConfiguration(string key)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var platform = new TechnicalPlatform { Code = "PRUEBA", Name = "Plataforma de prueba" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        const string secret = "secreto-ficticio-exclusivo-de-esta-prueba";
        var configuration = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            [key] = secret,
            ["host"] = "directorio.example.invalid",
            ["nested"] = new[] { new { password = secret, port = 636 } },
            ["embedded"] = JsonSerializer.Serialize(new { token = secret, enabled = true }),
            ["customCredential"] = secret
        });
        var connection = new TechnicalConnection { TechnicalPlatformId = platform.Id, Code = "PRUEBA", ConfigurationJson = configuration };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        db.TechnicalConnectionParameters.Add(new TechnicalConnectionParameter
        {
            TechnicalConnectionId = connection.Id, Key = "customCredential", IsSensitive = true, Value = "protected:prueba"
        });
        await db.SaveChangesAsync();
        var service = new TechnicalConnectionConsoleApplicationService(db, new TestSecretProtector(), PartialUpdateSqlFixture.Audit(db));

        var response = JsonSerializer.Serialize(await service.GetOperationalListAsync(1, 10));

        Assert.DoesNotContain(secret, response, StringComparison.Ordinal);
        Assert.Contains("directorio.example.invalid", response, StringComparison.Ordinal);
        Assert.Contains("secretState", response, StringComparison.Ordinal);
        Assert.Contains("636", response, StringComparison.Ordinal);
        Assert.Equal(configuration, connection.ConfigurationJson);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalConnectionCredentialsRejectPlaceholdersAndPreserveTheStoredSecret()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PRUEBA", Name = "Plataforma de prueba" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        const string secret = "credencial-ficticia-conservada";
        var connection = new TechnicalConnection
        {
            TechnicalPlatformId = platform.Id, Code = "PRUEBA", Name = "Conexión de prueba",
            ConfigurationJson = JsonSerializer.Serialize(new { password = secret, host = "example.invalid" })
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var protector = new TestSecretProtector();
        var service = new TechnicalConnectionConsoleApplicationService(db, protector, PartialUpdateSqlFixture.Audit(db));

        await service.ProtectStoredConfigurationAsync(connection, default);
        foreach (var placeholder in new[] { "", "[CONFIGURED]", "[REDACTED]", "********" })
        {
            var result = await service.ReplaceCredentialsAsync(connection.PublicId,
                new ReplaceTechnicalConnectionCredentialsRequest { RowVersion = connection.RowVersion, Values = new() { ["password"] = placeholder } });
            Assert.Equal(UseCaseHttpStatus.BadRequest, result.Status);
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(result.Value), StringComparison.Ordinal);
        }
        db.ChangeTracker.Clear();
        var stored = await db.TechnicalConnectionParameters.SingleAsync();
        Assert.True(stored.IsSensitive);
        Assert.Equal(secret, protector.Unprotect(stored.Value));
        Assert.DoesNotContain(secret, connection.ConfigurationJson, StringComparison.Ordinal);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalConnectionConsoleBlocksTypeAndPlatformChangesWhenTheConnectionIsReferenced()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var originalPlatform = new TechnicalPlatform { Code = "PLT-ORIGINAL", Name = "Plataforma original", Status = "Active" };
        var requestedPlatform = new TechnicalPlatform { Code = "PLT-REQUESTED", Name = "Plataforma solicitada", Status = "Active" };
        db.TechnicalPlatforms.AddRange(originalPlatform, requestedPlatform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-IMMUTABLE",
            Name = "Conexión técnica referenciada",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = originalPlatform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        db.Connectors.Add(new Connector
        {
            Code = "CON-IMMUTABLE",
            Name = "Conector referenciador",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        });
        await db.SaveChangesAsync();
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            rowVersion = technicalConnection.RowVersion,
            changes = new { type = TechnicalConnectionTypes.ActiveDirectoryLdap, technicalPlatformId = requestedPlatform.PublicId }
        }));
        var service = new TechnicalConnectionConsoleApplicationService(db, new TestSecretProtector(), PartialUpdateSqlFixture.Audit(db));

        var result = await service.PatchAsync(technicalConnection.PublicId, payload.RootElement.Clone());

        Assert.Equal(SATAxis.Application.Operations.UseCaseHttpStatus.Conflict, result.Status);
        db.ChangeTracker.Clear();
        var persisted = await db.TechnicalConnections.SingleAsync();
        Assert.Equal(TechnicalConnectionTypes.SqlServer, persisted.Type);
        Assert.Equal(originalPlatform.Id, persisted.TechnicalPlatformId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorConsoleRejectsATechnicalConnectionWithPendingDeletionOnCreateAndUpdate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PLT-PENDING", Name = "Plataforma pendiente", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-PENDING",
            Name = "Conexión pendiente de eliminación",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Inactive"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = "technical-catalog-lifecycle",
            JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle,
            OperationType = ExecutionOperationTypes.Delete,
            Status = ExecutionQueueStatuses.Paused,
            EntityType = ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            EntityId = technicalConnection.Id
        });
        await db.SaveChangesAsync();
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            code = "CON-PENDING",
            name = "Conector rechazado",
            technicalConnectionId = technicalConnection.PublicId
        }));
        var service = new ConnectorConsoleApplicationService(db, new NullExternalSqlReadService(), new TestSecretProtector(), PartialUpdateSqlFixture.Audit(db));

        var result = await service.CreateAsync(payload.RootElement.Clone());

        Assert.Equal(SATAxis.Application.Operations.UseCaseHttpStatus.BadRequest, result.Status);
        Assert.Empty(await db.Connectors.ToListAsync());

        var availableConnection = new TechnicalConnection
        {
            Code = "TECH-AVAILABLE",
            Name = "Conexión disponible",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(availableConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CON-AVAILABLE",
            Name = "Conector existente",
            TechnicalConnectionId = availableConnection.Id,
            Status = "Active"
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();

        var updateResult = await service.PatchAsync(connector.PublicId, JsonSerializer.SerializeToElement(new
        { rowVersion = connector.RowVersion, changes = new { technicalConnectionId = technicalConnection.PublicId } }));

        Assert.Equal(SATAxis.Application.Operations.UseCaseHttpStatus.BadRequest, updateResult.Status);
        Assert.Equal(availableConnection.Id, (await db.Connectors.SingleAsync()).TechnicalConnectionId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorConsoleCreateLoadsTechnicalConnectionBeforeBuildingResponse()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new ActionGovernancePolicy { Code = "TEST-CONNECTOR-CREATE-DIRECT", Name = "Alta inmediata para validar respuesta",
            EntityType = nameof(Connector), OperationType = ExecutionOperationTypes.Create,
            Status = GovernancePolicyStatuses.Active, ExecutionMode = ActionExecutionModes.Immediate });
        var platform = new TechnicalPlatform
        {
            Code = "PLT-CREATE",
            Name = "Plataforma de alta",
            Status = "Active"
        };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CREATE",
            Name = "Conexión para alta",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var technicalConnectionPublicId = technicalConnection.PublicId;
        db.ChangeTracker.Clear();
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            code = "CON-CREATE",
            name = "Conector creado",
            technicalConnectionId = technicalConnectionPublicId,
            operationalConfigurationJson = "{\"accountNamePolicyMode\":\"Disabled\"}",
            status = "Active"
        }));
        var service = new ConnectorConsoleApplicationService(db, new NullExternalSqlReadService(), new TestSecretProtector(), PartialUpdateSqlFixture.Audit(db));

        var result = await service.CreateAsync(payload.RootElement.Clone());

        Assert.Equal(SATAxis.Application.Operations.UseCaseHttpStatus.Ok, result.Status);
        var persisted = await db.Connectors.SingleAsync();
        Assert.Equal("CON-CREATE", persisted.Code);
        Assert.Equal(technicalConnectionPublicId, result.Value?.GetType().GetProperty("technicalConnectionId")?.GetValue(result.Value));
    }

    [Fact]
    public async Task AuditWriter_RedactsSecretsAndEmbeddedConfiguration()
    {
        var databaseName = "audit-security-" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        await using var db = new SataxisDbContext(options, new TestCurrentSysUserService());
        await db.Database.EnsureCreatedAsync();
        var writer = new AuditWriter(db, new TestCurrentSysUserService(), NullLogger<AuditWriter>.Instance);

        const string password = "NeverPersistThisPassword";
        const string token = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.signature123";
        const string connection = "Server=sql;Database=SATAxis;SysUser Id=runtime;Password=NeverPersistThisSqlPassword;";
        var embedded = "{\"host\":\"ldap.local\",\"bindPassword\":\"NeverPersistBindPassword\",\"port\":636}";

        await writer.WriteAsync(
            "Update",
            "SecurityConfiguration",
            Guid.NewGuid(),
            newValues: new
            {
                Password = password,
                AccessToken = token,
                ConnectionString = connection,
                ConfigurationJson = embedded,
                SafeValue = "visible"
            });

        var log = await db.AuditLogs.AsNoTracking().SingleAsync();
        Assert.DoesNotContain(password, log.NewValuesJson, StringComparison.Ordinal);
        Assert.DoesNotContain(token, log.NewValuesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("NeverPersistThisSqlPassword", log.NewValuesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("NeverPersistBindPassword", log.NewValuesJson, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", log.NewValuesJson, StringComparison.Ordinal);
        Assert.Contains("visible", log.NewValuesJson, StringComparison.Ordinal);

        await db.Database.EnsureDeletedAsync();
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


    private sealed class TestSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value)
        {
            return value?.StartsWith("protected:", StringComparison.Ordinal) == true;
        }
        public string Protect(string? plainText)
        {
            return string.IsNullOrEmpty(plainText) || IsProtected(plainText) ? plainText ?? string.Empty : "protected:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plainText));
        }
        public string Unprotect(string? protectedOrPlainText)
        {
            if (!IsProtected(protectedOrPlainText)) return protectedOrPlainText ?? string.Empty;
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedOrPlainText!["protected:".Length..]));
        }
    }

    private sealed class NullExternalSqlReadService : IExternalSqlReadService
    {
        public Task<ExternalSqlPreviewResult> PreviewAsync(
            IReadOnlyDictionary<string, object?> configuration,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(new ExternalSqlPreviewResult(Array.Empty<IReadOnlyDictionary<string, object?>>(), string.Empty, string.Empty, Array.Empty<string>()));
        }

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(
            string configurationJson,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<ExternalSqlAccessObservation>>(Array.Empty<ExternalSqlAccessObservation>());
        }

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
            string configurationJson,
            IReadOnlyCollection<string> externalAccountIds,
            CancellationToken cancellationToken = default
        )
        {
            return ReadAccessesAsync(configurationJson, cancellationToken);
        }

    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.Parse("7d2f7bd8-7a71-4ca9-a79f-33e3279226db");
        public long? SysUserId => 321;
        public string Username => "sataxis-security-test";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "SATAxisSecurityTest";
        public string CorrelationId => "sataxis-security-test";
        public string RequestPath => "/api/securitytest";
        public string HttpMethod => "POST";
    }
}
