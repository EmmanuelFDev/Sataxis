export type FieldType = 'text' | 'textarea' | 'checkbox' | 'date' | 'number' | 'select';

export type Option = {
  value: string;
  label: string;
};

export type LookupConfig = {
  resource: string;
  placeholder?: string;
  allowEmpty?: boolean;
};

export type FieldConfig = {
  name: string;
  label: string;
  type?: FieldType;
  placeholder?: string;
  help?: string;
  required?: boolean;
  options?: Option[];
  lookup?: LookupConfig;
};

export type ColumnConfig = {
  name: string;
  label: string;
  type?: FieldType | 'status' | 'criticality';
  lookup?: LookupConfig;
  required?: boolean;
};

export type ResourceConfig = {
  resource: string;
  path: string;
  title: string;
  description: string;
  icon?: string;
  fields: FieldConfig[];
  columns: ColumnConfig[];
  readOnly?: boolean;
};


const estadoBase: Option[] = [
  { value: 'Active', label: 'Activo' },
  { value: 'Inactive', label: 'Inactivo' },
  { value: 'Disabled', label: 'Deshabilitado' },
  { value: 'Blocked', label: 'Bloqueado' },
  { value: 'Draft', label: 'Borrador' },
  { value: 'PendingApproval', label: 'Pendiente de aprobación' },
  { value: 'Approved', label: 'Aprobado' },
  { value: 'Published', label: 'Publicado' },
  { value: 'Rejected', label: 'Rechazado' },
  { value: 'Archived', label: 'Archivado' },
  { value: 'Open', label: 'Abierto' },
  { value: 'Closed', label: 'Cerrado' },
  { value: 'Running', label: 'En ejecución' },
  { value: 'Completed', label: 'Completado' },
  { value: 'Failed', label: 'Fallido' },
  { value: 'Scheduled', label: 'Programado' },
  { value: 'Paused', label: 'Pausado' }
];

const estadosActivoInactivo: Option[] = [
  { value: 'Active', label: 'Activo' },
  { value: 'Inactive', label: 'Inactivo' }
];

const estadosCampaniaCertificacion: Option[] = [
  { value: 'Draft', label: 'Borrador' },
  { value: 'Scheduled', label: 'Programada' },
  { value: 'Running', label: 'En ejecución' },
  { value: 'Paused', label: 'Pausada' },
  { value: 'PendingVerification', label: 'Pendiente de verificación' },
  { value: 'Completed', label: 'Finalizada' },
  { value: 'Cancelled', label: 'Cancelada' },
  { value: 'Failed', label: 'Fallida' }
];

const criticidad: Option[] = [
  { value: 'Low', label: 'Baja' },
  { value: 'Medium', label: 'Media' },
  { value: 'High', label: 'Alta' },
  { value: 'Critical', label: 'Crítica' }
];

const tipoUsuario: Option[] = [
  { value: 'Employee', label: 'Empleado' },
  { value: 'External', label: 'Externo' },
  { value: 'Vendor', label: 'Proveedor' },
  { value: 'Service', label: 'Servicio' },
  { value: 'Technical', label: 'Técnico' }
];

const estadoLaboral: Option[] = [
  { value: 'Active', label: 'Activo' },
  { value: 'Inactive', label: 'Inactivo' },
  { value: 'Terminated', label: 'Baja' },
  { value: 'Leave', label: 'Licencia' },
  { value: 'Suspended', label: 'Suspendido' }
];

const tiposCuenta: Option[] = [
  { value: 'Named', label: 'Personal' },
  { value: 'Technical', label: 'Técnica' },
  { value: 'Service', label: 'Servicio' }
];

const technicalPlatformTypes: Option[] = [
  { value: 'Directory', label: 'Directorio' },
  { value: 'Database', label: 'Base de datos' },
  { value: 'CoreBanking', label: 'Core bancario' },
  { value: 'Legacy', label: 'Legacy' },
  { value: 'Application', label: 'Aplicación' },
  { value: 'Infrastructure', label: 'Infraestructura' }
];

const ambiente: Option[] = [
  { value: 'Production', label: 'Producción' },
  { value: 'PreProduction', label: 'Preproducción' },
  { value: 'Validacion', label: 'Validación' },
  { value: 'Development', label: 'Desarrollo' }
];

const tipoPermiso: Option[] = [
  { value: 'Read', label: 'Lectura' },
  { value: 'Write', label: 'Escritura' },
  { value: 'Approve', label: 'Aprobación' },
  { value: 'Admin', label: 'Administración' },
  { value: 'Execute', label: 'Ejecución' },
  { value: 'Entitlement', label: 'Permiso' }
];

const tiposModelo: Option[] = [
  { value: 'ByUser', label: 'Por usuario' },
  { value: 'ByPerson', label: 'Por Identidad' },
  { value: 'ByAccount', label: 'Por cuenta' },
  { value: 'ByRole', label: 'Por rol' },
  { value: 'ByPermission', label: 'Por permiso' },
  { value: 'ByApplication', label: 'Por aplicación' },
  { value: 'BySystem', label: 'Por Plataforma Técnica' },
  { value: 'ByOrganizationUnit', label: 'Por unidad organizativa' },
  { value: 'ByPosition', label: 'Por posición laboral' },
  { value: 'CriticalPermissions', label: 'Permisos críticos' },
  { value: 'incompatibilidad', label: 'Segregación de funciones' }
];

