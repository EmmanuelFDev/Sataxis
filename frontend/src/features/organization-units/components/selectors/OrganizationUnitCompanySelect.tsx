import { CompanySelect } from '@/features/companies';
import type { EntityId } from '@/shared/entityId';

interface Props {
  value: EntityId | null;
  disabled?: boolean;
  error?: string;
  onChange: (value: EntityId | null) => void;
}

export function OrganizationUnitCompanySelect({ value, disabled, error, onChange }: Props) {
  return (
    <CompanySelect
      name="companyId"
      disabled={disabled}
      value={value}
      error={error}
      allowEmpty
      onChange={onChange}
    />
  );
}
