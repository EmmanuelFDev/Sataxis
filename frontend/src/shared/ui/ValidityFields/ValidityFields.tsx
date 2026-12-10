import { DatePicker } from '@/components/ui/DatePicker';

export type ValidityMode = 'Permanente' | 'Temporal';

type ValidityOption = {
  value: string;
  label: string;
};

interface ValidityFieldsProps {
  mode: string;
  onModeChange: (mode: string) => void;
  validFrom: string;
  onValidFromChange: (value: string) => void;
  validTo: string;
  onValidToChange: (value: string) => void;
  modeLabel?: string;
  options?: ValidityOption[];
  permanentValue?: string;
  disabled?: boolean;
}

const DEFAULT_OPTIONS: ValidityOption[] = [
  { value: 'Permanente', label: 'Permanente' },
  { value: 'Temporal', label: 'Temporal' },
];

export function validityModeFromDates(validFrom?: string | null, validTo?: string | null): ValidityMode {
  return validFrom || validTo ? 'Temporal' : 'Permanente';
}

export function ValidityFields({
  mode,
  onModeChange,
  validFrom,
  onValidFromChange,
  validTo,
  onValidToChange,
  modeLabel = 'Tipo de vigencia',
  options = DEFAULT_OPTIONS,
  permanentValue = 'Permanente',
  disabled = false,
}: ValidityFieldsProps) {
  const isPermanent = mode === permanentValue;

  function changeMode(nextMode: string) {
    onModeChange(nextMode);
  }

  return (
    <>
      <label className="field">
        <span>{modeLabel}</span>
        <select value={mode} onChange={(event) => changeMode(event.target.value)} disabled={disabled}>
          {options.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}
        </select>
      </label>
      <label className="field">
        <span>Vigente desde1</span>
        <DatePicker
          value={parseDate(validFrom)}
          onChange={(date) => onValidFromChange(formatDate(date))}
          placeholder="Sin fecha de inicio"
          formatPattern="dd/MM/yyyy"
          disabled={disabled || isPermanent}
        />
      </label>
      <label className="field">
        <span>Vigente hasta</span>
        <DatePicker
          value={parseDate(validTo)}
          onChange={(date) => onValidToChange(formatDate(date))}
          placeholder="Sin fecha de fin"
          formatPattern="dd/MM/yyyy"
          disabled={disabled || isPermanent}
        />
      </label>
    </>
  );
}

function parseDate(value: string): Date | undefined {
  if (!value) return undefined;
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) return undefined;
  return new Date(year, month - 1, day);
}

function formatDate(value: Date | undefined): string {
  if (!value) return '';
  const year = value.getFullYear();
  const month = String(value.getMonth() + 1).padStart(2, '0');
  const day = String(value.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}
