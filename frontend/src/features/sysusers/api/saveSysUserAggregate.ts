import { createSysUser, updateSysUserDefinition } from './sysUsersRepository';
import { normalizeSysUserPayload } from '../domain/sysUserPresentation';
import type { SaveSysUserInput, SaveSysUserDefinitionInput, SysUser, SysUserFormDependencies, SysUserFormState } from '../domain/sysUserTypes';

export interface SysUserSaveSession {
  entity: SysUser | null;
  groupVersion: string | null;
  roleVersion: string | null;
}
export interface SysUserPersistence {
  create: typeof createSysUser;
  update: typeof updateSysUserDefinition;
}
const repositoryPersistence: SysUserPersistence = { create: createSysUser, update: updateSysUserDefinition };

export function createSysUserSaveSession(item: SysUser | null | undefined, dependencies: SysUserFormDependencies): SysUserSaveSession {
  return { entity: item ?? null, groupVersion: dependencies.groupsVersion, roleVersion: dependencies.rolesVersion };
}
export function sysUserEntityPayload(data: SysUserFormState, authenticationBaseline?: SysUser | null): SaveSysUserDefinitionInput {
  const payload: SaveSysUserInput = normalizeSysUserPayload(data, data.personId);
  if (data.userType === 'Internal' && (!authenticationBaseline || authenticationBaseline.userType !== 'Internal'
    || authenticationBaseline.authenticationSource !== 'Internal' || data.resetPassword)) {
    payload.password = data.password;
    payload.passwordConfirmation = data.passwordConfirmation;
  }
  return { ...payload, operationReason: data.operationReason.trim() || null,
    sysGroupIds: [...data.sysGroupIds].sort(), sysRoleIds: [...data.sysRoleIds].sort() };
}
export async function saveSysUserAggregate(data: SysUserFormState, authenticationBaseline: SysUser | null | undefined,
  session: SysUserSaveSession, persistence: SysUserPersistence = repositoryPersistence) {
  const payload = sysUserEntityPayload(data, authenticationBaseline);
  if (!session.entity) return persistence.create(payload);
  if (!session.groupVersion || !session.roleVersion) throw new Error('Recargue las asignaciones antes de guardar el Usuario.');
  return persistence.update(session.entity, payload, session.groupVersion, session.roleVersion);
}
