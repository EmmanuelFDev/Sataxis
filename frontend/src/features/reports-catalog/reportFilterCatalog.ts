import { auditResultOptions, categories, moduleOptions } from '@/features/audit/auditModel';
import { auditActionLabels } from '@/features/audit/domain/auditActionPresentation';
import { CRITICALITY_FILTER_OPTIONS } from '@/shared/ui/TableFilters/criticalityTableFilter';
import type { ReportFilter, ReportValueDomain } from './reportsCatalogTypes';

type Option = { value: string; label: string; group?: string };

const option = (value: string, label: string): Option => ({ value, label });

function uniqueOptions(options: readonly Option[]): Option[] {
  const values = new Set<string>();
  const labels = new Set<string>();
  return options.filter(item => {
    const value = item.value.trim().toLocaleLowerCase('es-AR');
    const label = item.label.trim().toLocaleLowerCase('es-AR');
    if (values.has(value) || labels.has(label)) return false;
    values.add(value);
    labels.add(label);
    return true;
  });
}

function withAll(label: string, options: readonly Option[]): Option[] {
  return [option('', label), ...uniqueOptions(options.filter(item => item.value !== ''))];
}

function auditActionGroup(value: string, label: string) {
  if (/^(Create|Update|UpdateAttributes|Activate|Deactivate|SoftDelete|Delete|Revoke)$/.test(value)
      || /^(Alta|Modificación|Activación|Desactivación|Baja|Revocación) de registro$/i.test(label)) {
    return 'Gestión de registros';
  }
  if (/(Link|Unlink|Assign|Unassign|Ownership|OrganizationalAssignment|AdditionalLaborRole|AgileRole|LaborRole|ApplicationConnector|AccountRecipient)/.test(value)
      || /(vinculación|desvinculación|asignación|titularidad|relación)/i.test(label)) {
    return 'Relaciones y asignaciones';
  }
  if (value.startsWith('Request') || /Approval|Governance|Approved|Rejected|Publish/.test(value)
      || /(solicitad|aprobación|aprobada|rechazada)/i.test(label)) {
    return 'Gobierno y aprobación';
  }
  if (/^(Certification|SoD|AccessDeviation|Incompatibility)/.test(value)) {
    return 'Certificación y cumplimiento';
  }
  if (/^(Remediation|AutomatedRemediation|Worker|EntityOperability|ExternalOutcome|FrozenIdempotent)/.test(value)) {
    return 'Remediación y procesamiento';
  }
  if (/^(Connector|BusinessApplication|ApplicationConnector|Technical|ReplaceCredentials|ProposeTechnical|ApplyTechnical)/.test(value)) {
    return 'Plataformas y accesos';
  }
  if (/^(Person|ApplyPerson|ApplyAccount|ApplyAgile|ApplyLabor|Organizational|LaborRole|AgileRole|UpdatePosition)/.test(value)) {
    return 'Identidades y organización';
  }
  if (/^(Login|Http|Export|Report|ScheduledJob|Unhandled|ExternalOperation)/.test(value)) {
    return 'Sistema, reportes y auditoría';
  }
  if (/^(Matrix|AddMatrix|CreateMatrix|EnterpriseConfiguration|ExternalDirectory|MailConfiguration|UpdateNotification)/.test(value)) {
    return 'Modelos y configuración';
  }
  return 'Otras acciones';
}

const AUDIT_ACTION_GROUP_ORDER = [
  'Gestión de registros',
  'Relaciones y asignaciones',
  'Gobierno y aprobación',
  'Identidades y organización',
  'Plataformas y accesos',
  'Modelos y configuración',
  'Certificación y cumplimiento',
  'Remediación y procesamiento',
  'Sistema, reportes y auditoría',
  'Otras acciones',
] as const;

const auditActionGroupOrder = new Map<string, number>(
  AUDIT_ACTION_GROUP_ORDER.map((group, index) => [group, index]),
);

const auditActionOptions = Object.entries(auditActionLabels)
  .map(([value, label]) => ({ value, label, group: auditActionGroup(value, label) }))
  .sort((left, right) => (auditActionGroupOrder.get(left.group) ?? Number.MAX_SAFE_INTEGER)
    - (auditActionGroupOrder.get(right.group) ?? Number.MAX_SAFE_INTEGER)
    || left.label.localeCompare(right.label, 'es-AR'));
