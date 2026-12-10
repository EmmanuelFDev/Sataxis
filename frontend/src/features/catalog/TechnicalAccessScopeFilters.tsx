import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  MultiSelectCombobox,
  type MultiSelectOption,
} from '@/shared/ui/MultiSelectCombobox';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import type { EntityId } from '@/shared/entityId';
import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { searchTechnicalAccessScopes, type TechnicalAccessScopeLookupItem } from './technicalAccessRepository';

export interface TechnicalAccessScopeFiltersProps {
  namePrefix: string;
  businessApplicationId: EntityId | null;
  connectorId: EntityId | null;
  selectedApplication?: MultiSelectOption<EntityId> | null;
  selectedConnector?: MultiSelectOption<EntityId> | null;
  onBusinessApplicationChange: (id: EntityId | null, option?: MultiSelectOption<EntityId> | null, item?: TechnicalAccessScopeLookupItem) => void;
  onConnectorChange: (id: EntityId | null, option?: MultiSelectOption<EntityId> | null, item?: TechnicalAccessScopeLookupItem) => void;
  disabled?: boolean;
  presentation?: 'filter' | 'definition';
  applicationError?: string;
  connectorError?: string;
  draftScope?: { application: TechnicalAccessScopeLookupItem; connectors: TechnicalAccessScopeLookupItem[] };
}

