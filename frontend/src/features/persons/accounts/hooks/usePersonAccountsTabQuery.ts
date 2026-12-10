import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useMemo } from 'react';
import { useQuery, useQueryClient, QueryClient } from '@tanstack/react-query';
import { api } from '@/services/api';
import { getPersonMainAccount } from '../../api/personMainAccountRepository';
import type { MainAccountSource } from '../domain/mainAccountTypes';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  GOVERNED_OPERATION_FALLBACK_INTERVAL_MS,
  governedOperationFallbackInterval,
} from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedOperationDependencyRefreshQueryMeta,
  governedOperationRefreshQueryMeta,
  governedRelatedCollectionQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedEntityRecord } from '@/shared/governed-operations/governedEntityState';
import { PERSON_ACCESS_MODEL_CHANGE_TYPES } from '../../domain/personGovernedRealtime';
import type {
  AccountGroupData,
  ExpectedApplicationConnectorTarget,
  PersonAccountItem,
  PersonAccountRecipientConnectorIdentity,
  PersonAccountRecipientItem,
} from '../domain/personAccountRecipientTypes';

export function dedupeAccountsForUi<
  T extends { id?: EntityId; username?: string | null; domain?: string | null; source?: string | null },
>(accounts: T[]): T[] {
  const byKey = new Map<string, T>();
  for (const account of accounts) {
    const key = [
      account.username ?? '',
      account.domain ?? '',
      account.source ?? '',
    ]
      .join('|')
      .toLowerCase();
    const safeKey = account.id ? String(account.id) : key;
    if (!byKey.has(safeKey)) byKey.set(safeKey, account);
  }
  return Array.from(byKey.values());
}

export interface UsePersonAccountsTabQueryOptions {
  enabled?: boolean;
}

interface RecipientsWorkspaceResponse {
  expectedCalculationAvailable?: boolean;
  associations?: import('@/features/accounts/domain/recipientAssociationPresentation').RecipientAssociationPresentation[];
  items: PersonAccountRecipientItem[];
  expectedAccess: ExpectedApplicationConnectorTarget[];
  preparationTargets?: Omit<ExpectedApplicationConnectorTarget, 'access'>[];
  allowAccountReuseOnReplication: boolean;
  defaultMainAccountOnCreate?: boolean;
  creationOperations?: GovernedOperationSummary[];
}

interface PersonAccountsSnapshot {
  accounts: PersonAccountItem[];
  recipientsWorkspace: RecipientsWorkspaceResponse;
  mainAccount?: MainAccountSource;
}

const fallbackQueryClient = new QueryClient({
  defaultOptions: { queries: { retry: false } },
});

