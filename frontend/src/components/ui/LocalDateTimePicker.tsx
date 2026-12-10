import { useEffect, useState } from 'react';
import { format } from 'date-fns';
import { DateTimePicker, type DateTimePickerProps } from './DatePicker';

interface LocalDateTimePickerProps extends Pick<DateTimePickerProps,
  'disabled' | 'clearable' | 'error' | 'required' | 'className' | 'fromDate' | 'toDate' | 'timeStep'> {
  value: string;
  onChange: (value: string) => void;
}

/** Fecha y hora local, sin convertir la zona; conserva la edición incompleta en el control. */
export function LocalDateTimePicker({ value, onChange, ...props }: LocalDateTimePickerProps) {
  const [local, setLocal] = useState(value);
  useEffect(() => setLocal(value), [value]);
  const [date, time = ''] = local.split('T');

  function update(next: string) {
    setLocal(next);
    onChange(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2})?$/.test(next) ? next : '');
  }

  return <DateTimePicker {...props}
    date={date ? new Date(`${date}T00:00:00`) : undefined} time={time}
    onDateChange={next => update(next ? `${format(next, 'yyyy-MM-dd')}T${time}` : '')}
    onTimeChange={next => update(`${date}T${next}`)} />;
}
