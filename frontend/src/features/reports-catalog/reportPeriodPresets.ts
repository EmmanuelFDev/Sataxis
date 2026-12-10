import type { DateRangeTableFilterPreset } from '@/shared/ui/TableFilters/tableFilterTypes';

function localDate(value: Date): string {
  const year = value.getFullYear();
  const month = String(value.getMonth() + 1).padStart(2, '0');
  const day = String(value.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

function shifted(value: Date, days: number): Date {
  const result = new Date(value.getFullYear(), value.getMonth(), value.getDate());
  result.setDate(result.getDate() + days);
  return result;
}

export function reportPeriodPresets(now = new Date()): DateRangeTableFilterPreset[] {
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const yesterday = shifted(today, -1);
  const startOfWeek = shifted(today, -((today.getDay() + 6) % 7));
  const startOfMonth = new Date(today.getFullYear(), today.getMonth(), 1);
  const startOfPreviousMonth = new Date(today.getFullYear(), today.getMonth() - 1, 1);
  const endOfPreviousMonth = new Date(today.getFullYear(), today.getMonth(), 0);
  const range = (id: string, label: string, from: Date, to = today): DateRangeTableFilterPreset => ({
    id, label, value: { from: localDate(from), to: localDate(to) },
  });

  return [
    range('today', 'Hoy', today),
    range('yesterday', 'Ayer', yesterday, yesterday),
    range('last-7-days', 'Últimos 7 días', shifted(today, -6)),
    range('last-30-days', 'Últimos 30 días', shifted(today, -29)),
    range('this-week', 'Esta semana', startOfWeek),
    range('this-month', 'Este mes', startOfMonth),
    range('previous-month', 'Mes anterior', startOfPreviousMonth, endOfPreviousMonth),
    { id: 'all', label: 'Todo el período', value: { from: '', to: '' } },
  ];
}
