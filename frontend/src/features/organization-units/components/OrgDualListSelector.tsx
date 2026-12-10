import { useMemo, useState } from 'react';
import { Building2 } from 'lucide-react';
import {
  ListDualSelector,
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

export interface OrgDualListSelectorProps {
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  withModal?: boolean;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  disabled?: boolean;
  paginationMode?: SelectorPaginationMode;
}

/**
 * Componente unificado del Dual Selector de Unidades Organizativas.
 * Se reutiliza idénticamente en modo Inline y dentro de PopoverModal.
 */
function OrgDualListBody({
  label = 'Unidades Organizativas',
  disabled = false,
  selectedIds,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 15,
  paginationMode = 'infinite',

}: {
  label?: string;
  disabled?: boolean;
  selectedIds: string[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
}) {
  const [search, setSearch] = useState('');

  const isPagedMode = paginationMode === 'paginated';
  const isInfiniteMode = paginationMode === 'infinite';
  const pagedQuery = useOrgUnitsPagedQuery(pageSize, false, isPagedMode);
  const infiniteQuery = useOrgUnitsInfiniteQuery(pageSize, search, isInfiniteMode);

  const handleFetchAll = async (searchTerm?: string) => {
    return fetchAllOrgUnitsSelectorItems(
      searchTerm ?? (paginationMode === 'infinite' ? search : pagedQuery.searchTerm) ?? ''
    );
  };

  if (isInfiniteMode) {
    return (
      <ListDualSelector
        label={label}
        disabled={disabled}
        items={infiniteQuery.items}
        totalAvailable={infiniteQuery.total}
        onFetchAll={handleFetchAll}
        selectedIds={selectedIds}
        onSelectionChange={onSelectionChange}
        maxHeight={maxHeight}
        minHeight={minHeight}
        searchPlaceholder="Buscar unidad o departamento..."
        onSearchChange={setSearch}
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
    <ListDualSelector
      label={label}
      disabled={disabled}
      items={pagedQuery.items}
      totalAvailable={pagedQuery.totalResults}
      onFetchAll={handleFetchAll}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      searchPlaceholder="Buscar unidad o departamento..."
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

export function OrgDualListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight,
  minHeight,
  pageSize = 15,
  disabled = false,
  paginationMode = 'infinite',
}: OrgDualListSelectorProps) {

  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const lookupQuery = useOrgUnitsInfiniteQuery(50, '', withModal);

  const resolvedSelectedItems = useMemo(() => {
    if (selectedItems && selectedItems.length > 0) return selectedItems.map(item => ({
      ...item,
      navigationTargets: item.navigationTargets ?? [entityNavigationTarget('organizationUnit', item.id)],
    }));
    const map = new Map(lookupQuery.items.map((it) => [String(it.id), it]));
    return selectedIds.map((id) => {
      const item = map.get(String(id)) ?? { id: String(id), name: `Unidad #${id}`, category: 'Unidad' };
      return {
        ...item,
        navigationTargets: item.navigationTargets ?? [entityNavigationTarget('organizationUnit', id)],
      };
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
    return (
      <div className="flex flex-col gap-2">
        <div>
          <h4 className="text-sm font-semibold text-primary-color m-0">Selector Dual — Modal</h4>
          <p className="text-xs text-secondary-color mt-0.5 mb-0">Abre el modal para gestionar la asignación</p>
        </div>
        <PopoverModal
          isOpen={isModalOpen}
          onOpenChange={handleOpenChange}
          onConfirm={handleConfirm}
          disabled={disabled}
          maxWidthClass="max-w-2xl"
          trigger={
            <SelectorTriggerCard
              title="Asignar Unidades Organizativas"
              icon={<Building2 className="w-4 h-4" />}
              selectedItems={resolvedSelectedItems}
              emptyText="Sin unidades asignadas — haz clic para agregar"
              actionLabel="Gestionar"
              disabled={disabled}
            />
          }
          title="Asignar Unidades Organizativas"
          subtitle="Mueve unidades entre los paneles para gestionar la estructura"
          confirmLabel="Guardar Cambios"
          cancelLabel="Cancelar"
        >
          {isModalOpen && (
            <OrgDualListBody
              selectedIds={modalDraftIds}
              onSelectionChange={setModalDraftIds}
              pageSize={pageSize}
              paginationMode={paginationMode}
              disabled={disabled}
              maxHeight={maxHeight}
              minHeight={minHeight}
            />
          )}
        </PopoverModal>
      </div>
    );
  }

  return (
    <OrgDualListBody
      label="Unidades Organizativas"
      disabled={disabled}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      pageSize={pageSize}
      paginationMode={paginationMode}
    />
  );
}

export default OrgDualListSelector;
