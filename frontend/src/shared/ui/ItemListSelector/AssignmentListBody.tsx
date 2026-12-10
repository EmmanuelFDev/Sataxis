import { useEffect, useMemo } from 'react';
import type { ListSelectorItem } from './ListSelector';
import { ListDualSelector } from './ListDualSelector';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { EmptyEntityCreateAction } from '@/shared/navigation/EmptyEntityCreateLink';
import type { EntityListNavigationKind } from '@/shared/navigation/entityListNavigation';

export interface AssignmentSelectorProps {
  selectedIds: string[];
  selectedItems: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  onRememberItems: (items: ListSelectorItem[]) => void;
  readOnly?: boolean;
  label: string;
  subtitle?: string;
  maxHeight?: string | number;
}

interface AssignmentListBodyProps extends AssignmentSelectorProps {
  items: ListSelectorItem[];
  search: string;
  onSearchChange: (search: string) => void;
  availableLabel: string;
  addedLabel: string;
  emptyCreateAction?: EmptyEntityCreateAction | EntityListNavigationKind;
  isLoading: boolean;
  isRefreshing: boolean;
  isError: boolean;
  hasNextPage: boolean;
  isFetchingNextPage: boolean;
  fetchNextPage: () => Promise<void>;
  onRefresh: () => void;
  onFetchAll: (search?: string) => Promise<ListSelectorItem[]>;
}

export function AssignmentListBody({ onRememberItems, onFetchAll, onRefresh, isRefreshing, isError, maxHeight = 320, ...props }: AssignmentListBodyProps) {
  useEffect(() => {
    onRememberItems(props.items.filter(item => props.selectedIds.includes(item.id)));
  }, [onRememberItems, props.items, props.selectedIds]);
  const selectedItems = useMemo(() => props.selectedItems.map(item =>
    props.selectedIds.includes(item.id) && item.removalDisabled === false
      ? { ...item, disabled: false, disabledReason: undefined } : item), [props.selectedItems, props.selectedIds]);
  const protectedIds = selectedItems.filter(item => item.disabled && props.selectedIds.includes(item.id)).map(item => item.id);
  return <div className="flex min-h-0 flex-1 flex-col gap-3">
    {isError && <div role="alert" className="flex items-center gap-2 text-sm text-secondary-color">
      No se pudieron actualizar las opciones. Conservamos la selección.
      <RefreshButton onRefresh={onRefresh} loading={isRefreshing} />
    </div>}
    <ListDualSelector
      {...props}
      selectedItems={selectedItems}
      transferMode="confirm"
      minHeight={'auto'}
      maxHeight={maxHeight}
      searchPlaceholder="Buscar..."
      onSelectionChange={ids => props.onSelectionChange(Array.from(new Set([...ids, ...protectedIds])).sort())}
      onFetchAll={async search => {
        const all = await onFetchAll(search);
        onRememberItems(all);
        return all;
      }}
    />
  </div>;
}
