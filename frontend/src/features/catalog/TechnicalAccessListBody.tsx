import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { ListDualSelector } from '@/shared/ui/ItemListSelector/ListDualSelector';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { EntityId } from '@/shared/entityId';
import { technicalAccessDestinationsLabel } from './technicalAccessDestinations';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import {
  mapTechnicalAccessItemFromWire,
  mapTechnicalAccessScopeOptionFromWire,
  type TechnicalAccessItem,
  type TechnicalAccessKind,
  type TechnicalAccessPageWireDto,
  type TechnicalAccessScopeOption,
  type TechnicalAccessScopeOptionWireDto,
} from './technicalAccessTypes';

interface Props {
  kind: TechnicalAccessKind;
  selected: TechnicalAccessItem[];
  onChange: (items: TechnicalAccessItem[]) => void;
  fixedApplicationId?: EntityId | null;
  fixedConnectorId?: EntityId | null;
  excludedId?: EntityId | null;
  readOnly?: boolean;
  disabled?: boolean;
  showScopeFilters?: boolean;
  allowCrossApplication?: boolean;
  availableLabel?: string;
  addedLabel?: string;
  emptyAddedText?: string;
  renderSelectedItemAction?: (item: TechnicalAccessItem) => ReactNode;
  draftItems?: TechnicalAccessItem[];
  fillAvailableHeight?: boolean;
}

const PAGE_SIZE = 30;
const keepTechnicalAccessItem = (item: TechnicalAccessItem) => item;
const toListItem = (item: TechnicalAccessItem, kind: TechnicalAccessKind) => ({
  id: item.id,
  name: item.name,
  secondaryText: [item.code, item.materializationMode === 'LogicalContainer' ? technicalAccessDestinationsLabel(item) : item.connectorName].filter(Boolean).join(' · '),
  category: item.materializationMode === 'LogicalContainer' ? 'Contenedor global' : item.applicationName ?? item.technicalPlatformName ?? 'Catálogo técnico',
  navigationTargets: [entityNavigationTarget(kind === 'technicalroles' ? 'technicalRole' : 'technicalPermission', item.id)],
});

