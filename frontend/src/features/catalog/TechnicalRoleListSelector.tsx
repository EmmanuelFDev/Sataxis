import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ShieldCheck } from 'lucide-react';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { technicalAccessDraftPage } from './technicalAccessDraftPage';
import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import {
  ListDualSelector,
  ListSelector,
  PopoverModal,
  SelectedItemsList,
  SelectorTriggerCard,
  type ListSelectorItem,
  type SelectorPaginationMode,
} from '@/shared/ui/ItemListSelector';
import { TechnicalAccessScopeFilters } from './TechnicalAccessScopeFilters';
import { listTechnicalRolesCatalog } from './technicalAccessRepository';
import type { TechnicalAccessItem } from './technicalAccessTypes';
import { TechnicalRoleTooltipCard } from './TechnicalRoleTooltipCard';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { StatusIndicatorPill } from '@/components/PriorityPill';

interface TechnicalRoleListSelectorBaseProps {
  selectedItems: TechnicalAccessItem[];
  maxHeight?: string | number;
  minHeight?: string | number;
  renderItemTooltip?: (item: ListSelectorItem) => ReactNode | null;
  tooltipDelay?: number;
}

interface TechnicalRoleListSelectorEditorProps extends TechnicalRoleListSelectorBaseProps {
  displayMode?: 'editor';
  onSelectionChange: (items: TechnicalAccessItem[]) => void;
  disabled?: boolean;
  readOnly?: boolean;
  disabledIds?: readonly string[];
  disabledReason?: string;
  pageSize?: number;
  withModal?: boolean;
  listMode?: 'flat' | 'dual';
  paginationMode?: SelectorPaginationMode;
  fixedApplicationId?: EntityId | null;
  fixedConnectorId?: EntityId | null;
  draftItems?: TechnicalAccessItem[];
  description?: string;
  excludedId?: EntityId | null;
  renderSelectedItemAction?: (item: TechnicalAccessItem) => ReactNode;
}

interface TechnicalRoleSelectedItemsProps extends TechnicalRoleListSelectorBaseProps {
  displayMode: 'selected-only';
}

export type TechnicalRoleListSelectorProps =
  | TechnicalRoleListSelectorEditorProps
  | TechnicalRoleSelectedItemsProps;

export function toRoleSelectorItem(item: TechnicalAccessItem, disabledIds: ReadonlySet<string>, disabledReason: string): ListSelectorItem {
  const itemDisabled = disabledIds.has(item.id);
  const isInactive = item.status === 'Inactive' || item.status === 'Inactivo';
  return {
    id: item.id,
    name: item.name,
    secondaryText: [item.code, item.materializationMode === 'LogicalContainer' ? 'Contenedor global' : item.connectorName]
      .filter(Boolean).join(' · '),
    category: item.materializationMode === 'LogicalContainer' ? 'Contenedor global' : item.applicationName ?? 'Sin aplicación',
    badge: item.criticality,
    statusIndicator: isInactive ? <StatusIndicatorPill value="Inactivo" minimal={false} /> : undefined,
    navigationTargets: [entityNavigationTarget('technicalRole', item.id)],
    disabled: itemDisabled,
    disabledReason: itemDisabled ? disabledReason : undefined,
  };
}

/** Selector completo de Roles Técnicos, con consulta, estado y presentación propios. */
export function TechnicalRoleListSelector(props: TechnicalRoleListSelectorProps) {
  if (props.displayMode === 'selected-only') {
    return <TechnicalRoleSelectedItems {...props} />;
  }

  return <TechnicalRoleListEditor {...props} />;
}

