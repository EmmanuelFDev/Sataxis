import { useQuery } from '@tanstack/react-query';
import { useCallback } from 'react';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernedOperationsRealtimeConnected } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { GOVERNED_OPERATION_FALLBACK_INTERVAL_MS } from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedOperationRefreshQueryMeta,
  governedOperationDependencyRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { GovernedEntityRecord } from '@/shared/governed-operations/governedEntityState';
import {
  getPersonAccessSummary,
  getPersonCurrentAccountAccess,
  type PersonAccessSummaryResponse,
  type PersonAccessTotals,
  type PersonCertifiedAccessResult,
  type PersonCurrentAccountAccessResult,
  type PersonExpectedAccessItem,
} from '../../api/personAccessRepository';
import type { PersonAccessDetailItem, PersonCurrentAccountAccess } from '../components/PersonAccessDetailDrawer';
import { CERTIFIED_COMPARISON_LABELS } from '../../domain/personAccessCertification';
import { PERSON_ACCESS_MODEL_CHANGE_TYPES } from '../../domain/personGovernedRealtime';

export function attachCertifiedComparison(
  items: PersonAccessDetailItem[],
  certified: PersonCertifiedAccessResult[],
  kind: PersonCertifiedAccessResult['accessKind'],
  matchAccount: boolean,
): PersonAccessDetailItem[] {
  return items.map(item => {
    const accessId = kind === 'TechnicalRole'
      ? item.technicalRoleId ?? item.id
      : item.technicalPermissionId ?? item.id;
    if (!accessId || (matchAccount && !item.accountId)) return item;
    const matches = certified.filter(result =>
      result.accessKind === kind
      && (kind === 'TechnicalRole' ? result.technicalRoleId : result.technicalPermissionId) === accessId
      && (!matchAccount || result.accountId === item.accountId));
    const knownMatches = matches.filter(result => CERTIFIED_COMPARISON_LABELS[result.comparisonResult]);
    return knownMatches.length > 0
      ? { ...item, certifiedComparisons: knownMatches }
      : item;
  });
}

export function dedupeEffectivePermissions(items: PersonAccessDetailItem[]): PersonAccessDetailItem[] {
  const byKey = new Map<string, PersonAccessDetailItem>();
  for (const item of items) {
    const key = `${String(item.technicalPermissionId ?? item.id ?? '')}|${item.code ?? ''}|${item.name ?? ''}`.toLowerCase();
    const existing = byKey.get(key);
    if (!existing) {
      byKey.set(key, item);
      continue;
    }
    const currentAccountAccesses = [...(existing.currentAccountAccesses ?? []), ...(item.currentAccountAccesses ?? [])]
      .filter((access, index, all) => all.findIndex(candidate =>
        candidate.accountId === access.accountId
        && candidate.applicationName === access.applicationName
        && candidate.connectorName === access.connectorName) === index);
    const observedAccounts = [...(existing.observedAccounts ?? []), ...(item.observedAccounts ?? [])]
      .filter((account, index, all) => all.findIndex(candidate => candidate.accountId === account.accountId) === index);
    const certifiedComparisons = [...(existing.certifiedComparisons ?? []), ...(item.certifiedComparisons ?? [])]
      .filter((result, index, all) => all.findIndex(candidate =>
        candidate.accountId === result.accountId
        && candidate.runNumber === result.runNumber
        && candidate.comparisonResult === result.comparisonResult) === index);
    const hasDifferentAccount = Boolean(existing.accountId && item.accountId && existing.accountId !== item.accountId);
    byKey.set(key, {
      ...existing,
      accountId: hasDifferentAccount ? undefined : existing.accountId,
      account: hasDifferentAccount ? undefined : existing.account,
      currentAccountAccesses: currentAccountAccesses.length > 0 ? currentAccountAccesses : existing.currentAccountAccesses,
      observedAccounts: observedAccounts.length > 0 ? observedAccounts : existing.observedAccounts,
      certifiedComparisons: certifiedComparisons.length > 0 ? certifiedComparisons : existing.certifiedComparisons,
    });
  }
  return Array.from(byKey.values());
}

export function attachObservedAccounts(items: PersonAccessDetailItem[]): PersonAccessDetailItem[] {
  return items.map(item => item.accountId && item.account
    ? { ...item, observedAccounts: [{ accountId: item.accountId, accountName: item.account }] }
    : item);
}

