using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Demo;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.TestData.Sets.Shared;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

/// <summary>
/// Administra exclusivamente un escenario de referencia optativo para validar el producto.
/// Una instalación o actualización productiva nunca invoca LoadAsync automáticamente.
/// </summary>
public sealed partial class DemoTestDataSet : ITestDataSet
{
    public TestDataSetDefinition Definition => DemoTestDataSetDefinition.Value;

    private const string ManifestParameter = "TestData.Demo.Manifest";
    private const string LoadedParameter = "TestData.Demo.Loaded";
    private const string ActiveParameter = "TestData.Demo.Active";
    private const string ScenarioRevisionParameter = "TestData.Demo.ScenarioRevision";
    private const string LoadedAtParameter = "TestData.Demo.LoadedAt";
    private const string TestDataPrefix = TestDataScenarioPolicy.Prefix;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAgileGovernanceStore _agile;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IConfigurationSecretProtector _configurationSecrets;
    private readonly IConfiguration _configuration;
    private readonly DbContextOptions<SataxisDbContext>? _failureContextOptions;

    public DemoTestDataSet(
        SataxisDbContext db,
        IAuditWriter audit,
        IAgileGovernanceStore agile,
        IPasswordHasher passwordHasher,
        IConfigurationSecretProtector configurationSecrets,
        IConfiguration configuration,
        DbContextOptions<SataxisDbContext>? failureContextOptions = null
    )
    {
        _db = db;
        _audit = audit;
        _agile = agile;
        _passwordHasher = passwordHasher;
        _configurationSecrets = configurationSecrets;
        _configuration = configuration;
        _failureContextOptions = failureContextOptions;
    }

