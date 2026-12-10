import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { modelEntityTypeLabel, type ModelEntityType } from '@/shared/domain/modelEntityTypePresentation';
import type { ReportFilter, ReportTemplate } from './reportsCatalogTypes';
import { approvalHistoryColumns } from './report-columns/approvalHistoryColumns';
import { auditLoginColumns } from './report-columns/auditLoginColumns';
import { auditActivityColumns } from './report-columns/auditActivityColumns';
import { loadEventsColumns } from './report-columns/loadEventsColumns';
import { certificationCampaignResultsColumns } from './report-columns/certificationCampaignResultsColumns';
import { certificationDeviationsColumns } from './report-columns/certificationDeviationsColumns';
import { organizationPersonnelColumns } from './report-columns/organizationPersonnelColumns';
import { organizationStructureColumns } from './report-columns/organizationStructureColumns';
import { accessByPersonColumns } from './report-columns/accessByPersonColumns';
import { accessByTechnicalPlatformColumns } from './report-columns/accessByTechnicalPlatformColumns';
import { platformChangeEvidenceColumns } from './report-columns/platformChangeEvidenceColumns';
import { expectedModelColumns } from './report-columns/expectedModelColumns';
import { sodConflictsColumns } from './report-columns/sodConflictsColumns';
import { personListColumns } from './report-columns/personListColumns';

export const commonDateFilters: ReportFilter[] = [
  { name: 'dateFrom', label: 'Desde', type: 'date' },
  { name: 'dateTo', label: 'Hasta', type: 'date' }
];

const APPROVAL_RESOURCE_TYPES = [
  'Company', 'OrganizationUnit', 'OrganizationUnitType', 'BusinessProcess', 'CostCenter',
  'Position', 'LaborRole', 'Person', 'Account', 'AccessDeviation', 'AccessRemediationTask',
  'TechnicalPlatform', 'BusinessApplication', 'Connector', 'TechnicalConnection',
  'TechnicalRole', 'TechnicalPermission', 'AgileTribe', 'AgileSquad', 'AgileChapter',
  'AgileGuild', 'AgileRole', 'ScheduledJob', 'ReportDefinition', 'CertificationCampaign',
  'MatrixGroup', 'MatrixTemplate', 'SecurityMatrix', 'AccessPolicyException', 'SoDRule',
  'SysUser', 'SysGroup', 'SysRole',
] as const satisfies readonly ModelEntityType[];

const APPROVAL_RESOURCE_TYPE_OPTIONS = [
  { value: '', label: 'Todos' },
  ...APPROVAL_RESOURCE_TYPES
    .map(value => ({ value, label: modelEntityTypeLabel(value) }))
    .sort((left, right) => left.label.localeCompare(right.label, 'es')),
];

