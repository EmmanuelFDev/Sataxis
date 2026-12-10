import { useMemo, useState } from 'react';
import { Users } from 'lucide-react';
import {
  ListDualSelector,
  ListSelectorItem,
  type SelectorPaginationMode,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import {
  usePeoplePagedQuery,
  usePeopleInfiniteQuery,
  fetchAllPeopleSelectorItems,
} from '../hooks/usePeopleInfiniteQuery';
import type { PersonDynamicFilter } from '../api/peopleRepository';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';

export interface PersonDualListSelectorProps {
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  withModal?: boolean;
  maxHeight?: string | number;
  minHeight?: string | number;
  label?: string;
  pageSize?: number;
  disabled?: boolean;
  readOnly?: boolean;
  error?: boolean;
  filters?: readonly PersonDynamicFilter[];
  paginationMode?: SelectorPaginationMode;
}

/**
 * Componente unificado del Dual Selector de Personas.
 * Se reutiliza idénticamente en modo Inline y dentro de PopoverModal.
 */
export function PersonDualListBody({
  label,
  disabled = false,
  selectedIds,
  selectedItems,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 15,
  paginationMode = 'infinite',
  error = false,
  filters = [],
}: {
  label?: string;
  disabled?: boolean;
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  error?: boolean;
  filters?: readonly PersonDynamicFilter[];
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
      <ListDualSelector
        label={label}
        disabled={disabled}
        items={infiniteQuery.items}
        selectedItems={selectedItems}
        addedPanelInvalid={error}
        totalAvailable={infiniteQuery.total}
        onFetchAll={handleFetchAll}
        selectedIds={selectedIds}
        onSelectionChange={onSelectionChange}
        maxHeight={maxHeight}
        minHeight={minHeight}
        searchPlaceholder="Buscar identidad o departamento..."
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
    <ListDualSelector
      label={label}
      disabled={disabled}
      items={pagedQuery.items}
      selectedItems={selectedItems}
      addedPanelInvalid={error}
      totalAvailable={pagedQuery.totalResults}
      onFetchAll={handleFetchAll}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      searchPlaceholder="Buscar identidad o departamento..."
      pagination={{
        page: pagedQuery.page,
        pageSize: pagedQuery.pageSize,
        totalResults: pagedQuery.totalResults,
        onPageChange: pagedQuery.setPage,
      }}
      onSearchChange={pagedQuery.setSearchTerm}
      emptyIcon={<Users className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="person"
      isLoading={pagedQuery.isLoading}
    />
  );
}

export function PersonDualListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight,
  minHeight,
  label = 'Miembros',
  pageSize = 15,
  disabled = false,
  readOnly = false,
  error = false,
  filters = [],
  paginationMode = 'infinite',
}: PersonDualListSelectorProps) {
  const isEffectiveDisabled = disabled || readOnly;

  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const navigableSelectedItems = useMemo(() => selectedItems?.map(item => ({
    ...item,
    navigationTargets: item.navigationTargets ?? [entityNavigationTarget('person', item.id)],
  })), [selectedItems]);

  const handleOpenChange = (open: boolean) => {
    if (open) setModalDraftIds(selectedIds);
    setIsModalOpen(open);
  };

  const handleConfirm = () => {
    onSelectionChange(modalDraftIds);
    setIsModalOpen(false);
  };

  if (withModal) {
    return (
      <div className="flex flex-col gap-2">
        <div>
          <h4 className="text-sm font-semibold text-primary-color m-0">Selector Dual — Modal</h4>
          <p className="text-xs text-secondary-color mt-0.5 mb-0">Abre el modal para gestionar miembros</p>
        </div>
        <PopoverModal
          isOpen={isModalOpen}
          onOpenChange={handleOpenChange}
          onConfirm={handleConfirm}
          disabled={isEffectiveDisabled}
          maxWidthClass="max-w-2xl md:w-[700px]"
          trigger={
            <SelectorTriggerCard
              title={label}
              icon={<Users className="w-4 h-4" />}
              selectedItems={navigableSelectedItems ?? []}
              emptyText="Sin identidades asignadas — haz clic para agregar"
              actionLabel="Gestionar"
              disabled={isEffectiveDisabled}
            />
          }
          title="Asignar Identidades al Equipo"
          subtitle="Selecciona las identidades que formarán parte de este grupo"
          confirmLabel="Guardar Cambios"
          cancelLabel="Cancelar"
        >
          {isModalOpen && (
            <PersonDualListBody
              selectedIds={modalDraftIds}
              selectedItems={navigableSelectedItems}
              onSelectionChange={setModalDraftIds}
              pageSize={pageSize}
              paginationMode={paginationMode}
              disabled={isEffectiveDisabled}
              maxHeight={maxHeight}
              minHeight={minHeight}
              error={error}
              filters={filters}
            />
          )}
        </PopoverModal>
      </div>
    );
  }

  return (
    <PersonDualListBody
      label={label}
      disabled={isEffectiveDisabled}
      selectedIds={selectedIds}
      selectedItems={navigableSelectedItems}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      pageSize={pageSize}
      paginationMode={paginationMode}
      error={error}
      filters={filters}
    />
  );
}

export default PersonDualListSelector;
