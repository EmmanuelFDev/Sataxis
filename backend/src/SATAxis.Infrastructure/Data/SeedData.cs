using SATAxis.Application.Notifications;
using SATAxis.Application.TestData.Sets.Default;
using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Application.TestData;

namespace SATAxis.Infrastructure.Data;

public static class SeedData
{
    public static async Task InitializeAsync(
        SataxisDbContext db,
        IPasswordHasher passwordHasher,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken = default
    )
    {
        // La contraseña de bootstrap se usa únicamente para crear el primer
        // administrador. En instalaciones productivas el instalador la elimina
        // del archivo de configuración después de validar el login. Los reinicios
        // posteriores deben mantener la contraseña elegida por el administrador.
        var seedPassword = configuration["SATAxis:SeedPassword"] ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_PASSWORD");

        var seedAdminUsername = NormalizeLoginName(configuration["SATAxis:SeedAdmin:Username"] ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_ADMIN_USERNAME") ?? "superadmin", "superadmin");
        var seedAdminEmail = NormalizeEmail(configuration["SATAxis:SeedAdmin:Email"] ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_ADMIN_EMAIL") ?? "superadmin@iam.local", "superadmin@iam.local");
        var seedAdminDisplayName = NormalizeDisplayName(configuration["SATAxis:SeedAdmin:DisplayName"] ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_ADMIN_DISPLAY_NAME") ?? "Super Administrador SATAxis");

        var workerThreads = NormalizeNumber(configuration["SATAxis:Worker:BootstrapMaxThreads"] ?? configuration["SATAxis:Worker:Threads"], "4", 1, 32);
        var certificationConcurrency = NormalizeNumber(configuration["SATAxis:Worker:Queues:certification:MaxConcurrency"], "2", 1, 32);
        var remediationConcurrency = NormalizeNumber(configuration["SATAxis:Worker:Queues:platform-remediation:MaxConcurrency"], "2", 1, 32);
        var workerPollingSeconds = NormalizeNumber(configuration["SATAxis:Worker:BootstrapPollIntervalSeconds"] ?? configuration["SATAxis:Worker:PollIntervalSeconds"], "20", 1, 300);

        logger.LogInformation("Verificando el catálogo inicial de SATAxis sin duplicar registros. Los datos de negocio permanecen vacíos por defecto.");

        var superAdministratorRole = await EnsureSysRoleAsync(db, SysRoleCodes.SuperAdministrator, "Super Administrador", "Administra toda la plataforma.", logger, cancellationToken);
        var iamAdministratorRole = await EnsureSysRoleAsync(db, SysRoleCodes.IamAdministrator, "Administrador IAM / Seguridad", "Administra catalogos, matrices y certificaciones.", logger, cancellationToken);
        var applicationOwnerRole = await EnsureSysRoleAsync(db, SysRoleCodes.ApplicationOwner, "Responsable de aplicación", "Gobierna Aplicaciones, responsables, Roles Técnicos y modelos de acceso.", logger, cancellationToken);
        await EnsureSysRoleAsync(db, SysRoleCodes.AreaManager, "Manager / Responsable de Area", "Certifica accesos del equipo.", logger, cancellationToken);
        var certifierRole = await EnsureSysRoleAsync(db, SysRoleCodes.Certifier, "Certificador", "Revisa items asignados.", logger, cancellationToken);
        var remediatorRole = await EnsureSysRoleAsync(db, SysRoleCodes.Remediator, "Remediador", "Ejecuta tareas de remediacion manual o dry-run automatico.", logger, cancellationToken);
        var auditorRole = await EnsureSysRoleAsync(db, SysRoleCodes.Auditor, "Auditor", "Solo lectura, auditoria y evidencias.", logger, cancellationToken);
        var connectorOperatorRole = await EnsureSysRoleAsync(db, SysRoleCodes.ConnectorOperator, "Operador de Conectores", "Ejecuta sincronizaciones y revisa logs tecnicos.", logger, cancellationToken);
        var readOnlyRole = await EnsureSysRoleAsync(db, SysRoleCodes.ReadOnlyUser, "Usuario Consulta", "Solo lectura limitada.", logger, cancellationToken);

        var seedAdmin = await EnsureLocalSysUserAsync(db, passwordHasher, seedAdminUsername, seedAdminEmail, seedAdminDisplayName, seedPassword, shouldResetPassword: false, logger, cancellationToken);
        await EnsureSysUserRoleAsync(db, seedAdmin.Id, superAdministratorRole.Id, logger, cancellationToken);

        var sysUsers = await EnsureSysGroupAsync(db, "SATAXIS_USERS", "Usuarios habilitados para SATAxis", "Grupo base de acceso a la herramienta.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var sataxisAdministrators = await EnsureSysGroupAsync(db, "SATAXIS_ADMINISTRATORS", "Administradores SATAxis", "Grupo local con administracion completa de la herramienta.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var sataxisCertifiers = await EnsureSysGroupAsync(db, "SATAXIS_CERTIFIERS", "Certificadores SATAxis", "Grupo local para responsables que revisan y certifican accesos.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var sataxisAuditors = await EnsureSysGroupAsync(db, "SATAXIS_AUDITORS", "Auditores SATAxis", "Grupo local de consulta, auditoria y evidencias.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var appGovernors = await EnsureSysGroupAsync(db, "SATAXIS_APPLICATION_GOVERNORS", "Gobierno de aplicaciones SATAxis", "Gobierno de Aplicaciones y Roles Técnicos.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var roleSecurityManagers = await EnsureSysGroupAsync(db, "SATAXIS_ROLE_SECURITY_MANAGERS", "Administradores de roles y permisos SATAxis", "Administración de roles, permisos y mapeos.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var accessAssigners = await EnsureSysGroupAsync(db, "SATAXIS_ACCESS_ASSIGNERS", "Asignadores de accesos SATAxis", "Asignación de roles y permisos.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var accessRemovers = await EnsureSysGroupAsync(db, "SATAXIS_ACCESS_REMOVERS", "Revocadores de accesos SATAxis", "Revocación de roles y permisos.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var connectorOperators = await EnsureSysGroupAsync(db, "SATAXIS_CONNECTOR_OPERATORS", "Operadores de conectores SATAxis", "Operación de conectores.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);
        var auditViewers = await EnsureSysGroupAsync(db, "SATAXIS_AUDIT_VIEWERS", "Auditores de trazabilidad SATAxis", "Consulta de auditoría, logs y evidencias.", SysGroupSources.Internal, string.Empty, logger, cancellationToken);

        await EnsureSysGroupRoleAsync(db, sysUsers.Id, readOnlyRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, sataxisAdministrators.Id, superAdministratorRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, sataxisCertifiers.Id, certifierRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, sataxisAuditors.Id, auditorRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, appGovernors.Id, applicationOwnerRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, roleSecurityManagers.Id, iamAdministratorRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, accessAssigners.Id, remediatorRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, accessRemovers.Id, remediatorRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, connectorOperators.Id, connectorOperatorRole.Id, logger, cancellationToken);
        await EnsureSysGroupRoleAsync(db, auditViewers.Id, auditorRole.Id, logger, cancellationToken);

        await EnsureSystemParameterAsync(db, "BusinessSeedMode", "EmptyByDefault", "String", "Seed", "La base de negocio inicia limpia.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, SystemTimeZoneParameter.Key, TimeZoneInfo.Local.Id, "String", "General", "Zona horaria general capturada durante la instalación y usada por la API, el Worker, las programaciones y las fechas visibles.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "AllowInternalUsers", "true", "Boolean", "Authentication", "Usuarios internos habilitados.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "AllowExternalUsers", "true", "Boolean", "Authentication", "Usuarios externos habilitados.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ActiveDirectoryAuthentication", "false", "Boolean", "Authentication", "Habilita validación externa contra Active Directory.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ResolveExternalGroups", "true", "Boolean", "Authentication", "Lee los grupos externos del usuario y los compara contra grupos definidos en SATAxis para calcular permisos internos.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExternalDirectoryTechnicalConnectionId", "", "String", "Authentication", "Conexión Técnica global de autenticación AD.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExternalDirectorySessionRevision", "initial", "String", "Authentication", "Versión interna de sesiones AD.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "ExternalDirectorySearchBaseDn", "", "String", "Authentication", "Base DN usada para localizar usuarios y grupos.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExternalDirectoryAutoProvisionUsers", "false", "Boolean", "Authentication", "Crea automáticamente el Usuario del Sistema después de validarlo externamente.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "AuthorizationModel", "DirectRolesAndGroups", "String", "Authentication", "Permisos internos por roles directos y por grupos internos o externos.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, WorkerDispatchParameterKeys.TechnicalAccessChange, WorkerDispatchModes.AutomaticAfterApproval, "String", "Governance", "Modo de despacho al Worker para cambios de acceso técnico después de completar aprobaciones.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, WorkerDispatchParameterKeys.AccessModelChange, WorkerDispatchModes.AutomaticAfterApproval, "String", "Governance", "Modo de despacho al Worker para cambios gobernados del modelo después de completar aprobaciones.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueue.LegacyConfigurationMigrated", "true", "Boolean", "Worker", "La configuración de procesos de certificación/remediación fue centralizada en procesamiento batch / Worker.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueuePaused", "false", "Boolean", "Worker", "Pausa global del procesamiento batch: finaliza lo que está corriendo y no toma nuevas ejecuciones hasta reactivar.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueueWorkerThreads", workerThreads, "Number", "Worker", "Threads globales activos del SATAxis Worker.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueuePollingSeconds", workerPollingSeconds, "Number", "Worker", "Intervalo de lectura de cola en segundos.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueueLockMinutes", "10", "Number", "Worker", "Minutos de bloqueo lógico de un trabajo tomado por el Worker.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueueEnabledQueues", string.Join(',', ExecutionQueueNames.All), "String", "Worker", "Colas habilitadas para procesamiento batch.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueueSettingsSchemaVersion", "259", "Number", "Worker", "Versión del contrato de colas batch SATAxis.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "ExecutionQueueItemLogLevel", "Information", "String", "Worker", "Nivel operativo de log del Worker.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueueSettingsVersion", "1", "Number", "Worker", "Versión lógica de configuración del Worker para recarga dinámica.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueue.Queue.certification.MaxConcurrency", certificationConcurrency, "Number", "Worker", "Concurrencia máxima de la cola certification.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueue.Queue.platform-remediation.MaxConcurrency", remediationConcurrency, "Number", "Worker", "Concurrencia máxima de la cola platform-remediation.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueue.Queue.iam-access.MaxConcurrency", "3", "Number", "Worker", "Concurrencia máxima de altas/bajas/asignaciones IAM.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueue.Queue.imports.MaxConcurrency", "1", "Number", "Worker", "Concurrencia máxima de importaciones batch.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ExecutionQueue.Queue.reports.MaxConcurrency", "1", "Number", "Worker", "Concurrencia máxima de reportes batch.", logger, cancellationToken);
        await EnsureWorkerQueueParameterDefaultsAsync(db, logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "DefaultLanguage", "es", "String", "Interface", "Idioma inicial sugerido para la interfaz.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "DemoDataLoaded", "false", "Boolean", "TestData", "Indica si existe un conjunto de datos de prueba administrado por SATAxis.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "DemoModeEnabled", "false", "Boolean", "TestData", "Indica si el conjunto de datos de prueba está visible y activo.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "DemoDataScenarioRevision", TestDataScenarioPolicy.ScenarioRevision.ToString(), "Number", "TestData", "Revisión del escenario administrado de datos de prueba.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "TestDataSetIdentifier", string.Empty, "String", "TestData", "Identificador del set de datos de prueba administrado.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "DemoDataLoadedAt", "", "String", "TestData", "Fecha de carga del conjunto de datos de prueba.", logger, cancellationToken, isEditable: false);
        await EnsureSystemParameterAsync(db, "DemoDataManifest", "", "LongText", "TestData", "Manifiesto interno de los registros de prueba administrados por SATAxis.", logger, cancellationToken, isSensitive: true, isEditable: false);

        await EnsureSystemParameterAsync(db, "MailEnabled", "false", "Boolean", "Mail", "Habilita el envío de notificaciones operativas por correo.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailFromAddress", "sataxis@example.local", "String", "Mail", "Dirección remitente de notificaciones SATAxis.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailFromName", "SATAxis", "String", "Mail", "Nombre visible del remitente de notificaciones.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailSmtpHost", "", "String", "Mail", "Servidor SMTP corporativo.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailSmtpPort", "587", "Number", "Mail", "Puerto SMTP.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailSmtpUseSsl", "true", "Boolean", "Mail", "Usar SSL/TLS para SMTP.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailSmtpUser", "", "String", "Mail", "Usuario SMTP opcional.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailSmtpPassword", "", "Protected", "Mail", "Password SMTP protegido por la política de instalación.", logger, cancellationToken, isSensitive: true);
        await EnsureSystemParameterAsync(db, "MailDefaultRecipients", "", "String", "Mail", "Destinatarios operativos por defecto separados por punto y coma.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateFooter", "SATAxis", "LongText", "MailTemplates", "Pie institucional para notificaciones; admite formato e imágenes insertadas desde el editor.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateDefaultSubject", "Notificación SATAxis", "String", "Mail", "Asunto base para notificaciones operativas.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateDefaultBody", "{message}", "LongText", "Mail", "Cuerpo base para notificaciones operativas. Tokens: {message}, {jobType}, {queueName}, {correlationId}.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateNotificationSubject", "Notificación operativa SATAxis", "String", "Mail", "Asunto para avisos operativos del Worker.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateNotificationBody", "<p>{message}</p><p><strong>Proceso:</strong> {jobType}<br/><strong>Cola:</strong> {queueName}</p>", "LongText", "Mail", "Cuerpo para avisos operativos. Tokens: {message}, {jobType}, {queueName}, {correlationId}.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "ApplicationPublicBaseUrl", "", "String", "Mail", "URL pública de SATAxis para los enlaces de correo.", logger, cancellationToken);
        await EnsureBusinessEmailTemplatesAsync(db, logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateErrorSubject", "Alerta operativa SATAxis", "String", "Mail", "Asunto para alertas operativas.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "MailTemplateErrorBody", "Se registró un evento que requiere atención: {message}", "LongText", "Mail", "Cuerpo para alertas operativas. Tokens: {message}, {jobType}, {queueName}, {correlationId}.", logger, cancellationToken);
        await EnsureSystemParameterAsync(db, "SessionTimeoutMinutes", "480", "Number", "Security", "Minutos de vigencia de la sesion de usuario.", logger, cancellationToken);

        logger.LogInformation("Seed base catalog only: technical platforms, connectors and scheduled processes are not created on clean install.");
    }

    internal static async Task EnsureBusinessEmailTemplatesAsync(SataxisDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        foreach (var template in EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Campaign, EmailTemplateCatalog.Report]))
        {
            await EnsureSystemParameterAsync(db, template.SubjectParameter, template.DefaultSubject, "String", "MailTemplates", "Asunto: " + template.Label, logger, cancellationToken);
            await EnsureSystemParameterAsync(db, template.BodyParameter, template.DefaultBody, "LongText", "MailTemplates", "Cuerpo HTML: " + template.Label, logger, cancellationToken);
            var body = await db.SystemParameters.SingleAsync(x => !x.IsDeleted && x.Key == template.BodyParameter, cancellationToken);
            if (body.Value == EmailTemplateCatalog.PreviousDefaultBody)
            {
                body.Value = template.DefaultBody;
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Plantilla de correo {Key}: actualizado el cuerpo predeterminado anterior; las personalizaciones se conservan.", template.Key);
            }
        }
    }

    private static string NormalizeNumber(
        string? configured,
        string fallback,
        int min,
        int max
    )
    {
        if (!int.TryParse(configured, out var value))
        {
            return fallback;
        }
        return Math.Clamp(value, min, max).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string NormalizeLoginName(
        string? configured,
        string fallback
    )
    {
        var value = string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        return value.Length == 0 ? fallback : value;
    }

    private static string NormalizeEmail(
        string? configured,
        string fallback
    )
    {
        var value = string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        return value.Length == 0 ? fallback : value;
    }

    private static string NormalizeDisplayName(
        string? configured
    )
    {
        var value = string.IsNullOrWhiteSpace(configured) ? "Super Administrador SATAxis" : configured.Trim();
        return value.Length == 0 ? "Super Administrador SATAxis" : value;
    }


    private static async Task<SysRole> EnsureSysRoleAsync(
        SataxisDbContext db,
        string code,
        string name,
        string description,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        var normalizedCode = code.Trim();
        var role = await db.SysRoles.FirstOrDefaultAsync(x => !x.IsDeleted && x.Code == normalizedCode, cancellationToken);
        if (role is null)
        {
            role = new SysRole
            {
                PublicId = TestDataPublicIds.For<SysRole>(normalizedCode),
                Code = normalizedCode,
                Name = name,
                Description = description,
                IsSystemRole = true,
                IsActive = true
            };
            db.SysRoles.Add(role);
            foreach (var key in ResourcePermissionCatalog.InitialPermissions(normalizedCode))
                db.SysRoleResourcePermissions.Add(new SysRoleResourcePermission { Role = role, PermissionKey = key });
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Seed creado: Rol de acceso del Sistema {Code}.", normalizedCode);
            return role;
        }

        if (!role.IsSystemRole)
        {
            role.IsSystemRole = true;
            await db.SaveChangesAsync(cancellationToken);
        }
        logger.LogInformation("Seed omitido: Rol de acceso del Sistema {Code} ya existia y se conservó sin reactivarlo ni sobrescribirlo.", normalizedCode);
        return role;
    }

    private static async Task<SysUser> EnsureLocalSysUserAsync(
        SataxisDbContext db,
        IPasswordHasher passwordHasher,
        string username,
        string email,
        string displayName,
        string? seedPassword,
        bool shouldResetPassword,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        var normalizedUsername = username.Trim().ToLowerInvariant();
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await db.SysUsers.FirstOrDefaultAsync(x => !x.IsDeleted && (
            x.Username.ToLower() == normalizedUsername ||
            x.Email.ToLower() == normalizedEmail),
            cancellationToken);

        var created = false;
        if (user is null)
        {
            if (string.IsNullOrWhiteSpace(seedPassword))
            {
                throw new InvalidOperationException("Configure SATAxis:SeedPassword or SATAXIS_SEED_PASSWORD para crear el administrador inicial.");
            }

            user = new SysUser
            {
                PublicId = TestDataPublicIds.For<SysUser>(normalizedUsername),
                Username = username.Trim(),
                Email = email.Trim(),
                DisplayName = displayName,
                UserType = SysUserTypes.Internal,
                AuthenticationSource = SysAuthenticationSources.Internal,
                PasswordHash = passwordHasher.HashPassword(seedPassword),
                PasswordMetadata = "PBKDF2-SHA256",
                IsActive = true
            };
            db.SysUsers.Add(user);
            created = true;
        }
        else
        {
            // El seed sólo asegura existencia. El estado y los datos administrados se conservan.
            if (shouldResetPassword || string.IsNullOrWhiteSpace(user.PasswordHash))
            {
                if (string.IsNullOrWhiteSpace(seedPassword))
                {
                    throw new InvalidOperationException("El administrador inicial no tiene contraseña y no se configuró una contraseña de bootstrap.");
                }

                user.PasswordHash = passwordHasher.HashPassword(seedPassword);
                user.PasswordMetadata = "PBKDF2-SHA256";
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(created ? "Seed creado: usuario {Username}." : "Seed omitido: usuario {Username} ya existia y se conservó sin reactivarlo ni sobrescribirlo.", username.Trim());
        return user;
    }

    private static async Task EnsureSysUserRoleAsync(
        SataxisDbContext db,
        long sysUserId,
        long sysRoleId,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        var relation = await db.SysUserRoles.FirstOrDefaultAsync(x => x.SysUserId == sysUserId && x.SysRoleId == sysRoleId, cancellationToken);
        if (relation is null)
        {
            db.SysUserRoles.Add(new SysUserRole { SysUserId = sysUserId, SysRoleId = sysRoleId, IsSystemAssignment = true });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!relation.IsSystemAssignment)
        {
            relation.IsSystemAssignment = true;
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<SysGroup> EnsureSysGroupAsync(
        SataxisDbContext db,
        string code,
        string name,
        string description,
        string groupSource,
        string externalKey,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        var normalizedCode = code.Trim();
        var group = await db.SysGroups.FirstOrDefaultAsync(x => !x.IsDeleted && x.Code == normalizedCode, cancellationToken);
        if (group is null)
        {
            group = new SysGroup
            {
                PublicId = TestDataPublicIds.For<SysGroup>(normalizedCode),
                Code = normalizedCode,
                Name = name,
                Description = description,
                GroupSource = groupSource,
                ExternalAccountName = externalKey,
                IsActive = true
            };
            db.SysGroups.Add(group);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Seed creado: Grupo de acceso del Sistema {Code}.", normalizedCode);
            return group;
        }

        logger.LogInformation("Seed omitido: Grupo de acceso del Sistema {Code} ya existia y se conservó sin reactivarlo ni sobrescribirlo.", normalizedCode);
        return group;
    }

    private static async Task EnsureSysGroupRoleAsync(
        SataxisDbContext db,
        long groupId,
        long technicalRoleId,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        var relation = await db.SysGroupRoles.FirstOrDefaultAsync(x => x.SysGroupId == groupId && x.SysRoleId == technicalRoleId, cancellationToken);
        if (relation is null)
        {
            db.SysGroupRoles.Add(new SysGroupRole { SysGroupId = groupId, SysRoleId = technicalRoleId, IsSystemAssignment = true });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!relation.IsSystemAssignment)
        {
            relation.IsSystemAssignment = true;
            await db.SaveChangesAsync(cancellationToken);
        }
    }
    private static async Task EnsureSystemParameterAsync(
        SataxisDbContext db,
        string key,
        string value,
        string valueType,
        string group,
        string description,
        ILogger logger,
        CancellationToken cancellationToken,
        bool isSensitive = false,
        bool isEditable = true
    )
    {
        var parameter = await db.SystemParameters.FirstOrDefaultAsync(x => !x.IsDeleted && x.Key == key, cancellationToken);
        if (parameter is null)
        {
            db.SystemParameters.Add(new SystemParameter
            {
                Key = key,
                Value = value,
                ValueType = valueType,
                Group = group,
                Description = description,
                IsSensitive = isSensitive || string.Equals(valueType, "Protected", StringComparison.OrdinalIgnoreCase),
                IsEditable = isEditable
            });
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Seed creado: parametro {Key}.", key);
            return;
        }

        parameter.ValueType = valueType;
        parameter.Group = group;
        parameter.Description = description;
        parameter.IsSensitive = parameter.IsSensitive || isSensitive || string.Equals(valueType, "Protected", StringComparison.OrdinalIgnoreCase);
        parameter.IsEditable = isEditable;
        // No pisar valores editables existentes salvo que esten vacios: evita borrar configuracion del cliente.
        if (string.IsNullOrWhiteSpace(parameter.Value))
        {
            parameter.Value = value;
        }
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seed omitido/actualizado: parametro {Key} ya existia.", key);
    }

    private static async Task EnsureWorkerQueueParameterDefaultsAsync(
        SataxisDbContext db,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        var definitions = new[]
        {
            new { Queue = "certification", MaxConcurrency = "2", PriorityWeight = "30", MaxAttempts = "3", RetryDelaySeconds = "180", TimeoutMinutes = "90" },
            new { Queue = "iam-access", MaxConcurrency = "3", PriorityWeight = "10", MaxAttempts = "3", RetryDelaySeconds = "60", TimeoutMinutes = "30" },
            new { Queue = "imports", MaxConcurrency = "1", PriorityWeight = "60", MaxAttempts = "2", RetryDelaySeconds = "300", TimeoutMinutes = "120" },
            new { Queue = "platform-remediation", MaxConcurrency = "2", PriorityWeight = "20", MaxAttempts = "3", RetryDelaySeconds = "120", TimeoutMinutes = "30" },
            new { Queue = "reports", MaxConcurrency = "1", PriorityWeight = "70", MaxAttempts = "2", RetryDelaySeconds = "180", TimeoutMinutes = "60" },
            new { Queue = "notifications", MaxConcurrency = "1", PriorityWeight = "80", MaxAttempts = "5", RetryDelaySeconds = "60", TimeoutMinutes = "15" },
            new { Queue = "scheduled", MaxConcurrency = "1", PriorityWeight = "90", MaxAttempts = "3", RetryDelaySeconds = "120", TimeoutMinutes = "60" },
            new { Queue = "default", MaxConcurrency = "1", PriorityWeight = "100", MaxAttempts = "3", RetryDelaySeconds = "120", TimeoutMinutes = "15" }
        };

        foreach (var definition in definitions)
        {
            var prefix = $"ExecutionQueue.Queue.{definition.Queue}.";
            await EnsureSystemParameterAsync(db, prefix + "MaxConcurrency", definition.MaxConcurrency, "Number", "Worker", $"Concurrencia máxima de la cola {definition.Queue}.", logger, cancellationToken);
            await EnsureSystemParameterAsync(db, prefix + "PriorityWeight", definition.PriorityWeight, "Number", "Worker", $"Prioridad de la cola {definition.Queue}; menor valor ejecuta antes.", logger, cancellationToken);
            await EnsureSystemParameterAsync(db, prefix + "MaxAttempts", definition.MaxAttempts, "Number", "Worker", $"Reintentos máximos de la cola {definition.Queue}.", logger, cancellationToken);
            await EnsureSystemParameterAsync(db, prefix + "RetryDelaySeconds", definition.RetryDelaySeconds, "Number", "Worker", $"Segundos de espera entre reintentos de la cola {definition.Queue}.", logger, cancellationToken);
            await EnsureSystemParameterAsync(db, prefix + "TimeoutMinutes", definition.TimeoutMinutes, "Number", "Worker", $"Timeout operativo de la cola {definition.Queue}.", logger, cancellationToken);
        }
    }

}