export function expectedAccessItems(items: PersonExpectedAccessItem[]): PersonAccessDetailItem[] {
  return items.filter(item => item.expected).map(item => ({
    id: item.id,
    name: item.name,
    code: item.code,
    technicalPlatform: item.technicalPlatformName,
    application: item.applicationName,
    observed: item.observed,
    configuredStatus: item.configuredStatus,
    materializationMode: item.materializationMode,
    physicalTargets: item.physicalTargets,
    expectedOrigins: item.expectedOrigins,
    source: item.expectedOrigins.length === 0
      ? 'Modelo de acceso'
      : item.expectedOrigins.length === 1
        ? item.expectedOrigins[0].sourceName
        : `${item.expectedOrigins.length} orígenes`,
  }));
}

export function attachExpectedRoleTargets(
  items: PersonAccessDetailItem[],
  currentAccess: PersonCurrentAccountAccessResult[],
  certified: PersonCertifiedAccessResult[],
): PersonAccessDetailItem[] {
  return items.map(item => {
    const physicalTargets = (item.physicalTargets ?? []).map(target => {
      const detail = attachCertifiedComparison(attachCurrentAccountAccess(
        [{ id: target.id, name: target.name }], currentAccess, target.accessType, false,
      ), certified, target.accessType, false)[0];
      return { ...target, currentAccountAccesses: detail.currentAccountAccesses ?? [],
        certifiedComparisons: detail.certifiedComparisons };
    });
    const ownTarget = physicalTargets.find(target => target.accessType === 'TechnicalRole' && target.id === item.id);
    return { ...item, physicalTargets, currentAccountAccesses: ownTarget?.currentAccountAccesses };
  });
}

export function attachCurrentAccountAccess(
  items: PersonAccessDetailItem[],
  currentAccess: PersonCurrentAccountAccessResult[],
  kind: PersonCertifiedAccessResult['accessKind'],
  matchAccount: boolean,
): PersonAccessDetailItem[] {
  return items.map(item => {
    const accessId = kind === 'TechnicalRole'
      ? item.technicalRoleId ?? item.id
      : item.technicalPermissionId ?? item.id;
    if (!accessId || (matchAccount && !item.accountId)) return item;

    const matches: PersonCurrentAccountAccess[] = [];
    const seen = new Set<string>();
    for (const access of currentAccess) {
      if (access.accessType !== kind || access.accessId !== accessId
        || (matchAccount && access.accountId !== item.accountId)) continue;
      const key = `${access.accountId}|${access.businessApplicationId}|${access.connectorId}|${accessId}`;
      if (seen.has(key)) continue;
      seen.add(key);
      matches.push({
        accountId: access.accountId,
        accountName: access.accountName,
        applicationName: access.applicationName,
        connectorName: access.connectorName,
        classification: access.classification,
      });
    }
    return { ...item, currentAccountAccesses: matches };
  });
}

export interface UsePersonAccessOptions {
  enabled?: boolean;
}

interface PersonAccessEntityReference extends GovernedEntityRecord {
  id: EntityId;
}

const defaultTotals: PersonAccessTotals = {
  accounts: 0,
  roles: 0,
  directPermissions: 0,
  inheritedPermissions: 0,
  effectivePermissions: 0,
  expected: 0,
  observed: 0,
  ok: 0,
  missing: 0,
  excess: 0,
};