function TechnicalRoleSelectedItems({
  selectedItems,
  maxHeight,
  minHeight,
  renderItemTooltip,
  tooltipDelay = 400,
}: TechnicalRoleSelectedItemsProps) {
  const selectorItems = useMemo(
    () => selectedItems.map(item => ({
      ...toRoleSelectorItem(item, new Set(), ''),
      secondaryText: item.materializationMode === 'LogicalContainer' ? 'Contenedor global' : [item.code, item.applicationName, item.connectorName]
        .filter(Boolean)
        .join(' · '),
    })),
    [selectedItems],
  );
  const itemsById = useMemo(
    () => new Map(selectedItems.map(item => [item.id, item])),
    [selectedItems],
  );
  const effectiveRenderTooltip = renderItemTooltip ?? ((row: ListSelectorItem) => {
    const item = itemsById.get(row.id);
    return item ? <TechnicalRoleTooltipCard item={item} /> : null;
  });

  return (
    <SelectedItemsList
      items={selectorItems}
      panelLabel="Asignados"
      emptyText="Sin roles técnicos asignados"
      minHeight={minHeight}
      maxHeight={maxHeight}
      renderItemTooltip={effectiveRenderTooltip}
      tooltipDelay={tooltipDelay}
      emptyIcon={<ShieldCheck className="w-6 h-6 text-placeholder-color opacity-50" />}
    />
  );
}