const auditEntityOptions: Option[] = [
  option('SysUser', 'Usuario del sistema'), option('SysGroup', 'Grupo del sistema'), option('SysRole', 'Rol del sistema'),
  option('Person', 'Identidad'), option('Account', 'Cuenta de acceso'), option('TechnicalRole', 'Rol técnico'),
  option('TechnicalPermission', 'Permiso técnico'), option('TechnicalPlatform', 'Plataforma técnica'), option('Connector', 'Conector'),
  option('BusinessApplication', 'Aplicación de negocio'), option('OrganizationUnit', 'Unidad organizativa'), option('Position', 'Posición laboral'),
  option('LaborRole', 'Rol laboral'), option('AccessDeviation', 'Desvío de acceso'), option('AccessRemediationTask', 'Tarea de remediación de acceso'),
  option('AccessChangeTask', 'Tarea de cambio de acceso'), option('CertificationCampaign', 'Campaña de certificación'),
  option('CertificationCampaignRun', 'Ejecución de campaña'), option('CertificationItem', 'Ítem técnico de certificación'),
  option('ReportDefinition', 'Definición de reporte'), option('ReportRun', 'Ejecución de reporte'), option('ScheduledJob', 'Proceso programado'),
  option('ScheduledJobRun', 'Ejecución programada'), option('AuditLog', 'Evento de auditoría'), option('HttpRequest', 'Evento técnico'),
  option('Configuration', 'Configuración'), option('Company', 'Empresa'), option('PersonOrganizationalAssignment', 'Asignación organizativa'),
  option('PersonAdditionalLaborRoleAssignment', 'Rol laboral adicional'), option('PersonAgileRoleAssignment', 'Asignación de Rol Agile'),
  option('AgileTribe', 'Tribu'), option('AgileSquad', 'Squad'), option('AgileChapter', 'Chapter'), option('AgileGuild', 'Guild'),
];

const statusOptions: Option[] = [
  option('Active', 'Activo'), option('Inactive', 'Inactivo'), option('Enabled', 'Habilitado'), option('Disabled', 'Deshabilitado'),
  option('Pending', 'Pendiente'), option('PendingApproval', 'Pendiente de aprobación'), option('PendingExecution', 'Pendiente de ejecución'),
  option('PendingVerification', 'Pendiente de verificación'), option('PendingRemediation', 'Pendiente de remediación'),
  option('Running', 'En ejecución'), option('Executed', 'Ejecutado'), option('Completed', 'Completado'),
  option('CompletedWithWarnings', 'Completado con advertencias'), option('Failed', 'Fallido'), option('Cancelled', 'Cancelado'),
  option('Paused', 'Pausado'), option('Draft', 'Borrador'), option('Scheduled', 'Programado'), option('Verified', 'Verificado'),
  option('InReview', 'En revisión'), option('Open', 'Abierto'), option('Resolved', 'Resuelto'), option('Closed', 'Cerrado'),
  option('Approved', 'Aprobado'), option('Rejected', 'Rechazado'), option('Remediated', 'Remediado'),
  option('FalsePositive', 'Falso positivo'), option('AcceptedRisk', 'Riesgo aceptado'), option('Terminated', 'Baja'),
];

const resultOptions: Option[] = [
  option('Success', 'Correcto'), option('Failed', 'Error'), option('Warning', 'Advertencia'), option('Cancelled', 'Cancelado'),
  option('Completed', 'Completado'), option('CompletedWithWarnings', 'Completado con advertencias'),
  option('Compliant', 'Conforme'), option('Missing', 'Faltante'), option('Excess', 'Excedente'), option('Forbidden', 'Prohibido'),
  option('Orphan', 'Huérfano'), option('Unmapped', 'Sin mapear'), option('NotEvaluable', 'No evaluable'),
  option('NotApplicable', 'No aplica'), option('NoManagedTargets', 'Sin objetivos administrados'),
  option('VerifiedManagedTargets', 'Objetivos administrados verificados'),
];

