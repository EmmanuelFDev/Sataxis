import { useMemo, useState } from 'react';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { AgileEntityReference } from '../domain/agileCommon.types';
import type { AgileStructureKind } from '../domain/agileStructureKind';
import { agileSelectLabel } from '../domain/agileSelectPresentation';
import {
  listAgileStructureOptions,
  type AgileStructureOption,
} from '../api/agileStructureOptionsRepository';

export interface AgileStructurePickerProps<K extends AgileStructureKind> {
  kind: K;
  value: AgileEntityReference | null;
  onChange: (value: AgileEntityReference | null) => void;
  disabled?: boolean;
  error?: string;
  placeholder?: string;
}

function option(item: AgileStructureOption): MultiSelectOption<string> {
  return {
    value: item.id,
    label: agileSelectLabel(item),
    description: item.status === 'Inactivo' ? ['Inactiva', item.ownerName].filter(Boolean).join(' · ') : item.ownerName,
  };
}

export function AgileStructurePicker<K extends AgileStructureKind>({
  kind,
  value,
  onChange,
  disabled = false,
  error,
  placeholder,
}: AgileStructurePickerProps<K>) {
  const [search, setSearch] = useState('');
  const query = useSelectorAppendQuery<AgileStructureOption, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.agileStructures.keys.select, kind],
    fetchPage: (page, pageSize, querySearch, signal) => listAgileStructureOptions(kind, {
      page,
      pageSize,
      search: querySearch,
    }, signal),
    mapToSelectorItem: option,
    pageSize: 20,
    search,
    enabled: !disabled,
    staleTime: DOMAIN_QUERIES.agileStructures.select.staleTime,
    gcTime: DOMAIN_QUERIES.agileStructures.select.gcTime,
  });
  const byId = useMemo(
    () => new Map(query.data.map(item => [item.id, item])),
    [query.data],
  );
  const selectedOptions = value
    ? [{ value: value.id, label: agileSelectLabel(value) }]
    : [];

  return (
    <MultiSelectCombobox<string>
      title={kind}
      value={value ? [value.id] : []}
      selectedOptions={selectedOptions}
      options={query.items}
      onChange={ids => {
        const selected = ids[0] ? byId.get(ids[0]) : undefined;
        onChange(selected ? { id: selected.id, code: selected.code, name: selected.name } : null);
      }}
      placeholder={placeholder ?? `Seleccionar ${kind}`}
      searchPlaceholder={`Buscar ${kind}...`}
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
      emptyCreateAction={
        kind === 'Tribe' ? 'tribe'
          : kind === 'Squad' ? 'squad'
            : kind === 'Chapter' ? 'chapter'
              : 'guild'
      }
    />
  );
}
