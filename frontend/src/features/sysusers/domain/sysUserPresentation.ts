import { EMPTY_SYS_USER, type PersonResponse, type SysGroupResponse, type SysRoleResponse, type SysUser, type SysUserGroupState, type SysUserInput, type SysUserRoleState } from "./sysUserTypes";

export function sysUserTitle(sysUser: SysUser | SysUserInput | null | undefined) {
  return sysUser?.displayName || sysUser?.email || sysUser?.username || "Usuario del Sistema";
}

export function sysUserSubtitle(sysUser: SysUser | null | undefined) {
  return [sysUser?.username, sysUser?.email].filter(Boolean).join(" · ") || "Sin datos adicionales";
}

export function normalizeSysUserPayload(draft: SysUserInput, personId: SysUserInput["personId"] = null): SysUserInput {
  return {
    username: draft.username.trim(),
    email: draft.email.trim(),
    displayName: draft.displayName.trim(),
    userType: draft.userType || "Internal",
    isActive: draft.isActive,
    personId,
  };
}

export function toSysUserGroupState(group: SysGroupResponse): SysUserGroupState {
  return {
    id: group.id,
    code: group.code,
    name: group.name,
    description: group.description,
    groupSource: group.groupSource || "Internal",
    externalAccountName: group.externalAccountName,
    groupIsActive: group.isActive,
    assigned: false,
    source: "Internal",
    canManage: true,
  };
}

export function toSysUserRoleState(role: SysRoleResponse): SysUserRoleState {
  return {
    id: role.id,
    code: role.code,
    name: role.name,
    description: role.description,
    isSystemRole: role.isSystemRole,
    roleIsActive: role.isActive,
    assigned: false,
    isSystemAssignment: false,
  };
}

export function personLookupLabel(person: PersonResponse) {
  return person.visibleName?.trim() || person.fullName || person.email || person.employeeNumber || "Identidad";
}

export function newSysUserDraft(): SysUserInput {
  return { ...EMPTY_SYS_USER };
}
