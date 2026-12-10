export type AuditLogDto = {
  timestamp: string;
  username: string;
  action: AuditAction;
  targetEntityType: string;
  targetEntityPublicId?: string;
  result: string;
  correlationId: string;
  ipAddress?: string;
  eventCode?: string;
  errorCode?: string;
  source?: string;
  module?: string;
  category?: string;
  severity?: string;
  eventType?: string;
  message?: string;
  requestPath?: string;
  httpMethod?: string;
  justification?: string;
  reasonPresentation?: {
    origin: string;
    initiator: string | null;
    author: string | null;
    originTaskId: string | null;
  } | null;
  oldValuesJson?: string;
  newValuesJson?: string;
  changeReference?: string | null;
  changeSummary?: string | null;
  changeCount?: number;
  isDataChange?: boolean;
  isPersonCreationReservation?: boolean;
};

export type AuditLog = AuditLogDto & { id: string };

export interface AuditFiltersState {
  category: AuditCategory;
  result: string;
  module: string;
  severity: string;
  correlationId: string;
  from: string;
  to: string;
}

export type AuditCategory = 'all' | 'Conexion' | 'Actividad' | 'CambioDatos' | 'CargaInformacion' | 'Certificacion' | 'Remediacion' | 'Reporte';
export type AuditCategoryConfig = { value: AuditCategory; label: string; title: string; tableTitle: string; icon: string; description: string };

export const categories: AuditCategoryConfig[] = [
  { value: 'all', label: 'Bitácora general', title: 'Bitácora general', tableTitle: 'Eventos auditables', icon: '☑', description: 'Trazabilidad completa de conexiones, actividad, cambios, cargas, certificaciones, remediaciones y reportes.' },
  { value: 'Conexion', label: 'Log de conexión', title: 'Log de conexión', tableTitle: 'Conexiones registradas', icon: '↪', description: 'Ingresos correctos, intentos fallidos, bloqueos y eventos de seguridad de autenticación.' },
  { value: 'Actividad', label: 'Log de actividad', title: 'Log de actividad', tableTitle: 'Actividad de usuarios', icon: '◴', description: 'Lecturas relevantes, descargas y acciones operativas dentro de la herramienta.' },
  { value: 'CambioDatos', label: 'Auditoría de cambios', title: 'Auditoría de cambios de datos', tableTitle: 'Cambios de datos auditados', icon: '✎', description: 'Altas, modificaciones, bajas y cambios sobre usuarios, cuentas, roles, permisos y datos maestros.' },
  { value: 'CargaInformacion', label: 'Cargas de información', title: 'Cargas de información', tableTitle: 'Cargas de información registradas', icon: '⇩', description: 'Cargas de información, conectores, importaciones, sincronizaciones y consolidación de datos.' },
  { value: 'Certificacion', label: 'Log de certificación', title: 'Log de certificación', tableTitle: 'Certificaciones auditadas', icon: '◎', description: 'Campañas, revisiones, decisiones, vencimientos y desvíos.' },
  { value: 'Remediacion', label: 'Log de remediación', title: 'Log de remediación', tableTitle: 'Remediaciones auditadas', icon: '↺', description: 'Correcciones, evidencias y verificaciones.' },
  { value: 'Reporte', label: 'Log de reportes', title: 'Log de reportes', tableTitle: 'Reportes ejecutados', icon: '▤', description: 'Generación, descarga, exportación y depuración de reportes.' },
];

export const moduleOptions = [
  { value: '', label: 'Todos' },
  { value: 'EXT', label: 'Sistemas externos' },
  { value: 'AUT', label: 'Autenticación' },
  { value: 'IAM', label: 'Identidades y cuentas' },
  { value: 'ORG', label: 'Organización' },
  { value: 'MTX', label: 'Modelos' },
  { value: 'CRT', label: 'Certificación' },
  { value: 'RMD', label: 'Remediación' },
  { value: 'RPT', label: 'Reportes' },
  { value: 'CFG', label: 'Configuración' },
  { value: 'CON', label: 'Conectores' },
  { value: 'JOB', label: 'Procesos programados' },
  { value: 'AUD', label: 'Auditoría' },
  { value: 'SYS', label: 'Sistema' },
];