export function TechnicalAccessScopeFilters({
  namePrefix,
  businessApplicationId,
  connectorId,
  selectedApplication,
  selectedConnector,
  onBusinessApplicationChange,
  onConnectorChange,
  disabled = false,
  presentation = 'filter',
  applicationError,
  connectorError,
  draftScope,
}: TechnicalAccessScopeFiltersProps) {
  const pageSize = 20;
  const [applicationSearch, setApplicationSearch] = useState('');
  const [connectorSearch, setConnectorSearch] = useState('');
  const debouncedApplicationSearch = useDebouncedValue(applicationSearch, 300);
  const debouncedConnectorSearch = useDebouncedValue(connectorSearch, 300);

  const [internalSelectedApplication, setInternalSelectedApplication] = useState<MultiSelectOption<EntityId> | null>(selectedApplication ?? null);
  const [internalSelectedConnector, setInternalSelectedConnector] = useState<MultiSelectOption<EntityId> | null>(selectedConnector ?? null);

  const effectiveSelectedApplication = selectedApplication !== undefined ? selectedApplication : internalSelectedApplication;
  const effectiveSelectedConnector = selectedConnector !== undefined ? selectedConnector : internalSelectedConnector;

  const mapOption = useCallback((item: TechnicalAccessScopeLookupItem): MultiSelectOption<EntityId> => ({
    value: item.id,
    label: item.name,
    description: [item.code, item.secondary].filter(Boolean).join(' · '),
  }), []);
  const fetchApplications = useCallback((page: number, size: number, search: string, signal?: AbortSignal) =>
    searchTechnicalAccessScopes({
      kind: 'applications',
      page,
      pageSize: size,
      search,
    }, signal), []);
  const fetchConnectors = useCallback((page: number, size: number, search: string, signal?: AbortSignal) =>
    searchTechnicalAccessScopes({
      kind: 'connectors',
      page,
      pageSize: size,
      search,
      businessApplicationId,
    }, signal), [businessApplicationId]);

  const applicationsQuery = useSelectorAppendQuery({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.businessApplications.keys.select,
      'technical-access-scopes',
      'infinite',
    ],
    fetchPage: fetchApplications,
    mapToSelectorItem: mapOption,
    pageSize,
    search: debouncedApplicationSearch,
    enabled: !draftScope,
    staleTime: DOMAIN_QUERIES.businessApplications.select.staleTime,
    gcTime: DOMAIN_QUERIES.businessApplications.select.gcTime,
  });

  const connectorsQuery = useSelectorAppendQuery({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.connectors.keys.select,
      'technical-access-scopes',
      'infinite',
      businessApplicationId,
    ],
    fetchPage: fetchConnectors,
    mapToSelectorItem: mapOption,
    pageSize,
    search: debouncedConnectorSearch,
    enabled: !draftScope && Boolean(businessApplicationId),
    staleTime: DOMAIN_QUERIES.connectors.select.staleTime,
    gcTime: DOMAIN_QUERIES.connectors.select.gcTime,
  });

  // Si se recibe un businessApplicationId y la query carga la lista, sincronizamos la opción seleccionada
  useEffect(() => {
    if (businessApplicationId) {
      const match = applicationsQuery.data.find((item) => item.id === businessApplicationId);
      if (match) {
        setInternalSelectedApplication({
          value: match.id,
          label: match.name,
          description: [match.code, match.secondary].filter(Boolean).join(' · '),
        });
      }
    } else {
      setInternalSelectedApplication(null);
    }
  }, [businessApplicationId, applicationsQuery.data]);

  useEffect(() => {
    if (connectorId) {
      const match = connectorsQuery.data.find((item) => item.id === connectorId);
      if (match) {
        setInternalSelectedConnector({
          value: match.id,
          label: match.name,
          description: [match.code, match.secondary].filter(Boolean).join(' · '),
        });
      }
    } else {
      setInternalSelectedConnector(null);
    }
  }, [connectorId, connectorsQuery.data]);

  const applicationItems = draftScope ? [draftScope.application] : applicationsQuery.data;
  const connectorItems = draftScope ? draftScope.connectors : connectorsQuery.data;
  const applications = useMemo<MultiSelectOption<EntityId>[]>(
    () => applicationItems.map((item) => ({
      value: item.id,
      label: item.name,
      description: [item.code, item.secondary].filter(Boolean).join(' · '),
    })),
    [applicationItems],
  );

  const connectors = useMemo<MultiSelectOption<EntityId>[]>(
    () => connectorItems.map((item) => ({
      value: item.id,
      label: item.name,
      description: [item.code, item.secondary].filter(Boolean).join(' · '),
    })),
    [connectorItems],
  );

  return (
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 min-w-0">
      <FormItem label={presentation === 'definition' ? 'Aplicación' : undefined} required={presentation === 'definition'} error={applicationError}>
      <MultiSelectCombobox<EntityId>
        title={`${namePrefix}-application`}
        value={businessApplicationId ? [businessApplicationId] : []}
        selectedOptions={effectiveSelectedApplication ? [effectiveSelectedApplication] : []}
        placeholder={presentation === 'definition' ? 'Seleccionar Aplicación' : 'Todas las aplicaciones'}
        searchPlaceholder="Buscar aplicación..."
        disabled={disabled || Boolean(draftScope)}
        isLoading={!draftScope && applicationsQuery.isLoading}
        isDebouncing={!draftScope && applicationSearch !== debouncedApplicationSearch}
        error={draftScope ? undefined : applicationsQuery.error}
        options={applications}
        onChange={(ids) => {
          const selectedId = ids[0] ?? null;
          const chosen = selectedId
            ? applications.find((opt) => opt.value === selectedId) ||
              (effectiveSelectedApplication?.value === selectedId ? effectiveSelectedApplication : null)
            : null;
          setInternalSelectedApplication(chosen);
          onBusinessApplicationChange(selectedId, chosen, applicationItems.find(item => item.id === selectedId));
          setInternalSelectedConnector(null);
          onConnectorChange(null, null);
          setConnectorSearch('');
        }}
        maxSelections={1}
        showSelectAll={false}
        remoteSearch={!draftScope}
        search={applicationSearch}
        onSearchChange={setApplicationSearch}
        totalItems={draftScope ? applicationItems.length : applicationsQuery.total}
        pagingMode="infinite"
        hasNextPage={!draftScope && applicationsQuery.hasNextPage}
        isFetchingNextPage={!draftScope && applicationsQuery.isFetchingNextPage}
        fetchNextPage={applicationsQuery.fetchNextPage}
        emptyCreateAction={draftScope ? undefined : 'application'}
      />
      </FormItem>
      <FormItem label={presentation === 'definition' ? 'Conector' : undefined} required={presentation === 'definition'} error={connectorError}>
      <MultiSelectCombobox<EntityId>
        title={`${namePrefix}-connector`}
        value={connectorId ? [connectorId] : []}
        selectedOptions={effectiveSelectedConnector ? [effectiveSelectedConnector] : []}
        placeholder={presentation === 'definition' ? 'Seleccionar Conector' : 'Todos los conectores'}
        searchPlaceholder="Buscar conector..."
        disabled={disabled || !businessApplicationId}
        isLoading={!draftScope && connectorsQuery.isLoading}
        isDebouncing={!draftScope && connectorSearch !== debouncedConnectorSearch}
        error={draftScope ? undefined : connectorsQuery.error}
        options={connectors}
        onChange={(ids) => {
          const selectedId = ids[0] ?? null;
          const chosen = selectedId
            ? connectors.find((opt) => opt.value === selectedId) ||
              (effectiveSelectedConnector?.value === selectedId ? effectiveSelectedConnector : null)
            : null;
          setInternalSelectedConnector(chosen);
          onConnectorChange(selectedId, chosen, connectorItems.find(item => item.id === selectedId));
        }}
        maxSelections={1}
        showSelectAll={false}
        remoteSearch={!draftScope}
        search={connectorSearch}
        onSearchChange={setConnectorSearch}
        totalItems={draftScope ? connectorItems.length : connectorsQuery.total}
        pagingMode="infinite"
        hasNextPage={!draftScope && connectorsQuery.hasNextPage}
        isFetchingNextPage={!draftScope && connectorsQuery.isFetchingNextPage}
        fetchNextPage={connectorsQuery.fetchNextPage}
        emptyCreateAction={draftScope ? undefined : 'connector'}
      />
      </FormItem>
    </div>
  );
}
