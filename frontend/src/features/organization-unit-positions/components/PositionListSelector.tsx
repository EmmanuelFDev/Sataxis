import { SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { type ReactNode, useCallback, useEffect, useMemo, useState } from 'react';
import { BriefcaseBusiness } from 'lucide-react';
import { useQuery } from '@tanstack/react-query';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import {
  ListDualSelector,
  type ListDualSelectorProps,
  ListSelector,
  type ListSelectorItem,
  type SelectorPaginationMode,
  type DualSelectorBulkAction,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import { listPositions } from '@/features/positions/api/positionsRepository';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { PositionListItem } from '@/features/positions/domain/types/positionTypes';
import type { PagedResult } from '@/services/api';

export interface PositionListSelectorProps {
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  withModal?: boolean;
  listMode?: 'flat' | 'dual';
  paginationMode?: SelectorPaginationMode;
  disabled?: boolean;
  required?: boolean;
  maxHeight?: string | number;
  minHeight?: string | number;
  title?: string;
  subtitle?: ReactNode;
  pageSize?: number;
  maxSelections?: number;
  disabledIds?: readonly string[];
  renderSelectedItemAction?: (item: ListSelectorItem) => React.ReactNode;
  renderSelectedItemMenuActions?: (item: ListSelectorItem) => readonly React.ReactNode[];
  getItemSecondaryText?: (item: ListSelectorItem) => string | undefined;
  onPositionDiscovered?: (item: ListSelectorItem) => void;
  /** Notifica los IDs marcados en el panel de Agregados (solo en listMode='dual') */
  onMarkedAddedIdsChange?: (ids: string[]) => void;
  /** Acciones globales para la columna de disponibles */
  availableBulkActions?: (DualSelectorBulkAction | React.ReactNode)[];
  /** Acciones globales para la columna de agregados */
  addedBulkActions?: (DualSelectorBulkAction | React.ReactNode)[];
  transferPermissions?: ListDualSelectorProps['transferPermissions'];
  className?: string;
}

export function positionToItem(pos: { id: string | number; name: string; code?: string }): ListSelectorItem {
  return {
    id: String(pos.id),
    name: pos.name,
    secondaryText: pos.code || 'Posición laboral',
    category: 'Posición',
    navigationTargets: [entityNavigationTarget('position', pos.id)],
  };
}

/**
 * Cuerpo interno del selector de posiciones.
 * Reutilizado sin duplicar marcado tanto en modo inline como dentro del PopoverModal,
 * y soportando modo de lista plana o lista dual.
 */
export function PositionListBody({
  label,
  subtitle,
  required = false,
  disabled = false,
  listMode = 'flat',
  paginationMode = 'infinite',
  selectedIds,
  selectedItems,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 20,
  maxSelections,
  disabledIds = [],
  renderSelectedItemAction,
  renderSelectedItemMenuActions,
  getItemSecondaryText,
  onPositionDiscovered,
  onMarkedAddedIdsChange,
  availableBulkActions,
  addedBulkActions,
  transferPermissions,
  className,
}: {
  label?: string;
  subtitle?: ReactNode;
  required?: boolean;
  disabled?: boolean;
  listMode?: 'flat' | 'dual';
  paginationMode?: SelectorPaginationMode;
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  maxSelections?: number;
  disabledIds?: readonly string[];
  renderSelectedItemAction?: (item: ListSelectorItem) => React.ReactNode;
  renderSelectedItemMenuActions?: (item: ListSelectorItem) => readonly React.ReactNode[];
  getItemSecondaryText?: (item: ListSelectorItem) => string | undefined;
  onPositionDiscovered?: (item: ListSelectorItem) => void;
  onMarkedAddedIdsChange?: (ids: string[]) => void;
  availableBulkActions?: (DualSelectorBulkAction | React.ReactNode)[];
  addedBulkActions?: (DualSelectorBulkAction | React.ReactNode)[];
  transferPermissions?: ListDualSelectorProps['transferPermissions'];
  className?: string;
}) {
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');

  const paginatedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationPagedQueryMeta<PositionListItem, PagedResult<PositionListItem>>('Position'),
    queryKey: ['positions', 'list-selector', page, pageSize, search],
    queryFn: ({ signal }) => listPositions(page, pageSize, search, undefined, signal),
    enabled: paginationMode === 'paginated',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
  });

  const disabledIdSet = useMemo(() => new Set(disabledIds), [disabledIds]);
  const mapPosition = useCallback((position: { id: string | number; name: string; code?: string }) => {
    const rawItem = positionToItem(position);
    const customSec = getItemSecondaryText ? getItemSecondaryText(rawItem) : undefined;
    const item: ListSelectorItem = {
      ...rawItem,
      secondaryText: customSec ?? rawItem.secondaryText,
    };
    return disabledIdSet.has(item.id)
      ? { ...item, disabled: true, disabledReason: 'Ya habilitada' }
      : item;
  }, [disabledIdSet, getItemSecondaryText]);

  const appendQuery = useSelectorAppendQuery({
    queryKeyPrefix: ['positions', 'list-selector', 'infinite'],
    meta: governedOperationPagedQueryMeta<PositionListItem, PagedResult<PositionListItem>>('Position'),
    fetchPage: (nextPage: number, size: number, query: string, signal) =>
      listPositions(nextPage, size, query, undefined, signal),
    mapToSelectorItem: mapPosition,
    pageSize,
    search,
    enabled: paginationMode === 'infinite',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });

  const paginatedItems = useMemo(
    () => (paginatedQuery.data?.items ?? []).map(mapPosition),
    [mapPosition, paginatedQuery.data?.items],
  );
  const items = paginationMode === 'infinite' ? appendQuery.items : paginatedItems;
  const total = paginationMode === 'infinite'
    ? appendQuery.total
    : (paginatedQuery.data?.total ?? 0);
  const isLoading = paginationMode === 'infinite'
    ? appendQuery.isLoading
    : paginatedQuery.isLoading;

  useEffect(() => {
    if (onPositionDiscovered) {
      items.forEach(onPositionDiscovered);
    }
  }, [items, onPositionDiscovered]);

  const pagination = paginationMode === 'paginated'
    ? {
        page,
        pageSize,
        totalResults: total,
        onPageChange: setPage,
      }
    : undefined;
  const infiniteProps = paginationMode === 'infinite'
    ? {
        hasNextPage: appendQuery.hasNextPage,
        isFetchingNextPage: appendQuery.isFetchingNextPage,
        fetchNextPage: appendQuery.fetchNextPage,
      }
    : {};

  if (listMode === 'dual') {
    return (
      <ListDualSelector
        label={label}
        subtitle={subtitle}
        disabled={disabled}
        items={items}
        totalAvailable={total}
        selectedItems={selectedItems}
        selectedIds={selectedIds}
        onSelectionChange={(ids) => onSelectionChange(ids.filter((id) => !disabledIdSet.has(id)))}
        onFetchAll={async (s) => {
          const res = await listPositions(1, 500, s ?? '');
          return res.items.map((pos) => {
            const rawItem = positionToItem(pos);
            const customSec = getItemSecondaryText ? getItemSecondaryText(rawItem) : undefined;
            return {
              ...rawItem,
              secondaryText: customSec ?? rawItem.secondaryText,
              disabled: disabledIdSet.has(rawItem.id),
              disabledReason: disabledIdSet.has(rawItem.id) ? 'Ya habilitada' : undefined,
            };
          });
        }}
        onMarkedAddedIdsChange={onMarkedAddedIdsChange}
        availableBulkActions={availableBulkActions}
        addedBulkActions={addedBulkActions}
        transferPermissions={transferPermissions}
        maxHeight={maxHeight}
        minHeight={minHeight}
        className={className}
        searchPlaceholder="Buscar posición laboral..."
        search={search}
        onSearchChange={(s) => {
          setSearch(s);
          setPage(1);
        }}
        renderSelectedItemAction={renderSelectedItemAction}
        renderSelectedItemMenuActions={renderSelectedItemMenuActions}
        emptyIcon={<BriefcaseBusiness className="w-6 h-6 text-placeholder-color opacity-50" />}
        emptyCreateAction="position"
        pagination={pagination}
        {...infiniteProps}
        isLoading={isLoading}
      />
    );
  }

  return (
    <ListSelector
      className={className}
      label={label}
      required={required}
      disabled={disabled}
      items={items}
      selectedItems={selectedItems}
      selectedIds={selectedIds}
      onSelectionChange={(ids) => onSelectionChange(ids.filter((id) => !disabledIdSet.has(id)))}
      maxHeight={maxHeight}
      minHeight={minHeight}
      maxSelections={maxSelections}
      renderSelectedItemAction={renderSelectedItemAction}
      renderSelectedItemMenuActions={renderSelectedItemMenuActions}
      searchPlaceholder="Buscar posición laboral..."
      search={search}
      onSearchChange={(s) => {
        setSearch(s);
        setPage(1);
      }}
      emptyIcon={<BriefcaseBusiness className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="position"
      pagination={pagination}
      {...infiniteProps}
      isLoading={isLoading}
    />
  );
}

export function PositionListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  listMode = 'flat',
  paginationMode = 'infinite',
  maxHeight,
  minHeight,
  title = 'Posiciones laborales globales',
  subtitle,
  pageSize = 20,
  disabled = false,
  required = false,
  maxSelections,
  disabledIds = [],
  renderSelectedItemAction,
  renderSelectedItemMenuActions,
  getItemSecondaryText,
  onPositionDiscovered,
  onMarkedAddedIdsChange,
  availableBulkActions,
  addedBulkActions,
  transferPermissions,
  className,
}: PositionListSelectorProps) {
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const disabledIdSet = useMemo(() => new Set(disabledIds), [disabledIds]);
  const selectableSelectedIds = useMemo(
    () => selectedIds.filter((id) => !disabledIdSet.has(id)),
    [disabledIdSet, selectedIds],
  );
  const selectableModalDraftIds = useMemo(
    () => modalDraftIds.filter((id) => !disabledIdSet.has(id)),
    [disabledIdSet, modalDraftIds],
  );

  const lookupQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationPagedQueryMeta<PositionListItem, PagedResult<PositionListItem>>('Position'),
    queryKey: ['positions', 'lookup-selector'],
    queryFn: ({ signal }) => listPositions(1, 50, '', undefined, signal),
    enabled: withModal,
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
  });

  const resolvedSelectedItems = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    if (selectedItems) {
      selectedItems.forEach((it) => map.set(String(it.id), it));
    }
    if (lookupQuery.data?.items) {
      lookupQuery.data.items.forEach((pos) => {
        const item = positionToItem(pos);
        map.set(item.id, item);
      });
    }
    return selectableSelectedIds.map(
      (id) => {
        const item = map.get(String(id)) ?? { id: String(id), name: `Posición #${id}`, category: 'Posición' };
        const customSec = getItemSecondaryText ? getItemSecondaryText(item) : undefined;
        return {
          ...item,
          secondaryText: customSec ?? item.secondaryText,
        };
      }
    );
  }, [selectableSelectedIds, selectedItems, lookupQuery.data?.items, getItemSecondaryText]);

  const handleOpenChange = (open: boolean) => {
    if (open) setModalDraftIds(selectableSelectedIds);
    setIsModalOpen(open);
  };

  const handleConfirm = () => {
    onSelectionChange(selectableModalDraftIds);
    setIsModalOpen(false);
  };

  if (withModal) {
    const isSingle = maxSelections === 1;
    const emptyText = isSingle
      ? 'Sin posición asignada — haz clic para asignar'
      : 'Sin posiciones seleccionadas — haz clic para agregar';
    const actionLabel = isSingle
      ? (selectableSelectedIds.length > 0 ? 'Cambiar' : 'Asignar')
      : 'Gestionar';

    return (
      <PopoverModal
        isOpen={isModalOpen}
        onOpenChange={handleOpenChange}
        onConfirm={handleConfirm}
        disabled={disabled}
        trigger={
          <SelectorTriggerCard
            title={title}
            required={required}
            icon={<BriefcaseBusiness className="w-4 h-4" />}
            selectedItems={resolvedSelectedItems}
            emptyText={emptyText}
            actionLabel={actionLabel}
            disabled={disabled}
          />
        }
        title={isSingle ? 'Asignar Posición Laboral' : 'Asignar Posiciones Laborales'}
        subtitle={isSingle ? 'Selecciona la posición laboral correspondiente' : 'Selecciona las posiciones laborales asociadas'}
        confirmLabel="Guardar Cambios"
        cancelLabel="Cancelar"
      >
        {isModalOpen && (
          <PositionListBody
            listMode={listMode}
            paginationMode={paginationMode}
            selectedIds={selectableModalDraftIds}
            selectedItems={resolvedSelectedItems}
            onSelectionChange={setModalDraftIds}
            pageSize={pageSize}
            disabled={disabled}
            maxHeight={maxHeight}
            minHeight={minHeight}
            subtitle={subtitle}
            maxSelections={maxSelections}
            disabledIds={disabledIds}
            renderSelectedItemAction={renderSelectedItemAction}
            renderSelectedItemMenuActions={renderSelectedItemMenuActions}
            getItemSecondaryText={getItemSecondaryText}
            onPositionDiscovered={onPositionDiscovered}
            availableBulkActions={availableBulkActions}
            addedBulkActions={addedBulkActions}
            transferPermissions={transferPermissions}
          />
        )}
      </PopoverModal>
    );
  }

  return (
    <PositionListBody
      label={title}
      subtitle={subtitle}
      required={required}
      disabled={disabled}
      listMode={listMode}
      paginationMode={paginationMode}
      selectedIds={selectableSelectedIds}
      selectedItems={resolvedSelectedItems}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      pageSize={pageSize}
      maxSelections={maxSelections}
      disabledIds={disabledIds}
      renderSelectedItemAction={renderSelectedItemAction}
      renderSelectedItemMenuActions={renderSelectedItemMenuActions}
      getItemSecondaryText={getItemSecondaryText}
      onPositionDiscovered={onPositionDiscovered}
      onMarkedAddedIdsChange={onMarkedAddedIdsChange}
      availableBulkActions={availableBulkActions}
      addedBulkActions={addedBulkActions}
      transferPermissions={transferPermissions}
      className={className}
    />
  );
}

export default PositionListSelector;
