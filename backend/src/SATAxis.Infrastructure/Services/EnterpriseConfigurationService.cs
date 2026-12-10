using SATAxis.Application.Auth;
using System.Net;
using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Infrastructure.Batch;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class EnterpriseConfigurationService : IEnterpriseConfigurationService
{
    public EmailTemplatePreviewResult PreviewMail(EmailTemplatePreviewRequest request) => EmailTemplatePreviewRenderer.Render(request);
    private const string SecretPlaceholder = "••••••••";

    private static readonly Dictionary<string, ParameterDefinition> Definitions =
        new Dictionary<string, ParameterDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["DefaultLanguage"] = new("es", "String", "General", "Idioma predeterminado de la interfaz.", false, true),
            [AccountNamePolicyResolver.GlobalExpressionKey] = new("", "LongText", "AccountDiscovery", "Expresión global opcional para identificar titulares por nombres de Cuentas. Sin expresión se conocen sólo las Cuentas locales.", false, true),
            [AccountNamePolicyResolver.GlobalCaseSensitiveKey] = new("false", "Boolean", "AccountDiscovery", "Distingue mayúsculas y minúsculas en la política global de nombres de Cuentas.", false, true),
            [SystemTimeZoneParameter.Key] = new(string.Empty, "String", "General", "Zona horaria general capturada durante la instalación y usada por la API, el Worker, las programaciones y las fechas visibles.", false, false),
            ["SessionTimeoutMinutes"] = new("480", "Number", "General", "Minutos de vigencia de la sesión de usuario.", false, true),
            ["AllowInternalUsers"] = new("true", "Boolean", "Security", "Permite usuarios administrados dentro de SATAxis.", false, true),
            ["AllowExternalUsers"] = new("true", "Boolean", "Security", "Permite usuarios validados por el directorio corporativo.", false, true),
            ["ActiveDirectoryAuthentication"] = new("false", "Boolean", "Security", "Habilita autenticación externa contra Active Directory.", false, true),
            ["ResolveExternalGroups"] = new("true", "Boolean", "Security", "Resuelve grupos externos para calcular roles de acceso del Sistema.", false, true),
            [ExternalDirectoryConfiguration.ConnectionKey] = new("", "String", "Security", "Conexión Técnica AD global para autenticar Usuarios.", false, true),
            [ExternalDirectoryConfiguration.RevisionKey] = new("initial", "String", "Security", "Versión interna de sesiones AD.", false, false),
            ["ExternalDirectorySearchBaseDn"] = new("", "String", "Security", "Base DN de búsqueda, por ejemplo DC=empresa,DC=local.", false, true),
            ["ExternalDirectoryAutoProvisionUsers"] = new("false", "Boolean", "Security", "Crea automáticamente el Usuario del Sistema después de validarlo externamente.", false, true),
            ["MailEnabled"] = new("false", "Boolean", "Mail", "Habilita el envío de notificaciones por correo.", false, true),
            [NotificationEmailPreparation.PublicBaseUrlKey] = new("", "String", "Mail", "URL pública de SATAxis para abrir los recursos desde los correos.", false, true),
            ["MailFromAddress"] = new("sataxis@example.local", "String", "Mail", "Dirección remitente de SATAxis.", false, true),
            ["MailFromName"] = new("SATAxis", "String", "Mail", "Nombre visible del remitente.", false, true),
            ["MailSmtpHost"] = new("", "String", "Mail", "Servidor SMTP corporativo.", false, true),
            ["MailSmtpPort"] = new("587", "Number", "Mail", "Puerto SMTP.", false, true),
            ["MailSmtpUseSsl"] = new("true", "Boolean", "Mail", "Usa SSL/TLS para el envío SMTP.", false, true),
            ["MailSmtpUser"] = new("", "String", "Mail", "Usuario SMTP opcional.", false, true),
            ["MailSmtpPassword"] = new("", "Protected", "Mail", "Contraseña protegida del usuario SMTP.", true, true),
            ["MailDefaultRecipients"] = new("", "String", "Mail", "Destinatarios por defecto separados por punto y coma.", false, true),
            ["MailTemplateFooter"] = new("SATAxis", "LongText", "MailTemplates", "Pie institucional de las notificaciones.", false, true),
            ["MailTemplateDefaultSubject"] = new("Notificación SATAxis", "String", "MailTemplates", "Asunto base de notificaciones.", false, true),
            ["MailTemplateDefaultBody"] = new("{message}", "LongText", "MailTemplates", "Cuerpo HTML base de notificaciones.", false, true),
            ["MailTemplateNotificationSubject"] = new("Notificación operativa SATAxis", "String", "MailTemplates", "Asunto de avisos operativos.", false, true),
            ["MailTemplateNotificationBody"] = new("<p>{message}</p><p><strong>Proceso:</strong> {jobType}<br/><strong>Cola:</strong> {queueName}</p>", "LongText", "MailTemplates", "Cuerpo HTML de avisos operativos.", false, true),
            ["MailTemplateReportSubject"] = new("Reporte programado SATAxis", "String", "MailTemplates", "Asunto de reportes programados.", false, true),
            ["MailTemplateReportBody"] = new("El reporte programado {reportCode} finalizó con resultado {result}.", "LongText", "MailTemplates", "Cuerpo HTML de reportes programados.", false, true),
            ["MailTemplateCampaignSubject"] = new("Certificación SATAxis", "String", "MailTemplates", "Asunto de campañas de certificación.", false, true),
            ["MailTemplateCampaignBody"] = new("La campaña {campaignName} finalizó con resultado {result}.", "LongText", "MailTemplates", "Cuerpo HTML de campañas.", false, true),
            ["MailTemplateErrorSubject"] = new("Alerta operativa SATAxis", "String", "MailTemplates", "Asunto de alertas operativas.", false, true),
            ["MailTemplateErrorBody"] = new("Se registró un evento que requiere atención: {message}", "LongText", "MailTemplates", "Cuerpo HTML de alertas.", false, true),
            [GovernanceParameterKeys.AllowRequesterSelfApproval] = new("false", "Boolean", "Governance", "Permite que la persona solicitante apruebe su propia solicitud tanto en gobierno de cambios como en gobierno de accesos.", false, true),
            [GovernanceParameterKeys.OperationReasonMode] = new(nameof(OperationReasonMode.Optional), "String", "Governance", "Modo general de ingreso de Motivo para operaciones.", false, true),
            [PersonFunctionPolicyParameters.AllowMultiple] = new("false", "Boolean", "Governance", "Desactivado permite como máximo una responsabilidad y un Rol Agile por Identidad en cada estructura Agile, sin acumular funciones entre Tribe y sus Squads; en las demás entidades exige una responsabilidad y conserva la exclusividad jerárquica formal. Activado permite multiplicidad. Nunca permite duplicar el mismo Rol Agile con vigencias superpuestas.", false, true),
            [WorkerDispatchParameterKeys.TechnicalAccessChange] = new(WorkerDispatchModes.AutomaticAfterApproval, "String", "Governance", "Modo de despacho al Worker para otorgar o revocar Roles y Permisos Técnicos después de completar sus aprobaciones.", false, true),
            [WorkerDispatchParameterKeys.AccessModelChange] = new(WorkerDispatchModes.AutomaticAfterApproval, "String", "Governance", "Modo de despacho al Worker para aplicar cambios gobernados del modelo después de completar sus aprobaciones.", false, true),
            [AccountCreationParameters.AllowAccountReuseOnReplication] = new("false", "Boolean", "Governance", "Permite elegir una Cuenta existente o la Cuenta de la primera fila al replicar. Deshabilitado exige crear una Cuenta nueva por cada Conector incluido.", false, true),
            [AccountRecipientRetentionPolicy.ParameterKey] = new(AccountRecipientRetentionPolicy.Retire, "String", "Governance", "Regla general para retirar o conservar la selección receptora al terminar toda necesidad de acceso. No conserva permisos injustificados.", false, true),
            [LogicalAccountRecipientPolicy.PrimaryKey] = new(LogicalAccountRecipientPolicy.DefaultPrimary.ToString(), "String", "Governance", "Responsabilidad que recibe las incidencias de Cuentas faltantes.", false, true),
            [LogicalAccountRecipientPolicy.ActionKey] = new(LogicalAccountRecipientPolicy.AssignIncident, "String", "Governance", "Acción cuando falta una Cuenta del Conector de destino y no hay una decisión interactiva.", false, true),
            [LogicalAccountRecipientPolicy.ExistingLinkKey] = new(LogicalAccountRecipientPolicy.DefaultExistingLink, "String", "Governance", "Vinculación receptora de una única Cuenta ya asociada al Conector y Conexión Técnica de destino. Conserva sus aprobaciones.", false, true),
            [LogicalAccountRecipientPolicy.FallbackKey] = new(LogicalAccountRecipientPolicy.DefaultFallback.ToString(), "String", "Governance", "Responsabilidad de respaldo cuando la principal no identifica a un Usuario que pueda resolver la incidencia.", false, true),

            // Metadatos operativos no sensibles. Las contraseñas nunca se exponen
            // por API; su rotación se realiza con la herramienta administrativa
            // elevada instalada junto con SATAxis.
            ["RuntimeIdentity.Sql.AuthMode"] = new("SQL", "String", "ProcessIdentities", "Modo de autenticación SQL de API y Worker.", false, false),
            ["RuntimeIdentity.Sql.User"] = new("sataxis_runtime", "String", "ProcessIdentities", "Usuario SQL runtime utilizado por API y Worker.", false, false),
            ["RuntimeIdentity.Sql.SecretSource"] = new("GeneratedLocal", "String", "ProcessIdentities", "Origen administrado de la credencial SQL runtime.", false, false),
            ["RuntimeIdentity.Sql.CredentialReference"] = new("", "String", "ProcessIdentities", "Referencia externa de la credencial SQL runtime, sin secretos.", false, false),
            ["RuntimeIdentity.Api.Mode"] = new("Cuenta virtual", "String", "ProcessIdentities", "Modo de identidad del servicio Windows SATAxisApi.", false, false),
            ["RuntimeIdentity.Api.User"] = new("NT SERVICE\\SATAxisApi", "String", "ProcessIdentities", "Principal operativo del servicio Windows SATAxisApi.", false, false),
            ["RuntimeIdentity.Worker.Mode"] = new("LocalSystem", "String", "ProcessIdentities", "Modo de identidad del servicio Windows SATAxisWorker.", false, false),
            ["RuntimeIdentity.Worker.User"] = new("NT AUTHORITY\\SYSTEM", "String", "ProcessIdentities", "Principal operativo del servicio Windows SATAxisWorker.", false, false),
            ["RuntimeIdentity.CredentialProvider.Enabled"] = new("false", "Boolean", "ProcessIdentities", "Indica si hay un proveedor PAM/PUM configurado.", false, false),
            ["RuntimeIdentity.CredentialProvider.Type"] = new("Ninguno", "String", "ProcessIdentities", "Proveedor PAM/PUM configurado.", false, false),
            ["RuntimeIdentity.CredentialProvider.Endpoint"] = new("", "String", "ProcessIdentities", "Endpoint o adaptador del proveedor PAM/PUM.", false, false),
            ["RuntimeIdentity.CredentialProvider.Vault"] = new("", "String", "ProcessIdentities", "Vault o contenedor lógico del proveedor PAM/PUM.", false, false),
            ["RuntimeIdentity.CredentialProvider.StorageMode"] = new("DPAPI de máquina", "String", "ProcessIdentities", "Modo de protección local de credenciales runtime.", false, false),
            ["RuntimeIdentity.CredentialProvider.AdapterPath"] = new("", "String", "ProcessIdentities", "Ruta del adaptador PowerShell utilizado para resolver referencias externas.", false, false),
            ["RuntimeIdentity.ReceiptPath"] = new(@"C:\ProgramData\SATAxis\Secure\process-identities.json", "String", "ProcessIdentities", "Comprobante local no sensible de identidades operativas.", false, false),
            ["RuntimeIdentity.LastChangedAt"] = new("", "String", "ProcessIdentities", "Última modificación de identidades operativas.", false, false),
            ["RuntimeIdentity.MaintenanceToolPath"] = new(@"C:\inetpub\SATAxis\tools\Manage-SATAxisRuntime.ps1", "String", "ProcessIdentities", "Herramienta elevada para validar o rotar cuentas de proceso.", false, false),

            // Alias de compatibilidad para instalaciones anteriores.
            ["Database.RuntimeAuthMode"] = new("SQL", "String", "ProcessIdentitiesLegacy", "Modo runtime histórico.", false, false),
            ["Database.RuntimeUser"] = new("sataxis_runtime", "String", "ProcessIdentitiesLegacy", "Usuario runtime histórico.", false, false),
            ["CredentialProvider.Enabled"] = new("false", "Boolean", "ProcessIdentitiesLegacy", "Proveedor histórico habilitado.", false, false),
            ["CredentialProvider.Type"] = new("Ninguno", "String", "ProcessIdentitiesLegacy", "Proveedor histórico.", false, false),
            ["CredentialProvider.Endpoint"] = new("", "String", "ProcessIdentitiesLegacy", "Endpoint histórico.", false, false),
            ["CredentialProvider.Vault"] = new("", "String", "ProcessIdentitiesLegacy", "Vault histórico.", false, false),
            ["CredentialStorage.Mode"] = new("", "String", "ProcessIdentitiesLegacy", "Almacenamiento histórico.", false, false),
            ["Worker.ServiceIdentityMode"] = new("LocalSystem", "String", "ProcessIdentitiesLegacy", "Identidad histórica del Worker.", false, false)
        };

    static EnterpriseConfigurationService()
    {
        foreach (var template in EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Campaign, EmailTemplateCatalog.Report]))
        {
            Definitions[template.SubjectParameter] = new(template.DefaultSubject, "String", "MailTemplates", "Asunto: " + template.Label, false, true);
            Definitions[template.BodyParameter] = new(template.DefaultBody, "LongText", "MailTemplates", "Cuerpo HTML: " + template.Label, false, true);
        }
    }

    private static readonly IReadOnlyDictionary<string, (int Min, int Max)> NumericRanges =
        new Dictionary<string, (int Min, int Max)>(StringComparer.OrdinalIgnoreCase)
        {
            ["SessionTimeoutMinutes"] = (5, 10080),
            ["MailSmtpPort"] = (1, 65535),
        };

    private static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedValues =
        new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["DefaultLanguage"] = new(StringComparer.OrdinalIgnoreCase) { "es", "en", "pt" },
            [GovernanceParameterKeys.OperationReasonMode] = new(Enum.GetNames<OperationReasonMode>(), StringComparer.OrdinalIgnoreCase),
            [WorkerDispatchParameterKeys.TechnicalAccessChange] = new(StringComparer.OrdinalIgnoreCase) { WorkerDispatchModes.Manual, WorkerDispatchModes.AutomaticAfterApproval },
            [WorkerDispatchParameterKeys.AccessModelChange] = new(StringComparer.OrdinalIgnoreCase) { WorkerDispatchModes.Manual, WorkerDispatchModes.AutomaticAfterApproval },
            [AccountRecipientRetentionPolicy.ParameterKey] = new(StringComparer.Ordinal) { AccountRecipientRetentionPolicy.Retire, AccountRecipientRetentionPolicy.Keep }
        };

    private readonly IExternalDirectoryConnectionProbe _directoryProbe;
    private readonly SataxisDbContext _db;
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly IExecutionQueueService _queue;
    private readonly IDemoDataService _demo;
    private readonly IExternalDirectoryConfigurationTester _externalDirectoryTester;
    private readonly IAuditWriter _audit;
    private readonly IConfigurationSecretProtector _secretProtector;
    private readonly AccountNamePolicyValidator _accountNamePolicies;
    private readonly IResourcePermissionEvaluator? _permissions;

    public EnterpriseConfigurationService(
        SataxisDbContext db,
        IExecutionQueueService queue,
        IDemoDataService demo,
        IExternalDirectoryConfigurationTester externalDirectoryTester,
        IAuditWriter audit,
        IConfigurationSecretProtector secretProtector,
        AccountNamePolicyValidator? accountNamePolicies = null,
        ExternalOperationErrorDiagnostics? externalErrors = null,
        IExternalDirectoryConnectionProbe? directoryProbe = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _permissions = permissions;
        _directoryProbe = directoryProbe ?? new ExternalDirectoryConnectionProbe();
        _externalErrors = externalErrors;
        _queue = queue;
        _demo = demo;
        _externalDirectoryTester = externalDirectoryTester;
        _audit = audit;
        _secretProtector = secretProtector;
        _accountNamePolicies = accountNamePolicies ?? new AccountNamePolicyValidator();
    }

    public async Task<EnterpriseConfigurationSnapshotDto> GetSnapshotAsync(
        CancellationToken cancellationToken = default
    )
    {
        var state = await LoadStateAsync(cancellationToken);
        var settings = BuildSafeSettings(state.Rows);
        var worker = await _queue.GetSettingsAsync(cancellationToken);
        var demo = await _demo.GetStatusAsync(cancellationToken);
        var externalDirectory = await BuildExternalDirectoryStatusAsync(settings, cancellationToken);
        var processIdentities = BuildProcessIdentityStatus(settings);
        return new EnterpriseConfigurationSnapshotDto(DateTimeOffset.UtcNow, settings, worker, externalDirectory, processIdentities, demo)
            { RowVersion = state.Version };
    }

    public async Task<EnterpriseConfigurationSnapshotDto> UpdateAsync(
        UpdateEnterpriseConfigurationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        if (_permissions is not null)
            await _permissions.RequireAsync(request.Values.Keys.Select(RequiredPermissionForKey).Distinct(StringComparer.Ordinal), cancellationToken);
        if (request.Values.Keys.Any(IsAccountPolicyKey))
        {
            // La validación aislada se ejecuta antes de adquirir los bloqueos de escritura.
            // UpdateCore vuelve a comprobar la versión completa dentro de la transacción.
            var state = await LoadStateAsync(cancellationToken);
            if (!state.Version.SequenceEqual(request.RowVersion))
                throw new ResourceVersionConflictException("La configuración cambió. Recargue y revise la edición.");
            string Value(string key, string fallback)
            {
                var proposed = request.Values.FirstOrDefault(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                return proposed.Key is not null ? proposed.Value ?? "" : state.Rows.GetValueOrDefault(key)?.Value ?? fallback;
            }
            var expression = Value(AccountNamePolicyResolver.GlobalExpressionKey, "");
            if (!bool.TryParse(Value(AccountNamePolicyResolver.GlobalCaseSensitiveKey, "false"), out var caseSensitive))
                throw new ValidationException("La opción de mayúsculas y minúsculas debe ser verdadera o falsa.");
            if (!string.IsNullOrWhiteSpace(expression))
            {
                try { await _accountNamePolicies.ValidateAsync(new(expression, caseSensitive), cancellationToken); }
                catch (AccountNamePolicyException failure) { throw new ValidationException(failure.Message, failure); }
            }
        }
        await using var directoryChange = request.Values.Keys.Any(IsDirectoryKey)
            ? await ExternalDirectoryChangeLock.AcquireAsync(_db, true, cancellationToken) : null;
        return _db.Database.IsRelational()
            ? await SataxisEfTransaction.ExecuteAsync(_db, ct => UpdateCoreAsync(request, ct), cancellationToken, IsolationLevel.Serializable)
            : await UpdateCoreAsync(request, cancellationToken);
    }

    private static string RequiredPermissionForKey(string key)
    {
        if (key.Equals("SessionTimeoutMinutes", StringComparison.OrdinalIgnoreCase))
            return ConfigurationPermissions.ManageDirectory;
        return Definitions.GetValueOrDefault(key)?.Group switch
        {
            "Security" => ConfigurationPermissions.ManageDirectory,
            "Mail" or "MailTemplates" => ConfigurationPermissions.ManageMail,
            "Governance" => ConfigurationPermissions.ManageGovernance,
            _ => ConfigurationPermissions.UpdateGeneral
        };
    }

    private static bool IsAccountPolicyKey(string key) => key.Equals(AccountNamePolicyResolver.GlobalExpressionKey, StringComparison.OrdinalIgnoreCase)
        || key.Equals(AccountNamePolicyResolver.GlobalCaseSensitiveKey, StringComparison.OrdinalIgnoreCase);

    private async Task<EnterpriseConfigurationSnapshotDto> UpdateCoreAsync(UpdateEnterpriseConfigurationRequest request, CancellationToken cancellationToken)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        if (request.Values.Keys.Any(key => key.Equals(AccountRecipientRetentionPolicy.ParameterKey, StringComparison.OrdinalIgnoreCase)))
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, cancellationToken);
        if (request.Values.Keys.Any(IsDirectoryKey))
        {
            await ExternalDirectoryChangeLock.EnsureHeldAsync(_db, true, cancellationToken);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, cancellationToken);
        }
        var previousDirectory = await ExternalDirectoryConfiguration.ReadStateAsync(_db, cancellationToken);
        var stored = await LoadStateAsync(cancellationToken);
        if (!stored.Version.SequenceEqual(request.RowVersion))
            throw new ResourceVersionConflictException("La configuración cambió. Recargue y revise la edición.");
        var state = await LoadStateAsync(cancellationToken, useTracking: true);
        if (!state.Version.SequenceEqual(request.RowVersion))
            throw new ResourceVersionConflictException("La configuración cambió. Recargue y revise la edición.");
        var rows = state.Rows;
        var previousRetentionMode = rows.GetValueOrDefault(AccountRecipientRetentionPolicy.ParameterKey)?.Value
            ?? AccountRecipientRetentionPolicy.Retire;
        RecipientRetentionReviewReceipt? retentionReview = null;
        var changedKeys = new List<string>();
        var previousSafeValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var currentSafeValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;

        foreach (var pair in request.Values)
        {
            if (!Definitions.TryGetValue(pair.Key, out var definition) || !definition.IsEditable)
            {
                throw new InvalidOperationException($"El parámetro {pair.Key} no existe o no admite edición desde la consola.");
            }

            var incoming = pair.Value;
            var existing = rows.TryGetValue(pair.Key, out var row) ? row : null;
            if (definition.IsSensitive && (string.IsNullOrWhiteSpace(incoming) || string.Equals(incoming, SecretPlaceholder, StringComparison.Ordinal)))
            {
                continue;
            }

            var normalized = NormalizeAndValidate(pair.Key, incoming ?? string.Empty, definition);
            if (pair.Key.Equals(ExternalDirectoryConfiguration.ConnectionKey, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(existing?.Value ?? definition.DefaultValue, normalized, StringComparison.Ordinal))
                await ModelChangeAdmissionGuard.RequireDirectorySelectionAsync(_db, existing?.Value, normalized, cancellationToken);
            if (!string.Equals(existing?.Value, normalized, StringComparison.Ordinal) && IsLogicalAccountRecipientKey(pair.Key)
                && LogicalAccountRecipientPolicy.ReadRecipient(normalized)?.UserId is Guid recipientId
                && await new LogicalAccountIncidentAssignment(_db).FindEligibleAsync(recipientId, cancellationToken) is null)
                throw new ValidationException("El Usuario seleccionado no está habilitado para resolver incidencias de Cuenta.");
            if (definition.IsSensitive)
            {
                if (existing is not null && string.Equals(_secretProtector.Unprotect(existing.Value), normalized, StringComparison.Ordinal))
                    continue;
                normalized = _secretProtector.Protect(normalized);
            }

            if (existing is null && string.Equals(normalized, definition.DefaultValue, StringComparison.Ordinal)) continue;

            if (existing is null)
            {
                if (!definition.IsSensitive)
                {
                    previousSafeValues[pair.Key] = definition.DefaultValue;
                    currentSafeValues[pair.Key] = normalized;
                }
                existing = new SystemParameter
                {
                    Key = pair.Key,
                    Value = normalized,
                    ValueType = definition.ValueType,
                    Group = definition.Group,
                    Description = definition.Description,
                    IsSensitive = definition.IsSensitive,
                    IsEditable = definition.IsEditable
                };
                _db.SystemParameters.Add(existing);
                rows[pair.Key] = existing;
                changedKeys.Add(pair.Key);
                continue;
            }

            if (!string.Equals(existing.Value ?? string.Empty, normalized, StringComparison.Ordinal))
            {
                existing.ValueType = definition.ValueType;
                existing.Group = definition.Group;
                existing.Description = definition.Description;
                existing.IsSensitive = definition.IsSensitive;
                existing.IsEditable = definition.IsEditable;
                if (!definition.IsSensitive)
                {
                    previousSafeValues[pair.Key] = existing.Value ?? definition.DefaultValue;
                    currentSafeValues[pair.Key] = normalized;
                }
                existing.Value = normalized;
                existing.UpdatedAt = now;
                changedKeys.Add(pair.Key);
            }
        }

        ValidateCrossFieldRules(rows);
        if (changedKeys.Any(IsDirectoryKey))
        {
            string Value(string key) => rows.GetValueOrDefault(key)?.Value ?? "";
            var nextDirectory = previousDirectory with
            {
                ConnectionId = Guid.TryParse(Value(ExternalDirectoryConfiguration.ConnectionKey), out var connectionId) ? connectionId : null,
                Enabled = ParseBool(Value("ActiveDirectoryAuthentication"), false),
                SearchBaseDn = Value("ExternalDirectorySearchBaseDn").Trim()
            };
            var changedScope = previousDirectory.ConnectionId != nextDirectory.ConnectionId
                || !string.Equals(previousDirectory.SearchBaseDn, nextDirectory.SearchBaseDn, StringComparison.OrdinalIgnoreCase);
            if (nextDirectory.ConnectionId.HasValue && (nextDirectory.Enabled || previousDirectory.ConnectionId != nextDirectory.ConnectionId))
            {
                var connection = await _db.TechnicalConnections.SingleOrDefaultAsync(x => x.PublicId == nextDirectory.ConnectionId, cancellationToken)
                    ?? throw new ValidationException("La Conexión Técnica seleccionada no existe.");
                if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(TechnicalConnection), connection.Id, cancellationToken))
                    throw new ValidationException("La Conexión Técnica tiene una eliminación pendiente.");
                var options = await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secretProtector, nextDirectory, cancellationToken);
                if (nextDirectory.Enabled && (!previousDirectory.Enabled || changedScope)
                    || previousDirectory.ConnectionId.HasValue && previousDirectory.ConnectionId != nextDirectory.ConnectionId)
                    await _directoryProbe.VerifyAsync(options, cancellationToken);
            }
            if (previousDirectory.Enabled && (!nextDirectory.Enabled || changedScope))
                await ExternalDirectoryConfiguration.InvalidateSessionsAsync(_db, cancellationToken);
        }

        if (changedKeys.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
            if (request.ReviewExistingRecipients && previousRetentionMode == AccountRecipientRetentionPolicy.Keep
                && rows.GetValueOrDefault(AccountRecipientRetentionPolicy.ParameterKey)?.Value == AccountRecipientRetentionPolicy.Retire)
                retentionReview = await AccountRecipientRetentionReviewService.QueueAsync(_db, _queue,
                    await AccountRecipientRetentionReviewService.InheritingConnectorsAsync(_db, cancellationToken), cancellationToken);
            await _audit.WriteAsync(
                "EnterpriseConfigurationUpdated",
                nameof(SystemParameter),
                null,
                oldValues: previousSafeValues.Count == 0 ? null : previousSafeValues,
                newValues: new
                {
                    keys = changedKeys.OrderBy(x => x).ToArray(),
                    values = currentSafeValues,
                    intent = new UpdateIntent(request.Values.Keys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToArray(), changedKeys.ToArray())
                },
                cancellationToken: cancellationToken,
                module: "Configuration",
                category: "Administration",
                severity: "Information",
                message: $"Se actualizaron {changedKeys.Count} parámetros de configuración.");
        }

        return (await GetSnapshotAsync(cancellationToken)) with { RecipientRetentionReview = retentionReview };
    }

    public async Task<ExternalDirectoryTestResultDto> TestExternalDirectoryAsync(
        ExternalDirectoryTestRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _externalDirectoryTester.TestAsync(request, cancellationToken);
        await _audit.WriteAsync(
            "ExternalDirectoryConfigurationTest",
            "ActiveDirectory",
            null,
            newValues: new { result.Succeeded, result.Server, result.Port, result.Domain, result.LatencyMilliseconds },
            result: result.Succeeded ? "Success" : "Failed",
            cancellationToken: cancellationToken,
            module: "Configuration",
            category: "Security",
            severity: result.Succeeded ? "Information" : "Warning",
            message: result.Message);
        return result;
    }

    public async Task<ConfigurationActionResultDto> TestMailAsync(
        MailTestRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var recipient = (request.Recipient ?? string.Empty).Trim();
        if (!MailAddress.TryCreate(recipient, out var recipientAddress))
        {
            throw new ValidationException("Ingrese un destinatario válido para la prueba de correo.");
        }

        var rows = await LoadRowsAsync(cancellationToken);
        string Value(
            string key
        )
        {
            return rows.TryGetValue(key, out var row) ? row.Value ?? string.Empty : Definitions[key].DefaultValue;
        }

        var host = Value("MailSmtpHost").Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new InvalidOperationException("Configure el servidor SMTP antes de enviar la prueba.");
        }

        if (!int.TryParse(Value("MailSmtpPort"), out var port) || port is < 1 or > 65535)
            throw new ValidationException("El puerto SMTP debe estar entre 1 y 65535.");
        var fromAddress = Value("MailFromAddress").Trim();
        if (!MailAddress.TryCreate(fromAddress, out _))
        {
            throw new ValidationException("Configure una dirección de correo válida para el remitente.");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(fromAddress, Value("MailFromName").Trim()),
            Subject = "Prueba de configuración SATAxis",
            Body = $"La configuración SMTP de SATAxis fue validada el {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}.",
            IsBodyHtml = false
        };
        message.To.Add(recipientAddress);

        using var client = new SmtpClient(host, port)
        {
            EnableSsl = ParseBool(Value("MailSmtpUseSsl"), true),
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false
        };

        var smtpUser = Value("MailSmtpUser").Trim();
        if (!string.IsNullOrWhiteSpace(smtpUser))
        {
            client.Credentials = new NetworkCredential(smtpUser, _secretProtector.Unprotect(Value("MailSmtpPassword")));
        }

        cancellationToken.ThrowIfCancellationRequested();
        ConfigurationActionResultDto result;
        try
        {
            if (_externalErrors is null) await client.SendMailAsync(message);
            else await _externalErrors.RunAsync(new("SMTP", "Enviar correo de prueba", host),
                () => client.SendMailAsync(message), client.Credentials is NetworkCredential credential ? [credential.Password] : []);
            result = new(true, $"Correo de prueba enviado a {recipient}.", DateTimeOffset.UtcNow);
        }
        catch (SmtpException exception)
        {
            var explanation = exception.GetBaseException() is SocketException
                ? "No se pudo conectar con el servidor SMTP. Revise el servidor, el puerto y la conectividad."
                : "El servidor SMTP no pudo completar el envío. Revise TLS, la autenticación y las direcciones de remitente y destinatario. Consulte el diagnóstico técnico de la prueba para conocer el rechazo del servidor.";
            result = new(false, explanation, DateTimeOffset.UtcNow);
        }
        await _audit.WriteAsync(
            "MailConfigurationTest",
            "SMTP",
            null,
            newValues: new { recipient, host, port, result.Succeeded },
            result: result.Succeeded ? "Success" : "Failed",
            cancellationToken: cancellationToken,
            module: "Configuration",
            category: "Notifications",
            severity: result.Succeeded ? "Information" : "Error",
            message: result.Message);
        return result;
    }

    private async Task<Dictionary<string, SystemParameter>> LoadRowsAsync(
        CancellationToken cancellationToken,
        bool useTracking = false
    )
    {
        return (await LoadStateAsync(cancellationToken, useTracking)).Rows;
    }

    private async Task<(Dictionary<string, SystemParameter> Rows, byte[] Version)> LoadStateAsync(CancellationToken cancellationToken, bool useTracking = false)
    {
        IQueryable<SystemParameter> query = _db.SystemParameters.IgnoreQueryFilters();
        if (!useTracking)
        {
            query = query.AsNoTracking();
        }
        var keys = Definitions.Keys.ToArray();
        var rows = await query.Where(x => keys.Contains(x.Key)).ToListAsync(cancellationToken);
        // SQL Server asigna rowversion creciente. Incluir bajas lógicas evita reutilizar
        // una base anterior al eliminar la última fila modificada del agregado.
        var version = new byte[8];
        foreach (var row in rows)
            if (row.RowVersion.Length == 8 && row.RowVersion.AsSpan().SequenceCompareTo(version) > 0)
                version = row.RowVersion.ToArray();
        var activeRows = rows.Where(row => !row.IsDeleted)
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt).First(),
                StringComparer.OrdinalIgnoreCase);
        return (activeRows, version);
    }

    private static IReadOnlyDictionary<string, ConfigurationValueDto> BuildSafeSettings(
        IReadOnlyDictionary<string, SystemParameter> rows
    )
    {
        var result = new Dictionary<string, ConfigurationValueDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in Definitions)
        {
            rows.TryGetValue(pair.Key, out var row);
            var rawValue = row?.Value ?? pair.Value.DefaultValue;
            result[pair.Key] = new ConfigurationValueDto(
                pair.Key,
                pair.Value.IsSensitive ? string.Empty : rawValue,
                !string.IsNullOrWhiteSpace(rawValue),
                pair.Value.ValueType,
                pair.Value.IsSensitive,
                pair.Value.Description,
                pair.Value.Group,
                pair.Value.IsEditable)
            {
                RequiredWritePermission = pair.Value.IsEditable ? RequiredPermissionForKey(pair.Key) : null
            };
        }
        return result;
    }

    private async Task<ExternalDirectoryStatusDto> BuildExternalDirectoryStatusAsync(
        IReadOnlyDictionary<string, ConfigurationValueDto> settings, CancellationToken token)
    {
        string Value(string key) => settings.TryGetValue(key, out var value) ? value.Value : "";
        var state = new ExternalDirectoryState(Guid.TryParse(Value(ExternalDirectoryConfiguration.ConnectionKey), out var id) ? id : null,
            ParseBool(Value("ActiveDirectoryAuthentication"), false), Value("ExternalDirectorySearchBaseDn"),
            ParseBool(Value("ResolveExternalGroups"), true), ParseBool(Value("ExternalDirectoryAutoProvisionUsers"), false), "");
        var options = new ActiveDirectoryOptions();
        try { options = await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secretProtector, state, token, includeSecrets: false); }
        catch (ValidationException) { /* La ficha conserva la referencia para permitir corregirla. */ }
        return new(state.Enabled, options.TechnicalConnectionId.HasValue && options.Server.Length > 0,
            "ActiveDirectory", options.Server, options.Port, options.UseSsl, options.Domain, state.SearchBaseDn,
            options.BindCredentialConfigured, state.ResolveGroups, state.AutoProvisionUsers,
            state.ConnectionId, options.ConnectionCode, options.ConnectionName);
    }

    private static bool IsDirectoryKey(string key) => key.Equals("ActiveDirectoryAuthentication", StringComparison.OrdinalIgnoreCase)
        || key.Equals(ExternalDirectoryConfiguration.ConnectionKey, StringComparison.OrdinalIgnoreCase)
        || key.Equals("ExternalDirectorySearchBaseDn", StringComparison.OrdinalIgnoreCase);

    private static ProcessIdentityStatusDto BuildProcessIdentityStatus(
        IReadOnlyDictionary<string, ConfigurationValueDto> settings
    )
    {
        string Value(
            string key,
            string fallback = ""
        )
        {
            return settings.TryGetValue(key, out var item) && !string.IsNullOrWhiteSpace(item.Value)
                ? item.Value.Trim()
                : fallback;
        }

        var sqlAuthMode = Value("RuntimeIdentity.Sql.AuthMode", Value("Database.RuntimeAuthMode", "SQL"));
        var sqlUser = Value("RuntimeIdentity.Sql.User", Value("Database.RuntimeUser", "sataxis_runtime"));
        var credentialSource = Value("RuntimeIdentity.Sql.SecretSource", "GeneratedLocal");
        var apiMode = Value("RuntimeIdentity.Api.Mode", "Cuenta virtual");
        var apiUser = Value("RuntimeIdentity.Api.User", "NT SERVICE\\SATAxisApi");
        var workerMode = Value("RuntimeIdentity.Worker.Mode", Value("Worker.ServiceIdentityMode", "LocalSystem"));
        var workerUser = Value("RuntimeIdentity.Worker.User", "NT AUTHORITY\\SYSTEM");
        var providerEnabled = ParseBool(
            Value("RuntimeIdentity.CredentialProvider.Enabled", Value("CredentialProvider.Enabled", "false")),
            false);
        var provider = Value("RuntimeIdentity.CredentialProvider.Type", Value("CredentialProvider.Type", "Ninguno"));
        var providerEndpoint = Value("RuntimeIdentity.CredentialProvider.Endpoint", Value("CredentialProvider.Endpoint"));
        var providerVault = Value("RuntimeIdentity.CredentialProvider.Vault", Value("CredentialProvider.Vault"));
        var storageMode = Value("RuntimeIdentity.CredentialProvider.StorageMode", Value("CredentialStorage.Mode", "DPAPI de máquina"));
        var lastChangedRaw = Value("RuntimeIdentity.LastChangedAt");
        DateTimeOffset? lastChangedAt = DateTimeOffset.TryParse(lastChangedRaw, out var parsedChangedAt) ? parsedChangedAt : null;

        var sqlConfigured = sqlAuthMode.Contains("Windows", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(sqlUser);
        var configured = sqlConfigured
            && !string.IsNullOrWhiteSpace(apiMode)
            && !string.IsNullOrWhiteSpace(workerMode);

        return new ProcessIdentityStatusDto(
            configured,
            configured ? "Configured" : "NeedsReview",
            sqlAuthMode,
            sqlUser,
            credentialSource,
            Value("RuntimeIdentity.Sql.CredentialReference"),
            apiMode,
            apiUser,
            workerMode,
            workerUser,
            providerEnabled,
            provider,
            providerEndpoint,
            providerVault,
            storageMode,
            Value("RuntimeIdentity.CredentialProvider.AdapterPath"),
            Value("RuntimeIdentity.ReceiptPath", @"C:\ProgramData\SATAxis\Secure\process-identities.json"),
            lastChangedAt,
            Value("RuntimeIdentity.MaintenanceToolPath", @"C:\inetpub\SATAxis\tools\Manage-SATAxisRuntime.ps1"),
            RuntimeDdlAllowed: false,
            SchemaAuthority: "SATAxis.DbInstaller");
    }

    private static string NormalizeAndValidate(
        string key,
        string value,
        ParameterDefinition definition
    )
    {
        if (key.Equals(AccountNamePolicyResolver.GlobalExpressionKey, StringComparison.OrdinalIgnoreCase))
        {
            if (value.Length > AccountNamePolicyTemplate.MaximumExpressionLength)
                throw new ValidationException("La expresión de nombres supera la longitud máxima admitida.");
            return string.IsNullOrWhiteSpace(value) ? "" : value;
        }
        var clean = value.Trim();
        if (key.Equals(NotificationEmailPreparation.PublicBaseUrlKey, StringComparison.OrdinalIgnoreCase) && clean.Length > 0)
        {
            _ = NotificationEmailPreparation.PublicUrl(clean, "/");
            return clean.TrimEnd('/');
        }
        var template = EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Campaign, EmailTemplateCatalog.Report])
            .FirstOrDefault(x => key.Equals(x.SubjectParameter, StringComparison.OrdinalIgnoreCase) || key.Equals(x.BodyParameter, StringComparison.OrdinalIgnoreCase));
        if (template is not null)
        {
            EmailTemplateRenderer.Validate(clean, EmailTemplateCatalog.AllowedVariables(template));
            if (key.Equals(template.SubjectParameter, StringComparison.OrdinalIgnoreCase) && clean.Any(char.IsControl))
                throw new InvalidOperationException("El asunto del correo no admite caracteres de control ni saltos de línea.");
            if (key.Equals(template.BodyParameter, StringComparison.OrdinalIgnoreCase)) clean = EmailTemplateRenderer.Sanitize(clean);
        }
        if (key.StartsWith("MailTemplate", StringComparison.OrdinalIgnoreCase) && key.EndsWith("Body", StringComparison.OrdinalIgnoreCase))
            clean = EmailTemplateRenderer.Sanitize(clean);
        if (key.Equals("MailTemplateFooter", StringComparison.OrdinalIgnoreCase))
            clean = EmailTemplateRenderer.NormalizeFooter(clean);
        if (key.Equals(LogicalAccountRecipientPolicy.ExistingLinkKey, StringComparison.OrdinalIgnoreCase))
            return clean switch
            {
                LogicalAccountRecipientPolicy.AutomaticLink => LogicalAccountRecipientPolicy.AutomaticLink,
                LogicalAccountRecipientPolicy.ExplicitLink => LogicalAccountRecipientPolicy.ExplicitLink,
                _ => throw new ValidationException("Seleccione un modo válido para vincular una Cuenta existente.")
            };
        if (key.Equals(LogicalAccountRecipientPolicy.ActionKey, StringComparison.OrdinalIgnoreCase))
            return clean switch
            {
                LogicalAccountRecipientPolicy.AssignIncident => LogicalAccountRecipientPolicy.AssignIncident,
                LogicalAccountRecipientPolicy.AttemptAutomatic => LogicalAccountRecipientPolicy.AttemptAutomatic,
                _ => throw new ValidationException("Seleccione una acción válida para resolver Cuentas faltantes.")
            };
        if (IsLogicalAccountRecipientKey(key))
        {
            var recipient = LogicalAccountRecipientPolicy.ReadRecipient(clean)
                ?? throw new ValidationException("Seleccione una responsabilidad o un Usuario válido para resolver las incidencias de Cuenta.");
            return recipient.UserId is Guid userId ? $"User:{userId:D}" : recipient.Source.ToString();
        }
        if (string.Equals(definition.ValueType, "Boolean", StringComparison.OrdinalIgnoreCase))
        {
            if (!bool.TryParse(clean, out var parsed))
            {
                throw new InvalidOperationException($"{key} debe ser true o false.");
            }
            return parsed ? "true" : "false";
        }

        if (NumericRanges.TryGetValue(key, out var range))
        {
            if (!int.TryParse(clean, out var parsed) || parsed < range.Min || parsed > range.Max)
            {
                throw new InvalidOperationException($"{key} debe estar entre {range.Min} y {range.Max}.");
            }
            return parsed.ToString();
        }

        if (AllowedValues.TryGetValue(key, out var allowed) && !allowed.Contains(clean))
        {
            throw new InvalidOperationException($"Valor no permitido para {key}.");
        }

        if (string.Equals(key, SystemTimeZoneParameter.Key, StringComparison.OrdinalIgnoreCase))
        {
            return SystemTimeZoneConversion.Resolve(clean).Id;
        }

        if (string.Equals(key, ExternalDirectoryConfiguration.ConnectionKey, StringComparison.OrdinalIgnoreCase) && clean.Length > 0 && !Guid.TryParse(clean, out _))
        {
            throw new InvalidOperationException("La Conexión Técnica debe identificarse mediante un PublicId válido.");
        }

        if ((string.Equals(key, "MailFromAddress", StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(clean))
        {
            _ = new MailAddress(clean);
        }

        var mailContent = key.Equals("MailTemplateFooter", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("MailTemplate", StringComparison.OrdinalIgnoreCase) && key.EndsWith("Body", StringComparison.OrdinalIgnoreCase);
        var maxLength = mailContent ? EmailInlineImages.MaximumFieldLength : string.Equals(definition.ValueType, "LongText", StringComparison.OrdinalIgnoreCase) ? 50000 : 4000;
        if (clean.Length > maxLength)
        {
            throw new InvalidOperationException($"{key} supera la longitud máxima permitida.");
        }
        return clean;
    }

    private static bool IsLogicalAccountRecipientKey(string key)
        => key.Equals(LogicalAccountRecipientPolicy.PrimaryKey, StringComparison.OrdinalIgnoreCase)
            || key.Equals(LogicalAccountRecipientPolicy.FallbackKey, StringComparison.OrdinalIgnoreCase);

    private static void ValidateCrossFieldRules(
        IReadOnlyDictionary<string, SystemParameter> rows
    )
    {
        string Value(
            string key
        )
        {
            return rows.TryGetValue(key, out var row) ? row.Value ?? string.Empty : Definitions[key].DefaultValue;
        }

        var allowInternalUsers = ParseBool(Value("AllowInternalUsers"), true);
        var allowExternalUsers = ParseBool(Value("AllowExternalUsers"), true);
        var activeDirectoryEnabled = ParseBool(Value("ActiveDirectoryAuthentication"), false);

        if (!allowInternalUsers && !allowExternalUsers)
        {
            throw new InvalidOperationException("Debe mantener habilitado al menos un método de acceso: usuarios internos o usuarios externos.");
        }

        if (activeDirectoryEnabled && !allowExternalUsers)
        {
            throw new InvalidOperationException("Para activar Active Directory también debe habilitar el acceso de usuarios externos.");
        }

        if (activeDirectoryEnabled && (!Guid.TryParse(Value(ExternalDirectoryConfiguration.ConnectionKey), out _) || string.IsNullOrWhiteSpace(Value("ExternalDirectorySearchBaseDn"))))
        {
            throw new InvalidOperationException("Para activar Active Directory seleccione una Conexión Técnica AD y configure la Base DN.");
        }

        if (ParseBool(Value("MailEnabled"), false))
        {
            _ = NotificationEmailPreparation.PublicUrl(Value(NotificationEmailPreparation.PublicBaseUrlKey), "/");
            if (string.IsNullOrWhiteSpace(Value("MailSmtpHost")))
            {
                throw new InvalidOperationException("Para activar el correo debe configurar el servidor SMTP.");
            }
            if (string.IsNullOrWhiteSpace(Value("MailFromAddress")))
            {
                throw new InvalidOperationException("Para activar el correo debe configurar la dirección remitente.");
            }
        }
    }

    private static bool ParseBool(
        string? value,
        bool defaultValue
    )
    {
        return bool.TryParse(value, out var parsed) ? parsed : defaultValue;
    }

    private sealed record ParameterDefinition(
        string DefaultValue,
        string ValueType,
        string Group,
        string Description,
        bool IsSensitive,
        bool IsEditable
    );
}
