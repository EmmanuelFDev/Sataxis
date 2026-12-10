import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { TableFilterOption } from '@/shared/ui/TableFilters/tableFilterTypes';
import {
  searchTechnicalAccessScopes,
  type TechnicalAccessScopeLookupItem,
} from '@/features/catalog/technicalAccessRepository';
import { usePeopleInfiniteQuery } from '@/features/persons/hooks/usePeopleInfiniteQuery';
import { listAccounts } from '@/features/accounts/api/accountsRepository';
import type { Account } from '@/features/accounts/api/accountContracts';
import { useConnectorInfiniteQuery } from '@/features/connectors/hooks/useConnectorInfiniteQuery';
import { listSysUsers } from '@/features/sysusers/api/sysUsersRepository';
import type { SysUser } from '@/features/sysusers/domain/sysUserTypes';
import { useTechnicalPlatformInfiniteQuery } from '@/features/technical-platforms/hooks/useTechnicalPlatformInfiniteQuery';
import { useOrganizationUnitInfiniteQuery } from '@/features/organization-units/hooks/useOrganizationUnitInfiniteQuery';
import { useOrgUnitTypesInfiniteQuery } from '@/features/organization-unit-types/hooks/useOrganizationUnitTypesSelectorQuery';
import { usePositionInfiniteQuery } from '@/features/positions/hooks/usePositionInfiniteQuery';
import { useLaborRoleInfiniteQuery } from '@/features/labor-roles/hooks/useLaborRoleInfiniteQuery';
import type { CompanyOptionItem } from '@/features/companies/hooks/useCompanyOptionsQuery';
import { listCostCenters } from '@/features/cost-centers/api/costCentersRepository';
import type { CostCenter } from '@/features/cost-centers/domain/costCenterTypes';
import type { ReportFilter, ReportFilterType } from '../reportsCatalogTypes';

export type ReportEntityFilterType = Extract<
  ReportFilterType,
  | 'application'
  | 'account'
  | 'connector'
  | 'person'
  | 'sys-user'
  | 'technical-platform'
  | 'organization-unit'
  | 'organization-unit-type'
  | 'position'
  | 'labor-role'
  | 'company'
  | 'cost-center'
>;

type SearchState = Partial<Record<ReportEntityFilterType, string>>;

export interface ReportEntityFilterSource {
  disabled?: boolean;
  options: readonly TableFilterOption[];
  searchValue: string;
  onSearchChange: (value: string) => void;
  searchPlaceholder: string;
  isLoading: boolean;
  hasNextPage: boolean;
  isFetchingNextPage: boolean;
  fetchNextPage?: () => void;
}

type ApplicationLookupWire = {
  id?: string;
  businessApplicationPublicId?: string;
  name?: string;
};

const ENTITY_FILTER_TYPES = new Set<ReportFilterType>([
  'application',
  'account',
  'connector',
  'person',
  'sys-user',
  'technical-platform',
  'organization-unit',
  'organization-unit-type',
  'position',
  'labor-role',
  'company',
  'cost-center',
]);

const SEARCH_PLACEHOLDERS: Record<ReportEntityFilterType, string> = {
  application: 'Buscar aplicación...',
  account: 'Buscar cuenta...',
  connector: 'Buscar conector...',
  person: 'Buscar identidad...',
  'sys-user': 'Buscar usuario...',
  'technical-platform': 'Buscar plataforma técnica...',
  'organization-unit': 'Buscar unidad organizativa...',
  'organization-unit-type': 'Buscar tipo de unidad...',
  position: 'Buscar puesto...',
  'labor-role': 'Buscar rol laboral...',
  company: 'Buscar empresa...',
  'cost-center': 'Buscar centro de costo...',
};

export function isReportEntityFilterType(type: ReportFilterType): type is ReportEntityFilterType {
  return ENTITY_FILTER_TYPES.has(type);
}

function entityName(item: unknown): string {
  if (!item || typeof item !== 'object') return '';
  const wire = item as Record<string, unknown>;
  return String(wire.name ?? wire.Name ?? '').trim();
}

