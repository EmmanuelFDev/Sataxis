import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedEntityStateArrayQueryMeta,
  governedOperationCollectionQueryMeta,
  governedOperationRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import {
  loadAccountGovernedDetail,
  loadAccountGovernedStates,
  loadPersonAccountGovernedDetails,
} from '../api/accountsRepository';
import type {
  Account,
  AccountGovernedDetailState,
  AccountTechnicalConnectionGovernedState,
} from '../api/accountContracts';

export function useAccountGovernedStates(accountIds: readonly string[]) {
  const ids = [...new Set(accountIds)].filter(Boolean).sort();
  return useQuery({
    queryKey: DOMAIN_QUERIES.accounts.keys.governedStates(ids),
    queryFn: ({ signal }) => loadAccountGovernedStates(ids, signal),
    enabled: ids.length > 0,
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.accounts.item.gcTime,
    meta: governedEntityStateArrayQueryMeta('Account'),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchIntervalInBackground: false,
  });
}

export function useAccountGovernedDetail(accountId: string | null) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.accounts.keys.governedDetail(accountId ?? 'none'),
    queryFn: ({ signal }) => loadAccountGovernedDetail(accountId!, signal),
    enabled: Boolean(accountId),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.accounts.item.gcTime,
    meta: combineGovernedOperationQueryMeta(
      governedOperationCollectionQueryMeta<AccountGovernedDetailState, Account>(
        'Account',
        data => [data.account],
        (data, accounts) => ({ ...data, account: accounts[0] ?? data.account }),
        'item',
      ),
      governedOperationRefreshQueryMeta<
        AccountGovernedDetailState,
        AccountTechnicalConnectionGovernedState
      >(
        ['AccountTechnicalConnection'],
        data => data.technicalConnections,
        'collection',
      ),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data
        ? [
          ...visibleEntityOperations(currentQuery.state.data.account),
          ...currentQuery.state.data.technicalConnections.flatMap(item => visibleEntityOperations(item)),
        ]
        : undefined,
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data
        ? [
          ...visibleEntityOperations(currentQuery.state.data.account),
          ...currentQuery.state.data.technicalConnections.flatMap(item => visibleEntityOperations(item)),
        ]
        : undefined,
    ),
    refetchIntervalInBackground: false,
  });
}

export function usePersonAccountGovernedDetails(personId: string | null, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.accounts.keys.personGovernedDetails(personId ?? 'none'),
    queryFn: ({ signal }) => loadPersonAccountGovernedDetails(personId!, signal),
    enabled: Boolean(personId) && enabled,
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.accounts.item.gcTime,
    meta: combineGovernedOperationQueryMeta(
      governedOperationCollectionQueryMeta<AccountGovernedDetailState[], Account>(
        'Account',
        details => details.map(detail => detail.account),
        (details, accounts) => {
          const byId = new Map(accounts.map(account => [account.id, account]));
          let changed = false;
          const next = details.map(detail => {
            const account = byId.get(detail.account.id);
            if (!account || account === detail.account) return detail;
            changed = true;
            return { ...detail, account };
          });
          return changed ? next : details;
        },
      ),
      governedOperationRefreshQueryMeta<
        AccountGovernedDetailState[],
        AccountTechnicalConnectionGovernedState
      >(
        ['AccountTechnicalConnection'],
        details => details.flatMap(detail => detail.technicalConnections),
      ),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.flatMap(detail => [
        ...detail.account.governedOperations,
        ...detail.technicalConnections.flatMap(item => visibleEntityOperations(item)),
      ]),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.flatMap(detail => [
        ...detail.account.governedOperations,
        ...detail.technicalConnections.flatMap(item => visibleEntityOperations(item)),
      ]),
    ),
    refetchIntervalInBackground: false,
  });
}
