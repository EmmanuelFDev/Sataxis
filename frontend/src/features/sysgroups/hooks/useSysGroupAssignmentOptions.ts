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
import { listSysGroups } from '../api/sysGroupsRepository';
import type { SysGroup } from '../sysGroupTypes';

export function sysGroupOption(item: SysGroup): ListSelectorItem {
  const pending = item.creationPending || item.deletionPending || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  return { id: item.id, name: item.name, secondaryText: item.code,
    disabled: !item.isActive || Boolean(pending),
    disabledReason: pending ? 'Hay una operación pendiente.' : !item.isActive ? 'El elemento está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysGroup', item.id)] };
}

export function useSysGroupAssignmentOptions(search: string, enabled = true, internalOnly = false) {
  const fetchPage = useCallback((page: number, size: number, term: string) =>
    listSysGroups(page, size, term, 'all', null, internalOnly ? 'Internal' : undefined), [internalOnly]);
  const options = useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.sysGroups.keys.list, 'assignments', internalOnly ? 'internal' : 'all'],
    fetchPage, mapToSelectorItem: sysGroupOption, search, enabled, pageSize: 40,
    meta: {
      ...governedOperationPagedQueryMeta<SysGroup, SelectorPagedResult<SysGroup>>('SysGroup'),
      ...queryErrorNotification('No se pudieron actualizar las opciones de Grupos.', 'sys-group-assignments'),
    },
  });
  const fetchAll = useCallback(async (term = '') => {
    try { return (await loadReferencePages((page, size) => fetchPage(page, size, term))).map(sysGroupOption); }
    catch (error) { notifyError(error, 'No se pudieron recuperar todas las opciones.'); throw error; }
  }, [fetchPage]);
  return { ...options, fetchAll };
}
