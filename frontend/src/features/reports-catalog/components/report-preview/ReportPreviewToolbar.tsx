import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { cn } from '@/lib/utils';
import type { ReportFilter } from '../../reportsCatalogTypes';
import { ReportTableFilters } from '../ReportTableFilters';
import type { ReactNode } from 'react';

export function ReportPreviewToolbar({
  reportCode,
  loading,
  filterDefinitions,
  filterValues,
  quickSearchFilter,
  quickSearchPlaceholder,
  statusFilter,
  showStatusFilterInFilterMenu = false,
  onFilterChange,
  onDateRangeChange,
  onRefresh,
  groupingControl,
}: {
  reportCode: string;
  loading: boolean;
  filterDefinitions: ReportFilter[];
  filterValues: Record<string, string>;
  quickSearchFilter?: string;
  quickSearchPlaceholder?: string;
  statusFilter?: string;
  showStatusFilterInFilterMenu?: boolean;
  onFilterChange: (name: string, value: string, displayLabel?: string) => void;
  onDateRangeChange: (from: string, to: string) => void;
  onRefresh?: () => void;
  groupingControl?: ReactNode;
}) {
  const statusDefinition = statusFilter
    ? filterDefinitions.find(definition => definition.name === statusFilter)
    : undefined;
  const statusOptions = statusDefinition?.options?.filter(option => option.value) ?? [];
  const excludedFilterNames = [
    showStatusFilterInFilterMenu ? undefined : statusDefinition?.name,
    quickSearchFilter,
  ]
    .filter((name): name is string => Boolean(name));

  return <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 px-0.5 sm:gap-3">
    <div className="flex min-w-0 flex-1 flex-wrap items-center gap-2">
      {statusDefinition && statusOptions.length > 0 && <PillGroup
        groups={{
          id: `report-${statusDefinition.name}`,
          options: [
            { label: 'Todos', value: 'all' },
            ...statusOptions.map(option => ({ label: option.label, value: option.value })),
          ],
          value: filterValues[statusDefinition.name] || 'all',
          onChange: value => onFilterChange(statusDefinition.name, value === 'all' ? '' : value),
          maxVisible: 3,
          overflowIconOnly: true,
        }}
        wrap={false}
      />}
      <ReportTableFilters
        reportCode={reportCode}
        definitions={filterDefinitions}
        values={filterValues}
        disabled={loading}
        excludedNames={excludedFilterNames}
        onChange={onFilterChange}
        onDateRangeChange={onDateRangeChange}
      />
    </div>
    <div className={cn(
      'ml-auto flex max-w-full shrink-0 items-center gap-1.5',
      (groupingControl || quickSearchFilter) && 'max-sm:w-full max-sm:justify-end',
    )}>
      {groupingControl}
      {quickSearchFilter && <SearchInput
        value={filterValues[quickSearchFilter] ?? ''}
        placeholder={quickSearchPlaceholder ?? 'Buscar...'}
        onSearchChange={value => onFilterChange(quickSearchFilter, value)}
      />}
      <RefreshButton onRefresh={onRefresh} loading={loading} disabled={!onRefresh} />
    </div>
  </div>;
}