const tiposCampoModelo: Option[] = [
  { value: 'Text', label: 'Texto' },
  { value: 'Number', label: 'Número' },
  { value: 'Decimal', label: 'Decimal' },
  { value: 'Date', label: 'Fecha' },
  { value: 'DateTime', label: 'Fecha y hora' },
  { value: 'Boolean', label: 'Sí / No' },
  { value: 'List', label: 'Lista' },
  { value: 'Catalog', label: 'Catálogo' },
  { value: 'User', label: 'Usuario' },
  { value: 'OrganizationUnit', label: 'Unidad organizativa' },
  { value: 'System', label: 'Plataforma Técnica' },
  { value: 'Application', label: 'Aplicación' },
  { value: 'Role', label: 'Rol' },
  { value: 'Permission', label: 'Permiso' },
  { value: 'Group', label: 'Grupo' },
  { value: 'Criticality', label: 'Criticidad' },
  { value: 'Risk', label: 'Riesgo' },
  { value: 'Status', label: 'Estado' },
  { value: 'Evidence', label: 'Evidencia' }
];

const frecuencia: Option[] = [
  { value: 'Monthly', label: 'Mensual' },
  { value: 'Quarterly', label: 'Trimestral' },
  { value: 'Cron', label: 'Programación avanzada' },
  { value: 'SemiAnnual', label: 'Semestral' },
  { value: 'Annual', label: 'Anual' },
  { value: 'OnDemand', label: 'A demanda' }
];

const formatoReporte: Option[] = [
  { value: 'Excel', label: 'Excel' },
  { value: 'CSV', label: 'CSV' },
  { value: 'PDF', label: 'PDF' },
  { value: 'JSON', label: 'JSON' },
  { value: 'HTML', label: 'HTML' },
  { value: 'TXT', label: 'TXT' }
];

const tipoProgramacion: Option[] = [
  { value: 'Manual', label: 'Manual' },
  { value: 'Once', label: 'Una vez' },
  { value: 'Daily', label: 'Diaria' },
  { value: 'Weekly', label: 'Semanal' },
  { value: 'Monthly', label: 'Mensual' },
  { value: 'Quarterly', label: 'Trimestral' },
];

const severidad: Option[] = [
  { value: 'Low', label: 'Baja' },
  { value: 'Medium', label: 'Media' },
  { value: 'High', label: 'Alta' },
  { value: 'Critical', label: 'Crítica' }
];

const tiposIncompatibilidad: Option[] = [
  { value: 'MutuallyExclusiveRoles', label: 'Roles incompatibles' },
  { value: 'MutuallyExclusivePermissions', label: 'Permisos incompatibles' },
  { value: 'ApprovalConflict', label: 'Carga y aprobación superpuestas' },
  { value: 'PaymentConflict', label: 'Conflicto de pagos' },
  { value: 'ProviderConflict', label: 'Conflicto de proveedores' },
  { value: 'UserAdministrationConflict', label: 'Administración y auditoría superpuestas' }
];


const origenReglaIncompatibilidad: Option[] = [
  { value: 'Manual', label: 'Carga manual' },
  { value: 'MatrixSuggested', label: 'Sugerida por modelo esperado esperado' },
  { value: 'Imported', label: 'Importada' }
];

const sysUserTypes: Option[] = [
  { value: 'Internal', label: 'Interno del Sistema' },
  { value: 'ExternalAd', label: 'Externo Active Directory' }
];

const sysAuthenticationSources: Option[] = [
  { value: 'Internal', label: 'Contraseña local' },
  { value: 'ActiveDirectory', label: 'Active Directory' }
];

const sysGroupSources: Option[] = [
  { value: 'Internal', label: 'Interno del Sistema' },
  { value: 'ActiveDirectory', label: 'Active Directory' }
];

