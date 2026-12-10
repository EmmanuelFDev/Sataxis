import { useCallback, useEffect, useState } from 'react';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { listTechnicalRolesCatalog } from './technicalAccessRepository';
import type { TechnicalAccessItem } from './technicalAccessTypes';
import { useTechnicalAccessSelectedItem } from './useTechnicalAccessSelectedItem';

export interface TechnicalRoleSelectProps {
  value?: string | null;
  onChange: (id: string, item?: TechnicalAccessItem) => void;
  onResolvedItem?: (item: TechnicalAccessItem) => void;
  disabled?: boolean;
  businessApplicationId?: string | null;
  connectorId?: string | null;
  technicalPlatformId?: string | null;
  connectorType?: string | null;
  minimumCriticality?: string | null;
  matchDeclaredRoleScope?: boolean;
  emptyLabel?: string;
  error?: string | boolean | Error | null;
}

export function TechnicalRoleSelect({
  value, onChange, onResolvedItem, disabled = false, businessApplicationId, connectorId,
  technicalPlatformId, connectorType, minimumCriticality, matchDeclaredRoleScope = false,
  emptyLabel = 'Sin rol técnico', error,
}: TechnicalRoleSelectProps) {
  const selectedId = value ? String(value) : '';
  const pageSize = 20;
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);

  const fetchPage = useCallback((page: number, size: number, query: string) => listTechnicalRolesCatalog({
    page,
    pageSize: size,
    search: query,
    businessApplicationId: businessApplicationId || null,
    connectorId: connectorId || null,
    technicalPlatformId,
    connectorType,
    minimumCriticality,
    matchDeclaredRoleScope,
  }), [businessApplicationId, connectorId, technicalPlatformId, connectorType, minimumCriticality, matchDeclaredRoleScope]);
  const mapOption = useCallback((item: TechnicalAccessItem): MultiSelectOption<string> => ({
    value: item.id,
    label: item.name,
    description: [item.code, item.applicationName].filter(Boolean).join(' · '),
  }), []);
  const listQuery = useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.technicalRoles.keys.select, 'infinite',
      businessApplicationId ?? '', connectorId ?? '', technicalPlatformId ?? '', connectorType ?? '',
      minimumCriticality ?? '', matchDeclaredRoleScope],
    fetchPage,
    mapToSelectorItem: mapOption,
    pageSize,
    search: debouncedSearch,
    staleTime: DOMAIN_QUERIES.technicalRoles.select.staleTime,
    gcTime: DOMAIN_QUERIES.technicalRoles.select.gcTime,
  });
  const selectedQuery = useTechnicalAccessSelectedItem('technicalroles', selectedId);
  const options = listQuery.items;
  const selected = selectedQuery.data;
  useEffect(() => {
    if (selected) onResolvedItem?.(selected);
  }, [onResolvedItem, selected]);
  const selectedOptions = selected
    ? [{ value: selected.id, label: selected.name, description: [selected.code, selected.applicationName].filter(Boolean).join(' · ') }]
    : selectedId ? [{ value: selectedId, label: selectedId }] : [];

  return <MultiSelectCombobox<string>
    title="Rol técnico" value={selectedId ? [selectedId] : []} selectedOptions={selectedOptions} options={options}
    onChange={ids => { const id = ids[0] ?? ''; onChange(id, listQuery.data.find(item => item.id === id)); }}
    placeholder={emptyLabel} searchPlaceholder="Buscar rol técnico..." disabled={disabled}
    isLoading={listQuery.isLoading || selectedQuery.isLoading} isDebouncing={search !== debouncedSearch}
    error={error || listQuery.error || selectedQuery.error} maxSelections={1} showSelectAll={false}
    remoteSearch search={search} onSearchChange={setSearch} pagingMode="infinite"
    onOpenChange={open => { if (open) void listQuery.refetch(); }}
    totalItems={listQuery.total} hasNextPage={listQuery.hasNextPage}
    isFetchingNextPage={listQuery.isFetchingNextPage} fetchNextPage={listQuery.fetchNextPage}
    emptyCreateAction="technicalRole"
  />;
}
