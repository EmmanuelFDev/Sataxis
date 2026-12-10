import { type ReactNode, useEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Workflow } from 'lucide-react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  ListDualSelector,
  SelectedItemsList,
  type ListSelectorItem,
  type SelectorPaginationMode,
} from '@/shared/ui/ItemListSelector';
import { fetchBusinessProcessOptions } from '../api/businessProcessesRepository';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useResourcePermission } from '@/features/auth/AuthContext';

function toSelectorItem(item: BusinessProcessItem, selectedIds: ReadonlySet<string>): ListSelectorItem {
  const id = String(item.id);
  const inactiveAndNotSelected = item.status === 'Inactive' && !selectedIds.has(id);
  return {
    id,
    name: item.name,
    secondaryText: item.code,
    category: 'Proceso',
    badge: item.status === 'Inactive' ? 'Inactivo' : undefined,
    badgeVariant: item.status === 'Inactive' ? 'gray' : undefined,
    navigationTargets: [entityNavigationTarget('businessProcess', id)],
    disabled: inactiveAndNotSelected,
    disabledReason: inactiveAndNotSelected
      ? 'No se puede agregar un Proceso de Negocio inactivo.'
      : undefined,
  };
}

interface BusinessProcessSelectorBaseProps {
  selectedIds: string[];
  disabled?: boolean;
  label?: string;
  subtitle?: ReactNode;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
}

type BusinessProcessDualListSelectorProps = BusinessProcessSelectorBaseProps & (
  | {
    displayMode?: 'dual';
    onSelectionChange: (ids: string[]) => void;
  }
  | {
    displayMode: 'selected-only';
    onSelectionChange?: never;
  }
);

export function BusinessProcessDualListSelector(props: BusinessProcessDualListSelectorProps) {
  const canRead = useResourcePermission('BusinessProcess.Read');
  const canCreate = useResourcePermission('BusinessProcess.Create');
  const {
    selectedIds,
    disabled = false,
    label = 'Procesos de negocio',
    subtitle,
    maxHeight = 'auto',
    minHeight = 'auto',
    pageSize = 20,
    paginationMode = 'infinite',
  } = props;
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [loadedCount, setLoadedCount] = useState(pageSize);
  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.businessProcesses.keys.select, search],
    queryFn: ({ signal }) => fetchBusinessProcessOptions(search, signal),
    enabled: canRead,
    staleTime: DOMAIN_QUERIES.businessProcesses.select.staleTime,
    gcTime: DOMAIN_QUERIES.businessProcesses.select.gcTime,
    meta: governedOperationArrayQueryMeta<BusinessProcessItem>('BusinessProcess'),
  });
  const selectedIdSet = useMemo(() => new Set(selectedIds), [selectedIds]);
  const items = useMemo<ListSelectorItem[]>(
    () => (canRead ? query.data ?? [] : []).map(item => toSelectorItem(item, selectedIdSet)),
    [canRead, query.data, selectedIdSet],
  );
  useEffect(() => {
    setPage(1);
    setLoadedCount(pageSize);
  }, [pageSize, search]);

  const visibleItems = paginationMode === 'paginated'
    ? items.slice((page - 1) * pageSize, page * pageSize)
    : items.slice(0, loadedCount);
  const selectedItems = items.filter(item => selectedIdSet.has(item.id));
  const hasNextPage = paginationMode === 'infinite' && loadedCount < items.length;

  if (!canRead) return <p role="status">No tenés permiso para consultar procesos de negocio.</p>;
  if (props.displayMode === 'selected-only') {
    return (
      <SelectedItemsList
        items={selectedItems}
        label={label}
        subtitle={subtitle}
        minHeight={minHeight}
        maxHeight={maxHeight}
        isLoading={query.isLoading}
        emptyText="Sin procesos vinculados"
        emptyIcon={<Workflow className="w-6 h-6 text-placeholder-color opacity-50" />}
      />
    );
  }

  return (
    <ListDualSelector
      className="h-full flex-1"
      label={label}
      subtitle={subtitle}
      disabled={disabled}
      items={visibleItems}
      selectedItems={selectedItems}
      totalAvailable={items.length}
      onFetchAll={async term => (await fetchBusinessProcessOptions(term ?? ''))
        .map(item => toSelectorItem(item, selectedIdSet))}
      selectedIds={selectedIds}
      onSelectionChange={props.onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      searchPlaceholder="Buscar proceso de negocio..."
      search={search}
      onSearchChange={setSearch}
      emptyIcon={<Workflow className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction={canCreate ? 'businessProcess' : undefined}
      isLoading={query.isLoading}
      pagination={paginationMode === 'paginated' ? {
        page,
        pageSize,
        totalResults: items.length,
        onPageChange: setPage,
      } : undefined}
      hasNextPage={hasNextPage}
      fetchNextPage={paginationMode === 'infinite'
        ? () => setLoadedCount(current => Math.min(current + pageSize, items.length))
        : undefined}
    />
  );
}
