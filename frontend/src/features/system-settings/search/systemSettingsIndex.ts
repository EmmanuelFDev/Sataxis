import { ACCESS_CHANGE_TASK_TAB_LABELS } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import type { ConfigurationSectionId } from '../../configuration/configurationTypes';

export { normalizeSearchText } from '@/shared/utils/textSearch';

export interface SettingsSearchableItem {
  id: string;
  section: ConfigurationSectionId;
  sectionLabel: string;
  panelTitle: string;
  fieldLabel?: string;
  description: string;
  settingKeys?: string[];
  keywords: string[];
  domId: string;
}
export const SYSTEM_SETTINGS_SEARCH_INDEX: SettingsSearchableItem[] = [
  {
    id: 'governance.recipientretention', section: 'governance', sectionLabel: 'Gobierno',
    panelTitle: 'Resolución de Cuentas receptoras', fieldLabel: 'Cuando termina la necesidad de acceso',
    description: 'Retirar o conservar el vínculo con la Aplicación al terminar la necesidad de acceso.',
    settingKeys: ['AccountRecipientRetention.Mode'], keywords: ['vinculo', 'receptor', 'conservar', 'retirar', 'sin acceso'],
    domId: 'setting-panel-gov-missing-accounts',
  },
  // --- ACCESO Y SESIÓN ---
  {
    id: 'access.auth.internal',
    section: 'access',
    sectionLabel: 'Acceso y sesión',
    panelTitle: 'Autenticación permitida',
    fieldLabel: 'Usuarios internos',
    description: 'Acceso con credenciales administradas por SATAxis.',
    settingKeys: ['AllowInternalUsers'],
    keywords: ['login', 'ingreso', 'autenticacion', 'password', 'clave', 'local'],
    domId: 'setting-panel-access-auth',
  },
  {
    id: 'access.auth.external',
    section: 'access',
    sectionLabel: 'Acceso y sesión',
    panelTitle: 'Autenticación permitida',
    fieldLabel: 'Usuarios de Active Directory',
    description: 'Acceso validado por el directorio corporativo.',
    settingKeys: ['AllowExternalUsers'],
    keywords: ['ad', 'active directory', 'ldap', 'corporativo', 'ingreso externo'],
    domId: 'setting-panel-access-auth',
  },
  {
    id: 'access.session.language',
    section: 'access',
    sectionLabel: 'Acceso y sesión',
    panelTitle: 'Sesión de usuario',
    fieldLabel: 'Idioma predeterminado',
    description: 'Idioma inicial de la interfaz.',
    settingKeys: ['DefaultLanguage'],
    keywords: ['idioma', 'lenguaje', 'es', 'en', 'pt', 'locale', 'traduccion'],
    domId: 'setting-panel-access-session',
  },
  {
    id: 'access.session.timezone',
    section: 'access',
    sectionLabel: 'Acceso y sesión',
    panelTitle: 'Sesión de usuario',
    fieldLabel: 'Zona horaria general',
    description: 'Se utiliza en fechas, agendas y ejecuciones.',
    settingKeys: ['SystemTimeZoneId'],
    keywords: ['hora', 'reloj', 'timezone', 'utc', 'fecha'],
    domId: 'setting-panel-access-session',
  },
  {
    id: 'access.session.timeout',
    section: 'access',
    sectionLabel: 'Acceso y sesión',
    panelTitle: 'Sesión de usuario',
    fieldLabel: 'Duración de sesión',
    description: 'Tiempo límite de expiración de sesión de usuario en minutos (entre 5 y 10080 minutos).',
    settingKeys: ['SessionTimeoutMinutes'],
    keywords: ['timeout', 'cierre', 'expiracion', 'desconexion', 'inactividad', 'minutos'],
    domId: 'setting-panel-access-session',
  },

  // --- DIRECTORIO EXTERNO ---
  {
    id: 'directory.validation',
    section: 'directory',
    sectionLabel: 'Directorio externo',
    panelTitle: 'Autenticación externa',
    fieldLabel: 'Validar usuarios con Active Directory',
    description: 'Al desactivarlo, cierra las sesiones AD y mantiene disponible el acceso interno.',
    settingKeys: ['ActiveDirectoryAuthentication'],
    keywords: ['active directory', 'ad', 'ldap', 'ldaps', 'autenticacion externa', 'dominio'],
    domId: 'setting-panel-directory-auth',
  },
  {
    id: 'directory.connection',
    section: 'directory',
    sectionLabel: 'Directorio externo',
    panelTitle: 'Conexión de Active Directory',
    fieldLabel: 'Conexión Técnica AD',
    description: 'Servidor, transporte, puerto y credenciales del directorio corporativo.',
    settingKeys: ['ExternalDirectoryTechnicalConnectionId'],
    keywords: ['conexion', 'servidor', 'host', 'puerto', 'ssl', 'ldaps', 'credencial'],
    domId: 'setting-panel-directory-connection',
  },
  {
    id: 'directory.basedn',
    section: 'directory',
    sectionLabel: 'Directorio externo',
    panelTitle: 'Búsqueda y autorización',
    fieldLabel: 'Base DN',
    description: 'Punto inicial de búsqueda. Ej.: DC=empresa,DC=local.',
    settingKeys: ['ExternalDirectorySearchBaseDn'],
    keywords: ['base dn', 'distinguished name', 'busqueda', 'ou', 'arbol'],
    domId: 'setting-panel-directory-search',
  },
  {
    id: 'directory.groups',
    section: 'directory',
    sectionLabel: 'Directorio externo',
    panelTitle: 'Búsqueda y autorización',
    fieldLabel: 'Resolver grupos externos',
    description: 'Incorpora grupos AD directos; no expande grupos anidados.',
    settingKeys: ['ResolveExternalGroups'],
    keywords: ['grupos ad', 'memberof', 'pertenencia', 'grupos'],
    domId: 'setting-panel-directory-search',
  },
  {
    id: 'directory.autoprovision',
    section: 'directory',
    sectionLabel: 'Directorio externo',
    panelTitle: 'Búsqueda y autorización',
    fieldLabel: 'Aprovisionamiento automático',
    description: 'Crea el Usuario del Sistema tras validarlo en AD; el ingreso requiere Roles activos.',
    settingKeys: ['ExternalDirectoryAutoProvisionUsers'],
    keywords: ['aprovisionamiento', 'alta automatica', 'provisioning', 'crear usuario'],
    domId: 'setting-panel-directory-search',
  },
  {
    id: 'directory.test',
    section: 'directory',
    sectionLabel: 'Directorio externo',
    panelTitle: 'Prueba de conexión',
    fieldLabel: 'Probar conexión',
    description: 'Comprueba la cuenta técnica y la lectura de la Base DN propuesta.',
    keywords: ['test', 'probar', 'ping', 'validar conexion', 'diagnostico'],
    domId: 'setting-panel-directory-test',
  },

  // --- WORKER Y COLAS ---
  {
    id: 'worker.control',
    section: 'worker',
    sectionLabel: 'Worker y colas',
    panelTitle: 'Control de ejecución',
    fieldLabel: 'Pausar o reanudar Worker',
    description: 'Control de ejecución global del Worker y colas de tareas en segundo plano.',
    keywords: ['worker', 'pausa', 'reanudar', 'servicio', 'procesamiento', 'cola'],
    domId: 'setting-panel-worker-control',
  },
  {
    id: 'worker.threads',
    section: 'worker',
    sectionLabel: 'Worker y colas',
    panelTitle: 'Servicio de procesamiento',
    fieldLabel: 'Ejecuciones en paralelo',
    description: 'Cantidad máxima de trabajos procesados en paralelo.',
    keywords: ['hilos', 'threads', 'concurrencia', 'capacidad', 'paralelismo'],
    domId: 'setting-panel-worker-concurrency',
  },
  {
    id: 'worker.queues',
    section: 'worker',
    sectionLabel: 'Worker y colas',
    panelTitle: 'Configuración por cola',
    fieldLabel: 'Estado y configuración',
    description: 'Estado, concurrencia, turno, reintentos e inactividad de cada cola.',
    keywords: ['colas', 'queues', 'importaciones', 'certificaciones', 'despacho'],
    domId: 'setting-panel-worker-queues',
  },

  // --- CUENTAS DE PROCESO ---
  {
    id: 'processAccounts.identities',
    section: 'processAccounts',
    sectionLabel: 'Cuentas de proceso',
    panelTitle: 'Identidades de ejecución',
    fieldLabel: 'Cuentas SQL y de servicio',
    description: 'Identidades de ejecución del API, Worker y conexión a base de datos.',
    keywords: ['sql', 'cuenta de servicio', 'usuario sql', 'sa', 'windows service'],
    domId: 'setting-panel-process-identities',
  },

  // --- NOTIFICACIONES ---
  {
    id: 'notifications.responsible',
    section: 'notifications',
    sectionLabel: 'Notificaciones',
    panelTitle: 'Centro de notificaciones',
    fieldLabel: 'Responsable técnico general',
    description: 'Persona destinataria de las notificaciones sin responsable asignado.',
    settingKeys: ['NotificationCenter.GeneralResponsiblePersonId'],
    keywords: ['responsable', 'destinatario', 'encargado', 'admin', 'avisos'],
    domId: 'setting-panel-notification-center',
  },
  {
    id: 'notifications.retention',
    section: 'notifications',
    sectionLabel: 'Notificaciones',
    panelTitle: 'Centro de notificaciones',
    fieldLabel: 'Conservación de notificaciones internas',
    description: 'Días de retención de eventos en el centro de notificaciones (entre 30 y 365 días).',
    settingKeys: ['NotificationCenter.RetentionDays'],
    keywords: ['retencion', 'conservacion', 'historial', 'dias', 'purgado'],
    domId: 'setting-panel-notification-center',
  },
  {
    id: 'notifications.mail.service',
    section: 'notifications',
    sectionLabel: 'Notificaciones',
    panelTitle: 'Correo electrónico',
    fieldLabel: 'Servicio de correo',
    description: 'Habilitar o deshabilitar el envío general de notificaciones por correo electrónico.',
    settingKeys: ['MailEnabled'],
    keywords: ['correo', 'email', 'mail', 'activar correo', 'smtp'],
    domId: 'setting-panel-mail-settings',
  },
  {
    id: 'notifications.mail.server',
    section: 'notifications',
    sectionLabel: 'Notificaciones',
    panelTitle: 'Correo electrónico',
    fieldLabel: 'Servidor y puerto SMTP',
    description: 'Dirección del host y puerto del servidor de correo saliente SMTP.',
    settingKeys: ['SmtpServer', 'SmtpPort', 'SmtpUseSsl'],
    keywords: ['smtp', 'servidor', 'host', 'puerto', 'ssl', 'tls', '25', '587', '465'],
    domId: 'setting-panel-mail-settings',
  },
  {
    id: 'notifications.mail.sender',
    section: 'notifications',
    sectionLabel: 'Notificaciones',
    panelTitle: 'Correo electrónico',
    fieldLabel: 'Remitente general',
    description: 'Dirección de correo remitente y nombre visible en los mensajes enviados.',
    settingKeys: ['SmtpSenderEmail', 'SmtpSenderName'],
    keywords: ['remitente', 'from', 'sender', 'email remitente', 'nombre remitente'],
    domId: 'setting-panel-mail-settings',
  },
  {
    id: 'notifications.mail.auth',
    section: 'notifications',
    sectionLabel: 'Notificaciones',
    panelTitle: 'Correo electrónico',
    fieldLabel: 'Autenticación SMTP',
    description: 'Usuario y contraseña para autenticar con el servidor de correo saliente.',
    settingKeys: ['SmtpUsername', 'SmtpPassword'],
    keywords: ['usuario smtp', 'password smtp', 'credenciales', 'autenticacion mail'],
    domId: 'setting-panel-mail-settings',
  },

  // --- PLANTILLAS DE CORREO ---
  {
    id: 'templates.mail',
    section: 'templates',
    sectionLabel: 'Plantillas de correo',
    panelTitle: 'Plantillas de correo',
    fieldLabel: 'Asunto y contenido',
    description: 'Mensajes generales, operativos, de reportes, certificaciones y alertas.',
    keywords: ['plantilla', 'template', 'asunto', 'cuerpo', 'variables', 'notificacion por mail'],
    domId: 'setting-panel-templates',
  },

  // --- DATOS DE PRUEBA ---
  {
    id: 'demo.dataset',
    section: 'demo',
    sectionLabel: 'Datos de prueba',
    panelTitle: 'Conjunto de datos de prueba',
    fieldLabel: 'Selección y estado del set',
    description: 'Carga, activación, desactivación y recarga de conjuntos de datos de prueba.',
    keywords: ['demo', 'datos de prueba', 'dataset', 'mock', 'set de prueba'],
    domId: 'setting-panel-demo-data',
  },

  // --- GOBIERNO ---
  {
    id: 'governance.functions',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Funciones simultáneas de Identidades',
    fieldLabel: 'Permitir funciones simultáneas de una Identidad',
    description: 'Permite combinar responsabilidades y Roles Agile compatibles.',
    settingKeys: ['AllowMultipleSimultaneousPersonFunctions'],
    keywords: ['funciones', 'roles agile', 'multiplicidad', 'tribe', 'squad', 'acumular'],
    domId: 'setting-panel-gov-functions',
  },
  {
    id: 'governance.selfapproval',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Separación entre solicitud y aprobación',
    fieldLabel: 'Permitir que la persona solicitante apruebe su propia solicitud',
    description: 'Permite que quien solicita también apruebe la misma solicitud.',
    settingKeys: ['GovernanceAllowRequesterSelfApproval'],
    keywords: ['autoaprobacion', 'aprobacion', 'solicitante'],
    domId: 'setting-panel-gov-separation',
  },
  {
    id: 'governance.accountreuse',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Creación de Cuentas',
    fieldLabel: 'Permitir reutilizar Cuentas al replicar',
    description: 'Permite usar una Cuenta existente o la seleccionada en la primera fila.',
    settingKeys: ['AccountCreation.AllowAccountReuseOnReplication'],
    keywords: ['reutilizar cuentas', 'replica', 'replicacion', 'cuentas existentes'],
    domId: 'setting-panel-gov-accounts',
  },
  {
    id: 'governance.missingaccountrecipients',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Resolución de Cuentas receptoras',
    fieldLabel: 'Vinculación de una Cuenta existente, creación sin usuario y responsables',
    description: 'Vínculo automático o explícito de una única candidata del Conector y Conexión Técnica de destino; creación sin usuario y destinatarios de incidencias.',
    settingKeys: ['LogicalAccountResolution.ExistingAccountLinkMode', 'LogicalAccountResolution.UnattendedAction', 'LogicalAccountResolution.PrimaryRecipient', 'LogicalAccountResolution.FallbackRecipient'],
    keywords: ['cuentas faltantes', 'cuentas receptoras', 'candidata', 'reutilizar', 'vinculacion', 'conector', 'explicita', 'incidencias', 'destinatario', 'respaldo'],
    domId: 'setting-panel-gov-missing-accounts',
  },
  {
    id: 'governance.dispatch',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Despacho de tareas gobernadas al Worker',
    fieldLabel: `${ACCESS_CHANGE_TASK_TAB_LABELS.access} / ${ACCESS_CHANGE_TASK_TAB_LABELS.model}`,
    description: 'Modo manual o automático después de aprobar para el despacho de tareas al Worker.',
    settingKeys: ['WorkerDispatch.TechnicalAccessChange', 'WorkerDispatch.AccessModelChange'],
    keywords: ['despacho', 'automatico', 'manual', 'worker', 'enviar al worker', 'cambios de modelo'],
    domId: 'setting-panel-gov-dispatch',
  },
  {
    id: 'governance.accountpolicy',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Política global de nombres de cuenta',
    fieldLabel: 'Identificación por nombre de cuenta',
    description: 'Regla predeterminada para los Conectores sin una política propia.',
    settingKeys: ['AccountDiscovery.GlobalExpression', 'AccountDiscovery.GlobalCaseSensitive'],
    keywords: ['expresion', 'nombres de cuenta', 'mayusculas', 'minusculas', 'inferencia'],
    domId: 'setting-panel-gov-account-discovery',
  },
  {
    id: 'governance.agileexpiration',
    section: 'governance',
    sectionLabel: 'Gobierno',
    panelTitle: 'Políticas de vencimiento Agile',
    fieldLabel: 'Aviso, gracia y tratamiento temporal',
    description: 'Valores predeterminados y excepciones por Tribe, Squad, Rol Agile y asignación.',
    keywords: ['agile', 'vencimiento', 'aviso', 'gracia', 'dias', 'excepcion', 'caducidad'],
    domId: 'setting-panel-gov-agile-expiration',
  },
];

export function searchSettings(query: string): SettingsSearchableItem[] {
  const normalized = normalizeSearchText(query);
  if (!normalized) return [];

  const terms = normalized.split(/\s+/).filter(Boolean);

  return SYSTEM_SETTINGS_SEARCH_INDEX.filter((item) => {
    const haystack = [
      item.sectionLabel,
      item.panelTitle,
      item.fieldLabel ?? '',
      item.description,
      ...(item.settingKeys ?? []),
      ...item.keywords,
    ]
      .map(normalizeSearchText)
      .join(' ');

    return terms.every((term) => haystack.includes(term));
  });
}