const domainOptions: Partial<Record<ReportValueDomain, Option[]>> = {
  AuditAction: auditActionOptions,
  AuditModule: moduleOptions.filter(item => item.value).map(item => option(item.value, item.label.replace(/^[A-Z]{3,4}\s*-\s*/, ''))),
  AuditEntity: auditEntityOptions,
  AuditCategory: categories.filter(item => item.value !== 'all').map(item => option(item.value, item.label)),
  AuditEventType: [
    option('Application', 'Aplicación'), option('Request', 'Solicitud HTTP'), option('Security', 'Seguridad'),
    option('DataLoad', 'Carga de datos'), option('DataChange', 'Cambio de datos'), option('Remediation', 'Remediación'),
    option('Certification', 'Certificación'), option('Matrix', 'Modelo de seguridad'), option('Error', 'Error'),
  ],
  AuditResult: auditResultOptions.map(item => option(item.value, item.label)),
  Result: resultOptions,
  Status: statusOptions,
  EmploymentStatus: [option('Active', 'Activo'), option('Inactive', 'Inactivo'), option('Terminated', 'Baja')],
  Criticality: CRITICALITY_FILTER_OPTIONS.filter(item => item.value !== 'all').map(item => option(item.value, item.label)),
  Severity: [
    option('Critical', 'Crítica'), option('High', 'Alta'), option('Medium', 'Media'), option('Low', 'Baja'),
    option('Warning', 'Advertencia'), option('Error', 'Error'), option('Information', 'Informativa'),
  ],
  AccessComparison: resultOptions.filter(item => [
    'Compliant', 'Missing', 'Excess', 'Forbidden', 'Orphan', 'Unmapped', 'NotEvaluable', 'NotApplicable',
    'NoManagedTargets', 'VerifiedManagedTargets',
  ].includes(item.value)),
  EvidenceStatus: [
    option('Available', 'Disponible'), option('Unavailable', 'No disponible'), option('Complete', 'Completa'),
    option('Incomplete', 'Incompleta'), option('Missing', 'Faltante'), option('Sufficient', 'Suficiente'), option('Insufficient', 'Insuficiente'),
  ],
  LoadType: [option('Matrix', 'Matriz'), option('Connector', 'Conector'), option('Load', 'Carga')],
  CertificationTarget: [
    option('TechnicalRole', 'Rol técnico'), option('TechnicalPermission', 'Permiso técnico'), option('PlatformAccount', 'Cuenta de plataforma'),
    option('AccountDiscovery', 'Descubrimiento de cuentas'),
  ],
  MaterializationMode: [
    option('Direct', 'Directa'), option('RoleOnly', 'Sólo rol'), option('PermissionOnly', 'Sólo permiso'),
    option('RoleAndPermission', 'Rol y permiso'), option('LogicalContainer', 'Contenedor lógico'), option('PlatformEntitlement', 'Derecho de plataforma'),
  ],
  QueryScope: [
    option('Account', 'Cuenta'), option('Person', 'Identidad'), option('Application', 'Aplicación'), option('Platform', 'Plataforma'),
    option('RoleOnly', 'Sólo rol'), option('ContentsOnly', 'Sólo contenido'), option('RoleAndContents', 'Rol y contenido'),
  ],
  ApplicationMode: [
    option('Automatic', 'Automática'), option('ControlledAutomatic', 'Automática controlada'), option('Manual', 'Manual'),
    option('Governed', 'Gobernada'), option('Immediate', 'Inmediata'), option('AutomaticAfterApproval', 'Automática después de aprobación'),
  ],
  Boolean: [option('true', 'Sí'), option('false', 'No')],
  Privilege: [option('true', 'Con privilegio'), option('false', 'Sin privilegio')],
  DeviationType: [
    option('UnexpectedAccess', 'Acceso no esperado'), option('MissingAccess', 'Acceso faltante'),
    option('MissingAccount', 'Cuenta faltante'), option('OrphanAccount', 'Cuenta huérfana'), option('SoDConflict', 'Conflicto SoD'),
    option('MissingTechnicalRole', 'Rol técnico faltante'), option('MissingTechnicalPermission', 'Permiso técnico faltante'),
  ],
  DeviationOrigin: [
    option('AutomaticDetection', 'Detección automática'), option('Certification', 'Certificación'),
    option('Manual', 'Manual'), option('Policy', 'Política'),
  ],
  CertificationDecision: [option('Approve', 'Aprobar'), option('Reject', 'Rechazar'), option('Revoke', 'Revocar'), option('Keep', 'Mantener')],
  VerificationStatus: statusOptions,
  OperationStatus: statusOptions,
  PlatformProvider: [
    option('ActiveDirectoryLdap', 'Active Directory (LDAP)'), option('SqlServer', 'SQL Server'),
    option('OracleDatabase', 'Oracle Database'), option('PostgreSql', 'PostgreSQL'), option('MySql', 'MySQL'), option('Db2', 'IBM Db2'),
    option('SapHr', 'SAP HR'), option('SapSuccessFactors', 'SAP SuccessFactors'), option('SapRoles', 'SAP Roles'), option('SapHana', 'SAP HANA'),
    option('GenericRestApi', 'API REST genérica'), option('GenericDatabase', 'Base de datos genérica'), option('GenericOdbc', 'ODBC genérico'),
    option('GenericFile', 'Archivo genérico'), option('AS400Adapter', 'IBM i / AS400'), option('BantotalAdapter', 'Bantotal'),
    option('PowerShell', 'PowerShell'), option('CommandLine', 'Línea de comandos'), option('TestData', 'Datos de prueba'),
  ],
  PlatformChangeOperation: [
    option('Query', 'Consultar'), option('Grant', 'Otorgar acceso'), option('Revoke', 'Revocar acceso'),
    option('Verify', 'Verificar'), option('Rollback', 'Revertir'), option('RollbackVerification', 'Verificar reversión'),
  ],
  PlatformEvidenceStatus: [
    option('DryRunCompleted', 'Simulación completada'), option('Executed', 'Ejecutada'),
    option('VerificationFailed', 'Verificación fallida'), option('Failed', 'Fallida'),
  ],
};

