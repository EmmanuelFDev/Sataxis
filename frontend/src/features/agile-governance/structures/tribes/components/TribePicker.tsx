import { useMemo, useState } from 'react';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { AgileEntityReference } from '../../../shared/domain/agileCommon.types';
import { agileSelectLabel } from '../../../shared/domain/agileSelectPresentation';
import { listTribes } from '../api/tribesRepository';
import type { TribeSummary } from '../domain/tribe.types';

interface TribePickerProps {
  value: AgileEntityReference | null;
  onChange: (value: AgileEntityReference | null) => void;
  disabled?: boolean;
  error?: string;
  placeholder?: string;
}

function toOption(item: TribeSummary): MultiSelectOption<string> {
  return {
    value: String(item.id),
    label: agileSelectLabel(item),
    description: item.ownerName,
  };
}

export function TribePicker({
  value,
  onChange,
  disabled = false,
  error,
  placeholder = 'Seleccionar Tribe',
}: TribePickerProps) {
  const [search, setSearch] = useState('');
  const query = useSelectorAppendQuery<TribeSummary, MultiSelectOption<string>>({
    queryKeyPrefix: DOMAIN_QUERIES.agileTribes.keys.select,
    fetchPage: (page, pageSize, querySearch, signal) => listTribes({
      page,
      pageSize,
      search: querySearch,
    }, signal),
    mapToSelectorItem: toOption,
    pageSize: 20,
    search,
    enabled: !disabled,
    staleTime: DOMAIN_QUERIES.agileTribes.select.staleTime,
    gcTime: DOMAIN_QUERIES.agileTribes.select.gcTime,
  });
  const byId = useMemo(
    () => new Map(query.data.map(item => [String(item.id), item])),
    [query.data],
  );
  const selectedOptions = value
    ? [{ value: value.id, label: agileSelectLabel(value) }]
    : [];

  return (
    <MultiSelectCombobox<string>
      title="Tribe"
      value={value ? [value.id] : []}
      selectedOptions={selectedOptions}
      options={query.items}
      onChange={ids => {
        const selected = ids[0] ? byId.get(ids[0]) : undefined;
        onChange(selected ? {
          id: selected.id,
          code: selected.code,
          name: selected.name,
        } : null);
      }}
      placeholder={placeholder}
      searchPlaceholder="Buscar Tribe..."
      disabled={disabled}
      isLoading={query.isLoading}
      error={error ?? query.error}
      maxSelections={1}
      showSelectAll={false}
      remoteSearch
      search={search}
      onSearchChange={setSearch}
      pagingMode="infinite"
      onOpenChange={open => { if (open) void query.refetch(); }}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      emptyCreateAction="tribe"
    />
  );
}