const personaLookup = { resource: 'persons', placeholder: 'Seleccione una Identidad', allowEmpty: true };
const sysUserLookup = { resource: 'sysusers', placeholder: 'Seleccione un Usuario del Sistema', allowEmpty: true };
const unidadLookup = { resource: 'organizationunits', placeholder: 'Seleccione una unidad', allowEmpty: true };
const tipoUnidadLookup = { resource: 'organizationunittypes', placeholder: 'Seleccione un tipo', allowEmpty: false };
const unidadPuestoLookup = { resource: 'organizationunitpositions', placeholder: 'Seleccione una combinación unidad / posición', allowEmpty: true };
const asignacionOrganizativaLookup = { resource: 'personorganizationalassignments', placeholder: 'Seleccione una asignación organizativa', allowEmpty: true };
const rolLaboralLookup = { resource: 'laborroles', placeholder: 'Seleccione un rol laboral', allowEmpty: true };
const technicalPlatformLookup = { resource: 'technicalplatforms', placeholder: 'Seleccione una Plataforma Técnica', allowEmpty: true };
const technicalConnectionLookup = { resource: 'technicalconnections', placeholder: 'Seleccione una Conexión Técnica', allowEmpty: true };
const aplicacionLookup = { resource: 'applications', placeholder: 'Seleccione una aplicación', allowEmpty: true };
const permisoTecnicoLookup = { resource: 'technicalpermissions', placeholder: 'Seleccione un Permiso Técnico', allowEmpty: true };
const recursoTecnicoAccesoLookup = { resource: 'technicalaccessresources', placeholder: 'Seleccione un recurso técnico de acceso', allowEmpty: true };
const rolTecnicoLookup = { resource: 'technicalroles', placeholder: 'Seleccione un Rol Técnico', allowEmpty: true };
const cuentaLookup = { resource: 'accounts', placeholder: 'Seleccione una cuenta', allowEmpty: true };
const campaniaLookup = { resource: 'certificationcampaigns', placeholder: 'Seleccione una campaña', allowEmpty: true };
const itemCertificacionLookup = { resource: 'certificationitems', placeholder: 'Seleccione un ítem de certificación', allowEmpty: true };
const desviacionLookup = { resource: 'accessdeviations', placeholder: 'Seleccione un desvío de acceso', allowEmpty: true };
const reglaincompatibilidadLookup = { resource: 'sodrules', placeholder: 'Seleccione una regla incompatibilidad', allowEmpty: true };
const conectorLookup = { resource: 'connectors', placeholder: 'Seleccione un conector', allowEmpty: true };


