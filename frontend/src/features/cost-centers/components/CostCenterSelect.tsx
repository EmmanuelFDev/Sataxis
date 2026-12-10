import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { getCostCenter, listCostCenters } from '../api/costCentersRepository';
import type { CostCenter } from '../domain/costCenterTypes';
import {
  governedOperationItemQueryMeta,
  governedOperationPagedQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';

interface CostCenterSelectProps {
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  error?: string;
}

export function CostCenterSelect({ value, onChange, disabled = false, error }: CostCenterSelectProps) {
  const canRead = useResourcePermission('CostCenter.Read');
  const canCreate = useResourcePermission('CostCenter.Create');
  const [search, setSearch] = useState('');
  const [open, setOpen] = useState(false);
  const optionsQuery = useSelectorAppendQuery<CostCenter, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.costCenters.keys.select, 'person'],
    fetchPage: (page, pageSize, term, signal) => listCostCenters({
      page,
      pageSize,
      search: term,
      status: 'Active',
    }, signal),
    mapToSelectorItem: item => ({
      value: item.id,
      label: item.name,
      description: item.code,
      disabled: item.deletionPending || item.creationPending,
    }),
    pageSize: 20,
    search,
    enabled: canRead && !disabled && (open || Boolean(value)),
    staleTime: DOMAIN_QUERIES.costCenters.select.staleTime,
    gcTime: DOMAIN_QUERIES.costCenters.select.gcTime,
    meta: governedOperationPagedQueryMeta<CostCenter, SelectorPagedResult<CostCenter>>('CostCenter'),
  });
  const selectedQuery = useQuery({
    queryKey: value ? DOMAIN_QUERIES.costCenters.keys.item(value) : [...DOMAIN_QUERIES.costCenters.keys.select, 'empty'],
    queryFn: ({ signal }) => getCostCenter(value, signal),
    enabled: canRead && Boolean(value),
    staleTime: DOMAIN_QUERIES.costCenters.item.staleTime,
    meta: governedOperationItemQueryMeta<CostCenter>('CostCenter'),
  });
  const selectedOptions = useMemo<MultiSelectOption<string>[]>(() => {
    if (!value) return [];
    if (!canRead) return [{ value, label: 'Centro de costo seleccionado' }];
    const item = selectedQuery.data ?? optionsQuery.data.find(candidate => candidate.id === value);
    if (!item) return [{ value, label: value }];
    return [{ value, label: item.name, description: [item.code, item.status === 'Inactive' ? 'Inactivo' : null].filter(Boolean).join(' · '),
      tone: item.status === 'Inactive' ? 'warning' : 'default' }];
  }, [canRead, value, selectedQuery.data, optionsQuery.data]);

  return <MultiSelectCombobox<string>
    title="Centro de costo principal"
    value={value ? [value] : []}
    selectedOptions={selectedOptions}
    options={canRead ? optionsQuery.items : []}
    onChange={values => onChange(values[0] ?? '')}
    placeholder="Seleccionar centro de costo"
    searchPlaceholder="Buscar centro de costo..."
    maxSelections={1}
    showSelectAll={false}
    clearable
    disabled={disabled || !canRead}
    error={error ?? optionsQuery.error}
    isLoading={optionsQuery.isLoading}
    remoteSearch
    search={search}
    onSearchChange={setSearch}
    pagingMode="infinite"
    hasNextPage={optionsQuery.hasNextPage}
    isFetchingNextPage={optionsQuery.isFetchingNextPage}
    fetchNextPage={optionsQuery.fetchNextPage}
    onOpenChange={nextOpen => {
      setOpen(nextOpen);
      if (nextOpen && !disabled && canRead) void optionsQuery.refetch();
    }}
    emptyCreateAction={canRead && canCreate ? 'costCenter' : undefined}
  />;
}