export const reportTemplates: ReportTemplate[] = [
  {
    code: 'LIST_PERSONS',
    name: 'Listado de Identidades',
    category: 'Gobierno de Identidades',
    description: 'Identidades con posición laboral principal, legajo, correo, tareas pendientes y estado.',
    purpose: 'Exportar el catálogo de Identidades conservando sus filtros, orden y columnas visibles.',
    audience: 'RRHH, seguridad, responsables de gobierno de Identidades y auditoría.',
    defaultExportFormat: 'EXCEL',
    defaultColumns: personListColumns.map(column => column.key),
    defaultSort: { field: 'nombre', direction: 'asc' },
    quickSearchFilter: 'search',
    quickSearchPlaceholder: 'Buscar por nombre, apellido, legajo o correo...',
    statusFilter: 'employmentStatus',
    filters: [
      { name: 'employmentStatus', label: 'Estado', type: 'select', valueDomain: 'EmploymentStatus' },
      { name: 'primaryPositionId', label: 'Posición laboral principal', type: 'position' },
    ],
    columns: personListColumns,
  },
  {
    code: 'APPROVAL_HISTORY',
    name: 'Solicitudes de aprobación',
    category: 'Auditoría',
    description: 'Solicitudes pendientes, aprobadas y rechazadas, con decisiones por política y nivel, motivos y observaciones. Conserva quién solicitó, quién decidió y cuándo.',
    purpose: 'Trazar la aprobación o el rechazo y distinguirlo de la ejecución y verificación del cambio.',
    audience: 'Auditoría, seguridad, responsables de recursos y aprobadores.',
    defaultExportFormat: 'PDF',
    additionalColumnFilters: false,
    quickSearchFilter: 'solicitud',
    quickSearchPlaceholder: 'Buscar por ID de solicitud...',
    statusFilter: 'resultado_solicitud',
    showStatusFilterInFilterMenu: false,
    defaultSort: { field: 'fecha_solicitud', direction: 'desc' },
    defaultColumns: [
      'solicitud', 'accion', 'fecha_solicitud', 'solicitante', 'recurso',
      'nivel', 'decisor', 'fecha_decision', 'decision', 'resultado_solicitud',
    ],
    filters: [
      ...commonDateFilters,
      {
        name: 'criterio_fecha',
        label: 'Fecha a evaluar',
        type: 'select',
        group: 'configuration',
        options: [
          { value: 'solicitud', label: 'Solicitud original' },
          { value: 'ciclo', label: 'Inicio del ciclo' },
          { value: 'resolucion', label: 'Resolución de la solicitud' },
          { value: 'decision', label: 'Decisión individual' },
        ],
      },
      { name: 'resultado_solicitud', label: 'Resultado de la solicitud', type: 'select', options: [{ value: '', label: 'Todos' }, { value: 'Pendiente', label: 'Pendiente' }, { value: 'Aprobada', label: 'Aprobada' }, { value: 'Rechazada', label: 'Rechazada' }, { value: 'Aprobación bloqueada', label: 'Aprobación bloqueada' }, { value: 'Sustituida', label: 'Sustituida' }] },
      { name: 'decision', label: 'Decisión del nivel', type: 'select', options: [{ value: '', label: 'Todas' }, { value: 'Pendiente', label: 'Pendiente' }, { value: 'En espera de nivel anterior', label: 'En espera de nivel anterior' }, { value: 'Aprobada', label: 'Aprobada' }, { value: 'Rechazada', label: 'Rechazada' }, { value: 'No intervino', label: 'No intervino' }] },
      { name: 'requester_public_id', label: 'Solicitante', type: 'sys-user', group: 'additional' },
      { name: 'decider_public_id', label: 'Usuario que decidió', type: 'sys-user', group: 'additional' },
      { name: 'accion', label: 'Acción solicitada', type: 'select', optionsSource: 'backend', buscador: true, group: 'additional' },
      { name: 'recurso', label: 'Recurso afectado', type: 'text', group: 'additional' },
      { name: 'tipo_recurso', label: 'Tipo de recurso', type: 'select', options: APPROVAL_RESOURCE_TYPE_OPTIONS, group: 'additional' },
      { name: 'politica', label: 'Política', type: 'text', group: 'additional' },
      { name: 'solicitud', label: 'ID de solicitud', type: 'text', group: 'additional' },
      { name: 'person_public_id', label: 'Identidad afectada', type: 'person', group: 'additional' },
      { name: 'account_public_id', label: 'Cuenta afectada', type: 'account', group: 'additional' },
      { name: 'application_public_id', label: 'Aplicación afectada', type: 'application', group: 'additional' },
      { name: 'technical_platform_public_id', label: 'Plataforma Técnica afectada', type: 'technical-platform', group: 'additional' },
      { name: 'connector_public_id', label: 'Conector afectado', type: 'connector', group: 'additional' }
    ],
    columns: approvalHistoryColumns
  },
  {
    code: 'AUD_LOGIN',
    name: 'Ingresos a la aplicación',
    category: 'Auditoría',
    description: 'Inicios de sesión correctos, fallidos, bloqueos, IP, usuario utilizado y correlación técnica.',
    purpose: 'Ingresos, intentos fallidos e incidentes de autenticación.',
    audience: 'Seguridad, auditoría interna, soporte y cumplimiento.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['fecha', 'usuario', 'accion', 'ip', 'resultado'],
    quickSearchFilter: 'usuario',
    quickSearchPlaceholder: 'Buscar usuario...',
    statusFilter: 'resultado',
    filters: [...commonDateFilters, { name: 'usuario', label: 'Usuario', type: 'text', placeholder: 'Buscar usuario...' }, { name: 'resultado', label: 'Resultado', type: 'select', valueDomain: 'AuditResult' }],
    columns: auditLoginColumns
  },
  {
    code: 'AUD_ACTIVITY',
    name: 'Auditoría de actividad',
    category: 'Auditoría',
    description: 'Acciones realizadas dentro de SATAxis: consultas, ejecuciones, descargas, cambios operativos y uso de pantallas.',
    purpose: 'Permite saber quién hizo qué, cuándo, desde qué módulo y con qué resultado.',
    audience: 'Auditoría, dueños de proceso y administradores de seguridad.',
    defaultExportFormat: 'PDF',
    defaultSort: { field: 'fecha', direction: 'desc' },
    defaultColumns: [
      'fecha', 'accion', 'usuario', 'solicitado_por', 'entidad', 'registro',
      'motivo', 'resultado',
    ],
    quickSearchFilter: 'usuario',
    quickSearchPlaceholder: 'Buscar usuario...',
    statusFilter: 'resultado',
    filters: [
      ...commonDateFilters,
      { name: 'accion', label: 'Acción', type: 'multi-select', valueDomain: 'AuditAction', buscador: true },
      { name: 'entidad', label: 'Entidad', type: 'select', valueDomain: 'AuditEntity', buscador: true, group: 'additional', section: 'Contexto del evento' },
      { name: 'registro', label: 'Registro', type: 'text', placeholder: 'Buscar registro...', group: 'additional', section: 'Contexto del evento' },
      { name: 'campos_modificados', label: 'Campos modificados', type: 'text', placeholder: 'Filtrar campo modificado...', group: 'additional', section: 'Contexto del evento' },
      { name: 'modulo', label: 'Módulo', type: 'select', valueDomain: 'AuditModule', buscador: true, group: 'additional', section: 'Contexto del evento' },
      {
        name: 'categoria',
        label: 'Categoría',
        type: 'select',
        valueDomain: 'AuditCategory',
        group: 'additional',
        section: 'Contexto del evento',
      },
      {
        name: 'severidad',
        label: 'Criticidad',
        type: 'select',
        options: [
          { value: '', label: 'Todas' },
          { value: 'C', label: 'Crítica' },
          { value: 'E', label: 'Error' },
          { value: 'W', label: 'Advertencia' },
          { value: 'I', label: 'Informativa' },
          { value: 'S', label: 'Severa' },
        ],
        group: 'additional',
        section: 'Diagnóstico',
      },
      { name: 'usuario', label: 'Ejecutado por', type: 'text', group: 'additional', section: 'Actores' },
      { name: 'solicitado_por', label: 'Solicitado por', type: 'text', group: 'additional', section: 'Actores' },
      { name: 'correlacion_tecnica', label: 'Correlación técnica', type: 'text', group: 'additional', section: 'Diagnóstico' },
      { name: 'resultado', label: 'Resultado', type: 'select', valueDomain: 'AuditResult' },
    ],
    columns: auditActivityColumns
  },
  {
    code: 'LOAD_EVENTS',
    name: 'Cargas de información',
    category: 'Datos y matrices',
    description: 'Cargas de información, matrices, importaciones, conectores y sincronizaciones con cantidad procesada y resultado.',
    purpose: 'Muestra qué información entró al catálogo, cuántos registros se cargaron, quién lo hizo y si hubo errores.',
    audience: 'Administradores de datos, auditoría, responsables de conectores y soporte.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['fecha', 'usuario', 'accion', 'mensaje', 'resultado'],
    quickSearchFilter: 'usuario',
    quickSearchPlaceholder: 'Buscar usuario...',
    statusFilter: 'resultado',
    filters: [...commonDateFilters, { name: 'tipoCarga', label: 'Tipo de carga', type: 'select', valueDomain: 'LoadType' },
      { name: 'resultado', label: 'Resultado', type: 'select', options: [
        { value: '', label: 'Todos' }, { value: 'Correcto', label: 'Correcto' },
        { value: 'Correcto con advertencias', label: 'Correcto con advertencias' },
        { value: 'Error', label: 'Error' }, { value: 'En proceso', label: 'En proceso' },
      ] }],
    columns: loadEventsColumns
  },
  {
    code: 'CERT_CAMPAIGN_RESULTS',
    name: 'Informe ejecutivo de certificación',
    category: 'Certificación',
    description: 'Informe gerencial y operativo con la jerarquía Plataforma, Aplicación, Unidad Organizativa, Posición, Rol Laboral y Identidad, más el resultado técnico dentro del alcance.',
    purpose: 'Sirve como evidencia formal de revisión periódica: qué se certificó, qué estuvo correcto, qué tuvo desvío, qué no pudo evaluarse y qué acción se requiere.',
    audience: 'CISO, auditoría, compliance, dueños de aplicaciones y revisores.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['inicio_ejecucion', 'campaña', 'plataforma_tecnica', 'aplicacion', 'persona', 'cuenta', 'resultado'],
    quickSearchFilter: 'campaña',
    quickSearchPlaceholder: 'Buscar campaña...',
    statusFilter: 'resultado',
    filters: [...commonDateFilters, { name: 'estado', label: 'Estado', type: 'select', valueDomain: 'Status' }, { name: 'resultado', label: 'Resultado', type: 'select', valueDomain: 'AccessComparison' }],
    columns: certificationCampaignResultsColumns
  },
  {
    code: 'CERT_DEVIATIONS',
    name: 'Desvíos detectados',
    category: 'Certificación',
    description: SHOW_ORPHAN_REFERENCES ? 'Accesos no esperados, faltantes, cuentas huérfanas, SoD y otros desvíos de certificación.' : 'Accesos no esperados, faltantes, SoD y otros desvíos de certificación.',
    purpose: 'Muestra una fila por cada detección, aunque corresponda al mismo desvío, con su fecha y evidencia de origen.', audience: 'Seguridad, auditoría y responsables de plataformas técnicas y aplicaciones.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['detectado', 'desvio', 'tipo', 'severidad', 'estado', 'persona', 'plataforma_tecnica'],
    quickSearchFilter: 'desvio',
    quickSearchPlaceholder: 'Buscar desvío...',
    statusFilter: 'estado',
    filters: [...commonDateFilters, { name: 'severidad', label: 'Criticidad', type: 'select', valueDomain: 'Criticality' }, { name: 'estado', label: 'Estado', type: 'select', valueDomain: 'Status' }],
    columns: certificationDeviationsColumns
  },
  {
    code: 'ORG_PERSONNEL_BY_POSITION',
    name: 'Personal por rol laboral y ámbito funcional',
    category: 'Gobierno de Identidades',
    description: 'Identidades por rol laboral, unidad organizativa, tipo de unidad y estado laboral.',
    purpose: 'Ayuda a revisar si las identidades están ubicadas correctamente en la organización y si su función justifica sus accesos.',
    audience: 'RRHH, seguridad, owners de proceso y auditoría.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['legajo', 'persona', 'unidad_organizativa', 'posicion_principal', 'estado_laboral'],
    quickSearchFilter: 'persona',
    quickSearchPlaceholder: 'Buscar identidad...',
    statusFilter: 'estado_laboral',
    filters: [{ name: 'position_public_id', label: 'Posición laboral', type: 'position' }, { name: 'labor_role_public_id', label: 'Rol laboral', type: 'labor-role' }, { name: 'organization_unit_public_id', label: 'Unidad organizativa', type: 'organization-unit' }, { name: 'organization_unit_type_public_id', label: 'Tipo de unidad', type: 'organization-unit-type' }, { name: 'cost_center_public_id', label: 'Centro de costo', type: 'cost-center' }, { name: 'estado_laboral', label: 'Estado laboral', type: 'select', valueDomain: 'EmploymentStatus' }, { name: 'person_public_id', label: 'Identidad', type: 'person' }],
    columns: organizationPersonnelColumns
  },
  {
    code: 'ORG_STRUCTURE',
    name: 'Organización completa',
    category: 'Gobierno de Identidades',
    description: 'Empresa, unidades organizativas de cualquier tipo, jerarquía y estado.',
    purpose: 'Valida estructura organizativa, dependencia jerárquica y alcance de certificaciones.',
    audience: 'Seguridad, RRHH, auditoría y responsables de gobierno de Identidades.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['nombre', 'tipo', 'padre', 'estado'],
    quickSearchFilter: 'nombre',
    quickSearchPlaceholder: 'Buscar unidad organizativa...',
    statusFilter: 'estado',
    filters: [{ name: 'estado', label: 'Estado', type: 'select', valueDomain: 'Status' }, { name: 'organization_unit_type_public_id', label: 'Tipo de unidad', type: 'organization-unit-type' }, { name: 'nombre', label: 'Nombre', type: 'text' }],
    columns: organizationStructureColumns
  },
  {
    code: 'ACCESS_BY_PERSON',
    name: 'Accesos por identidad',
    category: 'Accesos reales',
    description: 'Identidad, cuentas asociadas y comparación de Roles y Permisos Técnicos esperados y observados.',
    purpose: 'Calcula el esperado desde el modelo vigente y lo compara con la evidencia observada disponible de cada Cuenta y Plataforma Técnica.',
    audience: 'Seguridad, auditoría, managers y owners de aplicaciones.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['persona', 'cuenta', 'plataforma_tecnica', 'aplicacion', 'roles_esperados', 'permisos_esperados', 'roles_observados', 'permisos_observados', 'comparacion_accesos', 'esperado_calculado_al', 'evidencia_fecha', 'estado_evidencia'],
    quickSearchFilter: 'persona',
    quickSearchPlaceholder: 'Buscar identidad...',
    statusFilter: 'comparacion_accesos',
    filters: [
      { name: 'person_public_id', label: 'Identidad', type: 'person' },
      { name: 'technical_platform_public_id', label: 'Plataforma Técnica', type: 'technical-platform' },
      { name: 'applicationId', label: 'Aplicación', type: 'application' },
      { name: 'comparacion_accesos', label: 'Comparación de accesos', type: 'select', valueDomain: 'AccessComparison' },
    ],
    columns: accessByPersonColumns
  },
  {
    code: 'ACCESS_BY_TECHNICAL_PLATFORM',
    name: 'Accesos por plataforma',
    category: 'Accesos reales',
    description: 'Cuentas, identidades dueñas y comparación de Roles y Permisos esperados y observados por Plataforma Técnica o aplicación.',
    purpose: 'Permite revisar por Plataforma Técnica el esperado calculado desde el modelo vigente y la evidencia observada disponible, con sus fechas.',
    audience: 'Owners de aplicaciones, seguridad y auditoría.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['plataforma_tecnica', 'aplicacion', 'cuenta', 'persona', 'roles_esperados', 'permisos_esperados', 'roles_observados', 'permisos_observados', 'comparacion_accesos', 'esperado_calculado_al', 'evidencia_fecha', 'estado_evidencia'],
    quickSearchFilter: 'plataforma_tecnica',
    quickSearchPlaceholder: 'Buscar plataforma técnica...',
    statusFilter: 'comparacion_accesos',
    filters: [{ name: 'technical_platform_public_id', label: 'Plataforma Técnica', type: 'technical-platform' }, { name: 'applicationId', label: 'Aplicación', type: 'application' }, { name: 'comparacion_accesos', label: 'Comparación de accesos', type: 'select', valueDomain: 'AccessComparison' }],
    columns: accessByTechnicalPlatformColumns
  },
  {
    code: 'PLATFORM_CHANGE_EVIDENCE',
    name: 'Cambios ejecutados y evidencia de plataforma',
    category: 'Operación y evidencia',
    description: 'Registro de cambios operativos aplicados en las plataformas de destino y su evidencia de verificación posterior.',
    purpose: 'Acredita de forma auditable cada operación ejecutada sobre cuentas y derechos de acceso en los sistemas conectados.',
    audience: 'Operaciones, seguridad, auditoría, responsables de aplicaciones y soporte.',
    defaultExportFormat: 'PDF',
    additionalColumnFilters: false,
    defaultColumns: ['fecha', 'persona', 'cuenta', 'plataforma', 'operacion', 'verificacion', 'estado'],
    statusFilter: 'evidence_status',
    filters: [
      ...commonDateFilters,
      { name: 'provider', label: 'Proveedor técnico', type: 'select', valueDomain: 'PlatformProvider', buscador: true },
      { name: 'account_public_id', label: 'Cuenta', type: 'account' },
      { name: 'person_public_id', label: 'Identidad', type: 'person' },
      { name: 'operation', label: 'Operación', type: 'select', valueDomain: 'PlatformChangeOperation', buscador: true },
      { name: 'evidence_status', label: 'Estado', type: 'select', valueDomain: 'PlatformEvidenceStatus' },
      {
        name: 'verification_status', label: 'Resultado de verificación', type: 'select', options: [
          { value: '', label: 'Todos' }, { value: 'Executed', label: 'Ejecutada y verificada' },
          { value: 'VerificationFailed', label: 'Verificación fallida' },
          { value: 'Failed', label: 'Operación fallida' }, { value: 'DryRunCompleted', label: 'Prueba completada' }
        ]
      }
    ],
    columns: platformChangeEvidenceColumns
  },
  {
    code: 'EXPECTED_MODEL',
    name: 'Modelo esperado de acceso — detalle trazable',
    category: 'Modelo esperado',
    description: 'Relaciones reales de Posición Laboral y Rol Laboral con Roles Técnicos y Permisos Técnicos, incluyendo conector y operaciones configuradas.',
    purpose: 'Explica de dónde surge cada acceso esperado y qué configuración técnica existe para consultarlo, otorgarlo, retirarlo y verificarlo.',
    audience: 'Seguridad, responsables del modelo, auditoría y responsables de aplicaciones.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['puesto', 'plataforma_tecnica', 'aplicacion', 'tipo', 'acceso_esperado', 'criticidad', 'estado'],
    quickSearchFilter: 'puesto',
    quickSearchPlaceholder: 'Buscar rol o posición...',
    statusFilter: 'estado',
    filters: [{ name: 'labor_role_public_id', label: 'Rol laboral', type: 'labor-role' }, { name: 'technical_platform_public_id', label: 'Plataforma Técnica', type: 'technical-platform' }, { name: 'estado', label: 'Estado', type: 'select', valueDomain: 'Status' }],
    columns: expectedModelColumns
  },
  {
    code: 'SOD_CONFLICTS',
    name: 'Conflictos SoD',
    category: 'Riesgo y cumplimiento',
    description: 'Reglas SoD, conflictos detectados, criticidad, Identidad o cuenta afectada y estado.',
    purpose: 'Seguimiento de segregación de funciones e incompatibilidades críticas.',
    audience: 'CISO, riesgo operativo, compliance, seguridad y auditoría.',
    defaultExportFormat: 'PDF',
    defaultColumns: ['regla', 'persona', 'cuenta', 'plataforma_tecnica', 'severidad', 'estado', 'detectado'],
    quickSearchFilter: 'regla',
    quickSearchPlaceholder: 'Buscar regla...',
    statusFilter: 'estado',
    filters: [{ name: 'severidad', label: 'Criticidad', type: 'select', valueDomain: 'Criticality' }, { name: 'estado', label: 'Estado', type: 'select', valueDomain: 'Status' }],
    columns: sodConflictsColumns
  }
];

// Estos reportes se conservan para históricos y configuraciones existentes, pero no se ofrecen en el Centro de reportes.
export const hiddenReportTemplateCodes = new Set([
  'LIST_PERSONS',
  'LOAD_EVENTS',
  'CERT_CAMPAIGN_RESULTS',
  'EXPECTED_MODEL',
  'SOD_CONFLICTS',
]);