export function usePersonAccountsTabQuery(
  personId: EntityId | null | undefined,
  { enabled = true }: UsePersonAccountsTabQueryOptions = {},
) {
  let queryClient: QueryClient = fallbackQueryClient;
  try {
    queryClient = useQueryClient();
  } catch {
    queryClient = fallbackQueryClient;
  }

  const cleanPersonId = personId ? String(personId) : '';

  const query = useQuery(
    {
      queryKey: DOMAIN_QUERIES.persons.keys.accountsTab(cleanPersonId),
      queryFn: async ({ signal }): Promise<PersonAccountsSnapshot> => {
        if (!cleanPersonId) {
          return {
            accounts: [] as PersonAccountItem[],
            mainAccount: undefined as MainAccountSource | undefined,
            recipientsWorkspace: {
              items: [] as PersonAccountRecipientItem[],
              expectedAccess: [] as ExpectedApplicationConnectorTarget[],
              allowAccountReuseOnReplication: false,
            },
          };
        }

        const [accountsRaw, recipientsWorkspace, mainAccount] = await Promise.all([
          api.raw<PersonAccountItem[]>(`/api/persons/${cleanPersonId}/accounts`, { signal: signal }),
          api.raw<RecipientsWorkspaceResponse>(`/api/persons/${cleanPersonId}/applicationconnectoraccountrecipients`, { signal: signal }),
          getPersonMainAccount(cleanPersonId, signal).catch((): MainAccountSource => ({
            personId: cleanPersonId, accountId: null, username: null, identityRevision: null,
            status: 'Unavailable', error: 'No se pudo consultar la Cuenta principal. Actualice los datos antes de cambiarla.',
            pendingTaskIds: [], canUse: false,
          })),
        ]);

        return {
          accounts: accountsRaw,
          recipientsWorkspace,
          mainAccount,
        };
      },
      enabled: Boolean(queryClient && cleanPersonId && enabled),
      staleTime: 30_000,
      meta: combineGovernedOperationQueryMeta(
        governedRelatedCollectionQueryMeta('Person', cleanPersonId),
        governedOperationRefreshQueryMeta<PersonAccountsSnapshot, PersonAccountItem>(
          ['Account'],
          data => data.accounts,
        ),
        governedOperationDependencyRefreshQueryMeta(...PERSON_ACCESS_MODEL_CHANGE_TYPES),
        governedOperationRefreshQueryMeta<PersonAccountsSnapshot, GovernedEntityRecord>(
          ['ApplicationConnectorAccountRecipient'],
          data => [
            ...data.recipientsWorkspace.items,
            ...(data.recipientsWorkspace.creationOperations?.length
              ? [{ governedOperations: data.recipientsWorkspace.creationOperations }]
              : []),
          ],
        ),
        governedOperationRefreshQueryMeta<
          PersonAccountsSnapshot,
          PersonAccountRecipientConnectorIdentity
        >(
          ['AccountTechnicalConnection'],
          data => data.recipientsWorkspace.items
            .flatMap(recipient => recipient.connectorIdentities ?? []),
        ),
      ),
      refetchOnMount: 'always',
      refetchInterval: currentQuery => personAccountFallbackInterval(currentQuery.state.data),
      refetchIntervalInBackground: false,
    },
    queryClient,
  );

  const visibleAccounts = useMemo(() => {
    const raw = query.data?.accounts ?? [];
    return dedupeAccountsForUi(raw.filter((a) => !a.isDeleted));
  }, [query.data?.accounts]);

  useGovernedTerminalTransition(personAccountOperations(query.data), async () => {
    await Promise.all([
      invalidateOrganizationCatalogs(queryClient, ['persons', 'accounts', 'technicalRoles', 'technicalPermissions']),
      queryClient.invalidateQueries({ queryKey: ['person-accounts-tab', cleanPersonId] }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessSummary(cleanPersonId) }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.currentAccountAccess(cleanPersonId) }),
    ]);
  });

  const visibleRecipients = useMemo(() => {
    const raw = query.data?.recipientsWorkspace?.items ?? [];
    return raw.filter((item) => item.status !== 'Deleted');
  }, [query.data?.recipientsWorkspace?.items]);

  const expectedAccess = useMemo(() => {
    return query.data?.recipientsWorkspace?.expectedAccess ?? [];
  }, [query.data?.recipientsWorkspace?.expectedAccess]);
  const preparationTargets = useMemo(() => query.data?.recipientsWorkspace.preparationTargets ?? [],
    [query.data?.recipientsWorkspace.preparationTargets]);

  const allowAccountReuseOnReplication = useMemo(() => {
    return query.data?.recipientsWorkspace?.allowAccountReuseOnReplication === true;
  }, [query.data?.recipientsWorkspace?.allowAccountReuseOnReplication]);

  const accountGroups = useMemo<AccountGroupData[]>(() => {
    const groups = new Map<string, AccountGroupData>();

    visibleAccounts.forEach((account) => {
      const accountId = String(account.id ?? '');
      groups.set(accountId, {
        accountId,
        accountName: account.username ?? '',
        platformName: account.technicalPlatform ?? '',
        status: account.status || 'Active',
        accountDeletionPending: Boolean(account.accountDeletionPending),
        source: {
          ...account,
          personId: account.personId ?? (cleanPersonId || null),
        },
        items: [],
      });
    });

    visibleRecipients.forEach((item) => {
      const accountId = String(item.accountId);
      const existing = groups.get(accountId);
      if (existing) {
        existing.items.push(item);
        if (item.accountDeletionPending) {
          existing.accountDeletionPending = true;
        }
        if (!existing.platformName && item.technicalPlatformName) {
          existing.platformName = item.technicalPlatformName;
        }
        return;
      }
      groups.set(accountId, {
        accountId,
        accountName: item.accountName ?? '',
        platformName: item.technicalPlatformName ?? '',
        status: item.accountStatus || 'Active',
        accountDeletionPending: Boolean(item.accountDeletionPending),
        source: {
          id: item.accountId,
          personId: cleanPersonId || null,
          username: item.accountName ?? '',
          accountType: 'User',
          status: item.accountStatus || 'Active',
          isPrivileged: false,
          isTechnical: false,
          isOrphan: false,
          technicalPlatformId: item.technicalPlatformId,
          technicalPlatform: item.technicalPlatformName,
          accountDeletionPending: item.accountDeletionPending,
          accountDeletionTaskId: item.accountDeletionTaskId,
        },
        items: [item],
      });
    });

    for (const group of groups.values()) {
      group.expectedCalculationAvailable = query.data?.recipientsWorkspace.expectedCalculationAvailable;
      group.associations = query.data?.recipientsWorkspace.associations?.filter(item => item.accountId === group.accountId);
    }
    return Array.from(groups.values());
  }, [visibleAccounts, visibleRecipients, query.data?.recipientsWorkspace.associations]);

  return {
    accounts: visibleAccounts,
    recipients: visibleRecipients,
    accountGroups,
    expectedAccess,
    preparationTargets,
    allowAccountReuseOnReplication,
    mainAccount: query.data?.mainAccount,
    defaultMainAccountOnCreate: query.data?.recipientsWorkspace?.defaultMainAccountOnCreate === true,
    creationOperations: query.data?.recipientsWorkspace.creationOperations ?? [],
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error,
    refetch: query.refetch,
  };
}

function personAccountOperations(snapshot: PersonAccountsSnapshot | undefined) {
  return [
    ...(snapshot?.recipientsWorkspace.creationOperations ?? []),
    ...(snapshot?.accounts ?? []).flatMap(account => account.governedOperations ?? []),
    ...(snapshot?.recipientsWorkspace.items ?? []).flatMap(recipient => [
      ...(recipient.governedOperations ?? []),
      ...(recipient.connectorIdentities ?? []).flatMap(identity => identity.governedOperations ?? []),
    ]),
  ];
}

export function personAccountFallbackInterval(snapshot: PersonAccountsSnapshot | undefined): number | false {
  return governedOperationFallbackInterval(personAccountOperations(snapshot))
    || ((snapshot?.mainAccount?.pendingTaskIds?.length ?? 0) > 0 ? GOVERNED_OPERATION_FALLBACK_INTERVAL_MS : false)
    || (snapshot?.recipientsWorkspace.items.some(recipient => Number(recipient.pendingTaskCount ?? 0) > 0)
    ? GOVERNED_OPERATION_FALLBACK_INTERVAL_MS
    : false);
}

export default usePersonAccountsTabQuery;