export function TechnicalAccessListBody({
  kind,
  selected,
  onChange,
  fixedApplicationId,
  fixedConnectorId,
  excludedId,
  readOnly,
  disabled = false,
  showScopeFilters = true,
  allowCrossApplication = false,
  availableLabel = 'Disponibles',
  addedLabel = 'Agregados',
  emptyAddedText,
  renderSelectedItemAction,
  draftItems,
  fillAvailableHeight = false,
}: Props) {
  const [search, setSearch] = useState('');
  const [applicationSelection, setApplicationId] = useState(
    fixedApplicationId ?? selected[0]?.businessApplicationId ?? ''
  );
  const [connectorSelection, setConnectorId] = useState(fixedConnectorId ?? selected[0]?.connectorId ?? '');
  const businessApplicationId = fixedApplicationId !== undefined ? fixedApplicationId ?? '' : applicationSelection;
  const connectorId = fixedConnectorId !== undefined ? fixedConnectorId ?? '' : connectorSelection;
  const fetchedItemsById = useRef(new Map<string, TechnicalAccessItem>());
  const hasScope = allowCrossApplication || Boolean(businessApplicationId) && (showScopeFilters || Boolean(connectorId));
  const debouncedSearch = useDebouncedValue(search, 300);
  const selectedIds = useMemo(() => selected.map(item => item.id), [selected]);
  const domain = kind === 'technicalroles' ? DOMAIN_QUERIES.technicalRoles : DOMAIN_QUERIES.technicalPermissions;
  const scopes = useQuery({
    ...DOMAIN_QUERIES.connectors.select,
    enabled: showScopeFilters,
    queryKey: [...DOMAIN_QUERIES.connectors.keys.select, 'technical-access-scopes'],
    queryFn: async ({ signal }) =>
      (await api.raw<TechnicalAccessScopeOptionWireDto[]>('/api/technicalaccesscatalog/scopes', { signal })).map(
        mapTechnicalAccessScopeOptionFromWire
      ),
  });
  const applications = useMemo(() => {
    const unique = new Map<string, TechnicalAccessScopeOption>();
    for (const item of scopes.data ?? [])
      if (!unique.has(item.businessApplicationId)) unique.set(item.businessApplicationId, item);
    return [...unique.values()].sort((left, right) => left.applicationName.localeCompare(right.applicationName, 'es'));
  }, [scopes.data]);
  const connectors = useMemo(
    () =>
      (scopes.data ?? [])
        .filter((item) => item.businessApplicationId === businessApplicationId)
        .sort((left, right) => left.connectorName.localeCompare(right.connectorName, 'es')),
    [scopes.data, businessApplicationId]
  );
  useEffect(() => {
    if (
      fixedConnectorId === undefined &&
      scopes.isSuccess &&
      connectorId &&
      !connectors.some((item) => item.connectorId === connectorId)
    )
      setConnectorId('');
  }, [fixedConnectorId, scopes.isSuccess, connectorId, connectors]);
  const incompatibleDestination = (item: TechnicalAccessItem) => !allowCrossApplication
    && Boolean(fixedApplicationId && fixedConnectorId)
    && (item.destinations ?? []).some(destination => destination.businessApplicationId !== fixedApplicationId || destination.connectorId !== fixedConnectorId);
  const mapSelectableItem = useCallback((item: TechnicalAccessItem) => ({
    ...toListItem(item, kind),
    disabled: item.id === excludedId || incompatibleDestination(item),
    disabledReason: item.id === excludedId ? 'Un Rol no puede incluirse a sí mismo.'
      : incompatibleDestination(item) ? 'El contenedor incluye destinos ajenos a la Aplicación o al Conector del Rol físico.' : undefined,
  }), [allowCrossApplication, excludedId, fixedApplicationId, fixedConnectorId]);
  const fetchPage = useCallback(async (
    requestPage: number,
    requestPageSize: number,
    requestSearch: string,
    signal?: AbortSignal,
  ) => {
    const params = new URLSearchParams({
      page: String(requestPage),
      pageSize: String(requestPageSize),
    });
    if (businessApplicationId) params.set('businessApplicationId', businessApplicationId);
    if (connectorId) params.set('connectorId', connectorId);
    if (kind === 'technicalroles' && excludedId) {
      params.set('receivingTechnicalRoleId', excludedId);
    }
    if (requestSearch.trim()) params.set('search', requestSearch.trim());
    const raw = await api.raw<TechnicalAccessPageWireDto>(
      `/api/technicalaccesscatalog/${kind}?${params}`,
      {
        method: 'POST',
        query: true, signal,
        body: JSON.stringify(selectedIds),
      },
    );
    return { ...raw, items: raw.items.map(mapTechnicalAccessItemFromWire) };
  }, [businessApplicationId, connectorId, excludedId, kind, selectedIds]);
  const appendQuery = useSelectorAppendQuery({
    queryKeyPrefix: [
      ...domain.keys.list,
      'composition-infinite',
      businessApplicationId,
      connectorId,
      kind === 'technicalroles' ? excludedId : null,
      selectedIds,
    ],
    fetchPage,
    mapToSelectorItem: keepTechnicalAccessItem,
    pageSize: PAGE_SIZE,
    search: debouncedSearch,
    enabled: hasScope && !draftItems,
  });
  useEffect(() => {
    fetchedItemsById.current.clear();
  }, [businessApplicationId, connectorId, excludedId, kind]);
  const draftMatches = draftItems?.filter(item => item.id !== excludedId
    && (!businessApplicationId || item.businessApplicationId === businessApplicationId)
    && (!connectorId || item.connectorId === connectorId) && item.status === 'Active'
    && [item.name, item.code].some(value => normalizeSearchText(value).includes(normalizeSearchText(debouncedSearch))));
  const items = draftMatches ?? appendQuery.data;
  const total = draftMatches?.length ?? appendQuery.total;
  const fetchAllItems = useCallback(async (searchTerm?: string) => {
    const normalizedSearch = normalizeSearchText(searchTerm);
    if (draftItems) {
      const matches = draftItems.filter(item => item.id !== excludedId
        && (!businessApplicationId || item.businessApplicationId === businessApplicationId)
        && (!connectorId || item.connectorId === connectorId)
        && item.status === 'Active'
        && (!normalizedSearch || [item.name, item.code].some(value =>
          normalizeSearchText(value).includes(normalizedSearch))));
      matches.forEach(item => fetchedItemsById.current.set(item.id, item));
      return matches.map(mapSelectableItem);
    }

    const pageSize = 100;
    const allItems: TechnicalAccessItem[] = [];
    let requestPage = 1;
    let totalItems = Number.POSITIVE_INFINITY;
    while (allItems.length < totalItems) {
      const result = await fetchPage(requestPage, pageSize, searchTerm ?? '');
      totalItems = result.total;
      if (result.items.length === 0) break;
      allItems.push(...result.items);
      requestPage += 1;
    }
    const uniqueItems = [...new Map(allItems.map(item => [item.id, item])).values()];
    uniqueItems.forEach(item => fetchedItemsById.current.set(item.id, item));
    return uniqueItems.map(mapSelectableItem);
  }, [businessApplicationId, connectorId, draftItems, excludedId, fetchPage, mapSelectableItem]);
  function select(ids: string[]) {
    if (disabled || readOnly || !hasScope) return;
    const known = new Map([
      ...selected,
      ...items,
      ...fetchedItemsById.current.values(),
    ].map((item) => [item.id, item]));
    onChange(
      ids
        .filter((id) => id !== excludedId)
        .flatMap((id) => {
          const item = known.get(id);
          return item && (!incompatibleDestination(item) || selected.some(value => value.id === item.id)) ? [item] : [];
        })
    );
  }
  return (
    <div className={`flex flex-col gap-4 min-h-0 ${fillAvailableHeight ? 'flex-1 h-full' : ''}`}>
      {showScopeFilters && <FormGrid cols={2}>
        <FormItem label="Aplicación" required={!allowCrossApplication}>
          <CustomSelect
            name="application"
            aria-label="Aplicación"
            value={businessApplicationId}
            disabled={fixedApplicationId !== undefined || readOnly || disabled}
            onChange={(event) => {
              setApplicationId(event.target.value);
              setConnectorId('');
            }}
            options={[
              { value: '', label: allowCrossApplication ? 'Todas las Aplicaciones' : 'Seleccionar Aplicación' },
              ...applications.map((item) => ({
                value: item.businessApplicationId,
                label: `${item.applicationName} · ${item.technicalPlatformName}`,
              })),
            ]}
          />
        </FormItem>
        <FormItem label="Conector">
          <CustomSelect
            name="connector"
            aria-label="Conector"
            value={connectorId}
            disabled={!businessApplicationId || fixedConnectorId !== undefined || readOnly || disabled}
            onChange={(event) => setConnectorId(event.target.value)}
            options={[
              { value: '', label: 'Todos los conectores válidos' },
              ...connectors.map((item) => ({
                value: item.connectorId,
                label: item.connectorName,
              })),
            ]}
          />
        </FormItem>
      </FormGrid>}
      {!hasScope && (
        <p className="text-sm text-placeholder-color">
          {showScopeFilters
            ? 'Seleccioná una Aplicación para consultar su catálogo técnico.'
            : 'Definí la Aplicación y el Conector en «Destino y recurso» para consultar los elementos disponibles.'}
        </p>
      )}
      {!draftItems && (appendQuery.isError || (showScopeFilters && scopes.isError)) && (
        <div role="alert" className="flex items-center gap-2 text-sm text-secondary-color">
          No se pudo consultar el catálogo técnico.
          <RefreshButton
            onRefresh={async () => {
              await Promise.all([hasScope ? appendQuery.refetch() : undefined, showScopeFilters ? scopes.refetch() : undefined]);
            }}
          />
        </div>
      )}
      <ListDualSelector
        items={items.map(mapSelectableItem)}
        selectedItems={selected.map(item => toListItem(item, kind))}
        selectedIds={selectedIds}
        selectedInAvailableTotal={draftMatches
          ? draftMatches.filter(item => selectedIds.includes(item.id)).length
          : appendQuery.selectedTotal ?? 0}
        onSelectionChange={select}
        readOnly={readOnly}
        renderSelectedItemAction={renderSelectedItemAction ? (item) => {
          const access = selected.find((row) => row.id === item.id);
          return access ? renderSelectedItemAction(access) : null;
        } : undefined}
        availableLabel={availableLabel}
        addedLabel={addedLabel}
        emptyAddedText={emptyAddedText}
        emptyCreateAction={draftItems ? undefined : (kind === 'technicalroles' ? 'technicalRole' : 'technicalPermission')}
        search={search}
        onSearchChange={setSearch}
        searchPlaceholder="Buscar por nombre o código..."
        isLoading={!draftItems && appendQuery.isLoading}
        disabled={disabled || !hasScope}
        totalAvailable={total}
        onFetchAll={fetchAllItems}
        hasNextPage={!draftItems && appendQuery.hasNextPage}
        isFetchingNextPage={!draftItems && appendQuery.isFetchingNextPage}
        fetchNextPage={!draftItems ? appendQuery.fetchNextPage : undefined}
        minHeight={fillAvailableHeight ? "auto" : "280px"}
        maxHeight={fillAvailableHeight ? "auto" : "45vh"}
      />
    </div>
  );
}
