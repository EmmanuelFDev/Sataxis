import { useMemo, useState } from 'react';
import { Layers } from 'lucide-react';
import {
  ListDualSelector,
  ListSelectorItem,
  type SelectorPaginationMode,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import {
  useOrgUnitTypesPagedQuery,
  useOrgUnitTypesInfiniteQuery,
  fetchAllOrgUnitTypesSelectorItems,
} from '../hooks/useOrganizationUnitTypesSelectorQuery';

export interface OrgUnitTypeDualListSelectorProps {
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
 * Componente unificado del Dual Selector de Tipos de Unidad Organizativa.
 * Se reutiliza idénticamente en modo Inline y dentro de PopoverModal.
 */
function OrgUnitTypeDualListBody({
  label = 'Tipos de Unidad Organizativa',
  disabled = false,
  selectedIds,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 6,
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
  const pagedQuery = useOrgUnitTypesPagedQuery(pageSize, false, isPagedMode);
  const infiniteQuery = useOrgUnitTypesInfiniteQuery(pageSize, search, isInfiniteMode);

  const handleFetchAll = async (searchTerm?: string) => {
    return fetchAllOrgUnitTypesSelectorItems(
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
        searchPlaceholder="Buscar tipo de unidad..."
        onSearchChange={setSearch}
        emptyIcon={<Layers className="w-6 h-6 text-placeholder-color opacity-50" />}
        emptyCreateAction="organizationUnitType"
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
      searchPlaceholder="Buscar tipo de unidad..."
      pagination={{
        page: pagedQuery.page,
        pageSize: pagedQuery.pageSize,
        totalResults: pagedQuery.totalResults,
        onPageChange: pagedQuery.setPage,
      }}
      onSearchChange={pagedQuery.setSearchTerm}
      emptyIcon={<Layers className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="organizationUnitType"
      isLoading={pagedQuery.isLoading}
    />
  );
}

export function OrgUnitTypeDualListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight,
  minHeight,
  pageSize = 15,
  disabled = false,
  paginationMode = 'infinite',
}: OrgUnitTypeDualListSelectorProps) {

  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const lookupQuery = useOrgUnitTypesInfiniteQuery(50, '', withModal);

  const resolvedSelectedItems = useMemo(() => {
    if (selectedItems && selectedItems.length > 0) return selectedItems.map(item => ({
      ...item,
      navigationTargets: item.navigationTargets ?? [entityNavigationTarget('organizationUnitType', item.id)],
    }));
    const map = new Map(lookupQuery.items.map((it) => [String(it.id), it]));
    return selectedIds.map((id) => {
      const item = map.get(String(id)) ?? { id: String(id), name: `Tipo #${id}`, category: 'Tipo' };
      return {
        ...item,
        navigationTargets: item.navigationTargets ?? [entityNavigationTarget('organizationUnitType', id)],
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
          <p className="text-xs text-secondary-color mt-0.5 mb-0">Abre el modal para gestionar los tipos</p>
        </div>
        <PopoverModal
          isOpen={isModalOpen}
          onOpenChange={handleOpenChange}
          onConfirm={handleConfirm}
          disabled={disabled}
          maxWidthClass="max-w-2xl"
          trigger={
            <SelectorTriggerCard
              title="Asignar Tipos de Unidad"
              icon={<Layers className="w-4 h-4" />}
              selectedItems={resolvedSelectedItems}
              emptyText="Sin tipos asignados — haz clic para agregar"
              actionLabel="Gestionar"
              disabled={disabled}
            />
          }
          title="Asignar Tipos de Unidades Organizativas"
          subtitle="Mueve tipos entre los paneles para gestionar la asignación"
          confirmLabel="Guardar Cambios"
          cancelLabel="Cancelar"
        >
          {isModalOpen && (
            <OrgUnitTypeDualListBody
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
    <OrgUnitTypeDualListBody
      label="Tipos de Unidad Organizativa"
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

export default OrgUnitTypeDualListSelector;
