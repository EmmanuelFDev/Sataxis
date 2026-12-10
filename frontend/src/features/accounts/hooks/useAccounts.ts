import { useCallback, useEffect, useMemo, useState } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { type Account } from "../api/accountContracts";
import { DOMAIN_QUERIES } from '../../../shared/constants/queryKeys';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useAccountsTableQuery } from './useAccountsTableQuery';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import { useAccountGovernedDetail } from './useAccountGovernedState';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

export function useAccounts(initialPageSize = DEFAULT_PAGE_SIZE) {
  const queryClient = useQueryClient();
  const {
    navigation,
    selectEntity: selectAccount,
    replaceSelection: replaceAccountSelection,
    clearSelection: clearAccountSelection,
  } = useCatalogEntityNavigation('accountId');
  const selectedAccountId = navigation.id ? String(navigation.id) : null;
  const tableQuery = useAccountsTableQuery(undefined, initialPageSize);
  const [refreshing, setRefreshing] = useState(false);
  const governedDetailQuery = useAccountGovernedDetail(
    selectedAccountId,
  );
  const detailOperations = useMemo(
    () => governedDetailQuery.data
      ? [
        ...visibleEntityOperations(governedDetailQuery.data.account),
        ...governedDetailQuery.data.technicalConnections.flatMap(connection => connection.governedOperations),
      ]
      : [],
    [governedDetailQuery.data],
  );
  const trackedOperations = useMemo(
    () => Array.from(new Map(
      [...detailOperations].map(operation => [operation.taskId, operation]),
    ).values()),
    [detailOperations],
  );
  const refreshAtTerminal = useCallback(async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.table }),
      selectedAccountId
        ? queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.viewDetail(selectedAccountId) })
        : Promise.resolve(),
    ]);
  }, [queryClient, selectedAccountId]);
  useGovernedTerminalTransition(trackedOperations, refreshAtTerminal);

  useEffect(() => {
    if (!governedDetailQuery.data?.account.isDeleted) return;
    clearAccountSelection();
  }, [clearAccountSelection, governedDetailQuery.data?.account.isDeleted]);

  function openView(row: Account) {
    selectAccount(String(row.id), 'view');
  }

  useEffect(() => {
    if (selectedAccountId && navigation.mode !== 'view') {
      replaceAccountSelection(selectedAccountId, 'view');
    }
  }, [navigation.mode, replaceAccountSelection, selectedAccountId]);

  function closeDialog() {
    clearAccountSelection();
  }

  async function refresh() {
    setRefreshing(true);
    try {
      await Promise.all([
        tableQuery.refresh(),
        selectedAccountId ? governedDetailQuery.refetch() : Promise.resolve(),
        selectedAccountId
          ? queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.viewDetail(selectedAccountId) })
          : Promise.resolve(),
      ]);
    } finally {
      setRefreshing(false);
    }
  }

  return {
    ...tableQuery,
    loading: tableQuery.loading || refreshing,
    selectedAccountId, openView, closeDialog, refresh,
    error: tableQuery.error
      || (governedDetailQuery.error instanceof Error ? governedDetailQuery.error.message : ''),
  };
}
