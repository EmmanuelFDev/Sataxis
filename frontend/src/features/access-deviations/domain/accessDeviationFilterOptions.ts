export const ACCESS_DEVIATION_CATEGORY_FILTER_OPTIONS = [
  { value: 'all', label: 'Todos los tipos' },
  { value: 'Access', label: 'Accesos' },
  { value: 'Account', label: 'Cuentas' },
  { value: 'Other', label: 'Otros' },
] as const;

export { CRITICALITY_FILTER_OPTIONS as ACCESS_DEVIATION_CRITICALITY_FILTER_OPTIONS } from '@/shared/ui/TableFilters';
