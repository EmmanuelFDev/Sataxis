import PillGroup, { type PillFilterOption } from '@/shared/ui/FilterBar/PillGroup';
import type { AgileStatusFilter as AgileStatusFilterValue } from '../domain/agileCommon.types';

const STATUS_OPTIONS: readonly PillFilterOption[] = [
  { label: 'Todos', value: 'all' },
  { label: 'Activos', value: 'Activo' },
  { label: 'Inactivos', value: 'Inactivo' },
];

export function AgileStatusFilter({
  value,
  onChange,
}: {
  value: AgileStatusFilterValue;
  onChange: (value: AgileStatusFilterValue) => void;
}) {
  return (
    <PillGroup
      groups={{
        id: 'status',
        options: STATUS_OPTIONS,
        value,
        onChange: nextValue => onChange(nextValue as AgileStatusFilterValue),
      }}
    />
  );
}