export const severityLabels: Record<string, string> = { C: 'Crítico', E: 'Error', S: 'Severo', W: 'Advertencia', I: 'Informativo' };

export function createAuditFilters(category: AuditCategory = 'all'): AuditFiltersState {
  return { category, result: '', module: '', severity: '', correlationId: '', from: '', to: '' };
}

export function toAuditLog(dto: AuditLogDto): AuditLog {
  const identity = [
    dto.timestamp,
    dto.correlationId,
    dto.eventCode,
    dto.action,
    dto.targetEntityType,
    dto.targetEntityPublicId,
    dto.username,
    dto.requestPath,
    dto.message,
    dto.oldValuesJson,
    dto.newValuesJson,
  ].map(value => String(value ?? '')).join('\u001f');
  return { ...dto, id: identity };
}
const categoryLabels: Record<string, string> = Object.fromEntries(categories.map((item) => [item.value, item.label]));
/** Dominio cerrado que la UI admite para filtrar resultados de auditoría. */
export const auditResultOptions = [
  { value: 'Success', label: 'Correcto' },
  { value: 'Failed', label: 'Error' },
  { value: 'Warning', label: 'Advertencia' },
  { value: 'Cancelled', label: 'Cancelado' },
] as const;

const resultLabels: Record<string, string> = Object.fromEntries(
  auditResultOptions.map(item => [item.value, item.label]),
);
const entityLabels: Record<string, string> = {
  AccessGovernancePolicy: 'Política de gobierno de accesos',
  AccountOwnershipResolution: 'Resolución de titularidad de cuenta',
  ActionGovernancePolicy: 'Política de gobierno de cambios',
  ActionGovernanceSettings: 'Configuración de gobierno de cambios',
  ActiveDirectory: 'Active Directory',
  AgileExpirationPolicy: 'Política de vencimiento Agile',
  ApiRequest: 'Solicitud API',
  ApplicationConnectorAccountRecipient: 'Cuenta receptora de aplicación y conector',
  CertificationItemAnnotation: 'Anotación de ítem de certificación',
  Company: 'Empresa',
  ConnectorRun: 'Ejecución de conector',
  ExecutionQueueItem: 'Trabajo de la cola',
  PersonAgileRoleAssignments: 'Asignaciones de roles Agile de la identidad',
  SMTP: 'Correo SMTP',
  SystemParameter: 'Parámetro del sistema',
  WorkerControlCommand: 'Comando de control del Worker',
  WorkerSettings: 'Configuración del Worker',
  SysUser: 'Usuario del sistema', SysGroup: 'Grupo del sistema', SysRole: 'Rol del sistema',
  Account: 'Cuenta de acceso', AccountTechnicalConnection: 'Conexión técnica de la cuenta', DetectedIdentity: 'Identidad detectada', DetectedAccount: 'Cuenta detectada', DetectedTechnicalAccess: 'Acceso técnico detectado', AccessReconciliationRun: 'Ejecución de conciliación de accesos', AccessReconciliationResult: 'Resultado de conciliación de accesos', AccountTechnicalRoleAssignment: 'Rol técnico asignado a cuenta', AccountTechnicalPermissionAssignment: 'Asignación directa de permiso técnico', TechnicalAccessResource: 'Recurso técnico de acceso', TechnicalPermissionOperation: 'Operación de permiso técnico', TechnicalRole: 'Rol técnico', TechnicalPermission: 'Permiso técnico', TechnicalConnection: 'Conexión técnica', TechnicalPlatform: 'Plataforma técnica', Connector: 'Conector', BusinessApplication: 'Aplicación de negocio', BusinessApplicationConnector: 'Conector de aplicación',
  Person: 'Identidad', PersonOrganizationalAssignment: 'Unidad y posición por identidad', PersonAdditionalLaborRoleAssignment: 'Rol laboral adicional de la identidad', PersonAgileRoleAssignment: 'Rol Agile de la identidad', OrganizationUnit: 'Unidad organizativa', OrganizationUnitType: 'Tipo de unidad organizativa', OrganizationUnitPosition: 'Posición habilitada en unidad', OrganizationUnitPositionLaborRole: 'Rol laboral contextual', Position: 'Posición laboral', PositionLaborRole: 'Rol laboral base de la posición', LaborRole: 'Rol laboral', BusinessProcess: 'Proceso de negocio', CostCenter: 'Centro de costo',
  AgileTribe: 'Tribu', AgileSquad: 'Squad', AgileChapter: 'Chapter', AgileGuild: 'Guild', AgileRole: 'Rol Agile', AgileStructureRoleConfiguration: 'Configuración de rol Agile',
  MatrixGroup: 'Grupo de modelos', MatrixTemplate: 'Plantilla de modelo', SecurityMatrix: 'Modelo de seguridad', MatrixImportBatch: 'Carga de modelo', AccessRemediationTask: 'Tarea de remediación de acceso', AccessRemediationEvidence: 'Evidencia de remediación de acceso', AutomatedRemediationRun: 'Ejecución automática de remediación', AccessPolicyException: 'Excepción de acceso', SoDRule: 'Regla de segregación de funciones', SoDViolation: 'Incumplimiento de segregación de funciones',
  CertificationCampaign: 'Campaña de certificación', CertificationCampaignRun: 'Ejecución de campaña', CertificationItem: 'Ítem técnico congelado de certificación', CertificationCampaignEvent: 'Evento de campaña', CertificationEvidencePackage: 'Paquete de evidencia', CertificationEvidencePackageItem: 'Elemento de evidencia',
  CertificationWorkbench: 'Mesa de trabajo de certificación', ConnectorRawSnapshot: 'Captura original del conector', ConnectorSyncError: 'Error de sincronización del conector', ConnectorSyncWarning: 'Advertencia de sincronización del conector', AccessDeviation: 'Desvío de acceso', AccessChangeTask: 'Tarea de cambio de acceso', ReportDefinition: 'Definición de reporte', ReportRun: 'Ejecución de reporte', ScheduledJob: 'Proceso programado', ScheduledJobRun: 'Ejecución programada', HttpRequest: 'Evento técnico', AuditLog: 'Evento de auditoría', EnterpriseLookups: 'Catálogos empresariales', EnterpriseConfiguration: 'Configuración empresarial',
  positions: 'Posición laboral', persons: 'Identidad', accounts: 'Cuenta de acceso', roles: 'Rol técnico', permissions: 'Permiso técnico', connectors: 'Conector', certificationcampaigns: 'Campaña de certificación', certificationcampaignruns: 'Ejecución de campaña', certificationprocess: 'Proceso de certificación', certificationworkbench: 'Mesa de trabajo de certificación', certificationworkbenchdashboard: 'Resumen de certificación', certificationitems: 'Ítems de certificación', certificationpdfexports: 'Exportación PDF de certificación', accessdeviations: 'Desvío de acceso', accessdeviationcases: 'Caso de desvío de acceso', accessdeviationdetections: 'Detección de desvío de acceso', accessgovernancepolicies: 'Política de gobierno de accesos', actiongovernancepolicies: 'Política de gobierno de acciones', accesspolicyexceptions: 'Excepción de acceso', accessreconciliation: 'Conciliación de accesos', accessreconciliationruns: 'Ejecución de conciliación de accesos', accessreconciliationresults: 'Resultado de conciliación de accesos', sodrules: 'Regla de segregación de funciones', sodviolations: 'Incumplimiento de segregación de funciones', sod: 'Segregación de funciones', accessremediationtasks: 'Tarea de remediación de acceso', accessremediationevidence: 'Evidencia de remediación', accesschangetasks: 'Tarea de cambio de acceso', reports: 'Reporte', reportruns: 'Ejecución de reporte', auditlogs: 'Evento de auditoría', auth: 'Autenticación', enterpriselookups: 'Catálogos empresariales', enterpriseconfiguration: 'Configuración empresarial', enterpriseconnectors: 'Conectores empresariales', executionqueue: 'Cola de trabajo', executionqueueitemlogs: 'Eventos de la cola de trabajo', workernodes: 'Instancia de Worker', workercontrolcommands: 'Comando de supervisión del Worker', scheduledjobs: 'Proceso programado', scheduledjobruns: 'Ejecución programada', systemparameters: 'Parámetro del sistema', systemtimezone: 'Zona horaria del sistema', sysusers: 'Usuario del sistema', sysgroups: 'Grupo del sistema', sysroles: 'Rol del sistema', notifications: 'Notificación', organizationunits: 'Unidad organizativa', organizationunittypes: 'Tipo de unidad organizativa', organizationtree: 'Organigrama', organizationtreeadmin: 'Administración del organigrama', laborroles: 'Rol laboral', costcenters: 'Centro de costo', businessprocesses: 'Proceso de negocio', businessapplications: 'Aplicación de negocio', businessapplicationconnectors: 'Conector de aplicación', technicalplatforms: 'Plataforma técnica', technicalconnections: 'Conexión técnica', technicalroles: 'Rol técnico', technicalpermissions: 'Permiso técnico', technicalaccesscatalog: 'Catálogo de acceso técnico', technicalaccessresources: 'Recurso técnico de acceso', matrixgroups: 'Grupo de matrices', matrixtemplates: 'Plantilla de modelo', matriximports: 'Carga de modelo', securitymatrices: 'Modelo de seguridad', responsibles: 'Responsable', accountdiscoveries: 'Descubrimiento de cuentas', accountdiscoveryexecutions: 'Ejecución de descubrimiento de cuentas', accountdiscoveryobservations: 'Observación de descubrimiento de cuentas', accountownershipresolutions: 'Resolución de titularidad de cuenta',
};
const normalizedEntityLabels: Record<string, string> = Object.fromEntries(
  Object.entries(entityLabels).map(([key, label]) => [key.toLocaleLowerCase('es-AR'), label]),
);
export function isBusinessAuditEvent(row: AuditLog) { const result = String(row.result ?? '').toLowerCase(); const severity = String(row.severity ?? '').toUpperCase(); if (result === 'failed' || result === 'warning' || ['C', 'E', 'S', 'W'].includes(severity) || Boolean(row.errorCode?.trim())) return true; const entity = String(row.targetEntityType ?? '').toLowerCase(); const action = String(row.action ?? ''); const message = String(row.message ?? '').toLowerCase(); const path = String(row.requestPath ?? '').toLowerCase(); if (entity === 'httprequest' || entity === 'solicitud http' || action.startsWith('Http')) return false; if (action === 'LoginRequest' || action === 'Solicitud enviada' || action === 'Consulta de información') return false; if (message.startsWith('solicitud get') || message.startsWith('solicitud post')) return false; if (path === '/api/auth/me') return false; return true; }
export function safeDateTimeToIso(value: string, ianaId: string) { if (!value.trim()) return ''; try { return systemLocalDateTimeToUtc(value, ianaId); } catch { return ''; } }
export function resolveCategory(raw: string | null): AuditCategory { const value = (raw ?? 'all') as AuditCategory; return categories.some((item) => item.value === value) ? value : 'all'; }
export function formatCategory(value?: string) { return value ? (categoryLabels[value] ?? value) : '-'; }
export function formatModule(value?: string) { return moduleOptions.find((item) => item.value === value)?.label ?? value ?? '-'; }
export function formatAction(value?: string, isPersonCreationReservation = false) {
  return isPersonCreationReservation ? 'Reserva inicial de Identidad' : formatAuditAction(value);
}
export function formatEntity(value?: string) {
  const normalized = value?.trim();
  return normalized ? (normalizedEntityLabels[normalized.toLocaleLowerCase('es-AR')] ?? normalized) : '-';
}
export function formatResult(value?: string) { return value ? (resultLabels[value] ?? value) : '-'; }
export function displayUser(value?: string) { return !value || value === 'anonymous' ? 'No autenticado' : value; }
export function formatProcess(row: AuditLog) { if (row.category === 'Certificacion') return 'Proceso de certificación de accesos'; if (row.category === 'Remediacion') return 'Proceso de remediación'; if (row.category === 'Reporte') return 'Generación o descarga de reporte'; if (row.category === 'CargaInformacion') return 'Carga de información'; return formatEntity(row.targetEntityType); }
export function formatJustification(value?: string) { return value?.replace('Success', 'Correcto').replace('Failed', 'Error') || '-'; }
export function friendlyMessage(row: AuditLog) {
  if (row.isPersonCreationReservation) return 'Se reservó el registro de la Identidad. El alta todavía no se había aplicado en este evento.';
  const message = row.message?.replace('Success', 'Correcto').replace('Failed', 'Error');
  if (message && !/Http(Post|Put|Patch|Delete|Read)Action/.test(message)) return message;
  return `${formatAction(row.action)} sobre ${formatEntity(row.targetEntityType)}. Resultado: ${formatResult(row.result)}.`;
}
function parseRecord(value?: string): Record<string, unknown> { if (!value) return {}; try { const parsed = JSON.parse(value) as unknown; if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) return parsed as Record<string, unknown>; } catch { /* ignore */ } return {}; }
export function pretty(value?: string) { if (!value) return '{}'; try { return JSON.stringify(JSON.parse(value), null, 2); } catch { return value; } }
export function resolveAssociatedAuditAction(row: AuditLog): { label: string; to: string; state?: unknown } | null { const before = parseRecord(row.oldValuesJson); const after = parseRecord(row.newValuesJson); const merged = { ...before, ...after }; const value = (...keys: string[]) => { for (const key of keys) { const realKey = Object.keys(merged).find((candidate) => candidate.toLowerCase() === key.toLowerCase()); const found = realKey ? merged[realKey] : undefined; if (found !== undefined && found !== null && String(found).trim()) return String(found).trim(); } return ''; }; const entity = String(row.targetEntityType ?? '').toLowerCase(); const action = String(row.action ?? '').toLowerCase(); const targetEntityPublicId = String(row.targetEntityPublicId ?? '').trim(); const runId = value('runId', 'runPublicId', 'certificationCampaignRunId', 'lastRunPublicId') || (entity.includes('certificationcampaignrun') ? targetEntityPublicId : ''); const campaignId = value('campaignId', 'campaignPublicId', 'certificationCampaignId') || (entity.includes('certificationcampaign') ? targetEntityPublicId : ''); if (row.category === 'Reporte' || String(row.module).includes('RPT')) return { label: 'Ir al historial de reportes', to: '/reportruns' }; if (row.category === 'Certificacion' || String(row.module).includes('CRT')) { if (runId) return { label: 'Ir al reporte asociado', to: `/reports?template=CERT_CAMPAIGN_RESULTS&runId=${encodeURIComponent(runId)}` }; if (campaignId) return { label: 'Ir a la campaña asociada', ...certificationCampaignEditorNavigation(campaignId, 'edit') }; if (action.includes('campaign') || action.includes('campaña') || entity.includes('certification')) return { label: 'Ir a campañas de certificación', to: '/certification-process' }; return { label: 'Ir a reportes de certificación', to: '/reports?template=CERT_CAMPAIGN_RESULTS' }; } return null; }
import { certificationCampaignEditorNavigation } from '@/features/certification-process/domain/certificationCampaignsNavigation';
import { formatAuditAction, type AuditAction } from './domain/auditActionPresentation';
import { systemLocalDateTimeToUtc } from '../../services/systemTimeZone';
