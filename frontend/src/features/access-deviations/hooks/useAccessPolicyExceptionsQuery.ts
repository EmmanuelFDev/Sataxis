import { mergePreservingGovernedEntityMetadata, visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  nextColumnSort,
  type ColumnSort,
} from '@/shared/ui/DataTable/SortableHeader';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedDeleteResultFeedback } from '@/features/access-approval-policy/domain/actionExecutionPolicyDecision';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import type { AccessPolicyException } from '../domain/accessPolicyExceptionTypes';
import type {
  AccessPolicyExceptionStatusFilter,
} from '../domain/accessPolicyExceptionPresentation';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

const DEFAULT_SORT: ColumnSort = { field: 'expiresAt', direction: 'desc' };

export function useAccessPolicyExceptionsQuery(initialPageSize = DEFAULT_PAGE_SIZE) {
  const queryClient = useQueryClient();
  const { notifyError, notifySuccess } = useToastNotification();
  const revokePolicy = useActionExecutionPolicy({ entityType: 'AccessPolicyException', operationType: 'Revoke' });
  const revokeDraft = useRef<{ id: EntityId | null; reason: string }>({ id: null, reason: '' });
  const [search, setSearchState] = useRememberedViewState('access-deviations:exceptions:search', '');
  const [statusFilter, setStatusFilterState] = useRememberedViewState<AccessPolicyExceptionStatusFilter>(
    'access-deviations:exceptions:status',
    'all',
  );
  const [page, setPage] = useRememberedViewState('access-deviations:exceptions:page', 1);
  const [pageSize, setPageSize] = useRememberedViewState(
    'access-deviations:exceptions:page-size',
    initialPageSize,
  );
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'access-deviations:exceptions:sort',
    DEFAULT_SORT,
  );
  const [busyId, setBusyId] = useState<EntityId | null>(null);

  const query = useQuery({
    ...DOMAIN_QUERIES.accessPolicyExceptions.table,
    queryKey: [...DOMAIN_QUERIES.accessPolicyExceptions.keys.table, page, pageSize, search, statusFilter, sort],
    queryFn: ({ signal }) => api.list<AccessPolicyException>(
      'accesspolicyexceptions',
      page,
      pageSize,
      search,
      {
        sortBy: sort?.field ?? DEFAULT_SORT.field,
        sortDir: sort?.direction ?? DEFAULT_SORT.direction,
        filters: { status: statusFilter === 'all' ? undefined : statusFilter },
      }, signal
    ),
    meta: governedOperationPagedQueryMeta('AccessPolicyException'),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchIntervalInBackground: false,
  });

  useEffect(() => {
    if (!query.data) return;
    setPage(current => Math.min(
      current,
      Math.max(1, Math.ceil(query.data.total / pageSize)),
    ));
  }, [pageSize, query.data]);

  useEffect(() => {
    if (!query.error) return;
    notifyError(query.error instanceof Error
      ? query.error.message
      : 'No se pudieron cargar las excepciones de acceso.');
  }, [notifyError, query.error]);

  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, [setPage, setSort]);

  const setSearch = useCallback((value: string) => {
    setSearchState(value);
    setPage(1);
  }, [setPage, setSearchState]);

  const setStatusFilter = useCallback((value: AccessPolicyExceptionStatusFilter) => {
    setStatusFilterState(value);
    setPage(1);
  }, [setPage, setStatusFilterState]);

  const changePage = useCallback((nextPage: number, nextPageSize: number) => {
    setPageSize(nextPageSize);
    setPage(nextPageSize === pageSize ? nextPage : 1);
  }, [pageSize, setPage, setPageSize]);

  const refresh = useCallback(async () => {
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.accessPolicyExceptions.keys.domain,
    });
  }, [queryClient]);

  const getById = useCallback(async (id: EntityId): Promise<AccessPolicyException | null> => {
    try {
      const fresh = await api.get<AccessPolicyException>('accesspolicyexceptions', id);
      const current = query.data?.items.find(item => String(item.id) === String(id));
      return current ? mergePreservingGovernedEntityMetadata(current, fresh) : fresh;
    } catch (cause) {
      notifyError(cause instanceof Error
        ? cause.message
        : 'No se pudo abrir la excepción de acceso seleccionada.');
      return null;
    }
  }, [notifyError, query.data?.items]);

  const revoke = useCallback(async (item: AccessPolicyException): Promise<boolean> => {
    if (!revokePolicy.isReady || !revokePolicy.operationReasonMode) {
      notifyError(revokePolicy.error?.message ?? 'No se pudo consultar la política de revocación.');
      return false;
    }
    if (revokeDraft.current.id !== item.id) revokeDraft.current = { id: item.id, reason: '' };
    const reason = await confirmOperationReason('edit', {
      mode: revokePolicy.operationReasonMode,
      requiredByApproval: revokePolicy.operationReasonRequiredByApproval ?? false,
    }, revokeDraft.current.reason, value => { revokeDraft.current.reason = value; }, {
      title: 'Revocar excepción de acceso',
      message: 'La excepción seguirá vigente hasta que el Worker aplique la revocación, salvo que venza antes. ¿Querés continuar?',
      confirmLabel: 'Revocar',
    });
    if (reason === null) return false;

    setBusyId(item.id);
    try {
      const result = await api.post(
        `/api/accesspolicyexceptions/${item.id}/revoke`,
        { operationReason: reason },
      );
      const feedback = governedDeleteResultFeedback(
        result,
        'la revocación de la excepción de acceso',
      ).message;
      notifySuccess(feedback);
      revokeDraft.current = { id: null, reason: '' };
      await refresh();
      return true;
    } catch (cause) {
      notifyError(cause instanceof Error
        ? cause.message
        : 'No se pudo revocar la excepción de acceso.');
      return false;
    } finally {
      setBusyId(null);
    }
  }, [notifyError, notifySuccess, refresh, revokePolicy]);

  return {
    busyId,
    changePage,
    changeSort,
    error: query.error,
    getById,
    loading: tableQueryLoading(query),
    isFetching: query.isFetching,
    isLoading: query.isLoading,
    items: query.data?.items ?? [],
    page,
    pageSize,
    refresh,
    revoke,
    revokeReady: revokePolicy.isReady,
    search,
    setSearch,
    setStatusFilter,
    sort,
    statusFilter,
    total: query.data?.total ?? 0,
  };
}
