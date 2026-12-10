import { accessModelEntityLabel } from "./accessModelPresentation";
import { normalizeSearchText } from "@/shared/utils/textSearch";
import type {
  AccessModelData,
  AccessModelKpis,
  AccessModelPermission,
  AccessModelRow,
} from "./types/accessModelTypes";

function addAliases<T>(map: Map<string, T>, aliases: string[], value: T) {
  for (const alias of aliases) map.set(alias, value);
}

export function buildAccessModel(data: AccessModelData): AccessModelRow[] {
  const technicalPlatforms = new Map<string, string>();
  const applications = new Map<string, string>();
  const permissions = new Map<string, AccessModelPermission>();

  for (const item of data.technicalPlatforms) {
    addAliases(technicalPlatforms, item.aliases, accessModelEntityLabel(item.id, item.code, item.name));
  }
  for (const item of data.applications) {
    addAliases(applications, item.aliases, accessModelEntityLabel(item.id, item.code, item.name));
  }
  for (const item of data.permissions) {
    addAliases(permissions, item.aliases, item);
  }

  const permissionsByRole = new Map<string, AccessModelPermission[]>();
  for (const link of data.rolePermissions) {
    const permission = permissions.get(link.technicalPermissionId);
    if (!link.technicalRoleId || !permission) continue;
    const list = permissionsByRole.get(link.technicalRoleId) ?? [];
    list.push(permission);
    permissionsByRole.set(link.technicalRoleId, list);
  }

  return data.roles.map((role) => {
    const rolePermissions = role.aliases.flatMap(
      (key) => permissionsByRole.get(key) ?? [],
    );
    return {
      role,
      technicalPlatform: technicalPlatforms.get(role.technicalPlatformId) ?? "-",
      application: applications.get(role.businessApplicationId) ?? "-",
      permissions: rolePermissions
        .filter(
          (permission, index, rows) => rows.findIndex(
            (other) => other.id === permission.id,
          ) === index,
        )
        .sort((a, b) => accessModelEntityLabel(a.id, a.code, a.name).localeCompare(accessModelEntityLabel(b.id, b.code, b.name))),
    };
  });
}

export function filterAccessModel(rows: AccessModelRow[], search: string) {
  const query = normalizeSearchText(search);
  if (!query) return rows;
  return rows.filter((row) => (
    normalizeSearchText(`${row.technicalPlatform} ${row.application} ${accessModelEntityLabel(row.role.id, row.role.code, row.role.name)} ${row.permissions
      .map((permission) => accessModelEntityLabel(permission.id, permission.code, permission.name))
      .join(" ")}`)
      .includes(query)
  ));
}

export function calculateAccessModelKpis(
  data: AccessModelData,
  filteredRows: AccessModelRow[],
): AccessModelKpis {
  return {
    roles: data.roles.length,
    permissions: data.permissions.length,
    rolePermissions: data.rolePermissions.length,
    withoutPermissions: filteredRows.filter((row) => row.permissions.length === 0).length,
    criticalPermissions: data.permissions.filter(
      (permission) => permission.isCritical
        || ["High", "Critical"].includes(String(permission.criticality)),
    ).length,
  };
}
