import type { EntityId } from '@/shared/entityId';
import systemMenuLabels from '@/shared/domain/system-menu-labels.json';
import type { SysUserAssignmentState, SysRoleGroupState } from '@/features/sysusers/domain/sysSecurityAssignmentTypes';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import {
  WORKER_LOGS_LABEL,
  WORKER_NAVIGATION_GROUP_LABEL,
  WORKER_OPERATIONS_LABEL,
} from '@/shared/constants/workerNavigationLabels';

export type SysRoleAction = "view" | "create" | "edit" | "delete";

export type SysRoleInput = {
  code: string;
  name: string;
  description: string;
  isActive: boolean;
  isSystemRole: boolean;
  sysMenuPermissionsJson: string;
};

export type SysRoleRow = SysRoleInput & {
  resourcePermissionKeys?: string[];
  id: EntityId;
  rowVersion: string;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  creationPending?: boolean;
  governedTask?: import('@/shared/governed-operations/governedModelChangeFeedback').GovernedModelTaskResult | null;
  directUserCount: number;
  groupCount: number;
  sysUserIds: EntityId[];
  sysGroupIds: EntityId[];
  sysUserCollectionVersion: string;
  sysGroupCollectionVersion: string;
  assignedUsers: SysUserAssignmentState[];
  assignedGroups: SysRoleGroupState[];
};

export type LifecycleDeleteResponse = {
  deleted?: boolean;
  id?: EntityId;
};

export type SysMenuPermission = { menuKey: string; view: boolean; create: boolean; edit: boolean; delete: boolean };
export type SysMenuPermissionModel = { version: number; permissions: SysMenuPermission[]; updatedAt?: string };
export type SysMenuOption = { group: string; key: string; label: string; path: string };

const menuLabels = new Map<string, string>(Object.entries(systemMenuLabels));
export const SYS_MENU_OPTIONS: SysMenuOption[] = [
  { group: "Inicio", key: "dashboard", label: "Tablero ejecutivo", path: "/" },
  { group: "Organización formal", key: "companies", label: "Empresa", path: "/companies" },
  { group: "Organización formal", key: "org-tree", label: "Estructura de la empresa", path: "/org-tree" },
  { group: "Organización formal", key: "organizationunits", label: "Unidades organizativas", path: "/organizationunits" },
  { group: "Organización formal", key: "positions", label: "Posiciones laborales", path: "/positions" },
  { group: "Organización formal", key: "laborroles", label: "Roles laborales", path: "/laborroles" },
  { group: "Identidades", key: "persons", label: "Identidades", path: "/persons" },
  { group: "Organización ágil", key: "agile-overview", label: "Vista Agile", path: "/agile-governance" },
  { group: "Organización ágil", key: "agile-tribes", label: "Tribes", path: "/agile-governance/tribes" },
  { group: "Organización ágil", key: "agile-squads", label: "Squads", path: "/agile-governance/squads" },
  { group: "Organización ágil", key: "agile-chapters", label: "Chapters", path: "/agile-governance/chapters" },
  { group: "Organización ágil", key: "agile-guilds", label: "Guilds", path: "/agile-governance/guilds" },
  { group: "Organización ágil", key: "agile-roles", label: "Roles Agile", path: "/agile-governance/roles" },
  { group: "Organización ágil", key: "agile-role-configurations", label: "Asignación de Roles Agile", path: "/agile-governance/role-configurations" },
  { group: "Plataformas y aplicaciones", key: "technicalplatforms", label: "Plataformas Técnicas", path: "/technicalplatforms" },
  { group: "Plataformas y aplicaciones", key: "applications", label: "Aplicaciones", path: "/applications" },
  { group: "Plataformas y aplicaciones", key: "technicalroles", label: "Roles Técnicos", path: "/technicalroles" },
  { group: "Plataformas y aplicaciones", key: "connectors", label: "Conectores", path: "/connectors" },
  { group: "Certificación de accesos", key: "certification-process", label: "Crear / ejecutar certificación", path: "/certification-process" },
  { group: "Certificación de accesos", key: "scheduled-jobs", label: "Procesos programados", path: "/scheduled-jobs" },
  { group: "Certificación de accesos", key: "certification-campaigns", label: "Campañas", path: "/certification-campaigns" },
  { group: "Certificación de accesos", key: "accessdeviations", label: "Desvíos de acceso", path: "/accessdeviations" },
  { group: WORKER_NAVIGATION_GROUP_LABEL, key: "worker-operations", label: WORKER_OPERATIONS_LABEL, path: "/worker-operations" },
  { group: WORKER_NAVIGATION_GROUP_LABEL, key: "worker-configuration", label: "Configuración de colas", path: "/system-parameters?section=worker" },
  { group: WORKER_NAVIGATION_GROUP_LABEL, key: "worker-logs", label: WORKER_LOGS_LABEL, path: "/worker-logs" },
  { group: "Auditoría y reportes", key: "reports", label: "Reportes disponibles", path: "/reports" },
  { group: "Auditoría y reportes", key: "reportruns", label: "Historial de reportes", path: "/reportruns" },
  { group: "Auditoría y reportes", key: "audit", label: "Auditoría general", path: "/audit" },
  { group: "Configuración", key: "system-parameters", label: "Configuración", path: "/system-parameters?section=access" },
  { group: "Configuración", key: "sysusers", label: "Usuarios del Sistema", path: "/sysusers" },
  { group: "Configuración", key: "sysroles", label: "Roles de acceso del Sistema", path: "/sysroles" },
  { group: "Configuración", key: "language", label: "Idioma", path: "/language" },
].map(option => ({ ...option, label: menuLabels.get(option.key) ?? option.label }));

