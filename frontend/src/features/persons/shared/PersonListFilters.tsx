import { usePositionInfiniteQuery } from '@/features/positions/hooks/usePositionInfiniteQuery';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { TableFilters, type TableFilterDefinition, type TableFilterOption } from '@/shared/ui/TableFilters';
import { BriefcaseBusiness } from 'lucide-react';
import { useMemo, useState } from 'react';
import type { PersonStatusFilter } from '../api/personContracts';
import { PERSON_STATUS_OPTIONS } from '../form/domain/personPresentation';

export interface PersonListFiltersProps {
  statusFilter: PersonStatusFilter;
  onStatusFilterChange: (status: PersonStatusFilter) => void;
  primaryPositionId: string;
  onPrimaryPositionChange: (positionId: string) => void;
}

export function PersonListFilters({
  statusFilter,
  onStatusFilterChange,
  primaryPositionId,
  onPrimaryPositionChange,
}: PersonListFiltersProps) {
  const [positionSearch, setPositionSearch] = useState('');
  const debouncedPositionSearch = useDebouncedValue(positionSearch, 300);
  const [positionOptionsOpen, setPositionOptionsOpen] = useState(false);
  const [selectedPositionOption, setSelectedPositionOption] = useState<TableFilterOption | null>(null);
  const positionsQuery = usePositionInfiniteQuery({
    search: debouncedPositionSearch,
    pageSize: 20,
    enabled: positionOptionsOpen || Boolean(primaryPositionId),
  });

  const positionOptions = useMemo<TableFilterOption[]>(() => {
    const options = positionsQuery.items.map(position => ({
      value: String(position.value),
      label: position.label,
    }));
    const currentOption = options.find(option => option.value === primaryPositionId);
    const preservedSelectedOption = currentOption
      ?? (selectedPositionOption?.value === primaryPositionId ? selectedPositionOption : null);

    if (
      preservedSelectedOption
      && !options.some(option => option.value === preservedSelectedOption.value)
    ) {
      return [preservedSelectedOption, ...options];
    }

    return options;
  }, [positionsQuery.items, primaryPositionId, selectedPositionOption]);

  const tableFilters = useMemo<TableFilterDefinition[]>(() => [{
    kind: 'single-select',
    id: 'primary-position',
    label: 'Posición laboral',
    icon: <BriefcaseBusiness />,
    value: primaryPositionId,
    emptyValue: '',
    options: positionOptions,
    buscador: true,
    searchValue: positionSearch,
    onSearchChange: setPositionSearch,
    onOpenChange: setPositionOptionsOpen,
    searchPlaceholder: 'Buscar posición laboral...',
    isLoading: positionsQuery.isLoading,
    hasNextPage: positionsQuery.hasNextPage,
    isFetchingNextPage: positionsQuery.isFetchingNextPage,
    fetchNextPage: positionsQuery.fetchNextPage,
    onValueChange: (positionId) => {
      const selected = positionOptions.find(option => option.value === positionId) ?? null;
      setSelectedPositionOption(selected);
      onPrimaryPositionChange(positionId);
    },
  }], [
    onPrimaryPositionChange,
    positionOptions,
    positionSearch,
    positionsQuery.fetchNextPage,
    positionsQuery.hasNextPage,
    positionsQuery.isFetchingNextPage,
    positionsQuery.isLoading,
    primaryPositionId,
  ]);

  return (
    <div className="flex flex-row min-w-0 flex-wrap items-center gap-2">
      <div>
        <PillGroup
          groups={{
            id: 'status',
            options: [
              { label: 'Todos', value: 'all' },
              ...PERSON_STATUS_OPTIONS,
            ],
            value: statusFilter,
            onChange: (value) => onStatusFilterChange(value as PersonStatusFilter),
          }}
          maxVisible={3}
          wrap={false}
        />
      </div>
      <TableFilters filters={tableFilters} />
    </div>
  );
}