function TechnicalRoleListEditor({
  selectedItems,
  onSelectionChange,
  disabled = false,
  readOnly = false,
  disabledIds = [],
  disabledReason = 'Baja pendiente',
  pageSize = 20,
  maxHeight,
  minHeight,
  withModal = false,
  listMode = 'flat',
  paginationMode = 'infinite',
  fixedApplicationId,
  fixedConnectorId,
  draftItems,
  description = 'Perfiles técnicos heredados por este rol laboral.',
  excludedId,
  renderSelectedItemAction,
  renderItemTooltip,
  tooltipDelay = 400,
}: TechnicalRoleListSelectorEditorProps) {
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [applicationFilter, setBusinessApplicationId] = useState<EntityId | null>(null);
  const [connectorFilter, setConnectorId] = useState<EntityId | null>(null);
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftItems, setModalDraftItems] = useState<TechnicalAccessItem[]>(selectedItems);
  const disabledIdSet = useMemo(() => new Set(disabledIds), [disabledIds]);
  const effectiveSelectedItems = withModal ? modalDraftItems : selectedItems;
  const fixedScope = fixedApplicationId !== undefined || fixedConnectorId !== undefined;
  const businessApplicationId = fixedScope ? fixedApplicationId ?? null : applicationFilter;
  const connectorId = fixedScope ? fixedConnectorId ?? null : connectorFilter;
  const hasScope = !fixedScope || Boolean(businessApplicationId && connectorId);
  const queryEnabled = (!withModal || isModalOpen) && hasScope;
  const selectedIds = useMemo(() => effectiveSelectedItems.map(item => item.id), [effectiveSelectedItems]);

  const compositionDisabledReason = useCallback((item: TechnicalAccessItem) => {
    if (item.id === excludedId) return 'Un Rol no puede incluirse a sí mismo.';
    if (fixedScope && (item.destinations ?? []).some(destination =>
      destination.businessApplicationId !== businessApplicationId || destination.connectorId !== connectorId)) {
      return 'El contenedor incluye destinos ajenos a la Aplicación o al Conector del Rol físico.';
    }
    return undefined;
  }, [excludedId, fixedScope, businessApplicationId, connectorId]);
  const mapItem = useCallback((item: TechnicalAccessItem) => {
    const row = toRoleSelectorItem(item, disabledIdSet, disabledReason);
    // Una relación existente incompatible se puede retirar para corregir el borrador.
    const reason = selectedIds.includes(item.id) ? undefined : compositionDisabledReason(item);
    return reason ? { ...row, disabled: true, disabledReason: reason } : row;
  }, [disabledIdSet, disabledReason, selectedIds, compositionDisabledReason]);
  useEffect(() => setPage(1), [businessApplicationId, connectorId, search]);

  const request = useCallback(
    async (requestPage: number, requestPageSize: number, requestSearch: string, signal?: AbortSignal) => {
      const parameters = {
        page: requestPage, pageSize: requestPageSize, search: requestSearch,
        businessApplicationId, connectorId, selectedIds, receivingTechnicalRoleId: excludedId
      };
      return draftItems
        ? technicalAccessDraftPage(draftItems.filter(item => item.id !== excludedId), parameters)
        : listTechnicalRolesCatalog(parameters, signal);
    },
    [businessApplicationId, connectorId, selectedIds, draftItems, excludedId],
  );
  const paginatedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: [...DOMAIN_QUERIES.technicalRoles.keys.list, 'paginated', businessApplicationId, connectorId, excludedId, page, pageSize, search, selectedIds, draftItems],
    queryFn: ({ signal }) => request(page, pageSize, search, signal),
    enabled: queryEnabled && paginationMode === 'paginated',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });
  const appendQuery = useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.technicalRoles.keys.list, 'infinite', businessApplicationId, connectorId, excludedId, selectedIds, draftItems],
    fetchPage: request,
    mapToSelectorItem: mapItem,
    pageSize,
    search,
    enabled: queryEnabled && paginationMode === 'infinite',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });

  const paginatedItems = useMemo(() => (paginatedQuery.data?.items ?? []).map(mapItem), [mapItem, paginatedQuery.data?.items]);
  const queryItems = paginationMode === 'infinite' ? appendQuery.items : paginatedItems;
  const rawQueryItems = paginationMode === 'infinite' ? appendQuery.data : (paginatedQuery.data?.items ?? []);
  const total = paginationMode === 'infinite' ? appendQuery.total : (paginatedQuery.data?.total ?? 0);
  const isLoading = paginationMode === 'infinite' ? appendQuery.isLoading : paginatedQuery.isLoading;
  const queryError = paginationMode === 'infinite' ? appendQuery.error : paginatedQuery.error;
  const selectedSelectorItems = useMemo(() => effectiveSelectedItems.map(mapItem), [effectiveSelectedItems, mapItem]);
  const itemsById = useMemo(() => {
    const result = new Map<string, TechnicalAccessItem>();
    effectiveSelectedItems.forEach((item) => result.set(item.id, item));
    rawQueryItems.forEach((item) => result.set(item.id, item));
    return result;
  }, [effectiveSelectedItems, rawQueryItems]);

  const defaultRenderTooltip = useCallback((row: ListSelectorItem) => {
    const item = itemsById.get(row.id);
    return item ? <TechnicalRoleTooltipCard item={item} /> : null;
  }, [itemsById]);
  const effectiveRenderTooltip = renderItemTooltip ?? defaultRenderTooltip;

  const handleSelectionChange = useCallback((nextIds: string[]) => {
    if (disabled || readOnly || !hasScope) return;
    const effectiveIds = [...nextIds];
    effectiveSelectedItems.forEach((selected) => {
      if (disabledIdSet.has(selected.id) && !effectiveIds.includes(selected.id)) effectiveIds.push(selected.id);
    });
    const nextItems = effectiveIds.map((id) => itemsById.get(id)).filter((item): item is TechnicalAccessItem => item !== undefined)
      .filter(item => selectedIds.includes(item.id) || !compositionDisabledReason(item));
    if (withModal) setModalDraftItems(nextItems);
    else onSelectionChange(nextItems);
  }, [disabled, hasScope, selectedIds, compositionDisabledReason, disabledIdSet, effectiveSelectedItems, itemsById, onSelectionChange, readOnly, withModal]);

  const emptyIcon = <ShieldCheck className="w-6 h-6 text-placeholder-color opacity-50" />;
  const commonSelectorProps = {
    disabled: disabled || !hasScope,
    readOnly,
    items: queryItems,
    selectedItems: selectedSelectorItems,
    selectedIds: effectiveSelectedItems.map((item) => item.id),
    onSelectionChange: handleSelectionChange,
    maxHeight,
    minHeight,
    searchPlaceholder: 'Buscar rol técnico...',
    search,
    onSearchChange: setSearch,
    searchDebounceDelay: 350,
    renderItemTooltip: effectiveRenderTooltip,
    tooltipDelay,
    emptyIcon,
    emptyCreateAction: 'technicalRole' as const,
    pagination: paginationMode === 'paginated' ? { page, pageSize, totalResults: total, onPageChange: setPage } : undefined,
    hasNextPage: paginationMode === 'infinite' ? appendQuery.hasNextPage : false,
    isFetchingNextPage: paginationMode === 'infinite' && appendQuery.isFetchingNextPage,
    fetchNextPage: paginationMode === 'infinite' ? appendQuery.fetchNextPage : undefined,
    isLoading,
  };
  const selectorContent = (
    <div className="flex flex-1 min-h-0 flex-col gap-3 w-full h-full">
      {!fixedScope && <TechnicalAccessScopeFilters namePrefix="technicalroles" businessApplicationId={businessApplicationId} connectorId={connectorId} onBusinessApplicationChange={setBusinessApplicationId} onConnectorChange={setConnectorId} disabled={disabled || readOnly} />}
      {!hasScope && <p className="text-sm text-placeholder-color">Definí la Aplicación y el Conector en «Destino y recurso» para consultar los elementos disponibles.</p>}
      {queryError && <div role="alert" className="flex items-center gap-2 text-sm text-secondary-color">
        No se pudo consultar el catálogo técnico.
        <RefreshButton onRefresh={async () => {
          if (paginationMode === 'infinite') await appendQuery.refetch();
          else await paginatedQuery.refetch();
        }} />
      </div>}
      {listMode === 'dual' ? (
        <ListDualSelector
          {...commonSelectorProps}
          className="h-full min-h-0 flex-1"
          totalAvailable={total}
          selectedInAvailableTotal={paginationMode === 'infinite' ? appendQuery.rawQuery.data?.selectedTotal : paginatedQuery.data?.selectedTotal}
          renderSelectedItemAction={renderSelectedItemAction ? row => {
            const item = itemsById.get(row.id);
            return item ? renderSelectedItemAction(item) : null;
          } : undefined}
          onFetchAll={async (searchTerm) => {
            const result = await request(1, 500, searchTerm ?? '');
            result.items.forEach((item) => itemsById.set(item.id, item));
            return result.items.map(mapItem);
          }}
        />
      ) : <ListSelector {...commonSelectorProps} className="h-full min-h-0 flex-1" remoteSearch groupByCategory={false} error={queryError} />}
    </div>
  );

  if (withModal) {
    return (
      <PopoverModal
        isOpen={isModalOpen}
        onOpenChange={(open) => {
          if (open) { setModalDraftItems(selectedItems); setSearch(''); setPage(1); }
          setIsModalOpen(open);
        }}
        disabled={disabled}
        maxWidthClass="max-w-3xl"
        title="Seleccionar roles técnicos"
        subtitle={description}
        confirmLabel="Aplicar selección"
        cancelLabel={readOnly ? 'Cerrar' : 'Cancelar'}
        onConfirm={readOnly ? undefined : () => onSelectionChange(modalDraftItems)}
        trigger={<SelectorTriggerCard title="Roles técnicos" icon={emptyIcon} selectedItems={selectedItems.map(mapItem)} emptyText="Sin elementos asignados — hacé clic para agregar" actionLabel={readOnly ? 'Ver' : 'Gestionar'} disabled={disabled} />}
      >
        {isModalOpen && <div className="flex flex-col gap-3">{selectorContent}</div>}
      </PopoverModal>
    );
  }
  return (
    <AssignmentSectionLayout
      title="Roles técnicos"
      subtitle={description}
      className="h-full min-h-0 min-w-0 flex-1 overflow-hidden"
    >
      {selectorContent}
    </AssignmentSectionLayout>
  );
}

export default TechnicalRoleListSelector;