export function usePersonAccess(
  personId: EntityId | null | undefined,
  { enabled = true }: UsePersonAccessOptions = {},
) {
  const realtimeConnected = useGovernedOperationsRealtimeConnected();
  const canReadCurrentAccounts = useResourcePermission('Account.Read');
  // Las filas y sus estados dependen de cambios ejecutados fuera de esta ficha.
  // SignalR invalida ambas fuentes; sin canal, sólo se consulta la ficha visible.
  const summaryRefreshOptions = {
    meta: combineGovernedOperationQueryMeta(
      governedOperationDependencyRefreshQueryMeta(...PERSON_ACCESS_MODEL_CHANGE_TYPES,
        'PersonOrganizationalAssignment', 'PersonAdditionalLaborRoleAssignment', 'PersonAgileRoleAssignment',
        'ApplicationConnectorAccountRecipient', 'AccountTechnicalConnection'),
      governedOperationRefreshQueryMeta<PersonAccessSummaryResponse, GovernedEntityRecord>(
        ['Person'], () => [{ id: personId }], 'item',
      ),
    ),
    refetchOnMount: 'always' as const,
    refetchOnWindowFocus: false as const,
    refetchOnReconnect: 'always' as const,
    refetchInterval: realtimeConnected ? false as const : GOVERNED_OPERATION_FALLBACK_INTERVAL_MS,
    refetchIntervalInBackground: false,
  };
  const currentAccessRefreshOptions = {
    ...summaryRefreshOptions,
    meta: combineGovernedOperationQueryMeta(
      governedOperationDependencyRefreshQueryMeta(...PERSON_ACCESS_MODEL_CHANGE_TYPES,
        'PersonOrganizationalAssignment', 'PersonAdditionalLaborRoleAssignment', 'PersonAgileRoleAssignment',
        'ApplicationConnectorAccountRecipient', 'AccountTechnicalConnection'),
      governedOperationRefreshQueryMeta<PersonCurrentAccountAccessResult[], GovernedEntityRecord>(
        ['Person'], () => [{ id: personId }], 'item',
      ),
      governedOperationRefreshQueryMeta<
        PersonCurrentAccountAccessResult[],
        PersonAccessEntityReference
      >(
        ['Account'],
        data => data.map(item => ({ id: item.accountId })),
      ),
    ),
  };
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.persons.keys.accessSummary(personId ?? ''),
    queryFn: ({ signal }) => getPersonAccessSummary(personId!, signal),
    enabled: Boolean(personId && enabled),
    ...DOMAIN_QUERIES.persons.accessSummary,
    ...summaryRefreshOptions,
  });

  const currentAccessQuery = useQuery({
    queryKey: DOMAIN_QUERIES.persons.keys.currentAccountAccess(personId ?? ''),
    queryFn: ({ signal }) => getPersonCurrentAccountAccess(personId!, signal),
    enabled: Boolean(personId && enabled && canReadCurrentAccounts),
    ...DOMAIN_QUERIES.persons.currentAccountAccess,
    ...currentAccessRefreshOptions,
  });

  const refetch = useCallback(async () => {
    const [summaryResult] = await Promise.all([query.refetch(),
      canReadCurrentAccounts ? currentAccessQuery.refetch() : Promise.resolve()]);
    return summaryResult;
  }, [query.refetch, currentAccessQuery.refetch, canReadCurrentAccounts]);

  const summary = query.data;
  const certified = summary?.latestCertifiedAccess ?? [];
  const currentAccess = canReadCurrentAccounts ? currentAccessQuery.data : undefined;
  const observedRoles = attachObservedAccounts(summary?.roles ?? []);
  const observedDirectPermissions = attachObservedAccounts(summary?.directPermissions ?? []);
  const roles = attachCertifiedComparison(
    currentAccess ? attachCurrentAccountAccess(observedRoles, currentAccess, 'TechnicalRole', true) : observedRoles,
    certified, 'TechnicalRole', true);
  const directPermissions = attachCertifiedComparison(
    currentAccess ? attachCurrentAccountAccess(observedDirectPermissions, currentAccess, 'TechnicalPermission', true) : observedDirectPermissions,
    certified, 'TechnicalPermission', true);
  const inheritedPermissions = attachCertifiedComparison(summary?.inheritedPermissions ?? [], certified, 'TechnicalPermission', false);

  const effectivePermissions: PersonAccessDetailItem[] = dedupeEffectivePermissions([
    ...directPermissions,
    ...inheritedPermissions,
  ]);
  const expectedRoles = attachCertifiedComparison(
    currentAccess ? attachExpectedRoleTargets(expectedAccessItems(summary?.effectiveAccess?.roles ?? []), currentAccess, certified)
      : expectedAccessItems(summary?.effectiveAccess?.roles ?? []),
    certified, 'TechnicalRole', false);
  const expectedPermissions = attachCertifiedComparison(
    currentAccess ? attachCurrentAccountAccess(expectedAccessItems(summary?.effectiveAccess?.permissions ?? []), currentAccess, 'TechnicalPermission', false)
      : expectedAccessItems(summary?.effectiveAccess?.permissions ?? []),
    certified, 'TechnicalPermission', false);

  return {
    roles,
    directPermissions,
    inheritedPermissions,
    effectivePermissions,
    expectedRoles,
    expectedPermissions,
    totals: summary?.totals ?? defaultTotals,
    isLoading: query.isLoading,
    isFetching: query.isFetching || currentAccessQuery.isFetching,
    error: query.error,
    currentAccessLoading: currentAccessQuery.isLoading,
    currentAccessError: currentAccessQuery.error,
    refetch,
  };
}
