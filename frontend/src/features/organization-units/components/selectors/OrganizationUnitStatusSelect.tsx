import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { organizationUnitStatusSchema } from '../../api/organizationUnitSchemas';
import type { OrganizationUnitStatus } from '../../domain/organizationUnitTypes';

interface Props {
  value: OrganizationUnitStatus;
  disabled?: boolean;
  error?: string;
  onChange: (value: OrganizationUnitStatus) => void;
}

export function OrganizationUnitStatusSelect({ value, disabled, error, onChange }: Props) {
  return (
    <CustomSelect
      name="status"
      disabled={disabled}
      value={value}
      size="full"
      error={error}
      options={[
        { value: 'Active', label: 'Activo' },
        { value: 'Inactive', label: 'Inactivo' },
      ]}
      onChange={(event) => onChange(organizationUnitStatusSchema.parse(event.target.value))}
    />
  );
}
