import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import { InstantPicker } from '@/components/ui/InstantPicker';
import type { AgileValidityFormValues } from '../domain/agileCommon.types';

export interface AgileValidityFormFieldsProps {
  value: AgileValidityFormValues;
  onChange: (value: AgileValidityFormValues) => void;
  disabled?: boolean;
  error?: string;
}

export function AgileValidityFormFields({
  value,
  onChange,
  disabled = false,
  error,
}: AgileValidityFormFieldsProps) {
  const isPermanent = value.mode === 'Permanente';

  function changeMode(mode: AgileValidityFormValues['mode']) {
    onChange({ ...value, mode });
  }

  return (
    <FormLayout.Grid cols={2}>
      <FormLayout.Item label="Tipo de vigencia" className="col-start-1">
        <CustomSelect
          name="validityMode"
          value={value.mode}
          disabled={disabled}
          size="full"
          options={[
            { value: 'Permanente', label: 'Permanente' },
            { value: 'Temporal', label: 'Temporal' },
          ]}
          onChange={event => changeMode(event.target.value as AgileValidityFormValues['mode'])}
        />
      </FormLayout.Item>
      <FormLayout.Item className="col-start-1">
        <InstantPicker
          value={value.validFrom}
          disabled={disabled}
          error={error}
          required={!isPermanent}
          dateLabel={!isPermanent ? 'Fecha desde' : undefined}
          onChange={validFrom => onChange({ ...value, validFrom })}
        />
      </FormLayout.Item>
      {!isPermanent && (
        <FormLayout.Item className="col-start-1" required>
          <InstantPicker
            value={value.validTo}
            disabled={disabled}
            error={error}
            required
            dateLabel="Fecha hasta"
            onChange={validTo => onChange({ ...value, validTo })}
          />
        </FormLayout.Item>
      )}
      {error && (
        <p className="col-start-1 text-xs font-medium text-red-500" role="alert">
          {error}
        </p>
      )}
    </FormLayout.Grid>
  );
}
