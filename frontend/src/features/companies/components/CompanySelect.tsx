import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { NO_COMPANY_LABEL } from '@/shared/constants/companyLabels';
import type { EntityId } from '@/shared/entityId';
import { useMemo } from 'react';
import { useCompanyOptionsQuery } from '../hooks/useCompanyOptionsQuery';

export interface CompanySelectProps {
  value?: EntityId | null;
  onChange: (companyId: EntityId | null) => void;
  disabled?: boolean;
  error?: string | boolean | null;
  className?: string;
  name?: string;
  size?: 'sm' | 'md' | 'full';
  allowEmpty?: boolean;
  emptyLabel?: string;
}

export function CompanySelect({
  value,
  onChange,
  disabled = false,
  error,
  className = '',
  name = 'companyId',
  size = 'full',
  allowEmpty = true,
  emptyLabel = NO_COMPANY_LABEL,
}: CompanySelectProps) {
  const { companies, isLoading, refetch, canRead } = useCompanyOptionsQuery();

  const options = useMemo(() => {
    const items = companies.map((c) => ({
      value: String(c.id),
      label: c.name,
    }));
    if (allowEmpty) {
      return [{ value: '', label: emptyLabel }, ...items];
    }
    return items;
  }, [companies, allowEmpty, emptyLabel]);

  return (
    <CustomSelect
      name={name}
      disabled={disabled || isLoading || !canRead}
      isLoading={isLoading}
      value={value !== null && value !== undefined ? String(value) : ''}
      size={size}
      error={error}
      className={className}
      options={options}
      onOpenChange={open => { if (open && canRead) void refetch({ cancelRefetch: false }); }}
      placeholder={allowEmpty ? emptyLabel : undefined}
      onChange={(e) => {
        const val = e.target.value;
        onChange(val ? val as EntityId : null);
      }}
    />
  );
}

export default CompanySelect;