const columnDomains: Record<string, ReportValueDomain> = {
  accion: 'AuditAction', modulo: 'AuditModule', entidad: 'AuditEntity', categoria: 'AuditCategory', tipo_evento: 'AuditEventType',
  resultado: 'Result', estado: 'Status', estado_laboral: 'EmploymentStatus', estado_remediacion: 'Status',
  severidad: 'Criticality', criticidad: 'Criticality', comparacion_accesos: 'AccessComparison', resultado_comparacion: 'AccessComparison',
  evidencia: 'EvidenceStatus', tipo_carga: 'LoadType', tipo_objetivo: 'CertificationTarget', modo_materializacion: 'MaterializationMode',
  alcance_consulta: 'QueryScope', modo_aplicacion: 'ApplicationMode', decision: 'CertificationDecision', verificacion: 'VerificationStatus',
  tipo: 'DeviationType', origen: 'DeviationOrigin', privilegiada: 'Privilege', tecnica: 'Boolean', huerfana: 'Boolean',
  requerido: 'Boolean', permitido: 'Boolean', prohibido: 'Boolean', relaciones_completas: 'Boolean',
};

const entityTypes: Record<string, ReportFilter['type']> = {
  aplicacion: 'application', cuenta: 'account', conector: 'connector', persona: 'person', identidad: 'person', plataforma_tecnica: 'technical-platform',
  unidad_organizativa: 'organization-unit', tipo_unidad_organizativa: 'organization-unit-type', posicion_principal: 'position',
  puesto: 'position', rol_laboral: 'labor-role', empresa: 'company', centro_costo: 'cost-center',
};

export function reportValueDomainOptions(valueDomain?: ReportValueDomain | null): Option[] {
  return valueDomain ? uniqueOptions(domainOptions[valueDomain] ?? []) : [];
}

export function frontendReportColumnFilter(
  key: string,
  label: string,
  valueDomain?: ReportValueDomain | null,
  filterType?: ReportFilter['type'],
  filterOptions?: Option[],
): ReportFilter | null {
  const normalized = key.toLowerCase();
  const resolvedType = filterType ?? entityTypes[normalized];
  const resolvedDomain = valueDomain === undefined ? columnDomains[normalized] : valueDomain ?? undefined;

  // Estas columnas muestran texto, pero sus catálogos devuelven IDs. Sólo los
  // filtros *_public_id de cada reporte pueden seleccionar una Cuenta o Conector.
  if (resolvedType === 'account' || resolvedType === 'connector') {
    return { name: `column_${key}`, label, type: 'text', group: 'additional',
      placeholder: `Filtrar ${label.toLowerCase()}...` };
  }

  if (resolvedType && resolvedType !== 'select' && resolvedType !== 'text' && resolvedType !== 'date') {
    return {
      name: `column_${key}`,
      label,
      type: resolvedType,
      placeholder: `Buscar ${label.toLowerCase()}...`,
      group: 'additional',
    };
  }

  // Un dominio declarado por la pantalla siempre prevalece. Los metadatos o las
  // filas del reporte nunca deben inventar ni popular las opciones de la UI.
  const options = resolvedDomain
    ? reportValueDomainOptions(resolvedDomain)
    : (filterOptions ?? []);
  if (resolvedType === 'select' || options.length > 0) {
    return {
      name: `column_${key}`,
      label,
      type: 'select',
      valueDomain: resolvedDomain,
      buscador: options.length > 8,
      options: withAll(`Todos los valores de ${label.toLowerCase()}`, options),
      group: 'additional',
    };
  }

  if (resolvedType === 'date') {
    return { name: `column_${key}`, label, type: 'date', placeholder: 'Seleccionar fecha...', group: 'additional' };
  }

  if (resolvedType === 'text') {
    return { name: `column_${key}`, label, type: 'text', placeholder: `Filtrar ${label.toLowerCase()}...`, group: 'additional' };
  }

  return null;
}
