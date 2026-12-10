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
import { listSysUsers } from '../api/sysUsersRepository';
import type { SysUser } from '../domain/sysUserTypes';

export function sysUserOption(item: SysUser): ListSelectorItem {
  const pending = item.creationPending || item.deletionPending || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  return { id: item.id, name: item.username, secondaryText: [item.displayName, item.email].filter(Boolean).join(' · '),
    disabled: !item.isActive || Boolean(pending),
    disabledReason: pending ? 'Hay una operación pendiente.' : !item.isActive ? 'El elemento está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysUser', item.id)] };
}

export function useSysUserAssignmentOptions(search: string, enabled = true) {
  const fetchPage = useCallback((page: number, size: number, term: string) =>
    listSysUsers(page, size, term, 'all', null), []);
  const options = useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.sysUsers.keys.list, 'assignments'],
    fetchPage, mapToSelectorItem: sysUserOption, search, enabled, pageSize: 40,
    meta: {
      ...governedOperationPagedQueryMeta<SysUser, SelectorPagedResult<SysUser>>('SysUser'),
      ...queryErrorNotification('No se pudieron actualizar las opciones de Usuarios.', 'sys-user-assignments'),
    },
  });
  const fetchAll = useCallback(async (term = '') => {
    try { return (await loadReferencePages((page, size) => fetchPage(page, size, term))).map(sysUserOption); }
    catch (error) { notifyError(error, 'No se pudieron recuperar todas las opciones.'); throw error; }
  }, [fetchPage]);
  return { ...options, fetchAll };
}
