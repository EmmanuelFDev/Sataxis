import {
  DateRangePillFilter,
  type DateRangeMode,
  type DateRangePillFilterProps,
} from '@/shared/ui/FilterBar/DateRangePillFilter';

export type DashboardRangeMode = DateRangeMode;

export type DashboardRangeFilterProps = Pick<
  DateRangePillFilterProps,
  'mode' | 'from' | 'to'
> & {
  onModeChange: (mode: DashboardRangeMode) => void;
  onFromChange: (value: string) => void;
  onToChange: (value: string) => void;
};

/**
 * DashboardRangeFilter: Adaptador retrocompatible para el tablero que delega en DateRangePillFilter.
 */
export function DashboardRangeFilter({
  mode,
  from,
  to,
  onModeChange,
  onFromChange,
  onToChange,
}: DashboardRangeFilterProps) {
  return (
    <DateRangePillFilter
      variant="segmented"
      maxVisible={3}
      mode={mode}
      from={from}
      to={to}
      onModeChange={onModeChange}
      onFromChange={onFromChange}
      onToChange={onToChange}
      modalTitle="Rango de fechas"
      modalSubtitle="Selecciona el período de análisis para el tablero"
    />
  );
}

export default DashboardRangeFilter;