export const resourceConfigs: ResourceConfig[] = [
  {
    resource: 'companies',
    path: 'companies',
    title: 'Empresa',
    icon: '🏢',
    description: '',
    columns: [
      { name: 'name', label: 'Empresa' }, { name: 'legalName', label: 'Razón social' }, { name: 'taxId', label: 'CUIT / Identificación fiscal' }
    ],
    fields: [
      { name: 'name', label: 'Nombre de la empresa', required: true }, { name: 'legalName', label: 'Razón social' }, { name: 'taxId', label: 'CUIT / Identificación fiscal' }, { name: 'description', label: 'Notas / descripción', type: 'textarea' }
    ]
  },
  {
    resource: 'organizationunittypes',
    path: 'organizationunittypes',
    title: 'Tipos de unidades organizativas',
    icon: '◇',
    description: '',
    columns: [
      { name: 'code', label: 'Código interno' }, { name: 'name', label: 'Tipo de unidad' }, { name: 'status', label: 'Estado', type: 'status' }
    ],
    fields: [
      { name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Nombre', required: true }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }, { name: 'description', label: 'Descripción', type: 'textarea' }
    ]
  },
  {
    resource: 'organizationunits',
    path: 'organizationunits',
    title: 'Unidades organizativas',
    icon: '🧭',
    description: '',
    columns: [
      { name: 'code', label: 'Código interno' }, { name: 'name', label: 'Unidad' }, { name: 'organizationUnitTypeId', label: 'Tipo', lookup: tipoUnidadLookup }, { name: 'status', label: 'Estado', type: 'status' }
    ],
    fields: [
      { name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Nombre de la unidad', required: true }, { name: 'organizationUnitTypeId', label: 'Tipo de unidad', lookup: tipoUnidadLookup, required: true }, { name: 'parentOrganizationUnitId', label: 'Unidad superior', lookup: unidadLookup }, { name: 'responsiblePersonId', label: 'Responsable', lookup: personaLookup }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }, { name: 'description', label: 'Descripción', type: 'textarea' }
    ]
  },
  {
    resource: 'positions', path: 'positions', title: 'Posiciones laborales', icon: '▧', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Posición laboral' }, { name: 'criticality', label: 'Criticidad', type: 'criticality' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Posición laboral', required: true }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'criticality', label: 'Criticidad', type: 'select', options: criticidad }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }]
  },
  {
    resource: 'laborroles', path: 'laborroles', title: 'Roles laborales', icon: '▣', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Rol laboral' }, { name: 'criticality', label: 'Criticidad', type: 'criticality' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Rol laboral', required: true }, { name: 'description', label: 'Descripción funcional', type: 'textarea' }, { name: 'criticality', label: 'Criticidad', type: 'select', options: criticidad }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }]
  },
  {
    resource: 'persons', path: 'persons', title: 'Identidades', icon: '👥', description: '',
    columns: [{ name: 'employeeNumber', label: 'Legajo' }, { name: 'firstName', label: 'Nombre' }, { name: 'lastName', label: 'Apellido' }, { name: 'email', label: 'Correo' }, { name: 'employmentStatus', label: 'Estado laboral', type: 'status' }],
    fields: [
      { name: 'employeeNumber', label: 'Legajo', required: true }, { name: 'firstName', label: 'Nombre', required: true }, { name: 'lastName', label: 'Apellido', required: true }, { name: 'email', label: 'Correo electrónico' }, { name: 'documentNumber', label: 'Documento' }, { name: 'employmentType', label: 'Tipo de vínculo laboral', type: 'select', options: tipoUsuario }, { name: 'employmentStatus', label: 'Estado laboral', type: 'select', options: estadoLaboral }, { name: 'hireDate', label: 'Fecha de ingreso', type: 'date' }, { name: 'terminationDate', label: 'Fecha de baja', type: 'date' }, { name: 'notes', label: 'Observaciones', type: 'textarea' }
    ]
  },
  {
    resource: 'accounts', path: 'accounts', title: 'Cuentas de acceso', icon: '🔐', description: '',
    columns: [{ name: 'username', label: 'Nombre de cuenta' }, { name: 'personId', label: 'Identidad asociada', lookup: personaLookup }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup }, { name: 'accountType', label: 'Tipo' }, { name: 'status', label: 'Estado', type: 'status' }, { name: 'isPrivileged', label: 'Privilegiada', type: 'checkbox' }],
    fields: [
      { name: 'personId', label: 'Identidad asociada (opcional)', lookup: personaLookup }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup }, { name: 'username', label: 'Nombre de cuenta', required: true }, { name: 'domain', label: 'Dominio / inquilino' }, { name: 'accountType', label: 'Tipo de cuenta', type: 'select', options: tiposCuenta }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }, { name: 'lastLoginAt', label: 'Último login', type: 'date' }, { name: 'createdOnPlatformAt', label: 'Alta en plataforma', type: 'date' }, { name: 'expiresAt', label: 'Vence el', type: 'date' }, { name: 'isPrivileged', label: 'Cuenta privilegiada', type: 'checkbox' }, { name: 'source', label: 'Fuente' }, { name: 'notes', label: 'Observaciones', type: 'textarea' }
    ]
  },
  {
    resource: 'technicalplatforms', path: 'technicalplatforms', title: 'Plataformas Técnicas', icon: '🖥️', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Plataforma Técnica' }, { name: 'type', label: 'Tipo' }, { name: 'criticality', label: 'Criticidad', type: 'criticality' }, { name: 'functionalOwnerPersonId', label: 'Responsable funcional', lookup: personaLookup }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [
      { name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Plataforma Técnica', required: true }, { name: 'type', label: 'Tipo de plataforma', type: 'select', options: technicalPlatformTypes }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'criticality', label: 'Criticidad', type: 'select', options: criticidad }, { name: 'technicalOwnerPersonId', label: 'Responsable técnico', lookup: personaLookup }, { name: 'functionalOwnerPersonId', label: 'Responsable funcional', lookup: personaLookup }, { name: 'securityOwnerPersonId', label: 'Responsable de seguridad', lookup: personaLookup }, { name: 'environment', label: 'Ambiente', type: 'select', options: ambiente }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }
    ]
  },
  {
    resource: 'applications', path: 'applications', title: 'Aplicaciones', icon: '📦', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Aplicación' }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'criticality', label: 'Criticidad', type: 'criticality' }, { name: 'certificationFrequency', label: 'Certificación' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Aplicación', required: true }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'criticality', label: 'Criticidad', type: 'select', options: criticidad }, { name: 'functionalOwnerPersonId', label: 'Responsable funcional', lookup: personaLookup }, { name: 'technicalOwnerPersonId', label: 'Responsable técnico', lookup: personaLookup }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }, { name: 'certificationFrequency', label: 'Frecuencia de certificación', type: 'select', options: frecuencia }]
  },
  {
    resource: 'technicalroles', path: 'technicalroles', title: 'Roles Técnicos', icon: '🧩', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Rol Técnico' }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup, required: true }, { name: 'connectorId', label: 'Conector', lookup: conectorLookup, required: true }, { name: 'criticality', label: 'Criticidad', type: 'criticality' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Rol Técnico', required: true }, { name: 'businessApplicationId', label: 'Aplicación', lookup: { ...aplicacionLookup, allowEmpty: false }, required: true }, { name: 'connectorId', label: 'Conector del alcance del Rol Técnico', lookup: { ...conectorLookup, allowEmpty: false }, required: true }, { name: 'description', label: 'Descripción funcional', type: 'textarea' }, { name: 'criticality', label: 'Criticidad', type: 'select', options: criticidad }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }]
  },
  {
    resource: 'technicalpermissions', path: 'technicalpermissions', title: 'Permisos Técnicos', icon: '🛡️', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Permiso Técnico' }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup, required: true }, { name: 'connectorId', label: 'Conector', lookup: conectorLookup, required: true }, { name: 'technicalAccessResourceId', label: 'Recurso', lookup: recursoTecnicoAccesoLookup, required: true }, { name: 'action', label: 'Acción' }, { name: 'criticality', label: 'Criticidad', type: 'criticality' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Permiso Técnico', required: true }, { name: 'businessApplicationId', label: 'Aplicación', lookup: { ...aplicacionLookup, allowEmpty: false }, required: true }, { name: 'connectorId', label: 'Conector que consulta o aplica el Permiso Técnico', lookup: { ...conectorLookup, allowEmpty: false }, required: true }, { name: 'technicalAccessResourceId', label: 'Recurso técnico de acceso', lookup: { ...recursoTecnicoAccesoLookup, allowEmpty: false }, required: true }, { name: 'action', label: 'Acción', required: true }, { name: 'description', label: 'Descripción funcional', type: 'textarea' }, { name: 'criticality', label: 'Criticidad', type: 'select', options: criticidad }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }]
  },
  {
    resource: 'accessgovernancepolicies', path: 'accessgovernancepolicies', title: 'Políticas de gobierno de acceso', icon: '⚖️', description: 'Define requisitos acumulables de justificación, aprobaciones y evidencia.',
    columns: [{ name: 'code', label: 'Código' }, { name: 'name', label: 'Política' }, { name: 'requiresJustification', label: 'Justificación', type: 'checkbox' }, { name: 'requiredApprovalCount', label: 'Aprobaciones' }, { name: 'requiresEvidence', label: 'Evidencia', type: 'checkbox' }, { name: 'minimumCriticality', label: 'Criticidad mínima', type: 'criticality' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código', required: true }, { name: 'name', label: 'Nombre', required: true }, { name: 'requiresJustification', label: 'Requiere justificación', type: 'checkbox' }, { name: 'requiredApprovalCount', label: 'Cantidad de aprobaciones requeridas', type: 'number', required: true }, { name: 'requiresEvidence', label: 'Requiere evidencia', type: 'checkbox' }, { name: 'appliesToGrant', label: 'Aplicable al otorgamiento', type: 'checkbox' }, { name: 'appliesToRevoke', label: 'Aplicable a la revocación', type: 'checkbox' }, { name: 'minimumCriticality', label: 'Criticidad mínima', type: 'select', options: criticidad }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup }, { name: 'connectorType', label: 'Tipo de Conector' }, { name: 'connectorId', label: 'Conector específico', lookup: conectorLookup }, { name: 'technicalAction', label: 'Acción Técnica (sólo permisos)' }, { name: 'technicalRoleId', label: 'Rol Técnico específico', lookup: rolTecnicoLookup }, { name: 'technicalPermissionId', label: 'Permiso Técnico específico', lookup: permisoTecnicoLookup }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }]
  },
  {
    resource: 'matrixgroups',
    path: 'matrix-groups',
    title: 'Grupos de matrices',
    icon: '🗂️',
    description: '',
    columns: [
      { name: 'name', label: 'Grupo' },
      { name: 'description', label: 'Descripción' }
    ],
    fields: [
      { name: 'name', label: 'Nombre del grupo', required: true },
      { name: 'description', label: 'Descripción', type: 'textarea' }
    ]
  },
  {
    resource: 'matrixtemplates', path: 'matrix-templates', title: 'Plantillas de importación de modelo', icon: '☷', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Plantilla' }, { name: 'matrixType', label: 'Tipo de modelo' }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Plantilla', required: true }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'matrixType', label: 'Tipo de modelo', type: 'select', options: tiposModelo }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup }]
  },
  {
    resource: 'technicalconnections', path: 'technicalconnections', title: 'Conexiones técnicas', icon: '🔐', description: 'Accesos técnicos reutilizables por varios Conectores.',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Conexión Técnica' }, { name: 'type', label: 'Tipo' }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Conexión Técnica', required: true }, { name: 'type', label: 'Tipo de conexión', required: true }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }, { name: 'configurationJson', label: 'Datos de conexión', type: 'textarea' }, { name: 'description', label: 'Descripción', type: 'textarea' }]
  },
  {
    resource: 'connectors', path: 'connectors', title: 'Conectores', icon: '🔌', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Conector' }, { name: 'technicalConnectionId', label: 'Conexión Técnica', lookup: technicalConnectionLookup }, { name: 'status', label: 'Estado', type: 'status' }, { name: 'readOnlyMode', label: 'Solo lectura', type: 'checkbox' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Conector', required: true }, { name: 'technicalConnectionId', label: 'Conexión Técnica', lookup: technicalConnectionLookup, required: true }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }, { name: 'readOnlyMode', label: 'Modo solo lectura', type: 'checkbox' }, { name: 'supportsRemediation', label: 'Soporta remediación', type: 'checkbox' }, { name: 'operationalConfigurationJson', label: 'Configuración operativa', type: 'textarea' }, { name: 'description', label: 'Descripción', type: 'textarea' }]
  },
  {
    resource: 'certificationcampaigns', path: 'certification-campaigns', title: 'Campañas y ejecuciones', icon: '✅', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Campaña' }, { name: 'type', label: 'Tipo' }, { name: 'ownerPersonId', label: 'Identidad verificadora', lookup: personaLookup }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Campaña', required: true }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'type', label: 'Tipo de certificación' }, { name: 'scopeJson', label: 'Alcance', type: 'textarea' }, { name: 'status', label: 'Estado', type: 'select', options: estadosCampaniaCertificacion }, { name: 'ownerPersonId', label: 'Identidad verificadora', lookup: personaLookup, help: 'Para programar, ejecutar o verificar la campaña, la Identidad debe tener un Usuario del Sistema activo asociado.' }]
  },
  {
    resource: 'accessremediationtasks', path: 'accessremediationtasks', title: 'Tareas de remediación de acceso', icon: '🛠️', description: '',
    columns: [{ name: 'taskNumber', label: 'Número' }, { name: 'remediationType', label: 'Tipo de remediación' }, { name: 'status', label: 'Estado', type: 'status' }, { name: 'effectiveGovernancePolicyName', label: 'Política efectiva' }, { name: 'approvalCount', label: 'Aprobaciones registradas' }, { name: 'requiredApprovalCount', label: 'Aprobaciones requeridas' }, { name: 'responsibleSysUserId', label: 'Usuario responsable del Sistema', lookup: sysUserLookup }, { name: 'verifierSysUserId', label: 'Usuario verificador del Sistema', lookup: sysUserLookup }, { name: 'recommendedAction', label: 'Acción recomendada' }],
    fields: [{ name: 'taskNumber', label: 'Número de tarea', required: true }, { name: 'accessDeviationId', label: 'Desvío de acceso', lookup: desviacionLookup }, { name: 'certificationCampaignId', label: 'Campaña de certificación', lookup: campaniaLookup }, { name: 'remediationType', label: 'Tipo de remediación' }, { name: 'recommendedAction', label: 'Acción recomendada', type: 'textarea' }, { name: 'justification', label: 'Justificación de gobierno', type: 'textarea' }, { name: 'status', label: 'Estado', type: 'select', options: estadoBase }, { name: 'responsibleSysUserId', label: 'Usuario responsable del Sistema', lookup: sysUserLookup }, { name: 'verifierSysUserId', label: 'Usuario verificador del Sistema', lookup: sysUserLookup }, { name: 'resultSummary', label: 'Resumen del resultado', type: 'textarea' }, { name: 'evidenceReference', label: 'Referencia de evidencia' }, { name: 'comment', label: 'Comentario', type: 'textarea' }, { name: 'errorMessage', label: 'Error', type: 'textarea' }, { name: 'isAutomatic', label: 'Automática', type: 'checkbox' }, { name: 'isDryRunOnly', label: 'Solo simulación', type: 'checkbox' }]
  },
  {
    resource: 'reports', path: 'reports', title: 'Definiciones técnicas de reportes', icon: '📊', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Reporte' }, { name: 'category', label: 'Categoría' }, { name: 'defaultFormat', label: 'Formato' }, { name: 'isActive', label: 'Activo', type: 'checkbox' }],
    fields: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Reporte', required: true }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'category', label: 'Categoría' }, { name: 'defaultFormat', label: 'Formato predeterminado', type: 'select', options: formatoReporte }, { name: 'queryType', label: 'Tipo de consulta' }, { name: 'isActive', label: 'Activo', type: 'checkbox' }]
  },
  {
    resource: 'scheduledjobs', path: 'scheduled-jobs', title: 'Procesos programados', icon: '⏱️', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Proceso' }, { name: 'jobType', label: 'Tipo' }, { name: 'scheduleType', label: 'Programación' }, { name: 'enabled', label: 'Habilitado', type: 'checkbox' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Proceso', required: true }, { name: 'jobType', label: 'Tipo de proceso' }, { name: 'parametersJson', label: 'Parámetros JSON', type: 'textarea' }, { name: 'enabled', label: 'Habilitado', type: 'checkbox' }, { name: 'status', label: 'Estado', type: 'select', options: estadoBase }]
  },
  {
    resource: 'sodrules', path: 'sodrules', title: 'Reglas de segregación de funciones (SoD)', icon: '⚖️', description: '',
    columns: [
      { name: 'code', label: 'Código interno' }, { name: 'name', label: 'Regla' }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup },
      { name: 'firstTechnicalRoleId', label: 'Primer rol técnico', lookup: rolTecnicoLookup }, { name: 'secondTechnicalRoleId', label: 'Segundo rol técnico incompatible', lookup: rolTecnicoLookup },
      { name: 'firstTechnicalPermissionId', label: 'Primer permiso técnico', lookup: permisoTecnicoLookup }, { name: 'secondTechnicalPermissionId', label: 'Segundo permiso técnico incompatible', lookup: permisoTecnicoLookup },
      { name: 'severity', label: 'Severidad' }, { name: 'status', label: 'Estado', type: 'status' }
    ],
    fields: [
      { name: 'code', label: 'Código interno' }, { name: 'name', label: 'Nombre de la incompatibilidad', required: true }, { name: 'description', label: 'Motivo de control', type: 'textarea' },
      { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'businessApplicationId', label: 'Aplicación', lookup: aplicacionLookup },
      { name: 'incompatibilityType', label: 'Tipo de incompatibilidad', placeholder: 'Roles incompatibles, Pago y aprobación, Administración y auditoría...' },
      { name: 'firstTechnicalRoleId', label: 'Acceso A - rol técnico/perfil', lookup: rolTecnicoLookup },
      { name: 'secondTechnicalRoleId', label: 'Acceso B - rol incompatible', lookup: rolTecnicoLookup },
      { name: 'firstTechnicalPermissionId', label: 'Acceso A - permiso/transacción', lookup: permisoTecnicoLookup },
      { name: 'secondTechnicalPermissionId', label: 'Acceso B - permiso incompatible', lookup: permisoTecnicoLookup },
      { name: 'definitionSource', label: 'Origen de la regla', type: 'select', options: origenReglaIncompatibilidad },
      { name: 'severity', label: 'Severidad', type: 'select', options: severidad },
      { name: 'requiresAccessException', label: 'Requiere excepción aprobada', type: 'checkbox' },
      { name: 'validFrom', label: 'Vigente desde', type: 'date' }, { name: 'validTo', label: 'Vigente hasta', type: 'date' }, { name: 'status', label: 'Estado', type: 'select', options: estadosActivoInactivo }
    ]
  },
  {
    resource: 'accounttechnicalpermissionassignments', path: 'accounttechnicalpermissionassignments', title: 'Asignaciones directas de Permisos Técnicos', icon: '⇄', description: '',
    columns: [{ name: 'accountId', label: 'Cuenta', lookup: cuentaLookup }, { name: 'technicalPermissionId', label: 'Permiso Técnico', lookup: permisoTecnicoLookup }, { name: 'sourceSummary', label: 'Fuentes vigentes' }, { name: 'desiredState', label: 'Estado deseado' }, { name: 'observedState', label: 'Estado observado' }, { name: 'status', label: 'Estado', type: 'status' }, { name: 'lastObservedAt', label: 'Última observación', type: 'date' }],
    readOnly: true,
    fields: []
  },
  {
    resource: 'accounttechnicalroleassignments', path: 'accounttechnicalroleassignments', title: 'Roles técnicos por cuenta', icon: '⬡', description: '',
    columns: [{ name: 'accountId', label: 'Cuenta', lookup: cuentaLookup }, { name: 'technicalRoleId', label: 'Rol / perfil', lookup: rolTecnicoLookup }, { name: 'sourceSummary', label: 'Fuentes vigentes' }, { name: 'desiredState', label: 'Estado deseado' }, { name: 'observedState', label: 'Estado observado' }, { name: 'status', label: 'Estado', type: 'status' }, { name: 'lastObservedAt', label: 'Última observación', type: 'date' }],
    readOnly: true,
    fields: []
  },
  {
    resource: 'personorganizationalassignments', path: 'personorganizationalassignments', title: 'Asignaciones organizativas por identidad', icon: '↔', description: 'Vincula una identidad con una combinación válida de unidad organizativa y posición laboral.',
    columns: [{ name: 'personId', label: 'Identidad', lookup: personaLookup }, { name: 'organizationUnitPositionId', label: 'Unidad / posición', lookup: unidadPuestoLookup }, { name: 'isPrimary', label: 'Principal', type: 'checkbox' }, { name: 'assignmentSource', label: 'Origen de la asignación' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'personId', label: 'Identidad', lookup: personaLookup, required: true }, { name: 'organizationUnitPositionId', label: 'Unidad / posición', lookup: unidadPuestoLookup, required: true }, { name: 'isPrimary', label: 'Asignación principal', type: 'checkbox' }, { name: 'validFrom', label: 'Vigente desde', type: 'date' }, { name: 'validTo', label: 'Vigente hasta', type: 'date' }, { name: 'assignmentSource', label: 'Origen de la asignación' }, { name: 'status', label: 'Estado', type: 'select', options: estadoBase }]
  },
  {
    resource: 'personadditionallaborroleassignments', path: 'personadditionallaborroleassignments', title: 'Roles laborales adicionales por Identidad', icon: '⇆', description: '',
    columns: [{ name: 'personId', label: 'Identidad', lookup: personaLookup }, { name: 'laborRoleId', label: 'Rol laboral', lookup: rolLaboralLookup }, { name: 'personOrganizationalAssignmentId', label: 'Contexto organizativo', lookup: asignacionOrganizativaLookup }, { name: 'assignmentSource', label: 'Origen de la asignación' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: [{ name: 'personId', label: 'Identidad', lookup: personaLookup, required: true }, { name: 'laborRoleId', label: 'Rol laboral', lookup: rolLaboralLookup, required: true }, { name: 'personOrganizationalAssignmentId', label: 'Asignación organizativa asociada', lookup: asignacionOrganizativaLookup }, { name: 'validFrom', label: 'Vigente desde', type: 'date' }, { name: 'validTo', label: 'Vigente hasta', type: 'date' }, { name: 'assignmentSource', label: 'Origen de la asignación' }, { name: 'assignmentReason', label: 'Motivo de la asignación', type: 'textarea' }, { name: 'status', label: 'Estado', type: 'select', options: estadoBase }, { name: 'notes', label: 'Observaciones', type: 'textarea' }]
  },
  {
    resource: 'accesspolicyexceptions', path: 'accesspolicyexceptions', title: 'Excepciones de acceso', icon: '◇', description: 'Las concesiones, modificaciones, prórrogas y revocaciones se aplican mediante la política vigente. El vencimiento continúa siendo automático.',
    columns: [{ name: 'certificationCampaignId', label: 'Campaña de certificación', lookup: campaniaLookup }, { name: 'certificationItemId', label: 'Ítem de certificación', lookup: itemCertificacionLookup }, { name: 'justification', label: 'Justificación' }, { name: 'approvedBySysUserId', label: 'Usuario autorizante', lookup: sysUserLookup }, { name: 'expiresAt', label: 'Vence', type: 'date' }, { name: 'status', label: 'Estado', type: 'status' }, { name: 'changePending', label: 'Cambio pendiente', type: 'checkbox' }],
    fields: [{ name: 'certificationCampaignId', label: 'Campaña de certificación', lookup: campaniaLookup }, { name: 'certificationItemId', label: 'Ítem de certificación', lookup: itemCertificacionLookup }, { name: 'accessDeviationId', label: 'Desvío de acceso', lookup: desviacionLookup }, { name: 'justification', label: 'Justificación', type: 'textarea', required: true }, { name: 'expiresAt', label: 'Vence el', type: 'date', required: true }]
  },
  {
    resource: 'sodviolations', path: 'sodviolations', title: 'Incumplimientos de segregación de funciones', icon: '⛔', description: 'Evidencia de consulta. No admite edición administrativa genérica.',
    readOnly: true,
    columns: [{ name: 'personId', label: 'Identidad', lookup: personaLookup }, { name: 'soDRuleId', label: 'Incompatibilidad', lookup: reglaincompatibilidadLookup }, { name: 'accountId', label: 'Cuenta', lookup: cuentaLookup }, { name: 'technicalPlatformId', label: 'Plataforma Técnica', lookup: technicalPlatformLookup, required: true }, { name: 'severity', label: 'Severidad', type: 'criticality' }, { name: 'status', label: 'Estado', type: 'status' }],
    fields: []
  },
  {
    resource: 'sysusers', path: 'sysusers', title: 'Usuarios del Sistema', icon: '👤', description: '',
    columns: [{ name: 'username', label: 'Usuario' }, { name: 'email', label: 'Correo' }, { name: 'displayName', label: 'Nombre visible' }, { name: 'userType', label: 'Tipo' }, { name: 'isActive', label: 'Activo', type: 'checkbox' }],
    fields: [
      { name: 'username', label: 'Usuario', required: true },
      { name: 'email', label: 'Correo electrónico' },
      { name: 'displayName', label: 'Nombre visible' },
      { name: 'userType', label: 'Tipo de Usuario del Sistema', type: 'select', options: sysUserTypes },
      { name: 'isActive', label: 'Activo', type: 'checkbox' }
    ]
  },
  {
    resource: 'sysgroups', path: 'sysgroups', title: 'Grupos de acceso del Sistema', icon: '◫', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Grupo' }, { name: 'groupSource', label: 'Origen' }, { name: 'externalAccountName', label: 'Grupo AD' }, { name: 'isActive', label: 'Activo', type: 'checkbox' }],
    fields: [
      { name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Grupo', required: true }, { name: 'description', label: 'Descripción', type: 'textarea' },
      { name: 'groupSource', label: 'Origen del grupo', type: 'select', options: sysGroupSources },
      { name: 'externalAccountName', label: 'Nombre de cuenta del grupo AD' },
      { name: 'isActive', label: 'Activo', type: 'checkbox' }
    ]
  },
  {
    resource: 'sysroles', path: 'sysroles', title: 'Roles de acceso del Sistema', icon: '◇', description: '',
    columns: [{ name: 'code', label: 'Código interno' }, { name: 'name', label: 'Rol de acceso' }, { name: 'isSystemRole', label: 'Rol protegido del sistema', type: 'checkbox' }, { name: 'isActive', label: 'Activo', type: 'checkbox' }],
    fields: [{ name: 'code', label: 'Código interno', required: true }, { name: 'name', label: 'Rol de acceso', required: true }, { name: 'description', label: 'Descripción', type: 'textarea' }, { name: 'sysMenuPermissionsJson', label: 'Permisos por opción de menú (JSON)', type: 'textarea' }, { name: 'isSystemRole', label: 'Rol protegido del sistema', type: 'checkbox' }, { name: 'isActive', label: 'Activo', type: 'checkbox' }]
  }
];

export const valueTranslations: Record<string, string> = Object.fromEntries([
  ...estadoBase,
  ...criticidad,
  ...tipoUsuario,
  ...estadoLaboral,
  ...tiposCuenta,
  ...technicalPlatformTypes,
  ...ambiente,
  ...tipoPermiso,
  ...tiposModelo,
  ...tiposCampoModelo,
  ...frecuencia,
  ...formatoReporte,
  ...tipoProgramacion,
  ...severidad,
  ...tiposIncompatibilidad,
  ...origenReglaIncompatibilidad,
  ...sysUserTypes,
  ...sysAuthenticationSources,
  ...sysGroupSources
].map(option => [option.value, option.label]));
