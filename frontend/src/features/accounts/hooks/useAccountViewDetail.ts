import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { loadAccountViewDetail } from '../api/accountsRepository';
import type { Account, AccountViewDetail } from '../api/accountContracts';
import type { GovernedEntityRecord } from '@/shared/governed-operations/governedEntityState';
import {
  combineGovernedOperationQueryMeta,
  governedOperationDependencyRefreshQueryMeta,
  governedOperationRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';

export function useAccountViewDetail(accountId: string | null) {
  return useQuery({
    ...DOMAIN_QUERIES.accounts.item,
    queryKey: DOMAIN_QUERIES.accounts.keys.viewDetail(accountId ?? ''),
    queryFn: ({ signal }) => loadAccountViewDetail(accountId!, signal),
    enabled: Boolean(accountId),
    meta: combineGovernedOperationQueryMeta(
      governedOperationDependencyRefreshQueryMeta('AccountRecipientRetentionPolicy', 'Connector', 'TechnicalConnection', 'AccessRemediationTask', 'TechnicalRole', 'TechnicalPermission'),
      governedOperationRefreshQueryMeta<AccountViewDetail, Account>(
        ['Account'], data => [data.detail.account], 'item',
      ),
      governedOperationRefreshQueryMeta<AccountViewDetail, GovernedEntityRecord>(
        ['Person'],
        data => data.detail.account.personId ? [{ id: data.detail.account.personId }] : [],
        'item',
      ),
      governedOperationRefreshQueryMeta<AccountViewDetail, GovernedEntityRecord>(
        ['ApplicationConnectorAccountRecipient'], data => data.items,
      ),
    ),
    refetchOnMount: 'always',
  });
}