export const EMPTY_SYS_ROLE_DRAFT: SysRoleInput = { code: "", name: "", description: "", isActive: true, isSystemRole: false, sysMenuPermissionsJson: "{}" };

export function textValue(sysRole: SysRoleInput | SysRoleRow | null | undefined, key: "code" | "name" | "description" | "sysMenuPermissionsJson") {
  return sysRole?.[key] ?? "";
}

export function defaultSysMenuPermissions(sysRole?: SysRoleRow | null): SysMenuPermission[] {
  const code = textValue(sysRole, "code").toUpperCase();
  const name = textValue(sysRole, "name").toUpperCase();
  const fullAccess = code.includes("ADMIN") || code.includes("SUPER") || name.includes("ADMIN") || name.includes("SUPER");
  const readOnly = code.includes("READ") || code.includes("CONSULT") || name.includes("CONSULT") || name.includes("LECTURA") || name.includes("AUDITOR");
  return SYS_MENU_OPTIONS.map((option) => ({ menuKey: option.key, view: fullAccess || readOnly, create: fullAccess, edit: fullAccess, delete: fullAccess }));
}

export function normalizeSysMenuPermissions(sysRole?: SysRoleRow | null) {
  const json = textValue(sysRole, "sysMenuPermissionsJson");
  let parsed: Partial<SysMenuPermissionModel> | null = null;
  if (json.trim()) {
    try { parsed = JSON.parse(json) as Partial<SysMenuPermissionModel>; } catch { parsed = null; }
  }
  const fallback = defaultSysMenuPermissions(sysRole);
  const map = new Map<string, SysMenuPermission>();
  for (const item of Array.isArray(parsed?.permissions) ? parsed.permissions : fallback) {
    if (typeof item?.menuKey !== "string") continue;
    const menuKey = item.menuKey.toLowerCase();
    const permission = { menuKey, view: item.view === true, create: item.create === true, edit: item.edit === true, delete: item.delete === true };
    map.set(menuKey, permission);
  }
  return SYS_MENU_OPTIONS.map(option => map.get(option.key) ?? emptyPermission(option.key));
}

export function serializeSysMenuPermissions(permissions: SysMenuPermission[]) {
  const model: SysMenuPermissionModel = { version: 3, updatedAt: new Date().toISOString(),
    permissions: permissions.filter(permission => SYS_MENU_OPTIONS.some(option => option.key === permission.menuKey))
      .map(({ menuKey, view, create, edit, delete: remove }) => ({ menuKey, view, create, edit, delete: remove })) };
  return JSON.stringify(model, null, 2);
}

const BASIC_ACTIONS = ["view", "create", "edit", "delete"] as const;
export function permissionActions(): readonly SysRoleAction[] {
  return BASIC_ACTIONS;
}

export function setMenuPermissionAction(permission: SysMenuPermission, action: SysRoleAction, value: boolean): SysMenuPermission {
  if (!permissionActions().includes(action)) return permission;
  const next = { ...permission, [action]: value };
  if (value) next.view = true;
  if (action === "view" && !value) return emptyPermission(permission.menuKey);
  return next;
}

function emptyPermission(menuKey: string): SysMenuPermission {
  return { menuKey, view: false, create: false, edit: false, delete: false };
}

export function applyPermissionPreset(permission: SysMenuPermission, preset: string): SysMenuPermission {
  const empty = emptyPermission(permission.menuKey);
  switch (preset) {
    case "full":
      return permissionActions().reduce((next, action) => setMenuPermissionAction(next, action, true), empty);
    case "read":
      return setMenuPermissionAction(empty, "view", true);
    case "none":
      return empty;
    default:
      return permission;
  }
}

export function sysRoleGroupOptions() {
  return SYS_MENU_OPTIONS.reduce<Record<string, SysMenuOption[]>>((acc, option) => {
    acc[option.group] = acc[option.group] ?? [];
    acc[option.group].push(option);
    return acc;
  }, {});
}

export function sysRoleDeletionImpact(sysRole: Pick<SysRoleRow, "directUserCount" | "groupCount">) {
  const directUsers = sysRole.directUserCount === 1 ? "1 usuario directo" : `${sysRole.directUserCount} usuarios directos`;
  const groups = sysRole.groupCount === 1 ? "1 grupo" : `${sysRole.groupCount} grupos`;
  return `Este rol conserva relaciones con ${directUsers} y ${groups}. Al aplicarse la baja, dejará de otorgar acceso por estas relaciones, pero las relaciones se conservarán para trazabilidad.`;
}
