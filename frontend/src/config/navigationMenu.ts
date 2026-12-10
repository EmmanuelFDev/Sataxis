import {
  WORKER_LOGS_LABEL,
  WORKER_NAVIGATION_GROUP_LABEL,
  WORKER_OPERATIONS_LABEL,
} from '@/shared/constants/workerNavigationLabels';

export type IconName =
  | 'home' | 'company' | 'costCenter' | 'orgTree' | 'orgUnit' | 'orgUnitType' | 'users' | 'person' | 'position' | 'role' | 'account'
  | 'agileOverview' | 'tribe' | 'squad' | 'chapter' | 'guild' | 'agileRole' | 'assignment' | 'expected' | 'risk'
  | 'technicalPlatform' | 'technicalConnection' | 'permission' | 'application' | 'connector' | 'function' | 'group' | 'matrix' | 'import' | 'database' | 'workflow' | 'target'
  | 'certification' | 'run' | 'schedule' | 'campaign' | 'deviation' | 'remediation'
  | 'exception' | 'evidence' | 'report' | 'audit' | 'settings' | 'worker' | 'security'
  | 'processAccounts' | 'notifications' | 'mailTemplates' | 'governance'
  | 'changeTasks' | 'governancePolicies' | 'changeGovernance' | 'accessGovernance';

export type MenuLink = {
  key: string;
  to: string;
  label: string;
  icon: IconName;
};

export type MenuSubgroup = {
  key: string;
  label: string;
  icon: IconName;
  links: MenuLink[];
};

export type MenuItem = MenuLink | MenuSubgroup;

export type MenuGroup = {
  title: string;
  icon: IconName;
  to?: string;
  key?: string;
  links?: MenuItem[];
};

export type MenuOption = {
  group: string;
  key: string;
  label: string;
  path: string;
};

