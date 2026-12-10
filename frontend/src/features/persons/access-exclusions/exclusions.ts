import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta,
  governedRelatedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

export const labels = { LaborRole: 'Roles laborales', TechnicalRole: 'Roles técnicos', TechnicalPermission: 'Permisos técnicos' };
export type Kind = keyof typeof labels;
export type Target = { kind: Kind; id: string };
export type Selection = { targets: Target[]; reason: string; version: string };
export type Context = {
  personId?: string | null; origin: string; assignmentId?: string; organizationUnitPositionId?: string;
  structureId?: string; agileRoleId?: string; validFrom?: string; validTo?: string; ruleId?: string;
};
export type EditorContext = { context: Context; title: string; readOnly?: boolean; history?: boolean };
export interface Option extends Target {
  name: string; code: string; application?: string; sources: string[]; selected: boolean;
  available: boolean; otherSources: string[]; blockedBy?: string;
}
export interface Preview {
  version: string; options: Option[]; grants: number; revokes: number; retained: number;
  effectiveAt: string; scheduled: boolean; warning?: string; withoutTechnicalAccess?: boolean; inactive?: boolean;
  changes?: { action: string; name: string; code: string; application?: string; connector?: string; accounts: string[]; otherSources: string[] }[];
}
export interface ExclusionRow {
  id: string; origin: string; assignmentId?: string; context: string; kind: Kind; targetId: string;
  name: string; code: string; state: string; reason: string; author: string; createdAt: string;
  startsAt?: string; withdraws: boolean; incident?: string; otherSources: string[];
}
export const endpoint = '/api/personaccessexclusions';
export const listKey = DOMAIN_QUERIES.persons.keys.accessExclusions;
export interface ExclusionPage {
  activeOperations?: { assignmentId: string; operation: GovernedOperationSummary }[];
  assignments?: { assignmentId: string; count: number; dormant: number; additions: number; withdrawals: number }[];
  items: ExclusionRow[]; page: number; total: number; count: number; incidents: number;
  origins: string[]; kinds: Kind[]; contexts: string[]; states: string[];
}
const pageSize = 8;
const pageKey = (personId: string, filters: string[], descending: boolean) =>
  [...listKey(personId), 'list', ...filters, descending];
const operationDependencies = (person: string) => combineGovernedOperationQueryMeta(
  governedRelatedCollectionQueryMeta('Person', person),
  governedOperationDependencyRefreshQueryMeta('PersonAgileRoleAssignment', 'PersonOrganizationalAssignment'),
);
function fetchPage(personId: string, filters: string[], descending: boolean, page: number, search: string,
  signal?: AbortSignal, includeOperations = false) {
  const [origin = '', kind = '', context = '', state = ''] = filters;
  const query = new URLSearchParams({ personId, origin, kind, context, state, search: search.trim(),
    page: String(page), pageSize: String(pageSize), descending: String(descending),
    ...(includeOperations && { includeOperations: 'true' }),
  }).toString();
  return api.raw<ExclusionPage>(endpoint + '?' + query, { signal });
}
export function useExclusions(personId: string, enabled: boolean) {
  return useQuery({
    queryKey: [...listKey(personId), 'summary'], enabled: Boolean(personId) && enabled,
    staleTime: 0, refetchOnMount: 'always', meta: operationDependencies(personId),
    queryFn: ({ signal }) => fetchPage(personId, [], false, 1, '', signal, true),
    refetchInterval: query => query.state.data?.activeOperations?.length ? 3000 : false,
  });
}
export function useExclusionPages(person: string, enabled: boolean, search: string, filters: string[], descending: boolean) {
  return useSelectorAppendQuery<ExclusionRow, ExclusionRow, ExclusionPage>({
    queryKeyPrefix: pageKey(person, filters, descending),
    fetchPage: (page, _size, term, signal) => fetchPage(person, filters, descending, page, term, signal),
    mapToSelectorItem: row => row,
    pageSize, search: search.trim(), enabled: Boolean(person) && enabled,
    staleTime: 0, meta: operationDependencies(person),
  });
}
export function useAssignmentExclusions(personId: string | null | undefined, enabled: boolean) {
  const { data } = useExclusions(personId ?? '', enabled);
  const summary = (id: string | null | undefined) => {
    const item = data?.assignments?.find(x => x.assignmentId === id);
    if (!item) return '';
    return [item.count === 1 ? '1 exclusión' : item.count + ' exclusiones',
      item.dormant && item.dormant + ' sin aporte actual',
      item.additions && 'Altas preparadas · ' + item.additions,
      item.withdrawals && 'Retiros preparados · ' + item.withdrawals].filter(Boolean).join(' · ');
  };
  const operations = (...ids: (string | null | undefined)[]) =>
    data?.activeOperations?.filter(x => ids.includes(x.assignmentId)).map(x => x.operation) ?? [];
  return { summary, operations };
}
export const keyOf = ({ kind, id }: Target) => kind + '/' + id;
export const folded = (value: string) => value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
export function changed(options: Option[], targets: Target[]) {
  const prior = new Set(options.filter(o => o.selected).map(keyOf));
  return prior.size !== targets.length || targets.some(t => !prior.has(keyOf(t)));
}
export const selectedTargets = (options: Option[]) => options.filter(o => o.selected).map(({ kind, id }) => ({ kind, id }));
export function describeChange(data: Pick<Preview, 'revokes' | 'grants' | 'retained'>) {
  const { revokes, grants, retained } = data;
  return [revokes === 1 ? '1 retiro' : revokes + ' retiros', grants === 1 ? '1 alta' : grants + ' altas',
    retained === 1 ? '1 conservado por otro origen' : retained + ' conservados por otro origen'].join(' · ');
}
