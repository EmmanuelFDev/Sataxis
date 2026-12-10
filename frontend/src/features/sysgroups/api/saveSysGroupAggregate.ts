import type { EntityId } from '@/shared/entityId';
import type {
  SysGroup,
  SysGroupFormDependencies,
  SysGroupFormState,
  SysGroupInput,
} from '../sysGroupTypes';
import {
  createSysGroup,
  updateSysGroupDefinition,
} from './sysGroupsRepository';

export interface SysGroupSaveSession {
  entity: SysGroup | null;
  roleVersion: string | null;
  userVersion: string | null;
}

export interface SysGroupPersistence {
  create: typeof createSysGroup;
  update: typeof updateSysGroupDefinition;
}

const repositoryPersistence: SysGroupPersistence = {
  create: createSysGroup,
  update: updateSysGroupDefinition,
};

function sortedIds(values: Iterable<EntityId>) {
  return Array.from(values).sort((left, right) => String(left).localeCompare(String(right)));
}

export function createSysGroupSaveSession(
  item: SysGroup | null | undefined,
  dependencies: SysGroupFormDependencies,
): SysGroupSaveSession {
  return {
    entity: item ?? null,
    roleVersion: dependencies.rolesVersion,
    userVersion: item?.sysUserCollectionVersion ?? null,
  };
}

export function sysGroupEntityPayload(data: SysGroupFormState): SysGroupInput {
  return {
    code: data.code.trim(),
    name: data.name.trim(),
    description: data.description,
    groupSource: data.groupSource,
    externalAccountName: data.externalAccountName.trim(),
    isActive: data.isActive,
    operationReason: data.operationReason.trim() || null,
  };
}

export async function saveSysGroupAggregate(
  data: SysGroupFormState,
  session: SysGroupSaveSession,
  persistence: SysGroupPersistence = repositoryPersistence,
): Promise<SysGroup> {
  const payload = { ...sysGroupEntityPayload(data), sysRoleIds: sortedIds(data.sysRoleIds), sysUserIds: sortedIds(data.sysUserIds) };
  if (!session.entity) return persistence.create(payload);
  if (!session.roleVersion || !session.userVersion) throw new Error('No se pudieron determinar las versiones originales de las asignaciones.');
  return persistence.update(session.entity, payload, session.roleVersion, session.userVersion);
}
