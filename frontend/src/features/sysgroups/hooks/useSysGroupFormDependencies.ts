import { useMemo } from 'react';
import type { SysGroup, SysGroupFormDependencies } from '../sysGroupTypes';

// Las relaciones y sus versiones pertenecen al mismo snapshot que los atributos.
export function useSysGroupFormDependencies(item?: SysGroup | null) {
  const data = useMemo<SysGroupFormDependencies>(() => ({
    roles: item?.assignedRoles ?? [], rolesVersion: item?.sysRoleCollectionVersion ?? null,
  }), [item]);
  return { data, isLoading: false };
}
