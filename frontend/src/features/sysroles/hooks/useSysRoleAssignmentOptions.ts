import { useCallback } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';
import { loadReferencePages } from '@/services/loadReferencePages';
import { notifyError } from '@/shared/hooks/useToastNotification';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';
import { listSysRoles } from '../api/sysRolesRepository';
import type { SysRoleRow } from '../sysRolesModel';

export function sysRoleOption(item: SysRoleRow): ListSelectorItem {
  const pending = item.creationPending || item.deletionPending || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  return { id: item.id, name: item.name, secondaryText: item.code,
    disabled: !item.isActive || Boolean(pending),
    disabledReason: pending ? 'Hay una operación pendiente.' : !item.isActive ? 'El elemento está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysRole', item.id)] };
}

export function useSysRoleAssignmentOptions(search: string, enabled = true) {
  const fetchPage = useCallback((page: number, size: number, term: string) =>
    listSysRoles(page, size, term, 'all', null), []);
  const options = useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.sysRoles.keys.list, 'assignments'],
    fetchPage, mapToSelectorItem: sysRoleOption, search, enabled, pageSize: 40,
    meta: {
      ...governedOperationPagedQueryMeta<SysRoleRow, SelectorPagedResult<SysRoleRow>>('SysRole'),
      ...queryErrorNotification('No se pudieron actualizar las opciones de Roles.', 'sys-role-assignments'),
    },
  });
  const fetchAll = useCallback(async (term = '') => {
    try { return (await loadReferencePages((page, size) => fetchPage(page, size, term))).map(sysRoleOption); }
    catch (error) { notifyError(error, 'No se pudieron recuperar todas las opciones.'); throw error; }
  }, [fetchPage]);
  return { ...options, fetchAll };
}