export const NAVIGATION_GROUPS: MenuGroup[] = [
  { title: 'Inicio', icon: 'home', to: '/', key: 'dashboard' },
  {
    title: 'Organización formal', icon: 'company', links: [
      { key: 'companies', to: '/companies', label: 'Información de la empresa', icon: 'company' },
      { key: 'org-tree', to: '/org-tree', label: 'Estructura de la empresa', icon: 'orgTree' },
      { key: 'org-units', to: '/organizationunits', label: 'Unidades organizativas', icon: 'orgUnit' },
      { key: 'organization-unit-types', to: '/organizationunittypes', label: 'Tipos de unidad', icon: 'orgUnitType' },
      { key: 'business-processes', to: '/businessprocesses', label: 'Procesos de negocio', icon: 'workflow' },
      { key: 'cost-centers', to: '/costcenters', label: 'Centros de costo', icon: 'costCenter' },
      { key: 'positions', to: '/positions', label: 'Posiciones laborales', icon: 'position' },
      { key: 'labor-roles', to: '/laborroles', label: 'Roles laborales', icon: 'role' },
    ],
  },
  {
    title: 'Organización Agile', icon: 'tribe', links: [
      { key: 'agile-overview', to: '/agile-governance', label: 'Vista Agile', icon: 'agileOverview' },
      { key: 'agile-tribes', to: '/agile-governance/tribes', label: 'Tribes', icon: 'tribe' },
      { key: 'agile-squads', to: '/agile-governance/squads', label: 'Squads', icon: 'squad' },
      { key: 'agile-chapters', to: '/agile-governance/chapters', label: 'Chapters', icon: 'chapter' },
      { key: 'agile-guilds', to: '/agile-governance/guilds', label: 'Guilds', icon: 'guild' },
      { key: 'agile-roles', to: '/agile-governance/roles', label: 'Roles Agile', icon: 'agileRole' },
      { key: 'agile-role-configurations', to: '/agile-governance/role-configurations', label: 'Asignación de Roles Agile', icon: 'assignment' },
    ],
  },
  {
    title: 'Gestión de identidades', icon: 'users', links: [
      { key: 'persons', to: '/persons', label: 'Identidades', icon: 'person' },
    ],
  },
  {
    title: 'Plataformas técnicas y accesos', icon: 'application', links: [
      { key: 'technical-platforms', to: '/technicalplatforms', label: 'Plataformas técnicas', icon: 'technicalPlatform' },
      { key: 'business-applications', to: '/applications', label: 'Aplicaciones', icon: 'application' },
      { key: 'technical-roles', to: '/technicalroles', label: 'Roles técnicos', icon: 'role' },
      { key: 'technical-permissions', to: '/technicalpermissions', label: 'Permisos técnicos', icon: 'permission' },
      { key: 'accounts', to: '/accounts', label: 'Cuentas', icon: 'account' },
      { key: 'technical-connections', to: '/technicalconnections', label: 'Conexiones técnicas', icon: 'technicalConnection' },
      { key: 'connectors', to: '/connectors', label: 'Conectores', icon: 'connector' },
    ],
  },
  {
    title: 'Certificación de accesos', icon: 'certification', links: [
      {
        key: 'certification-process', to: '/certification-process', label: 'Procesos de certificación', icon: 'run'
      },
      { key: 'certification-campaigns', to: '/certification-campaigns', label: 'Campañas ejecutadas', icon: 'campaign' },
      { key: 'deviations', to: '/accessdeviations', label: 'Desvíos detectados', icon: 'deviation' },
    ],
  },
  {
    title: 'Gestión de cambios', icon: 'workflow', links: [
      { key: 'access-change-tasks', to: '/access-change-tasks', label: 'Tareas de cambios', icon: 'changeTasks' },
      { key: 'governance-policies', label: 'Políticas de gobierno', icon: 'governancePolicies', links: [
        { key: 'access-approval-policy', to: '/access-approval-policy', label: 'Gobierno de cambios', icon: 'changeGovernance' },
        { key: 'access-governance-policies', to: '/accessgovernancepolicies', label: 'Gobierno de accesos', icon: 'accessGovernance' },
      ] },
    ],
  },
  {
    title: WORKER_NAVIGATION_GROUP_LABEL, icon: 'worker', links: [
      { key: 'worker-operations', to: '/worker-operations', label: WORKER_OPERATIONS_LABEL, icon: 'workflow' },
      { key: 'worker-logs', to: '/worker-logs', label: WORKER_LOGS_LABEL, icon: 'audit' },
    ],
  },
  {
    title: 'Auditoría y reportes', icon: 'audit', links: [
      { key: 'reports', to: '/reports', label: 'Centro de reportes', icon: 'report' },
      { key: 'report-executions', to: '/reportruns', label: 'Historial de exportaciones', icon: 'evidence' },
      // La auditoría se consulta desde el reporte canónico AUD_ACTIVITY.
      // Se conserva /audit como ruta interna para no romper enlaces existentes.
      // { key: 'audit', to: '/audit', label: 'Auditoría de actividad', icon: 'audit' },
    ],
  },
  {
    title: 'Configuración', icon: 'settings', links: [
      { key: 'access-settings', to: '/system-parameters?section=access', label: 'Acceso y sesión', icon: 'account' },
      { key: 'directory', to: '/system-parameters?section=directory', label: 'Directorio externo', icon: 'connector' },
      { key: 'worker-config', to: '/system-parameters?section=worker', label: 'Worker y colas', icon: 'worker' },
      { key: 'process-accounts', to: '/system-parameters?section=processAccounts', label: 'Cuentas de proceso', icon: 'processAccounts' },
      { key: 'notification-settings', to: '/system-parameters?section=notifications', label: 'Notificaciones', icon: 'notifications' },
      { key: 'mail-templates', to: '/system-parameters?section=templates', label: 'Plantillas de correo', icon: 'mailTemplates' },
      { key: 'demo-data', to: '/system-parameters?section=demo', label: 'Datos de prueba', icon: 'database' },
      { key: 'governance-settings', to: '/system-parameters?section=governance', label: 'Gobierno', icon: 'governance' },
      { key: 'users', to: '/sysusers', label: 'Usuarios del sistema', icon: 'users' },
      { key: 'system-groups', to: '/sysgroups', label: 'Grupos de acceso del Sistema', icon: 'group' },
      { key: 'internal-roles', to: '/sysroles', label: 'Roles del sistema', icon: 'certification' },
    ],
  },
  ...(import.meta.env.DEV ? [{
    title: 'Laboratorio', icon: 'settings' as const, links: [
      { key: 'lab-split', to: '/lab/split', label: 'Split Layout Lab', icon: 'settings' as const },
      { key: 'lab-drawer', to: '/lab/drawer', label: 'Drawer Layout Lab', icon: 'settings' as const },
      { key: 'lab-home', to: '/lab/home', label: 'Home Lab Demo', icon: 'settings' as const },
      { key: 'lab-dimensions', to: '/lab/dimensions', label: 'Procesos de certificación', icon: 'settings' as const },
    ],
  }] : []),
];

export function visibleNavigationGroups(canRead: Readonly<Partial<Record<string, boolean>>>): MenuGroup[] {
  return NAVIGATION_GROUPS.flatMap(group => {
    if (group.to) return [group];

    const links = (group.links ?? []).flatMap<MenuItem>(item => {
      if (!('links' in item)) return canRead[item.key] ? [item] : [];

      const visibleLinks = item.links.filter(link => canRead[link.key]);
      return visibleLinks.length ? [{ ...item, links: visibleLinks }] : [];
    });
    return links.length ? [{ ...group, links }] : [];
  });
}

export const MENU_OPTIONS: MenuOption[] = NAVIGATION_GROUPS.flatMap((group) => {
  if (group.to) {
    return [
      {
        group: group.title,
        key: group.key ?? 'dashboard',
        label: group.title === 'Inicio' ? 'Tablero ejecutivo' : group.title,
        path: group.to,
      },
    ];
  }

  const links = (group.links ?? []).flatMap((item) => 'links' in item ? item.links : [item]);
  return links.map((link) => ({
    group: group.title,
    key: link.key,
    label: link.label,
    path: link.to,
  }));
});
