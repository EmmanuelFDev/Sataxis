import { useEffect, useRef, useState } from "react";
import { sataxisAlert } from "@/features/dialogs/SataxisDialogs";
import { ListDualSelector } from "./ListDualSelector";
import { ListSelectorItem, ListSelectorPaginationProps } from "./ListSelector";
import { PopoverModal, PopoverModalProps } from "./PopoverModal";

export interface ListDualSelectorModalProps extends Omit<PopoverModalProps, "children" | "onConfirm"> {
  items: ListSelectorItem[];
  allItems?: ListSelectorItem[];
  onFetchAll?: () => Promise<ListSelectorItem[]> | ListSelectorItem[];
  initialSelectedIds?: string[];
  onSave?: (selectedIds: string[]) => void;
  availableLabel?: string;
  addedLabel?: string;
  /** Modo de transferencia: 'confirm' (por defecto) o 'immediate' */
  transferMode?: 'confirm' | 'immediate';
  onMarkedAddedIdsChange?: (ids: string[]) => void;
  onMarkedAvailableIdsChange?: (ids: string[]) => void;
  searchPlaceholder?: string;
  search?: string;
  onSearchChange?: (search: string) => void;
  disabled?: boolean;
  pagination?: ListSelectorPaginationProps;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  totalAvailable?: number;
  emptyIcon?: React.ReactNode;
  emptyAvailableText?: string;
  emptyAddedText?: string;
  maxHeight?: string | number;
  minHeight?: string | number;
  /** Renderizador opcional de tooltip contextual para cada ítem */
  renderItemTooltip?: (item: ListSelectorItem) => React.ReactNode | null;
  /** Delay en ms antes de mostrar el tooltip (por defecto 300ms) */
  tooltipDelay?: number;
}

export type DualSelectionModalProps = ListDualSelectorModalProps;

/**
 * Modal wrapper around ListDualSelector.
 * Manages draft state independently from the parent; calls onSave on confirm.
 * Resets draft when modal opens.
 */
export function ListDualSelectorModal({
  items,
  allItems,
  onFetchAll,
  initialSelectedIds = [],
  onSave,
  isOpen,
  onOpenChange,
  availableLabel,
  addedLabel,
  transferMode = "confirm",
  onMarkedAddedIdsChange,
  onMarkedAvailableIdsChange,
  searchPlaceholder,
  search,
  onSearchChange,
  disabled,
  pagination,
  hasNextPage,
  isFetchingNextPage,
  fetchNextPage,
  isLoading,
  totalAvailable,
  emptyIcon,
  emptyAvailableText,
  emptyAddedText,
  maxHeight,
  minHeight,
  renderItemTooltip,
  tooltipDelay,
  ...popoverProps
}: ListDualSelectorModalProps) {
  const [draftIds, setDraftIds] = useState<string[]>(initialSelectedIds);
  const [markedAddedCount, setMarkedAddedCount] = useState(0);
  const [markedAvailableCount, setMarkedAvailableCount] = useState(0);
  const wasOpen = useRef(false);

  useEffect(() => {
    if (isOpen && !wasOpen.current) {
      setDraftIds(initialSelectedIds);
      setMarkedAddedCount(0);
      setMarkedAvailableCount(0);
    }
    wasOpen.current = Boolean(isOpen);
  }, [isOpen, initialSelectedIds]);

  const handleConfirm = () => {
    if (transferMode === "confirm" && (markedAvailableCount > 0 || markedAddedCount > 0)) {
      void sataxisAlert(
        "Hay elementos marcados sin transferir. Debes confirmar la transferencia con los botones centrales antes de guardar.",
        { title: "Transferencia pendiente", tone: "danger" }
      );
      return;
    }
    onSave?.(draftIds);
  };

  return (
    <PopoverModal
      isOpen={isOpen}
      onOpenChange={onOpenChange}
      onConfirm={handleConfirm}
      disabled={disabled}
      maxWidthClass="max-w-2xl"
      {...popoverProps}
    >
      <ListDualSelector
        items={items}
        allItems={allItems}
        onFetchAll={onFetchAll}
        selectedIds={draftIds}
        onSelectionChange={setDraftIds}
        availableLabel={availableLabel}
        addedLabel={addedLabel}
        transferMode={transferMode}
        onMarkedAddedIdsChange={(ids) => {
          setMarkedAddedCount(ids.length);
          onMarkedAddedIdsChange?.(ids);
        }}
        onMarkedAvailableIdsChange={(ids) => {
          setMarkedAvailableCount(ids.length);
          onMarkedAvailableIdsChange?.(ids);
        }}
        searchPlaceholder={searchPlaceholder}
        search={search}
        onSearchChange={onSearchChange}
        maxHeight={maxHeight}
        minHeight={minHeight}
        disabled={disabled}
        pagination={pagination}
        hasNextPage={hasNextPage}
        isFetchingNextPage={isFetchingNextPage}
        fetchNextPage={fetchNextPage}
        isLoading={isLoading}
        totalAvailable={totalAvailable}
        emptyIcon={emptyIcon}
        emptyAvailableText={emptyAvailableText}
        emptyAddedText={emptyAddedText}
        renderItemTooltip={renderItemTooltip}
        tooltipDelay={tooltipDelay}
      />
    </PopoverModal>
  );
}

export const DualSelectionModal = ListDualSelectorModal;
export default ListDualSelectorModal;
