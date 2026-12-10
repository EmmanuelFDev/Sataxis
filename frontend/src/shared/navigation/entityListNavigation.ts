export type EntityListNavigationKind =
  | 'actionGovernancePolicy'
  | 'accessGovernancePolicy'
  | 'account'
  | 'agileRole'
  | 'application'
  | 'businessProcess'
  | 'chapter'
  | 'connector'
  | 'costCenter'
  | 'guild'
  | 'laborRole'
  | 'organizationUnit'
  | 'organizationUnitType'
  | 'person'
  | 'position'
  | 'roleConfiguration'
  | 'scheduledJob'
  | 'sodRule'
  | 'squad'
  | 'sysGroup'
  | 'sysRole'
  | 'sysUser'
  | 'technicalConnection'
  | 'technicalPermission'
  | 'technicalPlatform'
  | 'technicalRole'
  | 'tribe';

export interface EntityListNavigationTarget {
  kind: EntityListNavigationKind;
  id: string;
  label?: string;
}

interface EntityNavigationDefinition {
  to: string;
  stateKey: string;
  label: string;
  readPermission: string | null;
}

const ENTITY_NAVIGATION_DEFINITIONS: Record<EntityListNavigationKind, EntityNavigationDefinition> = {
  actionGovernancePolicy: { to: '/access-approval-policy', stateKey: 'actionGovernancePolicyId', label: 'Política de cambio', readPermission: 'ActionGovernancePolicy.Read' },
  accessGovernancePolicy: { to: '/accessgovernancepolicies', stateKey: 'accessGovernancePolicyId', label: 'Política de acceso', readPermission: 'AccessGovernancePolicy.Read' },
  account: { to: '/accounts', stateKey: 'accountId', label: 'Cuenta', readPermission: 'Account.Read' },
  agileRole: { to: '/agile-governance/roles', stateKey: 'agileRoleId', label: 'Rol Agile', readPermission: 'AgileRole.Read' },
  application: { to: '/applications', stateKey: 'applicationId', label: 'Aplicación', readPermission: 'BusinessApplication.Read' },
  businessProcess: { to: '/businessprocesses', stateKey: 'businessProcessId', label: 'Proceso de negocio', readPermission: 'BusinessProcess.Read' },
  chapter: { to: '/agile-governance/chapters', stateKey: 'chapterId', label: 'Chapter', readPermission: 'AgileChapter.Read' },
  connector: { to: '/connectors', stateKey: 'connectorId', label: 'Conector', readPermission: 'Connector.Read' },
  costCenter: { to: '/costcenters', stateKey: 'costCenterId', label: 'Centro de costo', readPermission: 'CostCenter.Read' },
  guild: { to: '/agile-governance/guilds', stateKey: 'guildId', label: 'Guild', readPermission: 'AgileGuild.Read' },
  laborRole: { to: '/laborroles', stateKey: 'laborRoleId', label: 'Rol laboral', readPermission: 'LaborRole.Read' },
  organizationUnit: { to: '/organizationunits', stateKey: 'organizationUnitId', label: 'Unidad organizativa', readPermission: 'OrganizationUnit.Read' },
  organizationUnitType: { to: '/organizationunittypes', stateKey: 'organizationUnitTypeId', label: 'Tipo de unidad', readPermission: 'OrganizationUnitType.Read' },
  person: { to: '/persons', stateKey: 'personId', label: 'Identidad', readPermission: 'Person.Read' },
  position: { to: '/positions', stateKey: 'positionId', label: 'Posición', readPermission: 'Position.Read' },
  roleConfiguration: { to: '/agile-governance/role-configurations', stateKey: 'roleConfigurationId', label: 'Configuración Agile', readPermission: 'AgileRole.Read' },
  scheduledJob: { to: '/scheduled-jobs', stateKey: 'scheduledJobId', label: 'Tarea programada', readPermission: 'ScheduledJob.Read' },
  sodRule: { to: '/sodrules', stateKey: 'sodRuleId', label: 'Regla SoD', readPermission: null },
  squad: { to: '/agile-governance/squads', stateKey: 'squadId', label: 'Squad', readPermission: 'AgileSquad.Read' },
  sysGroup: { to: '/sysgroups', stateKey: 'sysGroupId', label: 'Grupo del sistema', readPermission: 'SysGroup.Read' },
  sysRole: { to: '/sysroles', stateKey: 'sysRoleId', label: 'Rol del sistema', readPermission: 'SysRole.Read' },
  sysUser: { to: '/sysusers', stateKey: 'sysUserId', label: 'Usuario del sistema', readPermission: 'SysUser.Read' },
  technicalConnection: { to: '/technicalconnections', stateKey: 'technicalConnectionId', label: 'Conexión técnica', readPermission: 'TechnicalConnection.Read' },
  technicalPermission: { to: '/technicalpermissions', stateKey: 'technicalPermissionId', label: 'Permiso técnico', readPermission: 'TechnicalPermission.Read' },
  technicalPlatform: { to: '/technicalplatforms', stateKey: 'technicalPlatformId', label: 'Plataforma técnica', readPermission: 'TechnicalPlatform.Read' },
  technicalRole: { to: '/technicalroles', stateKey: 'technicalRoleId', label: 'Rol técnico', readPermission: 'TechnicalRole.Read' },
  tribe: { to: '/agile-governance/tribes', stateKey: 'tribeId', label: 'Tribe', readPermission: 'AgileTribe.Read' },
};

export function canReadEntityListTarget(
  kind: EntityListNavigationKind,
  grantedPermissions?: readonly string[],
): boolean {
  const permission = ENTITY_NAVIGATION_DEFINITIONS[kind].readPermission;
  return permission !== null && grantedPermissions?.includes(permission) === true;
}

export function entityListNavigation(target: EntityListNavigationTarget) {
  const definition = ENTITY_NAVIGATION_DEFINITIONS[target.kind];
  return {
    to: definition.to,
    state: {
      [definition.stateKey]: target.id,
      mode: 'view' as const,
    },
    label: target.label ?? definition.label,
  };
}

export const ENTITY_CREATE_QUERY_PARAM = 'create';
export const ENTITY_CREATE_QUERY_VALUE = '1';

function resolveBasePath(): string {
  if (typeof document === 'undefined' || typeof window === 'undefined') return '';
  const baseHref = document.querySelector('base')?.getAttribute('href');
  if (!baseHref) return '';
  try {
    const pathname = new URL(baseHref, window.location.origin).pathname.replace(/\/$/, '');
    return pathname === '/' ? '' : pathname;
  } catch {
    return '';
  }
}

export function entityCreateHref(kind: EntityListNavigationKind): string {
  const definition = ENTITY_NAVIGATION_DEFINITIONS[kind];
  const basePath = resolveBasePath();
  return `${basePath}${definition.to}?${ENTITY_CREATE_QUERY_PARAM}=${ENTITY_CREATE_QUERY_VALUE}`;
}

export function entityCreateLabel(kind: EntityListNavigationKind): string {
  const definition = ENTITY_NAVIGATION_DEFINITIONS[kind];
  return `Crear ${definition.label}`;
}

export function entityNavigationTarget(
  kind: EntityListNavigationKind,
  id: string | number,
  label?: string,
): EntityListNavigationTarget {
  return { kind, id: String(id), label };
}
