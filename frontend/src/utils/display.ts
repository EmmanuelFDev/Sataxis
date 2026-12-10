import type { EntityId } from '../shared/entityId';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';

export type AnyRecord = Record<string, unknown> & { id?: EntityId };

const translations: Record<string, string> = {
  Company: 'Empresa', OrganizationUnit: 'Unidad organizativa', OrganizationUnitPosition: 'Posición de unidad organizativa',
  OrganizationUnitType: 'Tipo de unidad organizativa', BusinessProcess: 'Proceso de negocio', CostCenter: 'Centro de costo',
  Position: 'Posición', LaborRole: 'Rol Laboral', SysUser: 'Usuario del sistema', Person: 'Identidad', Identity: 'Identidad',
  TechnicalPlatform: 'Plataforma técnica', BusinessApplication: 'Aplicación', BusinessApplicationConnector: 'Conector de aplicación',
  Connector: 'Conector', TechnicalConnection: 'Conexión técnica', Account: 'Cuenta', AccountTechnicalConnection: 'Conexión de cuenta',
  TechnicalRole: 'Rol Técnico', TechnicalPermission: 'Permiso Técnico',
  PersonOrganizationalAssignment: 'Asignación organizativa', PositionLaborRole: 'Rol laboral de posición',
  OrganizationUnitPositionLaborRole: 'Rol laboral contextual', PersonAdditionalLaborRoleAssignment: 'Rol laboral adicional',
  AgileTribe: 'Tribu', AgileSquad: 'Squad', AgileChapter: 'Chapter', AgileGuild: 'Guild',
  AgileStructureRoleConfiguration: 'Configuración de rol Agile', ScheduledJob: 'Proceso programado',
  ReportDefinition: 'Definición de reporte', CertificationCampaign: 'Campaña de certificación',
  MatrixGroup: 'Grupo de modelos', MatrixTemplate: 'Plantilla de modelo', SecurityMatrix: 'Modelo de seguridad',
  AccessPolicyException: 'Excepción de acceso', SoDRule: 'Regla de incompatibilidad', SysGroup: 'Grupo del sistema', SysRole: 'Rol del sistema',
  AccountDiscovery: 'Descubrimiento de Cuentas', ReviewAccountDiscovery: 'Revisar la cobertura de descubrimiento',
  AccountDiscoveryEvidence: 'Evidencia de descubrimiento de Cuentas',
  Active: 'Activo', Inactive: 'Inactivo', Disabled: 'Deshabilitado', Blocked: 'Bloqueado', Applied: 'Aplicada', Reverted: 'Revertida',
  Draft: 'Borrador', Loaded: 'Cargada', PendingApproval: 'Pendiente de aprobación', Published: 'Publicada', Rejected: 'Rechazada', Obsolete: 'Obsoleta', Idle: 'En espera', Queued: 'En cola', Scheduled: 'Programada', Running: 'En ejecución', Paused: 'Pausada', Completed: 'Completada', CompletedWithWarnings: 'Completada con advertencias',
  Cancelled: 'Cancelada', Failed: 'Fallida', Archived: 'Archivada', Expired: 'Vencida', Closing: 'En cierre',
  ClosedWithExceptions: 'Cerrada con excepciones', CompletedWithIncidents: 'Finalizada con incidencias', NoEvidence: 'Finalizada sin evidencia', Pending: 'Pendiente', InReview: 'En revisión', Approved: 'Aprobado',
  Revoked: 'Revocado', Modified: 'Modificado', Delegated: 'Delegado', ExceptionRequested: 'Excepción solicitada',
  InformationRequested: 'Información solicitada', AwaitingEvidence: 'Esperando evidencia', NotEvaluable: 'No evaluable', RemediationCreated: 'Remediación creada', Created: 'Creada', PendingExecution: 'Pendiente de ejecución', VerificationPending: 'Pendiente de verificación', PendingVerification: 'Pendiente de verificación', Verified: 'Verificada', Closed: 'Cerrado',
  Open: 'Abierto', PendingRemediation: 'Pendiente de remediación', Remediated: 'Remediado', FalsePositive: 'Falso positivo',
  AcceptedRisk: 'Riesgo aceptado', Low: 'Bajo', Medium: 'Medio', High: 'Alto', Critical: 'Crítico',
  UnauthorizedAccess: 'Acceso indebido detectado', MissingRequiredAccess: 'Acceso faltante esperado', OrphanAccount: SHOW_ORPHAN_REFERENCES ? 'Cuenta huérfana' : 'Desvío de Cuenta',
  TerminatedUserWithAccess: 'Baja con acceso activo',
  UnknownExternalAccess: 'Acceso externo no correlacionado', UnknownExternalUser: 'Usuario externo no mapeado',
  MatrixMismatch: 'Fuera del perfil esperado', ManualReviewRequired: 'Revisión manual requerida',
  MissingRecipientAccount: 'Cuenta receptora faltante', AmbiguousRecipientAccount: 'Selección de Cuenta receptora pendiente',
  UnverifiedExternalIdentity: 'Identidad externa no verificada', ResolveExternalIdentity: 'Verificar identidad externa',
  ResolveRecipientAccount: 'Definir la Cuenta receptora del acceso',
  ResolveExternalAccountAndRecapture: 'Resolver o restablecer la Cuenta y volver a consultar',
  ExternalAccountAbsent: 'Cuenta externa ausente', PermissionNotObserved: 'Permiso no observado',
  ExternalAccountNotIdentified: 'Cuenta externa no identificada',
  ConflictingAccountEvidence: 'Evidencia de Cuenta contradictoria',
  PlatformConnector: 'conector de plataforma', PlatformAccount: 'cuenta de plataforma',
  FormalPositionRole: 'posición y rol laboral', FormalContextualRole: 'rol laboral contextual', FormalAdditionalRole: 'rol laboral adicional',
  PersonAgileRoleAssignment: 'asignación de Rol Agile', AuthorizedException: 'excepción autorizada',
  ObservedRoleAssignment: 'asignación de rol observada', ObservedPermissionAssignment: 'asignación de permiso observada',
  DirectAssignment: 'asignación directa', AgileRole: 'rol Agile',
  SoDViolation: 'Conflicto de incompatibilidad', ActiveDirectoryLdap: 'Active Directory / LDAP',
  SqlServer: 'SQL Server', BantotalAdapter: 'Bantotal',
  AdGroupMembership: 'Membresía en grupo de Active Directory', SqlEntitlementTable: 'Permiso en tabla de autorización SQL',
  SapRoleProfile: 'Rol o perfil SAP',
  AS400Adapter: 'AS400', SapHr: 'Fuente de Identidades y estructura', SapRoles: 'Roles y perfiles SAP',
  OracleDatabase: 'Oracle Database', ByApplication: 'Por aplicación', BySystem: 'Por Plataforma Técnica',
  ByOrganizationUnit: 'Por unidad organizativa', ByPosition: 'Por posición laboral', ByPerson: 'Por Identidad',
  CriticalPermissions: 'Permisos críticos', PrivilegedAccounts: 'Cuentas privilegiadas', OnDemand: 'A demanda', Named: 'Personal', Technical: 'Técnica', Service: 'Servicio', Privileged: 'Privilegiada', Shared: 'Compartida', Employee: 'Empleado', External: 'Externo', Vendor: 'Proveedor',
  Complete: 'Completa', Partial: 'Parcial', None: 'Sin evidencia', Sealed: 'Sellado',
  Maintain: 'Mantener el acceso', GrantOrValidate: 'Otorgar o validar el acceso', RevokeOrJustify: 'Revocar o justificar el acceso', Revoke: 'Revocar el acceso', DisableAccount: 'Deshabilitar la cuenta', WaitForEvidence: 'Esperar evidencia', Investigate: 'Investigar',
  Monthly: 'Mensual', Quarterly: 'Trimestral', SemiAnnual: 'Semestral', Annual: 'Anual',
  Uploaded: 'Archivo recibido', Parsed: 'Archivo leído', MappingPending: 'Mapeo pendiente', Validating: 'Validando',
  ValidatedWithErrors: 'Validada con errores', ReadyToCommit: 'Lista para confirmar', Committed: 'Confirmada'
};