    public async Task<DemoDataStatusDto> GetStatusAsync(
        CancellationToken cancellationToken = default
    )
    {
        var parameters = await _db.SystemParameters.AsNoTracking()
            .Where(x => x.Key == ManifestParameter
                        || x.Key == LoadedParameter
                        || x.Key == ActiveParameter
                        || x.Key == ScenarioRevisionParameter
                        || x.Key == LoadedAtParameter)
            .ToListAsync(cancellationToken);
        var map = parameters
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt).First().Value ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);

        var manifest = ParseManifest(map.GetValueOrDefault(ManifestParameter));
        var isLoaded = ReadBool(map, LoadedParameter, false) && manifest.TotalRecords > 0;
        var isActive = isLoaded && ReadBool(map, ActiveParameter, false);
        var loadedAt = map.TryGetValue(LoadedAtParameter, out var rawDate)
                       && DateTimeOffset.TryParse(rawDate, out var parsedDate)
            ? parsedDate
            : (DateTimeOffset?)null;
        var scenarioRevision = int.TryParse(map.GetValueOrDefault(ScenarioRevisionParameter), out var storedRevision) && storedRevision > 0
            ? storedRevision
            : TestDataScenarioPolicy.ScenarioRevision;

        var status = BuildStatus(manifest, isLoaded, isActive, scenarioRevision, isLoaded ? loadedAt : null);
        return status with { HasManagedRecords = manifest.TotalRecords > 0, SetIdentifier = Definition.Identifier, SetName = Definition.Name };
    }

    public Task<DemoDataStatusDto> LoadAsync(
        string? comment,
        CancellationToken cancellationToken = default
    )
    {
        return LoadAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken);
    }

    public async Task<DemoDataStatusDto> LoadAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default
    )
    {
        using var notificationSuppression = new SATAxis.Infrastructure.Persistence.NotificationPublicationScope();
        ArgumentNullException.ThrowIfNull(progress);
        await progress.ReportAsync(new TestDataProgressUpdate(2, 2, 100, "Verificando esquema y permisos runtime"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        await ValidateTestDataRuntimePreflightAsync(cancellationToken);
        var currentStatus = await GetStatusAsync(cancellationToken);
        if (currentStatus.IsLoaded
            && currentStatus.ScenarioRevision == TestDataScenarioPolicy.ScenarioRevision
            && TestDataScenarioPolicy.IsComplete(
                currentStatus.People,
                currentStatus.TechnicalPlatforms,
                currentStatus.BusinessApplications,
                currentStatus.Campaigns))
        {
            await RestoreCampaignAuthorizationCredentialsAsync(cancellationToken);
            return currentStatus.IsActive
                ? currentStatus
                : await ActivateAsync(comment, progress, cancellationToken);
        }

        // Un conjunto de prueba de una versión anterior nunca se mezcla con el
        // escenario vigente. Se retira de manera lógica y se genera nuevamente
        // con una identidad estable independiente del release.
        var previousManifest = await LoadManifestAsync(cancellationToken);
        if (previousManifest.TotalRecords > 0)
        {
            await PreserveTestTechnicalConnectionsAsync(previousManifest, cancellationToken);
            await progress.ReportAsync(new TestDataProgressUpdate(6, 6, 100, "Retirando de forma segura el escenario anterior"), cancellationToken);
            await progress.CheckpointAsync(cancellationToken);

            // No se mantiene una transacción SQL única durante toda la limpieza.
            // Cada bloque es idempotente y el manifiesto existente permite reanudar
            // con seguridad si el proceso se interrumpe.
            await RetireCertificationChildrenAsync(previousManifest, cancellationToken);
            await CollectRuntimeDiscoveryDependenciesAsync(previousManifest, cancellationToken);
            await CollectRuntimeAccountDependenciesAsync(previousManifest, cancellationToken);
            await CollectRuntimeOrganizationDependenciesAsync(previousManifest, cancellationToken);
            // Retiro lógico primero para cerrar asignaciones activas de forma auditable;
            // purga física después para liberar todas las FKs antes de borrar el manifiesto.
            await RetireAgileTestDataAsync(cancellationToken);
            await DeleteAsync<AgileTribeBusinessProcess>(previousManifest, cancellationToken);
            await PurgeAgileTestDataAsync(cancellationToken);
            await PurgeTestDataAsync(previousManifest, cancellationToken);
        }

        var manifest = new TestDataManifest();
        var loadedAt = DateTimeOffset.UtcNow;
        await PersistManifestCheckpointAsync(manifest, "Loading", loadedAt, cancellationToken);
        await progress.ReportAsync(new TestDataProgressUpdate(10, 10, 100, "Iniciando el escenario empresarial de referencia"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);

        try
        {
            // La carga empresarial se realiza por etapas cortas y confirmadas. Esto
            // evita una transacción de varios minutos que pueda bloquear el heartbeat
            // del Worker. El manifiesto se persiste incrementalmente y actúa como
            // compensación idempotente ante cualquier interrupción.
            await SeedEnterpriseScenarioAsync(manifest, loadedAt, progress, cancellationToken);
            await SeedSatControlStageAsync(manifest, cancellationToken);
            await SeedSoftwareSecurityAsync(manifest, cancellationToken);
            await SeedSapRolesAsync(manifest, cancellationToken);
            await SeedImportedLocalTechnicalCatalogAsync(manifest, cancellationToken);
            await PersistManifestCheckpointAsync(manifest, "CoreReady", loadedAt, cancellationToken);

            await progress.ReportAsync(new TestDataProgressUpdate(84, 84, 100, "Generando Tribes, Squads y organización ágil"), cancellationToken);
            await progress.CheckpointAsync(cancellationToken);
            await SeedAgileTechnicalCatalogAsync(manifest, cancellationToken);
            await SeedEnterpriseAgileScenarioAsync(cancellationToken);
            await SeedBusinessProcessTestDataAsync(manifest, cancellationToken);
            await SeedSoftwareSecurityAccountsAsync(manifest, cancellationToken);
            await SeedExpectedAccountRecipientsAsync(manifest, loadedAt, progress, cancellationToken);
            await SeedBranchTechnicalCatalogAsync(manifest, cancellationToken);
            // Las selecciones iniciales permanecen manuales. Los destinos incorporados
            // se resuelven desde el modelo actualizado y su única Cuenta candidata.
            await SeedExpectedAccountRecipientsAsync(manifest, loadedAt, progress, cancellationToken,
                ApplicationConnectorAccountRecipientSelectionSources.AutomaticUniqueCandidate);
            await SeedManualPermissionRecipientReferenceAsync(manifest, cancellationToken);
            await RemoveUnusedCashierAccountsAsync(manifest, loadedAt, cancellationToken);
            await PersistManifestCheckpointAsync(manifest, "AgileReady", loadedAt, cancellationToken);

            await progress.ReportAsync(new TestDataProgressUpdate(92, 92, 100, "Verificando el escenario sin campañas ni ejecuciones precargadas"), cancellationToken);
            await progress.CheckpointAsync(cancellationToken);
            await PersistManifestCheckpointAsync(manifest, "ScenarioReady", loadedAt, cancellationToken);

            await progress.ReportAsync(new TestDataProgressUpdate(97, 97, 100, "Registrando auditoría y verificando el manifiesto"), cancellationToken);
            await WriteAuditAsync("TestDataLoaded", manifest, cancellationToken);
            await progress.CheckpointAsync(cancellationToken);

            // El conjunto solo se declara cargado/visible cuando todas las etapas
            // funcionales y de control terminaron correctamente.
            await UpsertParameterAsync(ManifestParameter, JsonSerializer.Serialize(manifest), "LongText", "TestData", "Manifiesto interno del conjunto empresarial de datos de prueba.", false, cancellationToken);
            await UpsertParameterAsync(LoadedParameter, "true", "Boolean", "TestData", "Indica que existe un conjunto de datos de prueba administrado por SATAxis.", false, cancellationToken);
            await UpsertParameterAsync(ActiveParameter, "true", "Boolean", "TestData", "Indica que el conjunto de datos de prueba está visible.", false, cancellationToken);
            await UpsertParameterAsync(ScenarioRevisionParameter, TestDataScenarioPolicy.ScenarioRevision.ToString(), "Number", "TestData", "Revisión del escenario empresarial de datos de prueba.", false, cancellationToken);
            await UpsertParameterAsync(LoadedAtParameter, loadedAt.ToString("O"), "String", "TestData", "Fecha de carga del conjunto de datos de prueba.", false, cancellationToken);
            await UpsertParameterAsync("BusinessSeedMode", "TestDataLoaded", "String", "Seed", "La base contiene el escenario de referencia cargado explícitamente desde Configuración.", false, cancellationToken);
            await UpsertParameterAsync("TestData.Demo.LoadState", "Completed", "String", "TestData", "Estado interno de la carga controlada de datos de prueba.", false, cancellationToken);

            return BuildStatus(manifest, true, true, TestDataScenarioPolicy.ScenarioRevision, loadedAt);
        }
        catch
        {
            try
            {
                await PersistFailedLoadCheckpointAsync(CancellationToken.None);
            }
            catch
            {
                _db.ChangeTracker.Clear();
            }
            throw;
        }
    }

    public Task<DemoDataStatusDto> ActivateAsync(
        string? comment,
        CancellationToken cancellationToken = default
    )
    {
        return ActivateAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken);
    }

    public async Task<DemoDataStatusDto> ActivateAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(progress);
        await progress.ReportAsync(new TestDataProgressUpdate(10, 10, 100, "Validando el escenario de referencia"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var manifest = await LoadManifestAsync(cancellationToken);
        if (manifest.TotalRecords == 0)
        {
            return await LoadAsync(comment, progress, cancellationToken);
        }

        await progress.ReportAsync(new TestDataProgressUpdate(35, 35, 100, "Activando el escenario conservado"), cancellationToken);
        await progress.ReportAsync(new TestDataProgressUpdate(75, 75, 100, "Activando organización ágil"), cancellationToken);
        await SeedAgileTestDataFromDatabaseAsync(cancellationToken);
        await UpsertParameterAsync(LoadedParameter, "true", "Boolean", "TestData", "Indica si existe un conjunto de prueba administrado.", false, cancellationToken);
        await UpsertParameterAsync(ActiveParameter, "true", "Boolean", "TestData", "Indica si el conjunto de prueba está activo.", true, cancellationToken);
        await UpsertParameterAsync(ScenarioRevisionParameter, TestDataScenarioPolicy.ScenarioRevision.ToString(), "Number", "TestData", "Revisión del escenario de datos de prueba.", false, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await WriteAuditAsync("TestDataActivated", manifest, cancellationToken);
        return await GetStatusAsync(cancellationToken);
    }

    public Task<DemoDataStatusDto> DeactivateAsync(
        string? comment,
        CancellationToken cancellationToken = default
    )
    {
        return DeactivateAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken);
    }

    public async Task<DemoDataStatusDto> DeactivateAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(progress);
        await progress.ReportAsync(new TestDataProgressUpdate(15, 15, 100, "Validando el escenario de referencia"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var manifest = await LoadManifestAsync(cancellationToken);
        if (manifest.TotalRecords == 0)
        {
            return await GetStatusAsync(cancellationToken);
        }
        await progress.ReportAsync(new TestDataProgressUpdate(40, 40, 100, "Desactivando el escenario sin eliminar sus registros"), cancellationToken);
        await progress.ReportAsync(new TestDataProgressUpdate(80, 80, 100, "Desactivando relaciones ágiles del escenario"), cancellationToken);
        await RetireAgileTestDataAsync(cancellationToken);
        await UpsertParameterAsync(LoadedParameter, "true", "Boolean", "TestData", "Indica si existe un conjunto de prueba administrado.", false, cancellationToken);
        await UpsertParameterAsync(ActiveParameter, "false", "Boolean", "TestData", "Indica si el conjunto de prueba está activo.", true, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await WriteAuditAsync("TestDataDeactivated", manifest, cancellationToken);
        return await GetStatusAsync(cancellationToken);
    }

    public Task<DemoDataStatusDto> RemoveAsync(
        string? comment,
        CancellationToken cancellationToken = default
    )
    {
        return RemoveAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken);
    }

    public async Task<DemoDataStatusDto> RemoveAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(progress);
        await progress.ReportAsync(new TestDataProgressUpdate(10, 10, 100, "Leyendo el manifiesto del escenario de referencia"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var manifest = await LoadManifestAsync(cancellationToken);
        async Task RemoveManagedScenarioAsync(CancellationToken ct)
        {
            if (manifest.TotalRecords > 0)
            {
                await SATAxis.Infrastructure.Services.ExternalDirectoryConfiguration.EnsureConnectionsCanBeRemovedAsync(_db, manifest.Get<TechnicalConnection>().ToArray(), ct);
                await PreserveTestTechnicalConnectionsAsync(manifest, ct);
                await progress.ReportAsync(new TestDataProgressUpdate(30, 30, 100, "Retirando evidencias, campañas y dependencias"), ct);
                await progress.CheckpointAsync(ct);
                await RetireCertificationChildrenAsync(manifest, ct);
                await CollectRuntimeDiscoveryDependenciesAsync(manifest, ct);
                await CollectRuntimeScheduledJobDependenciesAsync(manifest, ct);
                await CollectRuntimeAccountDependenciesAsync(manifest, ct);
                await CollectRuntimeOrganizationDependenciesAsync(manifest, ct);
                await progress.ReportAsync(new TestDataProgressUpdate(48, 48, 100, "Retirando relaciones Agile que referencian identidades, plataformas técnicas y aplicaciones"), ct);
                await RetireAgileTestDataAsync(ct);
                await DeleteAsync<AgileTribeBusinessProcess>(manifest, ct);
                await PurgeAgileTestDataAsync(ct);
                await progress.ReportAsync(new TestDataProgressUpdate(60, 60, 100, "Eliminando exclusivamente registros declarados en el manifiesto"), ct);
                await PurgeTestDataAsync(manifest, ct);
            }

            await UpsertParameterAsync(ManifestParameter, string.Empty, "LongText", "TestData", "Manifiesto interno del conjunto de datos de prueba.", false, ct);
            await UpsertParameterAsync(LoadedParameter, "false", "Boolean", "TestData", "Indica si existe un conjunto de prueba administrado.", false, ct);
            await UpsertParameterAsync(ActiveParameter, "false", "Boolean", "TestData", "Indica si el conjunto de prueba está activo.", true, ct);
            await UpsertParameterAsync(ScenarioRevisionParameter, TestDataScenarioPolicy.ScenarioRevision.ToString(), "Number", "TestData", "Revisión del escenario de datos de prueba.", false, ct);
            await UpsertParameterAsync(LoadedAtParameter, string.Empty, "String", "TestData", "Fecha de carga del conjunto de datos de prueba.", false, ct);
            await UpsertParameterAsync("BusinessSeedMode", "ProductionEmpty", "String", "Seed", "La base no contiene información del escenario de referencia.", false, ct);
            await _db.SaveChangesAsync(ct);
        }

        if (_db.Database.IsRelational())
        {
            await SataxisEfTransaction.ExecuteAsync(_db, RemoveManagedScenarioAsync, cancellationToken);
        }
        else
        {
            await RemoveManagedScenarioAsync(cancellationToken);
        }

        await progress.ReportAsync(new TestDataProgressUpdate(88, 88, 100, "Confirmando retiro de la organización ágil"), cancellationToken);
        await progress.ReportAsync(new TestDataProgressUpdate(97, 97, 100, "Registrando la eliminación segura"), cancellationToken);
        await WriteAuditAsync("TestDataRemoved", manifest, cancellationToken);
        return BuildStatus(new TestDataManifest(), false, false, TestDataScenarioPolicy.ScenarioRevision, null);
    }

    private async Task ValidateTestDataRuntimePreflightAsync(
        CancellationToken cancellationToken
    )
    {
        var defaultCompanyExists = await _db.Companies.IgnoreQueryFilters()
            .AnyAsync(x => x.PublicId == DefaultCompanyDefinition.PublicId && !x.IsDeleted, cancellationToken);
        if (!defaultCompanyExists)
        {
            throw new InvalidOperationException(
                "No existe la Empresa predeterminada de la instalación. Los datos de prueba no pueden crearla ni reemplazarla.");
        }

        // Las pruebas de dominio usan el proveedor InMemory, donde no existe un
        // motor SQL ni permisos de esquema que validar. En producción SATAxis usa
        // SQL Server y el preflight se ejecuta completo antes de escribir datos.
        if (!_db.Database.IsRelational())
        {
            return;
        }

        // El escenario nunca debe intentar crear o alterar objetos con la identidad
        // runtime. Esa responsabilidad pertenece al DB Installer de SATAxis.
        await _agile.EnsureSchemaAsync(cancellationToken);

        const string sql = @"
SELECT
    HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'CONNECT') AS CanConnect,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'SELECT') AS CanSelect,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'INSERT') AS CanInsert,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'UPDATE') AS CanUpdate,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'DELETE') AS CanDelete,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'EXECUTE') AS CanExecute;";

        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new SataxisExecutionException(
                    "SQL_RUNTIME_PERMISSION_CHECK_FAILED",
                    "SQL Server no devolvió el diagnóstico de permisos runtime.",
                    retryable: false,
                    userAction: "Ejecute el administrador de cuentas de proceso y valide la conexión runtime.");
            }

            var missing = new List<string>();
            for (var index = 0; index < reader.FieldCount; index++)
            {
                if (reader.IsDBNull(index) || Convert.ToInt32(reader.GetValue(index)) != 1)
                {
                    missing.Add(reader.GetName(index));
                }
            }

            if (missing.Count > 0)
            {
                throw new SataxisExecutionException(
                    "SQL_RUNTIME_DML_PERMISSION_MISSING",
                    $"La identidad runtime no tiene todos los permisos operativos requeridos: {string.Join(", ", missing)}.",
                    retryable: false,
                    userAction: "Ejecute Manage-SATAxisRuntime.ps1 como administrador. El usuario runtime requiere SELECT, INSERT, UPDATE, DELETE y EXECUTE sobre el esquema sataxis; no requiere CREATE TABLE.");
            }
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task PersistManifestCheckpointAsync(
        TestDataManifest manifest,
        string state,
        DateTimeOffset loadedAt,
        CancellationToken cancellationToken
    )
    {
        await UpsertParameterAsync(
            ManifestParameter,
            JsonSerializer.Serialize(manifest),
            "LongText",
            "TestData",
            "Manifiesto incremental del conjunto empresarial de datos de prueba.",
            false,
            cancellationToken);
        await UpsertParameterAsync(LoadedParameter, "false", "Boolean", "TestData", "La carga todavía no finalizó.", false, cancellationToken);
        await UpsertParameterAsync(ActiveParameter, "false", "Boolean", "TestData", "Los datos no se consideran activos hasta completar todas las etapas.", false, cancellationToken);
        await UpsertParameterAsync(ScenarioRevisionParameter, TestDataScenarioPolicy.ScenarioRevision.ToString(), "Number", "TestData", "Revisión del escenario empresarial de datos de prueba.", false, cancellationToken);
        await UpsertParameterAsync(LoadedAtParameter, loadedAt.ToString("O"), "String", "TestData", "Fecha de inicio de la carga del conjunto de prueba.", false, cancellationToken);
        await UpsertParameterAsync("TestData.Demo.LoadState", state, "String", "TestData", "Estado interno de la carga controlada de datos de prueba.", false, cancellationToken);
    }

    private async Task PersistFailedLoadCheckpointAsync(CancellationToken cancellationToken)
    {
        // El manifiesto del último checkpoint confirmado es la autoridad. El objeto
        // en memoria puede contener identificadores de una transacción revertida.
        var options = _failureContextOptions;
        if (options is null && _db.Database.IsSqlServer())
        {
            options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(_db.Database.GetConnectionString()).Options;
        }
        await using var separateContext = options is null ? null : new SataxisDbContext(options);
        var db = separateContext ?? _db;
        if (separateContext is null) db.ChangeTracker.Clear();

        async Task Persist(CancellationToken ct)
        {
            foreach (var (key, value) in new[]
            {
                (LoadedParameter, "false"),
                (ActiveParameter, "false"),
                ("TestData.Demo.LoadState", "Failed")
            })
            {
                var row = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == key, ct);
                if (row is null)
                {
                    row = new SystemParameter { Key = key, ValueType = "String", Group = "TestData",
                        Description = "Estado de la carga controlada de datos de prueba." };
                    db.SystemParameters.Add(row);
                }
                row.Value = value;
                row.UpdatedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync(ct);
        }

        if (db.Database.IsRelational())
            await SataxisEfTransaction.ExecuteAsync(db, Persist, cancellationToken);
        else
            await Persist(cancellationToken);
    }

    private async Task SeedAgileTechnicalCatalogAsync(TestDataManifest manifest, CancellationToken ct)
    {
        var app = await _db.BusinessApplications.SingleAsync(x => x.Code == AgileTestDataCatalog.ApplicationCode, ct);
        var connector = await _db.Connectors.SingleAsync(x => x.Code == AgileTestDataCatalog.ConnectorCode, ct);
        var suffix = TestDataScenarioPolicy.AccountUsernameSuffix.ToUpperInvariant();
        var resources = AgileTestDataCatalog.CreateResources(connector.TechnicalConnectionId, suffix,
            code => DemoTestDataPublicIds.For<TechnicalAccessResource>(app.Code, code));
        await AddAndTrackAsync(manifest, resources, ct);
        var permissions = AgileTestDataCatalog.CreatePermissions(app.Id, connector.Id, resources,
            code => DemoTestDataPublicIds.For<TechnicalPermission>(app.Code, code));
        await AddAndTrackAsync(manifest, permissions, ct);
        await AddAndTrackAsync(manifest, AgileTestDataCatalog.CreateOperations(permissions), ct);
    }

    private async Task SeedAgileTestDataFromDatabaseAsync(
        CancellationToken cancellationToken
    )
    {
        var people = await _db.Persons
            .Where(x => x.EmployeeNumber.StartsWith(TestDataPrefix))
            .OrderBy(x => x.EmployeeNumber)
            .Take(80)
            .ToListAsync(cancellationToken);
        var positions = await _db.Positions
            .Where(x => x.Code.StartsWith(TestDataPrefix + "POS-"))
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms
            .Where(x => x.Code == "PLAT_WINDOWS_AD")
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);
        var applications = await _db.BusinessApplications
            .Where(x => x.Code.StartsWith(TestDataPrefix + "APP-"))
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);
        var connectors = await _db.Connectors
            .Where(x => x.Code == "AD_NOVA")
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);
        var permissionCodes = AgileTestDataCatalog.Accesses.Select(access => access.PermissionCode).ToArray();
        var permissionIds = await _db.TechnicalPermissions.AsNoTracking()
            .Where(x => permissionCodes.Contains(x.Code))
            .ToDictionaryAsync(x => x.Code, x => x.Id, cancellationToken);
        if (permissionIds.Count != permissionCodes.Length)
            throw new InvalidOperationException("Faltan permisos de Banca Operativa para configurar los roles Agile del escenario.");

        if (people.Count == 0)
        {
            throw new InvalidOperationException("El escenario Agile requiere identidades activas.");
        }
        if (positions.Count == 0)
        {
            throw new InvalidOperationException("El escenario Agile requiere posiciones laborales.");
        }
        if (applications.Count == 0 || technicalPlatforms.Count == 0 || connectors.Count == 0)
        {
            throw new InvalidOperationException("El escenario Agile requiere al menos una aplicación, una Plataforma Técnica y un conector.");
        }

        var applicationIds = applications.Select(x => x.Id).ToArray();
        var applicationPlatformMap = (await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                .Where(x => applicationIds.Contains(x.BusinessApplicationId))
                .OrderBy(x => x.TechnicalPlatformId)
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.BusinessApplicationId)
            .ToDictionary(x => x.Key, x => x.Select(item => item.TechnicalPlatformId).First());
        var models = new List<AppModel>(applications.Count);
        for (var index = 0; index < applications.Count; index++)
        {
            var application = applications[index];
            var technicalPlatform = technicalPlatforms.FirstOrDefault(x => x.Id == applicationPlatformMap.GetValueOrDefault(application.Id))
                ?? technicalPlatforms[index % technicalPlatforms.Count];

            var connector = connectors.FirstOrDefault(x => x.TechnicalConnection.TechnicalPlatformId == technicalPlatform.Id)
                ?? connectors[index % connectors.Count];

            models.Add(new AppModel(
                new AppDefinition(
                    application.Code.Split('-').Last(),
                    application.Name,
                    technicalPlatform.Type,
                    application.Criticality,
                    Array.Empty<string>(),
                    Array.Empty<string>()),
                technicalPlatform,
                application,
                connector,
                [],
                []));
        }

        await SeedAgileTestDataAsync(people, positions, models, permissionIds, cancellationToken);
    }

    private async Task SeedAgileTestDataAsync(
        IReadOnlyList<Person> people,
        IReadOnlyList<Position> positions,
        IReadOnlyList<AppModel> apps,
        IReadOnlyDictionary<string, long> permissionIds,
        CancellationToken cancellationToken
    )
    {
        if (people.Count == 0)
        {
            throw new InvalidOperationException("El escenario Agile no puede generarse sin identidades.");
        }
        if (positions.Count == 0)
        {
            throw new InvalidOperationException("El escenario Agile no puede generarse sin posiciones laborales.");
        }
        if (apps.Count == 0)
        {
            throw new InvalidOperationException("El escenario Agile no puede generarse sin aplicaciones.");
        }

        Person PersonAt(
            int index
        )
        {
            return people[index % people.Count];
        }
        AppModel AppAt(
            int index
        )
        {
            return apps[index % apps.Count];
        }

        await _agile.EnsureSchemaAsync(cancellationToken);
        // Las relaciones demo ya están activas. Fechas iniciales pasadas harían
        // que el descubridor de vigencias encolara activaciones al cargarlas.
        var tribeNames = new[] { "Identidad Segura", "Finanzas Digitales", "Operaciones Confiables", "Experiencia de Clientes" };

        for (var index = 0; index < tribeNames.Length; index++)
        {
            var app = AppAt(index);
            var tribeCode = $"{TestDataPrefix}TRIBE-{index + 1:00}";
            await _agile.ExecuteAsync(AgileCommand.UpsertTribe, Params(
                ("@publicId", DemoTestDataPublicIds.For<AgileTribe>(tribeCode)),
                ("@code", tribeCode), ("@name", tribeNames[index]), ("@description", "Tribe de la organización ágil."),
                ("@owner", PersonAt(index).FullName), ("@sponsor", "Dirección de Tecnología"),
                ("@ownerPersonId", PersonAt(index).Id),
                ("@systems", app.TechnicalPlatform.Code), ("@risk", app.Definition.Criticality), ("@status", "Activo"),
                ("@startDate", null), ("@endDate", "")), cancellationToken);

            for (var squad = 1; squad <= 2; squad++)
            {
                var squadCode = $"{TestDataPrefix}SQUAD-{index + 1:00}-{squad:00}";
                await _agile.ExecuteAsync(AgileCommand.UpsertSquad, Params(
                    ("@publicId", DemoTestDataPublicIds.For<AgileSquad>(squadCode)),
                    ("@code", squadCode), ("@name", $"{tribeNames[index]} · Squad {squad}"),
                    ("@tribeCode", tribeCode), ("@productOwner", PersonAt(index + squad).FullName), ("@technicalLead", PersonAt(index + squad + 4).FullName),
                    ("@functionalOwner", PersonAt(index + squad + 8).FullName), ("@systems", app.TechnicalPlatform.Code),
                    ("@productOwnerPersonId", PersonAt(index + squad).Id),
                    ("@technicalLeadPersonId", PersonAt(index + squad + 4).Id),
                    ("@functionalOwnerPersonId", PersonAt(index + squad + 8).Id),
                    ("@objective", "Validar accesos esperados y observados de manera transversal."), ("@risk", app.Definition.Criticality),
                    ("@status", "Activo"), ("@startDate", null), ("@endDate", "")), cancellationToken);
            }
        }

        await _agile.ExecuteAsync(AgileCommand.UpsertChapter, Params(
            ("@publicId", DemoTestDataPublicIds.For<AgileChapter>(TestDataPrefix + "CHAPTER-SEC")),
            ("@code", TestDataPrefix + "CHAPTER-SEC"), ("@name", "Capítulo de Seguridad"),
            ("@ownerPersonId", PersonAt(0).Id),
            ("@lead", PersonAt(0).FullName), ("@description", "Prácticas de seguridad e identidad."), ("@status", "Activo")), cancellationToken);
        await _agile.ExecuteAsync(AgileCommand.UpsertChapter, Params(
            ("@publicId", DemoTestDataPublicIds.For<AgileChapter>(TestDataPrefix + "CHAPTER-ENG")),
            ("@code", TestDataPrefix + "CHAPTER-ENG"), ("@name", "Capítulo de Ingeniería"),
            ("@ownerPersonId", PersonAt(1).Id),
            ("@lead", PersonAt(1).FullName), ("@description", "Ingeniería y plataformas."), ("@status", "Activo")), cancellationToken);
        await _agile.ExecuteAsync(AgileCommand.UpsertGuild, Params(
            ("@publicId", DemoTestDataPublicIds.For<AgileGuild>(TestDataPrefix + "GUILD-IAM")),
            ("@code", TestDataPrefix + "GUILD-IAM"), ("@name", "Guild de Identidades"),
            ("@ownerPersonId", PersonAt(2).Id),
            ("@lead", PersonAt(2).FullName), ("@description", "Comunidad transversal de gobierno de identidades."), ("@status", "Activo")), cancellationToken);

        foreach (var role in AgileTestDataCatalog.Roles)
        {
            var agileRoleCode = TestDataPrefix + "AGILE-" + role.Code;
            await _agile.ExecuteAsync(AgileCommand.UpsertRole, Params(
                ("@publicId", DemoTestDataPublicIds.For<AgileRole>(agileRoleCode)),
                ("@code", agileRoleCode), ("@name", role.Name),
                ("@description", "Función reutilizable cuya composición técnica depende de cada estructura."),
                ("@risk", role.Criticality), ("@status", "Activo"),
                ("@validFrom", ""), ("@validTo", "")), cancellationToken);
        }

        foreach (var access in AgileTestDataCatalog.Accesses)
        {
            var structureCode = TestDataPrefix + access.Structure.Code;
            var agileRoleCode = TestDataPrefix + "AGILE-" + access.Role.Code;
            await _agile.ExecuteAsync(AgileCommand.UpsertStructureRoleConfiguration, Params(
                ("@publicId", DemoTestDataPublicIds.For<AgileStructureRoleConfiguration>(
                    access.Structure.Type, structureCode, agileRoleCode)),
                ("@agileRoleCode", agileRoleCode),
                ("@structureType", access.Structure.Type),
                ("@structureCode", structureCode),
                ("@technicalRoleIds", ""),
                ("@technicalPermissionIds", permissionIds[access.PermissionCode].ToString(System.Globalization.CultureInfo.InvariantCulture))),
                cancellationToken);
        }
        // Conservar la población y variante originales; retirar Personas no reasigna Roles Agile.
        var agileIndexByEmployeeNumber = Enumerable.Range(TestDataScenarioPolicy.ReusedDocumentedPersonCount + 1,
                80 - TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .ToDictionary(TestDataScenarioPolicy.EmployeeNumber,
                sequence => sequence - TestDataScenarioPolicy.ReusedDocumentedPersonCount - 1,
                StringComparer.OrdinalIgnoreCase);
        foreach (var person in people.Where(person => agileIndexByEmployeeNumber.ContainsKey(person.EmployeeNumber)))
        {
            var index = agileIndexByEmployeeNumber[person.EmployeeNumber];
            var tribe = index % tribeNames.Length;
            var assignmentVariant = index % 5;
            string structureType;
            string structureCode;
            string agileRoleCode;

            switch (assignmentVariant)
            {
                case 0:
                    structureType = "Squad";
                    structureCode = $"{TestDataPrefix}SQUAD-{tribe + 1:00}-01";
                    agileRoleCode = TestDataPrefix + "AGILE-PRODUCT-OWNER";
                    break;
                case 1:
                    structureType = "Squad";
                    structureCode = $"{TestDataPrefix}SQUAD-{tribe + 1:00}-02";
                    agileRoleCode = TestDataPrefix + "AGILE-TECH-LEAD";
                    break;
                case 2:
                    structureType = "Chapter";
                    structureCode = TestDataPrefix + (index % 2 == 0 ? "CHAPTER-SEC" : "CHAPTER-ENG");
                    agileRoleCode = TestDataPrefix + "AGILE-SECURITY-CHAMPION";
                    break;
                case 3:
                    structureType = "Guild";
                    structureCode = TestDataPrefix + "GUILD-IAM";
                    agileRoleCode = TestDataPrefix + "AGILE-BUSINESS-ANALYST";
                    break;
                default:
                    structureType = "Tribe";
                    structureCode = $"{TestDataPrefix}TRIBE-{tribe + 1:00}";
                    agileRoleCode = TestDataPrefix + "AGILE-BUSINESS-ANALYST";
                    break;
            }

            await _agile.ExecuteAsync(AgileCommand.UpsertAssignment, Params(
                ("@publicId", DemoTestDataPublicIds.For<PersonAgileRoleAssignment>(
                    person.EmployeeNumber, structureType, structureCode, agileRoleCode)),
                ("@employeeNumber", person.EmployeeNumber), ("@personDisplayName", person.FullName),
                ("@structureType", structureType), ("@structureCode", structureCode),
                ("@agileRoleCode", agileRoleCode),
                ("@startDate", ""), ("@endDate", ""),
                ("@status", "Activo")), cancellationToken);
        }

        // La carga demo no genera un catálogo paralelo de acceso esperado.
    }

    private Task RetireAgileTestDataAsync(
        CancellationToken cancellationToken
    )
    {
        return _agile.ExecuteAsync(AgileCommand.RetireTestData, Params(("@prefix", TestDataPrefix)), cancellationToken);
    }

    private Task PurgeAgileTestDataAsync(
        CancellationToken cancellationToken
    )
    {
        return _agile.ExecuteAsync(AgileCommand.PurgeTestData, Params(("@prefix", TestDataPrefix)), cancellationToken);
    }

    private async Task<TestDataManifest> LoadManifestAsync(
        CancellationToken cancellationToken
    )
    {
        var value = await _db.SystemParameters.AsNoTracking()
            .Where(x => x.Key == ManifestParameter)
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return ParseManifest(value);
    }

    private async Task PurgeTestDataAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        // La recuperación de una carga parcial no tiene una transacción general.
        // El bloqueo del Directorio necesita una unidad corta también en ese camino.
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExternalDirectoryConfiguration.EnsureConnectionsCanBeRemovedAsync(_db, manifest.Get<TechnicalConnection>().ToArray(), ct);
        }, cancellationToken);
        // Eliminación física controlada: dependientes primero y exclusivamente IDs del manifiesto.
        await DeleteAsync<PersonOrganizationalMovement>(manifest, cancellationToken);
        await DeleteDiscoveryDependenciesAsync(manifest, cancellationToken);
        await DeleteRemediationOriginsAsync(manifest, cancellationToken);
        await DeleteQueueDependenciesAsync(manifest, cancellationToken);
        await DeleteAsync<ScheduledJobRun>(manifest, cancellationToken);
        await DeleteAsync<ScheduledJob>(manifest, cancellationToken);
        await DeleteAsync<ReportDefinition>(manifest, cancellationToken);
        await DeleteAsync<SoDRule>(manifest, cancellationToken);
        await DeleteAsync<AccessGovernancePolicy>(manifest, cancellationToken);
        await DeleteAsync<ActionGovernancePolicy>(manifest, cancellationToken);
        await DeleteAsync<MatrixTemplate>(manifest, cancellationToken);
        await DeleteAsync<PlatformAccessChangeEvidence>(manifest, cancellationToken);
        await DeleteAsync<AutomatedRemediationRun>(manifest, cancellationToken);
        await DeleteAsync<AccessRemediationApproval>(manifest, cancellationToken);
        await DeleteAsync<ExecutionQueueItemLog>(manifest, cancellationToken);
        await DeleteAsync<ExecutionQueueItem>(manifest, cancellationToken);
        await DeleteAsync<CertificationEvidencePackageItem>(manifest, cancellationToken);
        await DeleteAsync<CertificationEvidencePackage>(manifest, cancellationToken);
        await DeleteAsync<AccessRemediationEvidence>(manifest, cancellationToken);
        await DeleteAsync<AccessPolicyException>(manifest, cancellationToken);
        await DeleteAsync<CertificationCampaignEvent>(manifest, cancellationToken);
        await DeleteAsync<AccessRemediationTask>(manifest, cancellationToken);
        await DeleteAsync<AccessDeviation>(manifest, cancellationToken);
        await DeleteAsync<CertificationItem>(manifest, cancellationToken);
        await DeleteAsync<CertificationCampaignRun>(manifest, cancellationToken);
        await DetachCertificationCampaignSourcesAsync(manifest, cancellationToken);
        await DeleteAsync<CertificationCampaign>(manifest, cancellationToken);
        await DeleteAsync<DetectedTechnicalAccess>(manifest, cancellationToken);
        await DeleteAsync<DetectedAccount>(manifest, cancellationToken);
        await DeleteAsync<DetectedIdentity>(manifest, cancellationToken);
        await DeleteAsync<ConnectorRawSnapshot>(manifest, cancellationToken);
        await DeleteAsync<ConnectorSyncWarning>(manifest, cancellationToken);
        await DeleteAsync<ConnectorSyncError>(manifest, cancellationToken);
        await DeleteAsync<ConnectorRunLog>(manifest, cancellationToken);
        await DeleteAsync<ConnectorRun>(manifest, cancellationToken);
        await DeleteAsync<AccountTechnicalPermissionAssignmentSource>(manifest, cancellationToken);
        await DeleteAsync<AccountTechnicalRoleAssignmentSource>(manifest, cancellationToken);
        await DeleteAsync<AccountTechnicalPermissionAssignment>(manifest, cancellationToken);
        await DeleteAsync<AccountTechnicalRoleAssignment>(manifest, cancellationToken);
        await DeleteAsync<ApplicationConnectorAccountRecipient>(manifest, cancellationToken);
        await DeleteAsync<AccountTechnicalConnection>(manifest, cancellationToken);
        await DeleteAsync<Account>(manifest, cancellationToken);
        await DetachPurgedMatrixVersionsAsync(manifest, cancellationToken);
        await DeleteAsync<SecurityMatrixRow>(manifest, cancellationToken);
        await DeleteAsync<SecurityMatrixVersion>(manifest, cancellationToken);
        await DeleteAsync<SecurityMatrix>(manifest, cancellationToken);
        await DeleteAsync<MatrixGroup>(manifest, cancellationToken);
        await DeleteAsync<LaborRoleTechnicalPermissionRequirement>(manifest, cancellationToken);
        await DeleteAsync<LaborRoleTechnicalRoleRequirement>(manifest, cancellationToken);
        await DeleteAsync<OrganizationUnitPositionLaborRole>(manifest, cancellationToken);
        await DeleteAsync<PositionLaborRole>(manifest, cancellationToken);
        await DeleteAsync<TechnicalRolePermission>(manifest, cancellationToken);
        await DeleteAsync<TechnicalPermissionOperation>(manifest, cancellationToken);
        await DeleteAsync<TechnicalPermission>(manifest, cancellationToken);
        await DeleteAsync<TechnicalRole>(manifest, cancellationToken);
        await DeleteAsync<TechnicalAccessResource>(manifest, cancellationToken);
        await DeleteAsync<BusinessApplicationBusinessProcess>(manifest, cancellationToken);
        await PurgeResidualBusinessApplicationConnectorsAsync(manifest, cancellationToken);
        await DeleteAsync<BusinessApplicationConnector>(manifest, cancellationToken);
        // Volver a validar bajo el mismo bloqueo que protege la eliminación y
        // sus credenciales: la selección pudo cambiar durante los bloques previos.
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExternalDirectoryConfiguration.EnsureConnectionsCanBeRemovedAsync(_db, manifest.Get<TechnicalConnection>().ToArray(), ct);
            await DeleteAsync<ConnectorOperationConfiguration>(manifest, ct);
            await DeleteAsync<TechnicalConnectionParameter>(manifest, ct);
            await DeleteAsync<Connector>(manifest, ct);
            await DeleteAsync<TechnicalConnection>(manifest, ct);
        }, cancellationToken);
        await DeleteAsync<BusinessApplication>(manifest, cancellationToken);
        await DeleteAsync<BusinessProcess>(manifest, cancellationToken);
        await DeleteAsync<TechnicalPlatform>(manifest, cancellationToken);
        await PurgeManagedSysGroupsAsync(manifest, cancellationToken);
        await DeleteAsync<SysUserRole>(manifest, cancellationToken);
        await PurgeManagedSysUsersAsync(manifest, cancellationToken);
        await DeleteAsync<SysRole>(manifest, cancellationToken);
        await DetachRetainedCertificationCampaignReferencesAsync(manifest, cancellationToken);
        await DetachRetainedSysUsersFromTestPeopleAsync(manifest, cancellationToken);
        await DeleteAsync<PersonAdditionalLaborRoleAssignment>(manifest, cancellationToken);
        await DeleteAsync<PersonOrganizationalAssignment>(manifest, cancellationToken);
        await DeleteAsync<OrganizationUnitPosition>(manifest, cancellationToken);
        await DeleteAsync<LaborRole>(manifest, cancellationToken);
        await DeleteAsync<Position>(manifest, cancellationToken);
        await DeleteAsync<Person>(manifest, cancellationToken);
        await DeleteAsync<CostCenter>(manifest, cancellationToken);
        await DeleteAsync<OrganizationUnit>(manifest, cancellationToken);
        await DeleteAsync<OrganizationUnitType>(manifest, cancellationToken);
        await DeleteAsync<Company>(manifest, cancellationToken);
    }

    private async Task PurgeManagedSysGroupsAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        var groupIds = manifest.Get<SysGroup>();
        if (groupIds.Count == 0)
        {
            return;
        }

        manifest.AddIds<SysUserGroup>(await _db.SysUserGroups.IgnoreQueryFilters()
            .Where(link => groupIds.Contains(link.SysGroupId))
            .Select(link => link.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<SysGroupRole>(await _db.SysGroupRoles.IgnoreQueryFilters()
            .Where(link => groupIds.Contains(link.SysGroupId))
            .Select(link => link.Id)
            .ToListAsync(cancellationToken));
        await DeleteAsync<SysUserGroup>(manifest, cancellationToken);
        await DeleteAsync<SysGroupRole>(manifest, cancellationToken);
        await DeleteAsync<SysGroup>(manifest, cancellationToken);
    }

    private async Task DetachCertificationCampaignSourcesAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var campaignIds = manifest.Get<CertificationCampaign>();
        if (campaignIds.Count == 0)
        {
            return;
        }

        var linkedCampaigns = await _db.CertificationCampaigns.IgnoreQueryFilters()
            .Where(x => x.SourceCertificationCampaignId.HasValue
                        && campaignIds.Contains(x.SourceCertificationCampaignId.Value))
            .ToListAsync(cancellationToken);
        if (linkedCampaigns.Count == 0)
        {
            return;
        }

        foreach (var campaign in linkedCampaigns)
        {
            campaign.SourceCertificationCampaignId = null;
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task PurgeManagedSysUsersAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        var ids = manifest.Get<SysUser>();
        if (ids.Count == 0) return;
        var requesters = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => task.RequestedBySysUserId.HasValue && ids.Contains(task.RequestedBySysUserId.Value))
            .Select(task => task.RequestedBySysUserId!.Value).Distinct().ToArrayAsync(cancellationToken);
        // Las entregas son historia del destinatario; retirar un set no puede eliminarlas.
        var retained = await _db.SysUsers.IgnoreQueryFilters().Where(user => ids.Contains(user.Id)
            && (_db.UserNotifications.IgnoreQueryFilters().Any(receipt => receipt.RecipientSysUserId == user.Id)
                || requesters.Contains(user.Id)))
            .ToArrayAsync(cancellationToken);
        foreach (var user in retained)
        {
            user.IsActive = false;
            user.IsDeleted = true;
            user.PersonId = null;
        }
        await _db.SaveChangesAsync(cancellationToken);
        var purge = ids.Except(retained.Select(user => user.Id)).ToArray();
        _db.ChangeTracker.Clear();
        await _db.HardDeleteAsync<SysUser>(purge, cancellationToken);
    }

    private async Task DetachRetainedSysUsersFromTestPeopleAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var personIds = manifest.Get<Person>();
        if (personIds.Count == 0)
        {
            return;
        }

        var managedSysUserIds = manifest.Get<SysUser>();
        var retainedUsers = await _db.SysUsers.IgnoreQueryFilters()
            .Where(x => x.PersonId.HasValue
                        && personIds.Contains(x.PersonId.Value)
                        && !managedSysUserIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (retainedUsers.Count == 0)
        {
            return;
        }

        foreach (var user in retainedUsers)
        {
            user.PersonId = null;
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task DetachRetainedCertificationCampaignReferencesAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var personIds = manifest.Get<Person>();
        var companyIds = manifest.Get<Company>();
        if (personIds.Count == 0 && companyIds.Count == 0)
        {
            return;
        }

        var retainedCampaigns = await _db.CertificationCampaigns.IgnoreQueryFilters()
            .Where(x => (x.OwnerPersonId.HasValue && personIds.Contains(x.OwnerPersonId.Value))
                        || (x.CompanyId.HasValue && companyIds.Contains(x.CompanyId.Value)))
            .ToListAsync(cancellationToken);
        if (retainedCampaigns.Count == 0)
        {
            return;
        }

        foreach (var campaign in retainedCampaigns)
        {
            if (campaign.OwnerPersonId.HasValue && personIds.Contains(campaign.OwnerPersonId.Value))
            {
                campaign.OwnerPersonId = null;
            }
            if (campaign.CompanyId.HasValue && companyIds.Contains(campaign.CompanyId.Value))
            {
                campaign.CompanyId = null;
            }
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task CollectRuntimeScheduledJobDependenciesAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var scheduledJobIds = manifest.Get<ScheduledJob>();
        if (scheduledJobIds.Count == 0)
        {
            return;
        }
        manifest.AddIds<ScheduledJobRun>(await _db.ScheduledJobRuns
            .IgnoreQueryFilters()
            .Where(x => scheduledJobIds.Contains(x.ScheduledJobId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
    }

    private async Task CollectRuntimeAccountDependenciesAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var accountIds = manifest.Get<Account>();
        if (accountIds.Count == 0)
        {
            return;
        }

        var applicationConnectorAccountRecipientIds = await _db.ApplicationConnectorAccountRecipients
            .IgnoreQueryFilters()
            .Where(x => accountIds.Contains(x.AccountTechnicalConnection.AccountId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<ApplicationConnectorAccountRecipient>(applicationConnectorAccountRecipientIds);

        var accountTechnicalConnectionIds = await _db.AccountTechnicalConnections
            .IgnoreQueryFilters()
            .Where(x => accountIds.Contains(x.AccountId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<AccountTechnicalConnection>(accountTechnicalConnectionIds);

        manifest.AddIds<AccountTechnicalPermissionAssignment>(await _db.AccountTechnicalPermissionAssignments
            .IgnoreQueryFilters()
            .Where(x => accountIds.Contains(x.AccountId)
                        || (x.ApplicationConnectorAccountRecipientId.HasValue && applicationConnectorAccountRecipientIds.Contains(x.ApplicationConnectorAccountRecipientId.Value)))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<AccountTechnicalRoleAssignment>(await _db.AccountTechnicalRoleAssignments
            .IgnoreQueryFilters()
            .Where(x => accountIds.Contains(x.AccountId)
                        || (x.ApplicationConnectorAccountRecipientId.HasValue && applicationConnectorAccountRecipientIds.Contains(x.ApplicationConnectorAccountRecipientId.Value)))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        var permissionAssignmentIds = manifest.Get<AccountTechnicalPermissionAssignment>();
        manifest.AddIds<AccountTechnicalPermissionAssignmentSource>(await _db.AccountTechnicalPermissionAssignmentSources
            .IgnoreQueryFilters()
            .Where(x => permissionAssignmentIds.Contains(x.AccountTechnicalPermissionAssignmentId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        var roleAssignmentIds = manifest.Get<AccountTechnicalRoleAssignment>();
        manifest.AddIds<AccountTechnicalRoleAssignmentSource>(await _db.AccountTechnicalRoleAssignmentSources
            .IgnoreQueryFilters()
            .Where(x => roleAssignmentIds.Contains(x.AccountTechnicalRoleAssignmentId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<AccessDeviation>(await _db.AccessDeviations
            .IgnoreQueryFilters()
            .Where(x => x.AccountId.HasValue && accountIds.Contains(x.AccountId.Value))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));

        var remediationTaskIds = await _db.AccessRemediationTasks
            .IgnoreQueryFilters()
            .Where(x => (x.AccountId.HasValue && accountIds.Contains(x.AccountId.Value))
                        || (x.ApplicationConnectorAccountRecipientId.HasValue && applicationConnectorAccountRecipientIds.Contains(x.ApplicationConnectorAccountRecipientId.Value))
                        || (x.AccountTechnicalConnectionId.HasValue && accountTechnicalConnectionIds.Contains(x.AccountTechnicalConnectionId.Value)))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<AccessRemediationTask>(remediationTaskIds);

        manifest.AddIds<AccessRemediationApproval>(await _db.AccessRemediationApprovals
            .IgnoreQueryFilters()
            .Where(x => remediationTaskIds.Contains(x.AccessRemediationTaskId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<AccessRemediationEvidence>(await _db.AccessRemediationEvidences
            .IgnoreQueryFilters()
            .Where(x => remediationTaskIds.Contains(x.AccessRemediationTaskId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<AutomatedRemediationRun>(await _db.AutomatedRemediationRuns
            .IgnoreQueryFilters()
            .Where(x => remediationTaskIds.Contains(x.AccessRemediationTaskId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<PlatformAccessChangeEvidence>(await _db.PlatformAccessChangeEvidence
            .IgnoreQueryFilters()
            .Where(x => (x.AccessRemediationTaskId.HasValue && remediationTaskIds.Contains(x.AccessRemediationTaskId.Value))
                        || (x.AccountId.HasValue && accountIds.Contains(x.AccountId.Value)))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));

        var executionQueueItemIds = await _db.ExecutionQueueItems
            .IgnoreQueryFilters()
            .Where(x => x.EntityType == nameof(AccessRemediationTask)
                        && x.EntityId.HasValue
                        && remediationTaskIds.Contains(x.EntityId.Value))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<ExecutionQueueItem>(executionQueueItemIds);
        manifest.AddIds<ExecutionQueueItemLog>(await _db.ExecutionQueueItemLogs
            .IgnoreQueryFilters()
            .Where(x => executionQueueItemIds.Contains(x.ExecutionQueueItemId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
    }

    private async Task CollectRuntimeOrganizationDependenciesAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var personIds = manifest.Get<Person>();
        var organizationUnitIds = manifest.Get<OrganizationUnit>();
        var companyIds = manifest.Get<Company>();
        var positionIds = manifest.Get<Position>();
        var laborRoleIds = manifest.Get<LaborRole>();
        var technicalRoleIds = manifest.Get<TechnicalRole>();
        var technicalPermissionIds = manifest.Get<TechnicalPermission>();
        var technicalPlatformIds = manifest.Get<TechnicalPlatform>();
        var businessApplicationIds = manifest.Get<BusinessApplication>();
        var connectorIds = manifest.Get<Connector>();
        var matrixVersionIds = manifest.Get<SecurityMatrixVersion>();

        var runtimeOrganizationUnitPositionIds = await _db.OrganizationUnitPositions
            .IgnoreQueryFilters()
            .Where(x => organizationUnitIds.Contains(x.OrganizationUnitId)
                        || positionIds.Contains(x.PositionId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<OrganizationUnitPosition>(runtimeOrganizationUnitPositionIds);
        var organizationUnitPositionIds = manifest.Get<OrganizationUnitPosition>();

        var runtimeOrganizationalAssignmentIds = await _db.PersonOrganizationalAssignments
            .IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.PersonId)
                        || organizationUnitPositionIds.Contains(x.OrganizationUnitPositionId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<PersonOrganizationalAssignment>(runtimeOrganizationalAssignmentIds);
        var organizationalAssignmentIds = manifest.Get<PersonOrganizationalAssignment>();

        manifest.AddIds<PersonOrganizationalMovement>(await _db.PersonOrganizationalMovements
            .IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.PersonId)
                        || organizationalAssignmentIds.Contains(x.SourceAssignmentId)
                        || organizationalAssignmentIds.Contains(x.TargetAssignmentId)
                        || (x.ReturnAssignmentId.HasValue && organizationalAssignmentIds.Contains(x.ReturnAssignmentId.Value)))
            .Select(x => x.Id).ToListAsync(cancellationToken));

        manifest.AddIds<PersonAdditionalLaborRoleAssignment>(await _db.PersonAdditionalLaborRoleAssignments
            .IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.PersonId)
                        || laborRoleIds.Contains(x.LaborRoleId)
                        || (x.PersonOrganizationalAssignmentId.HasValue
                            && organizationalAssignmentIds.Contains(x.PersonOrganizationalAssignmentId.Value)))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<OrganizationUnitPositionLaborRole>(await _db.OrganizationUnitPositionLaborRoles
            .IgnoreQueryFilters()
            .Where(x => organizationUnitPositionIds.Contains(x.OrganizationUnitPositionId)
                        || laborRoleIds.Contains(x.LaborRoleId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<PositionLaborRole>(await _db.PositionLaborRoles
            .IgnoreQueryFilters()
            .Where(x => positionIds.Contains(x.PositionId)
                        || laborRoleIds.Contains(x.LaborRoleId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<LaborRoleTechnicalRoleRequirement>(await _db.LaborRoleTechnicalRoleRequirements
            .IgnoreQueryFilters()
            .Where(x => laborRoleIds.Contains(x.LaborRoleId)
                        || technicalRoleIds.Contains(x.TechnicalRoleId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));
        manifest.AddIds<LaborRoleTechnicalPermissionRequirement>(await _db.LaborRoleTechnicalPermissionRequirements
            .IgnoreQueryFilters()
            .Where(x => laborRoleIds.Contains(x.LaborRoleId)
                        || technicalPermissionIds.Contains(x.TechnicalPermissionId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken));

        var referencedOrganizationUnits = await _db.OrganizationUnits
            .IgnoreQueryFilters()
            .Where(x => (x.ResponsiblePersonId.HasValue && personIds.Contains(x.ResponsiblePersonId.Value))
                        || (x.ParentOrganizationUnitId.HasValue && organizationUnitIds.Contains(x.ParentOrganizationUnitId.Value))
                        || (x.CompanyId.HasValue && companyIds.Contains(x.CompanyId.Value)))
            .ToListAsync(cancellationToken);
        foreach (var organizationUnit in referencedOrganizationUnits)
        {
            if (organizationUnit.ResponsiblePersonId.HasValue
                && personIds.Contains(organizationUnit.ResponsiblePersonId.Value))
            {
                organizationUnit.ResponsiblePersonId = null;
            }
            if (organizationUnit.ParentOrganizationUnitId.HasValue
                && organizationUnitIds.Contains(organizationUnit.ParentOrganizationUnitId.Value))
            {
                organizationUnit.ParentOrganizationUnitId = null;
            }
            if (organizationUnit.CompanyId.HasValue
                && companyIds.Contains(organizationUnit.CompanyId.Value))
            {
                organizationUnit.CompanyId = null;
            }
        }

        var referencedPositions = await _db.Positions.IgnoreQueryFilters()
            .Where(position => position.ResponsiblePersonId.HasValue && personIds.Contains(position.ResponsiblePersonId.Value))
            .ToListAsync(cancellationToken);
        foreach (var position in referencedPositions)
            position.ResponsiblePersonId = null;

        if (referencedOrganizationUnits.Count > 0 || referencedPositions.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task DetachPurgedMatrixVersionsAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var matrixIds = manifest.Get<SecurityMatrix>();
        var versionIds = manifest.Get<SecurityMatrixVersion>();
        if (matrixIds.Count == 0 || versionIds.Count == 0)
            return;

        // Romper el ciclo matriz -> versión -> matriz sólo dentro del agregado a purgar.
        var matrices = await _db.Set<SecurityMatrix>().IgnoreQueryFilters()
            .Where(x => matrixIds.Contains(x.Id)).ToListAsync(cancellationToken);
        foreach (var matrix in matrices)
        {
            if (matrix.CurrentVersionId is long current && versionIds.Contains(current))
                matrix.CurrentVersionId = null;
            if (matrix.PublishedVersionId is long published && versionIds.Contains(published))
                matrix.PublishedVersionId = null;
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task DeleteRemediationOriginsAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var taskIds = manifest.Get<AccessRemediationTask>();
        var jobIds = manifest.Get<ExecutionQueueItem>();
        if (taskIds.Count > 0 || jobIds.Count > 0)
        {
            // El vínculo puede haberse generado después de la carga del escenario.
            // Incluir también los retirados: sus FKs siguen referenciando a ambos padres.
            manifest.AddIds<AccessRemediationTaskOrigin>(await _db.Set<AccessRemediationTaskOrigin>()
                .IgnoreQueryFilters()
                .Where(x => taskIds.Contains(x.AccessRemediationTaskId) || jobIds.Contains(x.ExecutionQueueItemId))
                .Select(x => x.Id)
                .ToListAsync(cancellationToken));
        }
        await DeleteAsync<AccessRemediationTaskOrigin>(manifest, cancellationToken);
    }

    private async Task DeleteQueueDependenciesAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var executionQueueItemIds = manifest.Get<ExecutionQueueItem>();
        if (executionQueueItemIds.Count == 0)
        {
            return;
        }

        var resourceIds = await _db.ExecutionQueueItemResources
            .IgnoreQueryFilters()
            .Where(x => executionQueueItemIds.Contains(x.ExecutionQueueItemId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        if (resourceIds.Count > 0)
        {
            await _db.HardDeleteAsync<ExecutionQueueItemResource>(resourceIds, cancellationToken);
            foreach (var entry in _db.ChangeTracker.Entries<ExecutionQueueItemResource>()
                         .Where(x => resourceIds.Contains(x.Entity.Id))
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }
        }

        var snapshots = await _db.AccessChangeEntitySnapshots
            .IgnoreQueryFilters()
            .Where(x => executionQueueItemIds.Contains(x.ExecutionQueueItemId))
            .ToListAsync(cancellationToken);

        if (snapshots.Count > 0)
        {
            _db.AccessChangeEntitySnapshots.RemoveRange(snapshots);
        }
        if (snapshots.Count == 0)
        {
            return;
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task PurgeResidualBusinessApplicationConnectorsAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var businessApplicationIds = manifest.Get<BusinessApplication>();
        var connectorIds = manifest.Get<Connector>();
        if (businessApplicationIds.Count == 0 && connectorIds.Count == 0)
        {
            return;
        }

        var residualIds = await _db.BusinessApplicationConnectors
            .IgnoreQueryFilters()
            .Where(x => businessApplicationIds.Contains(x.BusinessApplicationId)
                        || connectorIds.Contains(x.ConnectorId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        if (residualIds.Count == 0)
        {
            return;
        }
        await _db.HardDeleteAsync<BusinessApplicationConnector>(residualIds, cancellationToken);
        foreach (var id in residualIds)
        {
            manifest.Remove<BusinessApplicationConnector>(id);
        }
    }

    private async Task DeleteAsync<TEntity>(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var ids = manifest.Get<TEntity>();
        if (ids.Count == 0)
        {
            return;
        }
        // Cada tipo se elimina por IDs ya persistidos y en orden de dependencia.
        // Evitar que relaciones de tipos eliminados en pasos anteriores sobrevivan
        // solamente en el ChangeTracker y provoquen conceptual nulls en InMemory.
        _db.ChangeTracker.Clear();
        await _db.HardDeleteAsync<TEntity>(ids, cancellationToken);
    }

    private async Task UpsertBusinessApplicationConnectorAndTrackAsync(
        TestDataManifest manifest,
        BusinessApplicationConnector candidate,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.ConnectorId <= 0)
        {
            throw new InvalidOperationException("La vinculación Aplicación-Conector de prueba requiere un Conector persistido.");
        }

        BusinessApplicationConnector? persisted = null;
        var manifestEntryAdded = false;
        try
        {
            // Serializable aprovecha el índice único por Aplicación y Conector
            // para impedir que dos Workers creen la misma vinculación en
            // paralelo. La transacción sigue siendo corta: lectura, upsert y
            // checkpoint del manifiesto.
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                persisted = await _db.BusinessApplicationConnectors
                    .Where(x => x.BusinessApplicationId == candidate.BusinessApplicationId
                                && x.ConnectorId == candidate.ConnectorId)
                    .OrderBy(x => x.Id)
                    .FirstOrDefaultAsync(ct);

                if (persisted is null)
                {
                    persisted = candidate;
                    _db.BusinessApplicationConnectors.Add(persisted);
                }
                else
                {
                    persisted.UpdatedAt = DateTimeOffset.UtcNow;
                }

                await _db.SaveChangesAsync(ct);
                var applicationConnector = persisted
                    ?? throw new InvalidOperationException("No se pudo persistir la vinculación Aplicación-Conector.");
                if (!manifest.Get<BusinessApplicationConnector>().Contains(applicationConnector.Id))
                {
                    manifest.Add(applicationConnector);
                    manifestEntryAdded = true;
                }
                await PersistManifestOnlyAsync(manifest, ct);
            }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
        }
        catch
        {
            if (persisted is not null)
            {
                // Si la relación ya estaba en el manifiesto antes del upsert, no
                // debe retirarse de memoria por una falla posterior del checkpoint.
                if (manifestEntryAdded)
                {
                    manifest.Remove<BusinessApplicationConnector>(persisted.Id);
                }

                var entry = _db.Entry(persisted);
                if (entry.State != EntityState.Detached)
                {
                    entry.State = EntityState.Detached;
                }
            }
            DetachPendingManifestParameter();
            throw;
        }
    }

    private async Task AddAndTrackAsync<TEntity>(
        TestDataManifest manifest,
        TEntity entity,
        CancellationToken cancellationToken
    )
        where TEntity : BaseEntity
    {
        ArgumentNullException.ThrowIfNull(entity);

        try
        {
            // Cada checkpoint es una unidad atómica corta: el registro y su Id en
            // el manifiesto se confirman juntos. Si el Worker se interrumpe entre
            // ambos pasos no queda un registro de prueba huérfano que provoque una
            // clave duplicada al reanudar la carga.
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                _db.Set<TEntity>().Add(entity);
                await _db.SaveChangesAsync(ct);
                manifest.Add(entity);
                await PersistManifestOnlyAsync(manifest, ct);
            }, cancellationToken, retryOperation: false);
        }
        catch
        {
            manifest.Remove<TEntity>(entity.Id);
            var entry = _db.Entry(entity);
            if (entry.State != EntityState.Detached)
            {
                entry.State = EntityState.Detached;
            }
            DetachPendingManifestParameter();
            throw;
        }
    }

    private async Task AddAndTrackAsync<TEntity>(
        TestDataManifest manifest,
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken
    )
        where TEntity : BaseEntity
    {
        var list = entities.ToList();
        if (list.Count == 0)
        {
            return;
        }

        try
        {
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                _db.Set<TEntity>().AddRange(list);
                await _db.SaveChangesAsync(ct);
                foreach (var entity in list)
                {
                    manifest.Add(entity);
                }
                await PersistManifestOnlyAsync(manifest, ct);
            }, cancellationToken, retryOperation: false);
        }
        catch
        {
            foreach (var entity in list)
            {
                manifest.Remove<TEntity>(entity.Id);
                var entry = _db.Entry(entity);
                if (entry.State != EntityState.Detached)
                {
                    entry.State = EntityState.Detached;
                }
            }
            DetachPendingManifestParameter();
            throw;
        }
    }

    private async Task AddAndTrackTechnicalRolePermissionsAsync(
        TestDataManifest manifest,
        IEnumerable<TechnicalRolePermission> entities,
        CancellationToken cancellationToken
    )
    {
        var list = entities.ToList();
        if (list.Count == 0)
        {
            return;
        }

        try
        {
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                _db.TechnicalRolePermissions.AddRange(list);
                await _db.SaveChangesAsync(ct);
                manifest.AddIds<TechnicalRolePermission>(list.Select(entity => entity.Id));
                await PersistManifestOnlyAsync(manifest, ct);
            }, cancellationToken, retryOperation: false);
        }
        catch
        {
            foreach (var entity in list)
            {
                manifest.Remove<TechnicalRolePermission>(entity.Id);
                var entry = _db.Entry(entity);
                if (entry.State != EntityState.Detached)
                {
                    entry.State = EntityState.Detached;
                }
            }
            DetachPendingManifestParameter();
            throw;
        }
    }

    private void DetachPendingManifestParameter()
    {
        foreach (var entry in _db.ChangeTracker.Entries<SystemParameter>()
                     .Where(x => string.Equals(x.Entity.Key, ManifestParameter, StringComparison.OrdinalIgnoreCase)
                                 && x.State is EntityState.Added or EntityState.Modified))
        {
            entry.State = EntityState.Detached;
        }
    }

    private async Task PersistManifestOnlyAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        await UpsertParameterAsync(
            ManifestParameter,
            JsonSerializer.Serialize(manifest),
            "LongText",
            "TestData",
            "Manifiesto incremental del conjunto empresarial de datos de prueba.",
            false,
            cancellationToken);
    }

    private async Task UpsertParameterAsync(
        string key,
        string value,
        string valueType,
        string group,
        string description,
        bool isEditable,
        CancellationToken cancellationToken
    )
    {
        var row = await _db.SystemParameters.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (row is null)
        {
            row = new SystemParameter { Key = key };
            _db.SystemParameters.Add(row);
        }
        row.Value = value;
        row.ValueType = valueType;
        row.Group = group;
        row.Description = description;
        row.IsEditable = isEditable;
        row.IsSensitive = false;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }

    private Task WriteAuditAsync(
        string action,
        TestDataManifest manifest,
        CancellationToken cancellationToken,
        string? message = null
    )
    {
        return _audit.WriteAsync(
            action,
            "TestData",
            null,
            newValues: new { setIdentifier = Definition.Identifier, scenarioRevision = TestDataScenarioPolicy.ScenarioRevision, records = manifest.TotalRecords, people = manifest.Count<Person>(), applications = manifest.Count<BusinessApplication>(), campaigns = manifest.Count<CertificationCampaign>() },
            cancellationToken: cancellationToken,
            module: "Configuration",
            category: "TestData",
            severity: "Information",
            message: message ?? $"{action}: {manifest.TotalRecords} registros del escenario administrados.");
    }

    private static DemoDataStatusDto BuildStatus(
        TestDataManifest manifest,
        bool isLoaded,
        bool isActive,
        int scenarioRevision,
        DateTimeOffset? loadedAt
    )
    {
        return new(
            isLoaded,
            isActive,
            !isLoaded ? "NotLoaded" : isActive ? "Active" : "Inactive",
            scenarioRevision,
            loadedAt,
            manifest.Count<Company>(),
            manifest.Count<Person>(),
            manifest.Count<TechnicalPlatform>(),
            manifest.Count<BusinessApplication>(),
            manifest.Count<TechnicalRole>(),
            manifest.Count<TechnicalPermission>(),
            manifest.Count<CertificationCampaign>(),
            manifest.Count<AccessDeviation>(),
            manifest.Count<AccessRemediationTask>(),
            manifest.TotalRecords);
    }

    private static TestDataManifest ParseManifest(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new TestDataManifest();
        }
        const string invalidManifest = "El manifiesto de datos de prueba no es válido. No se puede cargar ni retirar otro set hasta revisar su estado.";
        try
        {
            var manifest = JsonSerializer.Deserialize<TestDataManifest>(value, JsonOptions);
            if (manifest?.Entities is null || manifest.Entities.Any(entry => string.IsNullOrWhiteSpace(entry.Key)
                || entry.Value is null || entry.Value.Any(id => id <= 0)))
                throw new TestDataSetConflictException(invalidManifest);
            return manifest;
        }
        catch (JsonException error) { throw new TestDataSetConflictException(invalidManifest, error); }
    }

    private static bool ReadBool(
        IReadOnlyDictionary<string, string> map,
        string key,
        bool fallback
    )
    {
        return map.TryGetValue(key, out var value) && bool.TryParse(value, out var parsed) ? parsed : fallback;
    }


    private static Dictionary<string, object?> Params(
        params (string Key, object? Value)[] values
    )
    {
        return values.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static string Humanize(
        string value
    )
    {
        var normalized = value.Replace('-', '_').Trim().ToUpperInvariant();
        return normalized switch
        {
            "VIEWER" => "Consulta",
            "OPERATOR" => "Operador",
            "SUPERVISOR" => "Supervisor",
            "ADMIN" => "Administrador",
            "SELLER" => "Ejecutivo comercial",
            "MANAGER" => "Responsable comercial",
            "READ" => "Consulta",
            "OPERATE" => "Operación",
            "CHANGE" => "Modificación",
            "MODIFY" => "Modificación",
            "AUTHORIZE" => "Autorización",
            "EXPORT" => "Exportación",
            "CONFIGURE" => "Configuración",
            "DELETE" => "Eliminación",
            "CREATE" => "Alta",
            "APPROVE" => "Aprobación",
            "PRODUCT_OWNER" => "Responsable de producto",
            "TECH_LEAD" => "Líder técnico",
            "SECURITY_CHAMPION" => "Referente de seguridad",
            "BUSINESS_ANALYST" => "Analista funcional",
            _ => string.Join(' ', normalized.Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(token => token.Length == 0 ? token : char.ToUpperInvariant(token[0]) + token[1..].ToLowerInvariant()))
        };
    }

    private sealed record AppDefinition(
        string Code,
        string Name,
        string TechnicalPlatformType,
        string Criticality,
        IReadOnlyList<string> RoleCodes,
        IReadOnlyList<string> PermissionCodes
    );

    private sealed record AppModel(
        AppDefinition Definition,
        TechnicalPlatform TechnicalPlatform,
        BusinessApplication Application,
        Connector Connector,
        IReadOnlyList<TechnicalRole> Roles,
        IReadOnlyList<TechnicalPermission> Permissions
    );

    private sealed class TestDataManifest
    {
        public Dictionary<string, List<long>> Entities { get; set; } = new(StringComparer.Ordinal);
        public int TotalRecords => Entities.Values.Sum(ids => ids.Count);

        public void Add<TEntity>(
            TEntity entity
        )
            where TEntity : BaseEntity
        {
            AddId<TEntity>(entity.Id);
        }

        public void AddId<TEntity>(
            long id
        )
        {
            var key = typeof(TEntity).Name;
            if (!Entities.TryGetValue(key, out var ids))
            {
                ids = new List<long>();
                Entities[key] = ids;
            }
            if (id > 0 && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        public void AddIds<TEntity>(
            IEnumerable<long> ids
        )
        {
            foreach (var id in ids)
            {
                AddId<TEntity>(id);
            }
        }

        public void Remove<TEntity>(
            long id
        )
        {
            if (id <= 0)
            {
                return;
            }
            var key = typeof(TEntity).Name;
            if (!Entities.TryGetValue(key, out var ids))
            {
                return;
            }
            ids.Remove(id);
            if (ids.Count == 0)
            {
                Entities.Remove(key);
            }
        }

        public List<long> Get<TEntity>()
        {
            return Entities.TryGetValue(typeof(TEntity).Name, out var ids) ? ids : new List<long>();
        }

        public int Count<TEntity>()
        {
            return Get<TEntity>().Count;
        }
    }
}
