import { useEffect, useRef, useState } from "react";
import { ListSelector, ListSelectorItem, ListSelectorPaginationProps } from "./ListSelector";
import { PopoverModal, PopoverModalProps } from "./PopoverModal";
import type { EmptyEntityCreateAction } from "@/shared/navigation/EmptyEntityCreateLink";
import type { EntityListNavigationKind } from "@/shared/navigation/entityListNavigation";

export interface ListSelectorModalProps extends Omit<PopoverModalProps, "children" | "onConfirm"> {
  items: ListSelectorItem[];
  allItems?: ListSelectorItem[];
  onFetchAll?: (search?: string) => Promise<ListSelectorItem[]> | ListSelectorItem[];
  initialSelectedIds?: string[];
  onSave?: (selectedIds: string[]) => void;
  disabled?: boolean;
  groupByCategory?: boolean;
  searchPlaceholder?: string;
  search?: string;
  onSearchChange?: (searchTerm: string) => void;
  remoteSearch?: boolean;
  page?: number;
  totalPages?: number;
  onPageChange?: (page: number) => void;
  totalItems?: number;
  pagination?: ListSelectorPaginationProps;
  // Infinite scroll support
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  error?: string | boolean | Error | null;
  maxHeight?: string | number;
  minHeight?: string | number;
  emptyIcon?: React.ReactNode;
  emptyCreateAction?: EmptyEntityCreateAction | EntityListNavigationKind;
  /** Límite opcional de selecciones (ej: 1 para selección única) */
  maxSelections?: number;
  /** Renderizador opcional de tooltip contextual para cada ítem */
  renderItemTooltip?: (item: ListSelectorItem) => React.ReactNode | null;
  /** Delay en ms antes de mostrar el tooltip (por defecto 300ms) */
  tooltipDelay?: number;
}

export type ItemSelectionModalProps = ListSelectorModalProps;

/**
 * Composite Component that combines PopoverModal (Container Shell) with ListSelector (Selection View).
 * Encapsulates draft state management for simple ID multi-selection.
 * Delegates pagination, search, remote backend queries, and on-demand full catalog fetching to ListSelector.
 */
export function ListSelectorModal({
  items,
  allItems,
  onFetchAll,
  initialSelectedIds = [],
  onSave,
  isOpen,
  onOpenChange,
  disabled,
  groupByCategory = false,
  searchPlaceholder,
  search,
  onSearchChange,
  remoteSearch,
  page,
  totalPages,
  onPageChange,
  totalItems,
  pagination,
  hasNextPage,
  isFetchingNextPage,
  fetchNextPage,
  isLoading,
  error,
  maxHeight,
  minHeight,
  emptyIcon,
  emptyCreateAction,
  maxSelections,
  renderItemTooltip,
  tooltipDelay,
  ...popoverProps
}: ListSelectorModalProps) {
  const [draftSelectedIds, setDraftSelectedIds] = useState<string[]>(initialSelectedIds);
  const wasOpen = useRef(false);

  useEffect(() => {
    if (isOpen && !wasOpen.current) setDraftSelectedIds(initialSelectedIds);
    wasOpen.current = Boolean(isOpen);
  }, [initialSelectedIds, isOpen]);

  const handleConfirm = () => {
    onSave?.(draftSelectedIds);
  };

  const effectivePagination: ListSelectorPaginationProps | undefined =
    page !== undefined && onPageChange
      ? {
          page,
          pageSize: 30,
          totalResults: totalItems ?? (totalPages ? totalPages * 30 : 0),
          onPageChange,
        }
      : pagination;

  return (
    <PopoverModal
      isOpen={isOpen}
      onOpenChange={onOpenChange}
      onConfirm={handleConfirm}
      disabled={disabled}
      {...popoverProps}
    >
      <ListSelector
        items={items}
        groupByCategory={groupByCategory}
        allItems={allItems}
        onFetchAll={onFetchAll}
        selectedIds={draftSelectedIds}
        onSelectionChange={setDraftSelectedIds}
        maxHeight={maxHeight}
        minHeight={minHeight}
        searchPlaceholder={searchPlaceholder}
        search={search}
        onSearchChange={onSearchChange}
        remoteSearch={remoteSearch}
        pagination={effectivePagination}
        hasNextPage={hasNextPage}
        isFetchingNextPage={isFetchingNextPage}
        fetchNextPage={fetchNextPage}
        isLoading={isLoading}
        error={error}
        disabled={disabled}
        emptyIcon={emptyIcon}
        emptyCreateAction={emptyCreateAction}
        maxSelections={maxSelections}
        renderItemTooltip={renderItemTooltip}
        tooltipDelay={tooltipDelay}
      />
    </PopoverModal>
  );
}

export const ItemSelectionModal = ListSelectorModal;
export default ListSelectorModal;
