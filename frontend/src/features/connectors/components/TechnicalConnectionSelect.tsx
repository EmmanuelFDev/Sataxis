import { useMemo, useState } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { listTechnicalCatalogTable, type TechnicalCatalogTableItem } from '../api/technicalCatalogTableRepository';

export type TechnicalConnectionOption = Pick<TechnicalCatalogTableItem,
  'id' | 'name' | 'code' | 'type' | 'technicalPlatformId' | 'governedOperations' | 'pendingOperations'>;

export function TechnicalConnectionSelect({ value, selectedOption, selectedLabel, onChange, disabled = false, error }: {
  value: string;
  selectedOption?: TechnicalConnectionOption | null;
  selectedLabel?: string;
  onChange: (id: string, option?: TechnicalConnectionOption) => void;
  disabled?: boolean;
  error?: string;
}) {
  const [search, setSearch] = useState('');
  const [cached, setCached] = useState<TechnicalConnectionOption | null>(null);
  const query = useSelectorAppendQuery<TechnicalCatalogTableItem, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.technicalConnections.keys.select, 'paged-operational-select'],
    fetchPage: (page, pageSize, term, signal) => listTechnicalCatalogTable('technicalconnections',
      { page, pageSize, search: term, status: 'All', sortBy: 'name', sortDir: 'asc' }, signal),
    mapToSelectorItem: item => ({ value: item.id, label: `${item.name} (${item.code})`,
      description: item.technicalPlatformName, disabled: hasActiveGovernedEntityWork(item) }),
    pageSize: 20, search, enabled: !disabled,
    staleTime: DOMAIN_QUERIES.technicalConnections.select.staleTime,
    gcTime: DOMAIN_QUERIES.technicalConnections.select.gcTime,
  });
  const current = [selectedOption, cached, ...query.data].find(item => item?.id === value);
  const selectedOptions = useMemo(() => value ? [{ value,
    label: current ? `${current.name} (${current.code})` : selectedLabel || 'Conexión Técnica seleccionada' }] : [], [value, current, selectedLabel]);
  return <MultiSelectCombobox<string> title="Conexión Técnica"
    value={value ? [value] : []} selectedOptions={selectedOptions} options={query.items}
    maxSelections={1} showSelectAll={false} placeholder="Seleccionar Conexión Técnica"
    searchPlaceholder="Buscar Conexión Técnica..." disabled={disabled} error={error ?? query.error}
    remoteSearch search={search} onSearchChange={setSearch} isLoading={query.isLoading}
    pagingMode="infinite" hasNextPage={query.hasNextPage} isFetchingNextPage={query.isFetchingNextPage}
    fetchNextPage={query.fetchNextPage} onOpenChange={open => { if (open) void query.refetch(); }}
    emptyCreateAction="technicalConnection"
    onChange={values => {
      const id = values[0] ?? '';
      const chosen = query.data.find(item => item.id === id) ?? (current?.id === id ? current : undefined);
      setCached(chosen ?? null); onChange(id, chosen);
    }} />;
}
