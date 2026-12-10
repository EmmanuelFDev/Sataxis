import { useMemo, useState } from 'react';
import { Layers } from 'lucide-react';
import {
  ListSelector,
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

export interface OrgUnitTypeListSelectorProps {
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


/**
 * Componente unificado del Selector de Tipos de Unidades Organizativas.
 * Se reutiliza de forma idéntica tanto en modo Inline como dentro de PopoverModal.
 */
function OrgUnitTypeListBody({
  label,
  disabled = false,
  groupByCategory = false,
  selectedIds,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 6,
  paginationMode = 'infinite',
  maxSelections,
}: {
  label?: string;
  disabled?: boolean;
  groupByCategory?: boolean;
  selectedIds: string[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  maxSelections?: number;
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
      <ListSelector
        label={label}
        disabled={disabled}
        groupByCategory={groupByCategory}
        items={infiniteQuery.items}
        onFetchAll={handleFetchAll}
        selectedIds={selectedIds}
        onSelectionChange={onSelectionChange}
        maxHeight={maxHeight}
        minHeight={minHeight}
        maxSelections={maxSelections}
        searchPlaceholder="Buscar tipo por nombre o código"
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
    <ListSelector
      label={label}
      disabled={disabled}
      groupByCategory={groupByCategory}
      items={pagedQuery.items}
      onFetchAll={handleFetchAll}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      maxSelections={maxSelections}
      searchPlaceholder="Buscar tipo por nombre o código"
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

export function OrgUnitTypeListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight,
  minHeight,
  title = 'Tipos de Unidad Organizativa',
  pageSize = 6,
  disabled = false,
  groupByCategory = false,
  paginationMode = 'infinite',
  maxSelections,
}: OrgUnitTypeListSelectorProps) {
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);
  const lookupQuery = useOrgUnitTypesInfiniteQuery(30, '', withModal);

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
    const isSingle = maxSelections === 1;
    const emptyText = isSingle
      ? "Sin tipo asignado — haz clic para asignar"
      : "Sin tipos asignados — haz clic para agregar";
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
            icon={<Layers className="w-4 h-4" />}
            selectedItems={resolvedSelectedItems}
            emptyText={emptyText}
            actionLabel={actionLabel}
            disabled={disabled}
          />
        }

        title={isSingle ? "Asignar Tipo de Unidad" : "Asignar Tipos de Unidad"}
        subtitle={isSingle ? "Selecciona el tipo de unidad correspondiente" : "Selecciona los tipos de unidad que aplicarán"}
        confirmLabel="Guardar Cambios"
        cancelLabel="Cancelar"
      >
        {isModalOpen && (
          <OrgUnitTypeListBody
            selectedIds={modalDraftIds}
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
    <OrgUnitTypeListBody
      label={title}
      disabled={disabled}
      groupByCategory={groupByCategory}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      pageSize={pageSize}
      paginationMode={paginationMode}
      maxSelections={maxSelections}
    />
  );
}

export default OrgUnitTypeListSelector;
