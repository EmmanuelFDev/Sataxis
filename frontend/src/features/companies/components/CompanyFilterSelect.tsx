import { useMemo } from 'react';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import type { EntityId } from '@/shared/entityId';
import { useCompanyOptionsQuery } from '../hooks/useCompanyOptionsQuery';

export type CompanyFilterValue = 'all' | 'global' | EntityId;

export interface CompanyFilterSelectProps {
  value: CompanyFilterValue;
  onChange: (value: CompanyFilterValue) => void;
  disabled?: boolean;
  className?: string;
  name?: string;
}

export function CompanyFilterSelect({
  value,
  onChange,
  disabled = false,
  className = '',
  name = 'company-filter',
}: CompanyFilterSelectProps) {
  const { companies, isLoading, error } = useCompanyOptionsQuery();

  const options = useMemo(() => [
    { value: 'all', label: 'Todas las empresas' },
    { value: 'global', label: 'Sin empresa específica' },
    ...companies.map((company) => ({
      value: String(company.id),
      label: company.name,
    })),
  ], [companies]);

  const errorMessage = error ? 'No se pudieron cargar las empresas.' : undefined;

  return (
    <div className={className} title={errorMessage}>
      <CustomSelect
        name={name}
        value={value}
        size="full"
        options={options}
        isLoading={isLoading}
        disabled={disabled || Boolean(error)}
        error={errorMessage}
        onChange={(event) => onChange(event.target.value as CompanyFilterValue)}
      />
    </div>
  );
}

export default CompanyFilterSelect;