export function t(value: unknown): string {
  if (value == null || value === '') return '-';
  if (typeof value === 'boolean') return value ? 'Sí' : 'No';
  const text = String(value);
  return translations[text] ?? text;
}

export function dateOnly(value: unknown): string {
  if (!value) return '-';
  const text = String(value);
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(text);
  return match ? `${match[3]}/${match[2]}/${match[1]}` : text;
}

export function short(value: unknown, max = 72): string {
  const text = t(value);
  return text.length > max ? `${text.slice(0, max - 1)}…` : text;
}

export function numberValue(value: unknown, fallback = 0): number {
  if (typeof value === 'number') return Number.isFinite(value) ? value : fallback;
  if (typeof value === 'string') {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : fallback;
  }
  return fallback;
}

export function percent(done: number, total: number): number {
  if (total <= 0) return 0;
  return Math.max(0, Math.min(100, Math.round((done / total) * 100)));
}

export function deletionPendingOf(
  item: { deletionPending?: boolean; accountDeletionPending?: boolean; DeletionPending?: boolean } | AnyRecord | null | undefined,
): boolean {
  if (!item) return false;
  const record = item as { deletionPending?: boolean; accountDeletionPending?: boolean; DeletionPending?: boolean };
  return Boolean(record.deletionPending ?? record.accountDeletionPending ?? record.DeletionPending);
}

