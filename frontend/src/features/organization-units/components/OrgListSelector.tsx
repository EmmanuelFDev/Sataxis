import { useMemo, useState } from 'react';
import { Building2 } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import {
  ListSelector,
  ListSelectorItem,
  type SelectorPaginationMode,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import {
  useOrgUnitsPagedQuery,
  useOrgUnitsInfiniteQuery,
  fetchAllOrgUnitsSelectorItems,
} from '../hooks/useOrgUnitsSelectorQuery';

export interface OrgListSelectorProps {
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  withModal?: boolean;
  maxHeight?: string | number;
  minHeight?: string | number;
  title?: string;
  pageSize?: number;
  disabled?: boolean;
  groupByCategory?: boolean;
  paginationMode?: SelectorPaginationMode;
  maxSelections?: number;
}

export interface OrgListBodyProps {
  className?: string;
  label?: string;
  panelLabel?: string;
  disabled?: boolean;
  readOnly?: boolean;
  hideActions?: boolean;
  hideSelectionIndicator?: boolean;
  groupByCategory?: boolean;
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  maxSelections?: number;
  organizationUnitTypeFilter?: { id: EntityId; name: string };
  parentOrganizationUnitId?: EntityId;
}


/**
 * Componente unificado del Selector de Unidades Organizativas.
 * Se reutiliza idénticamente en modo Inline y dentro de PopoverModal.
 */
export function OrgListBody({
  className,
  label,
  panelLabel,
  disabled = false,
  readOnly = false,
  hideActions = false,
  hideSelectionIndicator = false,
  groupByCategory = false,
  selectedIds,
  selectedItems,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 15,
  paginationMode = 'infinite',
  maxSelections,
  organizationUnitTypeFilter,
  parentOrganizationUnitId,
}: OrgListBodyProps) {
  const [search, setSearch] = useState('');

  const isPagedMode = paginationMode === 'paginated';
  const isInfiniteMode = paginationMode === 'infinite';
  const pagedQuery = useOrgUnitsPagedQuery(pageSize, false, isPagedMode);
  const infiniteQuery = useOrgUnitsInfiniteQuery(
    pageSize,
    search,
    isInfiniteMode,
    organizationUnitTypeFilter,
    parentOrganizationUnitId,
  );

  const handleFetchAll = async (searchTerm?: string) => {
    return fetchAllOrgUnitsSelectorItems(
      searchTerm ?? (paginationMode === 'infinite' ? search : pagedQuery.searchTerm) ?? '',
      organizationUnitTypeFilter, parentOrganizationUnitId,
    );
  };

  if (isInfiniteMode) {
    return (
      <ListSelector
        className={className}
        label={label}
        panelLabel={panelLabel}
        panelCount={infiniteQuery.total}
        disabled={disabled}
        readOnly={readOnly}
        hideActions={hideActions}
        hideSelectionIndicator={hideSelectionIndicator}
        groupByCategory={groupByCategory}
        items={infiniteQuery.items}
        selectedItems={selectedItems}
        onFetchAll={readOnly ? undefined : handleFetchAll}
        selectedIds={selectedIds}
        onSelectionChange={onSelectionChange}
        maxHeight={maxHeight}
        minHeight={minHeight}
        maxSelections={maxSelections}
        searchPlaceholder="Buscar por nombre o código"
        search={search}
        onSearchChange={setSearch}
        remoteSearch
        emptyIcon={<Building2 className="w-6 h-6 text-placeholder-color opacity-50" />}
        emptyCreateAction="organizationUnit"
        hasNextPage={infiniteQuery.hasNextPage}
        isFetchingNextPage={infiniteQuery.isFetchingNextPage}
        fetchNextPage={infiniteQuery.fetchNextPage}
        isLoading={infiniteQuery.isLoading}
      />
    );
  }

  return (
    <ListSelector
      className={className}
      label={label}
      panelLabel={panelLabel}
      panelCount={pagedQuery.totalResults}
      disabled={disabled}
      readOnly={readOnly}
      hideActions={hideActions}
      hideSelectionIndicator={hideSelectionIndicator}
      groupByCategory={groupByCategory}
      items={pagedQuery.items}
      selectedItems={selectedItems}
      onFetchAll={readOnly ? undefined : handleFetchAll}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      maxSelections={maxSelections}
      searchPlaceholder="Buscar por nombre o código"
      search={pagedQuery.searchTerm}
      pagination={{
        page: pagedQuery.page,
        pageSize: pagedQuery.pageSize,
        totalResults: pagedQuery.totalResults,
        onPageChange: pagedQuery.setPage,
      }}
      onSearchChange={pagedQuery.setSearchTerm}
      emptyIcon={<Building2 className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="organizationUnit"
      isLoading={pagedQuery.isLoading}
    />
  );
}

export function OrgListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight,
  minHeight,
  title = 'Unidades Organizativas',
  pageSize = 6,
  disabled = false,
  groupByCategory = false,
  paginationMode = 'infinite',
  maxSelections,
}: OrgListSelectorProps) {
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const lookupQuery = useOrgUnitsInfiniteQuery(30, '', withModal);

  const resolvedSelectedItems = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    if (selectedItems) {
      selectedItems.forEach((it) => map.set(String(it.id), it));
    }
    lookupQuery.items.forEach((it) => map.set(String(it.id), it));
    return selectedIds.map(
      (id) => {
        const item = map.get(String(id)) ?? { id: String(id), name: `Unidad #${id}`, category: 'Unidad' };
        return {
          ...item,
          navigationTargets: item.navigationTargets ?? [entityNavigationTarget('organizationUnit', id)],
        };
      }
    );
  }, [selectedIds, selectedItems, lookupQuery.items]);

  const handleOpenChange = (open: boolean) => {
    if (open) setModalDraftIds(selectedIds);
    setIsModalOpen(open);
  };

  const handleConfirm = () => {
    onSelectionChange(modalDraftIds);
    setIsModalOpen(false);
  };

  if (withModal) {
    const isSingle = maxSelections === 1;
    const emptyText = isSingle
      ? "Sin unidad asignada — haz clic para asignar"
      : "Sin unidades asignadas — haz clic para agregar";
    const actionLabel = isSingle
      ? (selectedIds.length > 0 ? "Cambiar" : "Asignar")
      : "Gestionar";

    return (
      <PopoverModal
        isOpen={isModalOpen}
        onOpenChange={handleOpenChange}
        onConfirm={handleConfirm}
        disabled={disabled}
        maxWidthClass="max-w-xl md:w-[580px]"
        trigger={
          <SelectorTriggerCard
            title={title}
            icon={<Building2 className="w-4 h-4" />}
            selectedItems={resolvedSelectedItems}
            emptyText={emptyText}
            actionLabel={actionLabel}
            disabled={disabled}
          />
        }

        title={isSingle ? "Asignar Unidad Organizativa" : "Asignar Unidades Organizativas"}
        subtitle={isSingle ? "Selecciona la unidad correspondiente" : "Selecciona las unidades organizativas asociadas"}
        confirmLabel="Guardar Cambios"
        cancelLabel="Cancelar"
      >
        {isModalOpen && (
          <OrgListBody
            selectedIds={modalDraftIds}
            selectedItems={resolvedSelectedItems}
            onSelectionChange={setModalDraftIds}
            pageSize={pageSize}
            groupByCategory={groupByCategory}
            paginationMode={paginationMode}
            disabled={disabled}
            maxHeight={maxHeight}
            minHeight={minHeight}
            maxSelections={maxSelections}
          />
        )}
      </PopoverModal>
    );
  }

  return (
    <OrgListBody
      label={title}
      disabled={disabled}
      groupByCategory={groupByCategory}
      selectedIds={selectedIds}
      selectedItems={resolvedSelectedItems}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      pageSize={pageSize}
      paginationMode={paginationMode}
      maxSelections={maxSelections}
    />
  );
}

export default OrgListSelector;
