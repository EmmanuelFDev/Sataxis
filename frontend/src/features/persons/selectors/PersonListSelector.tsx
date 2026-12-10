import { useMemo, useState } from 'react';

import { Users } from 'lucide-react';
import {
  ListSelector,
  ListSelectorItem,
  type SelectorPaginationMode,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import {
  usePeoplePagedQuery,
  usePeopleInfiniteQuery,
  fetchAllPeopleSelectorItems,
} from '../hooks/usePeopleInfiniteQuery';
import type { PersonDynamicFilter } from '../api/peopleRepository';

export interface PersonListSelectorProps {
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
  filters?: readonly PersonDynamicFilter[];
  readOnly?: boolean;
  hideActions?: boolean;
  hideSelectionIndicator?: boolean;
  remoteSearch?: boolean;
  className?: string;
}

/**
 * Componente unificado del Selector de Personas.
 * Se reutiliza idénticamente en modo Inline y dentro de PopoverModal.
 */
export function PersonListBody({
  label,
  panelLabel,
  disabled = false,
  groupByCategory = false,
  selectedIds,
  selectedItems,
  onSelectionChange,
  maxHeight = 300,
  minHeight = 'auto',
  pageSize = 8,
  paginationMode = 'infinite',
  maxSelections,
  filters = [],
  readOnly = false,
  hideActions = false,
  hideSelectionIndicator = false,
  remoteSearch = false,
  className,
}: {
  label?: string;
  panelLabel?: string;
  disabled?: boolean;
  groupByCategory?: boolean;
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  maxSelections?: number;
  filters?: readonly PersonDynamicFilter[];
  readOnly?: boolean;
  hideActions?: boolean;
  hideSelectionIndicator?: boolean;
  remoteSearch?: boolean;
  className?: string;
}) {
  const [search, setSearch] = useState('');

  const isPagedMode = paginationMode === 'paginated';
  const isInfiniteMode = paginationMode === 'infinite';
  const pagedQuery = usePeoplePagedQuery(pageSize, false, isPagedMode, filters);
  const infiniteQuery = usePeopleInfiniteQuery(pageSize, search, isInfiniteMode, filters);

  const handleFetchAll = async (searchTerm?: string) => {
    return fetchAllPeopleSelectorItems(
      searchTerm ?? (paginationMode === 'infinite' ? search : pagedQuery.searchTerm) ?? '',
      filters,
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
        remoteSearch={remoteSearch}
        groupByCategory={groupByCategory}
        items={infiniteQuery.items}
        selectedItems={selectedItems}
        onFetchAll={handleFetchAll}
        selectedIds={selectedIds}
        onSelectionChange={onSelectionChange}
        maxHeight={maxHeight}
        minHeight={minHeight}
        maxSelections={maxSelections}
        searchPlaceholder="Buscar por nombre, email o legajo"
        search={search}
        onSearchChange={setSearch}
        emptyIcon={<Users className="w-6 h-6 text-placeholder-color opacity-50" />}
        emptyCreateAction="person"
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
      remoteSearch={remoteSearch}
      groupByCategory={groupByCategory}
      items={pagedQuery.items}
      selectedItems={selectedItems}
      onFetchAll={handleFetchAll}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      maxSelections={maxSelections}
      searchPlaceholder="Buscar por nombre, email o legajo"
      search={pagedQuery.searchTerm}
      onSearchChange={pagedQuery.setSearchTerm}
      pagination={{
        page: pagedQuery.page,
        pageSize: pagedQuery.pageSize,
        totalResults: pagedQuery.totalResults,
        onPageChange: pagedQuery.setPage,
      }}
      emptyIcon={<Users className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="person"
      isLoading={pagedQuery.isLoading}
    />
  );
}

export function PersonListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight = 300,
  minHeight = 'auto',
  title = 'Identidades',
  pageSize = 15,
  disabled = false,
  groupByCategory = false,
  paginationMode = 'infinite',
  maxSelections,
  filters = [],
  readOnly = false,
  hideActions = false,
  hideSelectionIndicator = false,
  remoteSearch = false,
  className,
}: PersonListSelectorProps) {
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const lookupQuery = usePeopleInfiniteQuery(30, '', withModal);

  const resolvedSelectedItems = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    if (selectedItems) {
      selectedItems.forEach((it) => map.set(String(it.id), it));
    }
    lookupQuery.items.forEach((it) => map.set(String(it.id), it));
    return selectedIds.flatMap((id) => {
      const item = map.get(String(id));
      return item ? [{
        ...item,
        navigationTargets: item.navigationTargets ?? [entityNavigationTarget('person', id)],
      }] : [];
    });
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
      ? "Sin identidad asignada — haz clic para asignar"
      : "Sin identidades asignadas — haz clic para agregar miembros";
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
            icon={<Users className="w-4 h-4" />}
            selectedItems={resolvedSelectedItems}
            emptyText={emptyText}
            actionLabel={actionLabel}
            disabled={disabled}
          />
        }
        title={isSingle ? "Asignar Identidad Responsable" : "Asignar Identidades al Equipo"}
        subtitle={isSingle ? "Selecciona la identidad responsable asignada" : "Selecciona las identidades que formarán parte de este grupo"}
        confirmLabel="Guardar Cambios"
        cancelLabel="Cancelar"
      >
        {isModalOpen && (
          <PersonListBody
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
            filters={filters}
            readOnly={readOnly}
            hideActions={hideActions}
            hideSelectionIndicator={hideSelectionIndicator}
            remoteSearch={remoteSearch}
            className={className}
          />
        )}
      </PopoverModal>
    );
  }

  return (
    <PersonListBody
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
      filters={filters}
      readOnly={readOnly}
      hideActions={hideActions}
      hideSelectionIndicator={hideSelectionIndicator}
      remoteSearch={remoteSearch}
      className={className}
    />
  );
}

export default PersonListSelector;