export function personLabel(item?: AnyRecord): string {
  if (!item) return '-';
  const fullName = [item.firstName, item.lastName].filter(Boolean).join(' ');
  return [fullName || item.email || item.employeeNumber, item.employeeNumber].filter(Boolean).join(' · ');
}

export function entityLabel(item?: object | null): string {
  if (!item) return '-';
  const record = item as AnyRecord;
  if (record.firstName || record.lastName || record.employeeNumber) return personLabel(record);
  const name = record.name ?? record.Name;
  const code = record.code ?? record.Code;
  const displayName = record.displayName ?? record.DisplayName;
  const username = record.username ?? record.UserName ?? record.Username;
  const email = record.email ?? record.Email;
  if (name && code) return `${name} · ${code}`;
  if (displayName) return String(displayName);
  if (name) return String(name);
  if (code) return String(code);
  if (username) return String(username);
  if (email) return String(email);
  return record.id || '-';
}

export function buildLookup<T extends { id?: EntityId }>(items: T[] | undefined): Map<string, T> {
  const map = new Map<string, T>();
  for (const item of items ?? []) {
    if (item.id) {
      map.set(String(item.id), item);
    }
  }
  return map;
}

export function lookupLabel<T extends object>(map: Map<string, T>, id: unknown): string {
  if (!id) return '-';
  return entityLabel(map.get(String(id))) || 'Referencia no encontrada';
}

export function riskClass(value: unknown): string {
  const text = String(value ?? '').toLowerCase();
  if (text.includes('critical') || text.includes('crítico')) return 'red';
  if (text.includes('high') || text.includes('alto')) return 'orange';
  if (text.includes('medium') || text.includes('medio')) return 'blue';
  return 'green';
}

export function parseScope(scopeJson: unknown): AnyRecord {
  if (!scopeJson || typeof scopeJson !== 'string') return {};
  try {
    const parsed = JSON.parse(scopeJson);
    return parsed && typeof parsed === 'object' ? parsed as AnyRecord : {};
  } catch {
    return {};
  }
}

export function technicalJsonForDisplay(value: unknown): string {
  let parsed = value;
  if (typeof value === 'string') {
    if (!value) return '{}';
    try { parsed = JSON.parse(value); }
    catch { return technicalTextForDisplay(value); }
  }

  try {
    const sanitized = sanitizeTechnicalValue(parsed);
    return typeof sanitized === 'string' ? sanitized : JSON.stringify(sanitized, null, 2);
  } catch {
    return '[detalle técnico no disponible]';
  }
}

function sanitizeTechnicalValue(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(sanitizeTechnicalValue);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value as AnyRecord)
      .filter(([key, item]) => !key.toLowerCase().includes('cron') && !isTechnicalSchedule(key, item))
      .map(([key, item]) => [key, sanitizeTechnicalValue(item)]));
  }
  if (typeof value === 'string') return technicalTextForDisplay(value);
  return value;
}

function isTechnicalSchedule(key: string, value: unknown) {
  return key.toLowerCase().includes('schedule') && typeof value === 'string' && isTechnicalScheduleExpression(value);
}

export function isTechnicalScheduleExpression(value: unknown) {
  if (typeof value !== 'string') return false;
  const fields = value.trim().split(/\s+/);
  return fields.length >= 5 && fields.length <= 7
    && fields.slice(0, 2).every((field) => /^[\d*?,/\-#]+$/i.test(field))
    && fields.slice(2).every(isTechnicalScheduleField);
}

export function technicalTextForDisplay(value: unknown): string {
  const text = String(value ?? '');
  if (isTechnicalScheduleExpression(text)) return '[programación técnica oculta]';
  const names = String.raw`(?:JAN|FEB|MAR|APR|MAY|JUN|JUL|AUG|SEP|OCT|NOV|DEC|MON|TUE|WED|THU|FRI|SAT|SUN)`;
  const scheduleField = String.raw`(?:[\d*?,/\-#LW]+|${names}(?:[-/,]${names})*)`;
  const fields = String.raw`(?:[\d*?,/\-#]+\s+){2}(?:${scheduleField}\s+){2,4}${scheduleField}`;
  return text
    .replace(new RegExp(`cron(?:Expression)?\\s*[:=]?\\s*${fields}`, 'gi'), '[programación técnica oculta]')
    .replace(new RegExp(`(^|[\\s:=])(${fields})(?=$|[\\s,;.])`, 'gi'), '$1[programación técnica oculta]');
}

function isTechnicalScheduleField(field: string) {
  if (/^[\d*?,/\-#LW]+$/i.test(field)) return true;
  const name = '(?:JAN|FEB|MAR|APR|MAY|JUN|JUL|AUG|SEP|OCT|NOV|DEC|MON|TUE|WED|THU|FRI|SAT|SUN)';
  return new RegExp(`^${name}(?:[-/,]${name})*$`, 'i').test(field);
}
