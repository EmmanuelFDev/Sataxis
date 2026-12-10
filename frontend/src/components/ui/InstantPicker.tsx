import { useEffect, useState } from 'react';
import { format } from 'date-fns';
import { DateTimePicker } from './DatePicker';
import { CustomSelect } from './selects/CustomSelect';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import { exactOffsetLabel, exactSystemCandidates, exactSystemLocal, isExactInstant } from '@/services/exactSystemTime';

interface InstantPickerProps {
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  required?: boolean;
  error?: string | boolean;
  dateLabel?: string;
  label?: string;
  timeLabel?: string;
}

/** Edición en la zona del sistema; conserva los borradores ambiguos hasta resolver su desplazamiento. */
export function InstantPicker({
  value,
  onChange,
  disabled,
  required,
  error,
  dateLabel,
  label,
  timeLabel,
}: InstantPickerProps) {
  const { data: zone, isError } = useSystemTimeZone();
  const [local, setLocal] = useState('');
  useEffect(() => {
    if (!value) setLocal('');
    else if (zone && isExactInstant(value)) setLocal(exactSystemLocal(value, zone.ianaId));
    else if (!isExactInstant(value)) setLocal(value);
  }, [value, zone?.ianaId]);
  const [date, time = ''] = local.split('T');
  const candidates = zone ? exactSystemCandidates(local, zone.ianaId) : [];
  function update(next: string) {
    setLocal(next);
    const resolved = zone ? exactSystemCandidates(next, zone.ianaId) : [];
    onChange(resolved.length === 1 ? resolved[0] : next);
  }
  const issue = !zone ? (isError ? 'No se pudo cargar la zona horaria del sistema.' : 'Cargando zona horaria…')
    : local && candidates.length === 0 ? 'Esta fecha y hora no existe en la zona horaria seleccionada.'
      : candidates.length > 1 && !candidates.includes(value) ? 'Esta hora se repite. Seleccione el desplazamiento UTC.' : '';
  return <div className="flex flex-col gap-2">
    <DateTimePicker date={date ? new Date(`${date}T00:00:00`) : undefined} time={time} timeStep={1}
      onDateChange={next => update(next ? `${format(next, 'yyyy-MM-dd')}T${time || '00:00:00'}` : '')}
      onTimeChange={next => update(`${date ?? ''}T${next}`)} clearable={!required}
      required={required} disabled={disabled || !zone} error={error || Boolean(issue && zone)}
      dateLabel={dateLabel} label={label} timeLabel={timeLabel} />
    {zone && candidates.length > 1 &&
      <CustomSelect name="utcOffset" size="full" value={candidates.includes(value) ? value : ''}
        disabled={disabled} options={[{ value: '', label: 'Seleccionar desplazamiento UTC' },
        ...candidates.map(x => ({ value: x, label: exactOffsetLabel(x, zone.ianaId) }))]}
        onChange={event => onChange(event.target.value)} />}
    {issue && <p className="text-xs text-destructive" role="alert">{issue}</p>}
  </div>;
}