function withSelectedValue(options: TableFilterOption[], selectedValue: string): TableFilterOption[] {
  const selected = selectedValue.trim();
  if (!selected || options.some(option => option.value === selected)) return options;
  return [{ value: selected, label: selected }, ...options];
}

function accountFilterLabel(account: Account): string {
  const username = account.username.split('\\').at(-1)?.trim() || account.username;
  const platform = account.technicalPlatformName?.trim() || account.technicalPlatformCode?.trim();
  return platform ? `${username} · ${platform}` : username;
}

function namedOptions(items: readonly unknown[], selectedValue: string): TableFilterOption[] {
  const options = new Map<string, TableFilterOption>();
  for (const item of items) {
    const name = entityName(item);
    if (name) options.set(name, { value: name, label: name });
  }
  return withSelectedValue([...options.values()], selectedValue);
}

export function useReportEntityFilterCatalogs(
  definitions: readonly ReportFilter[],
  values: Record<string, string>,
) {
  const [searches, setSearches] = useState<SearchState>({});
  const canReadPosition = useResourcePermission('Position.Read');
  const canReadUnitType = useResourcePermission('OrganizationUnitType.Read');
  const canReadCompany = useResourcePermission('Company.Read');
  const canReadCostCenter = useResourcePermission('CostCenter.Read');
  const canReadUnit = useResourcePermission('OrganizationUnit.Read');
  const canReadLaborRole = useResourcePermission('LaborRole.Read');
  const canReadPerson = useResourcePermission('Person.Read');
  const canReadSysUser = useResourcePermission('SysUser.Read');
  const canReadApplication = useResourcePermission('BusinessApplication.Read');
  const canReadAccount = useResourcePermission('Account.Read');
  const canReadConnector = useResourcePermission('Connector.Read');
  const canReadPlatform = useResourcePermission('TechnicalPlatform.Read');
  const readable = useMemo<Partial<Record<ReportEntityFilterType, boolean>>>(() => ({
    position: canReadPosition,
    'organization-unit-type': canReadUnitType,
    company: canReadCompany,
    'cost-center': canReadCostCenter,
    'organization-unit': canReadUnit,
    'labor-role': canReadLaborRole,
    person: canReadPerson,
    'sys-user': canReadSysUser,
    application: canReadApplication,
    account: canReadAccount,
    connector: canReadConnector,
    'technical-platform': canReadPlatform,
  }), [canReadPosition, canReadUnitType, canReadCompany, canReadCostCenter, canReadUnit, canReadLaborRole, canReadPerson, canReadSysUser,
    canReadApplication, canReadAccount, canReadConnector, canReadPlatform]);
  const activeTypes = useMemo(
    () => new Set(definitions.map(filter => filter.type)
      .filter(type => isReportEntityFilterType(type) && readable[type] !== false)),
    [definitions, readable],
  );

  const debouncedApplicationSearch = useDebouncedValue(searches.application ?? '', 300);
  const debouncedAccountSearch = useDebouncedValue(searches.account ?? '', 300);
  const debouncedConnectorSearch = useDebouncedValue(searches.connector ?? '', 300);
  const debouncedPersonSearch = useDebouncedValue(searches.person ?? '', 300);
  const debouncedSysUserSearch = useDebouncedValue(searches['sys-user'] ?? '', 300);
  const debouncedPlatformSearch = useDebouncedValue(searches['technical-platform'] ?? '', 300);
  const debouncedOrganizationSearch = useDebouncedValue(searches['organization-unit'] ?? '', 300);
  const debouncedOrganizationTypeSearch = useDebouncedValue(searches['organization-unit-type'] ?? '', 300);
  const debouncedPositionSearch = useDebouncedValue(searches.position ?? '', 300);
  const debouncedLaborRoleSearch = useDebouncedValue(searches['labor-role'] ?? '', 300);
  const debouncedCompanySearch = useDebouncedValue(searches.company ?? '', 300);
  const debouncedCostCenterSearch = useDebouncedValue(searches['cost-center'] ?? '', 300);

  const applicationIdDefinition = definitions.find(filter => filter.type === 'application' && filter.name === 'applicationId');
  const applicationId = applicationIdDefinition ? values[applicationIdDefinition.name] ?? '' : '';
  const knownApplicationOptionsRef = useRef<Map<string, TableFilterOption>>(new Map());
  const applicationsQuery = useSelectorAppendQuery<TechnicalAccessScopeLookupItem, TableFilterOption>({
    queryKeyPrefix: [...DOMAIN_QUERIES.businessApplications.keys.select, 'report-filter'],
    fetchPage: (page, pageSize, search, signal) => searchTechnicalAccessScopes({
      kind: 'applications', page, pageSize, search,
    }, signal),
    mapToSelectorItem: item => ({ value: item.id, label: item.name }),
    pageSize: 50,
    search: debouncedApplicationSearch,
    enabled: activeTypes.has('application'),
    staleTime: DOMAIN_QUERIES.businessApplications.select.staleTime,
  });
  const selectedApplicationQuery = useQuery({
    ...DOMAIN_QUERIES.businessApplications.item,
    queryKey: DOMAIN_QUERIES.businessApplications.keys.item(applicationId),
    queryFn: ({ signal }) => api.get<ApplicationLookupWire>('applications', applicationId, signal),
    enabled: activeTypes.has('application') && Boolean(applicationId),
  });
  const peopleQuery = usePeopleInfiniteQuery(50, debouncedPersonSearch, activeTypes.has('person'));
  const accountsQuery = useSelectorAppendQuery<Account, TableFilterOption>({
    queryKeyPrefix: [...DOMAIN_QUERIES.accounts.keys.select, 'report-filter'],
    fetchPage: (page, pageSize, search, signal) => listAccounts({
      page, pageSize, search, sortBy: 'username', sortDir: 'asc', status: 'All',
    }, signal),
    mapToSelectorItem: account => ({
      value: String(account.id),
      label: accountFilterLabel(account),
    }),
    pageSize: 50,
    search: debouncedAccountSearch,
    enabled: activeTypes.has('account'),
    staleTime: DOMAIN_QUERIES.accounts.select.staleTime,
  });
  const connectorsQuery = useConnectorInfiniteQuery({
    search: debouncedConnectorSearch,
    pageSize: 50,
    enabled: activeTypes.has('connector'),
  });
  const sysUsersQuery = useSelectorAppendQuery<SysUser, TableFilterOption>({
    queryKeyPrefix: [...DOMAIN_QUERIES.sysUsers.keys.select, 'report-filter'],
    fetchPage: (page, pageSize, search, signal) => listSysUsers(page, pageSize, search, 'all', undefined, undefined, signal),
    mapToSelectorItem: user => ({
      value: String(user.id),
      label: user.displayName?.trim() || user.username,
    }),
    pageSize: 50,
    search: debouncedSysUserSearch,
    enabled: activeTypes.has('sys-user'),
    staleTime: DOMAIN_QUERIES.sysUsers.select.staleTime,
  });
  const platformsQuery = useTechnicalPlatformInfiniteQuery({
    search: debouncedPlatformSearch,
    pageSize: 50,
    enabled: activeTypes.has('technical-platform'),
  });
  const organizationUnitsQuery = useOrganizationUnitInfiniteQuery({
    search: debouncedOrganizationSearch,
    pageSize: 50,
    enabled: activeTypes.has('organization-unit'),
  });
  const organizationUnitTypesQuery = useOrgUnitTypesInfiniteQuery(
    50,
    debouncedOrganizationTypeSearch,
    activeTypes.has('organization-unit-type'),
  );
  const positionsQuery = usePositionInfiniteQuery({
    search: debouncedPositionSearch,
    pageSize: 50,
    enabled: activeTypes.has('position'),
  });
  const laborRolesQuery = useLaborRoleInfiniteQuery({
    search: debouncedLaborRoleSearch,
    pageSize: 50,
    enabled: activeTypes.has('labor-role'),
  });
  const companiesQuery = useSelectorAppendQuery<CompanyOptionItem, TableFilterOption>({
    queryKeyPrefix: [...DOMAIN_QUERIES.companies.keys.select, 'report-filter'],
    fetchPage: (page, pageSize, search, signal) => api.list<CompanyOptionItem>(
      'companies', page, pageSize, search || undefined, { sortBy: 'name', sortDir: 'asc' }, signal
    ),
    mapToSelectorItem: item => ({ value: item.name, label: item.name }),
    pageSize: 50,
    search: debouncedCompanySearch,
    enabled: activeTypes.has('company'),
    staleTime: DOMAIN_QUERIES.companies.select.staleTime,
  });
  const costCentersQuery = useSelectorAppendQuery<CostCenter, TableFilterOption>({
    queryKeyPrefix: ['cost-centers', 'report-filter'],
    fetchPage: (page, pageSize, search, signal) => listCostCenters({
      page,
      pageSize,
      search,
      status: 'all',
    }, signal),
    mapToSelectorItem: item => ({ value: item.name, label: item.name }),
    pageSize: 50,
    search: debouncedCostCenterSearch,
    enabled: activeTypes.has('cost-center'),
    staleTime: 60_000,
  });

  useEffect(() => {
    for (const item of applicationsQuery.data) {
      if (item.id && item.name) {
        knownApplicationOptionsRef.current.set(item.id, { value: item.id, label: item.name });
      }
    }
    const selected = selectedApplicationQuery.data;
    const resolvedId = selected?.id ?? selected?.businessApplicationPublicId ?? applicationId;
    if (resolvedId && selected?.name) {
      knownApplicationOptionsRef.current.set(resolvedId, { value: resolvedId, label: selected.name });
    }
  }, [applicationId, applicationsQuery.data, selectedApplicationQuery.data]);

  const applicationIdOptions = useMemo(() => {
    const options = new Map<string, TableFilterOption>();
    const selected = selectedApplicationQuery.data;
    const resolvedId = selected?.id ?? selected?.businessApplicationPublicId ?? applicationId;
    if (resolvedId && selected?.name) {
      options.set(resolvedId, { value: resolvedId, label: selected.name });
    } else if (applicationId) {
      const cached = knownApplicationOptionsRef.current.get(applicationId);
      if (cached) options.set(applicationId, cached);
    }
    for (const item of applicationsQuery.data) {
      if (item.id && item.name) options.set(item.id, { value: item.id, label: item.name });
    }
    return withSelectedValue([...options.values()], applicationId);
  }, [applicationId, applicationsQuery.data, selectedApplicationQuery.data]);

  const applicationNameOptions = useMemo(() => namedOptions(
    applicationsQuery.data,
    '',
  ), [applicationsQuery.data]);

  const personNameOptions = useMemo(() => peopleQuery.people
    .filter(person => person.visibleName.trim())
    .map(person => ({ value: person.visibleName.trim(), label: person.visibleName.trim() })), [peopleQuery.people]);
  const personIdOptions = useMemo(() => peopleQuery.people
    .map(person => ({ value: String(person.id), label: person.visibleName.trim() || 'Sin nombre visible' })), [peopleQuery.people]);
  const knownOptionsRef = useRef(new Map<string, Map<string, TableFilterOption>>());

  const setSearch = useCallback((type: ReportEntityFilterType, value: string) => {
    setSearches(current => ({ ...current, [type]: value }));
  }, []);

  const sourceFor = useCallback((definition: ReportFilter): ReportEntityFilterSource => {
    if (!isReportEntityFilterType(definition.type)) {
      throw new Error(`El filtro ${definition.name} no corresponde a un catálogo de entidad.`);
    }
    const type = definition.type;
    if (readable[type] === false) {
      knownOptionsRef.current.delete(definition.name);
      return {
        disabled: true, options: [], searchValue: '', onSearchChange: () => {},
        searchPlaceholder: SEARCH_PLACEHOLDERS[type], isLoading: false, hasNextPage: false, isFetchingNextPage: false,
      };
    }
    const selectedValue = values[definition.name] ?? '';
    const paging = type === 'application'
      ? applicationsQuery
      : type === 'account'
        ? accountsQuery
      : type === 'connector'
        ? connectorsQuery
      : type === 'person'
        ? peopleQuery
      : type === 'sys-user'
        ? sysUsersQuery
      : type === 'technical-platform'
        ? platformsQuery
      : type === 'organization-unit'
        ? organizationUnitsQuery
        : type === 'organization-unit-type'
          ? organizationUnitTypesQuery
        : type === 'position'
          ? positionsQuery
          : type === 'labor-role'
            ? laborRolesQuery
            : type === 'company'
              ? companiesQuery
              : costCentersQuery;
    const baseOptions = type === 'application'
      ? (definition.name === 'applicationId' || definition.name.includes('public_id') ? applicationIdOptions : applicationNameOptions)
      : type === 'account'
        ? accountsQuery.items
      : type === 'connector'
        ? connectorsQuery.items
      : type === 'person'
        ? (definition.name.includes('public_id') || definition.name.endsWith('_id') ? personIdOptions : personNameOptions)
      : type === 'sys-user'
        ? sysUsersQuery.items
        : type === 'technical-platform'
          ? (definition.name.includes('public_id') ? platformsQuery.items : namedOptions(platformsQuery.platforms, ''))
          : type === 'organization-unit'
            ? (definition.name.includes('public_id') ? organizationUnitsQuery.items : namedOptions(organizationUnitsQuery.rawUnits, ''))
            : type === 'organization-unit-type'
              ? (definition.name.includes('public_id')
                ? organizationUnitTypesQuery.unitTypes.map(item => ({ value: String(item.id), label: item.name }))
                : namedOptions(organizationUnitTypesQuery.unitTypes, ''))
              : type === 'position'
                ? (definition.name.includes('public_id') ? positionsQuery.items : namedOptions(positionsQuery.positions, ''))
                : type === 'labor-role'
                  ? (definition.name.includes('public_id') ? laborRolesQuery.items : namedOptions(laborRolesQuery.laborRoles, ''))
                  : type === 'company'
                    ? namedOptions(companiesQuery.data, '')
                    : (definition.name.includes('public_id')
                      ? costCentersQuery.items
                      : namedOptions(costCentersQuery.data, ''));
    const known = knownOptionsRef.current.get(definition.name) ?? new Map<string, TableFilterOption>();
    for (const item of baseOptions) known.set(item.value, item);
    knownOptionsRef.current.set(definition.name, known);
    const options = new Map(baseOptions.map(option => [option.value, option]));
    const selectedOption = selectedValue ? known.get(selectedValue) : undefined;
    if (selectedOption) options.set(selectedOption.value, selectedOption);
    return {
      options: withSelectedValue([...options.values()], selectedValue),
      searchValue: searches[type] ?? '',
      onSearchChange: value => setSearch(type, value),
      searchPlaceholder: SEARCH_PLACEHOLDERS[type],
      isLoading: Boolean(paging.isLoading),
      hasNextPage: Boolean(paging?.hasNextPage),
      isFetchingNextPage: Boolean(paging?.isFetchingNextPage),
      fetchNextPage: paging?.fetchNextPage,
    };
  }, [
    applicationIdOptions,
    applicationNameOptions,
    applicationsQuery,
    accountsQuery,
    companiesQuery,
    connectorsQuery,
    costCentersQuery,
    laborRolesQuery,
    organizationUnitsQuery,
    organizationUnitTypesQuery,
    peopleQuery,
    personIdOptions,
    personNameOptions,
    platformsQuery,
    positionsQuery,
    readable,
    searches,
    setSearch,
    sysUsersQuery,
    values,
  ]);

  return { sourceFor };
}
