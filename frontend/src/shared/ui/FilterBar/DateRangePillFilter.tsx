import { useState, useMemo } from 'react';
import { PillGroup, type PillFilterOption, type PillGroupVariant } from './PillGroup';
import { DatePicker } from '@/components/ui/DatePicker';
import { ModalDialog } from '@/shared/ui/Modal/ModalDialog';
import Button from '@/components/ui/AxisButton/Button';
import { Subtitle, Title } from '@/shared/ui/Typography';
import { Calendar as CalendarIcon, X } from 'lucide-react';
import type { DateRange } from 'react-day-picker';

export type DateRangeMode = 'today' | '7d' | '30d' | 'custom';

export interface DateRangePillFilterProps {
  mode: DateRangeMode;
  from: string;
  to: string;
  onModeChange?: (mode: DateRangeMode) => void;
  onFromChange?: (value: string) => void;
  onToChange?: (value: string) => void;
  onChange?: (range: { mode: DateRangeMode; from: string; to: string }) => void;
  getPresetRange?: (mode: DateRangeMode) => { from: string; to: string };
  className?: string;
  variant?: PillGroupVariant;
  modalTitle?: string;
  modalSubtitle?: string;
  maxVisible?: number;
  overflowIconOnly?: boolean;
}

function parseLocalDate(dateStr: string): Date {
  if (!dateStr) return new Date();
  const [year, month, day] = dateStr.split('-').map(Number);
  return new Date(year, (month || 1) - 1, day || 1);
}

function formatLocalDate(d: Date): string {
  const year = d.getFullYear();
  const month = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

function formatDisplayDate(dateStr: string): string {
  if (!dateStr) return '';
  const parts = dateStr.split('-');
  if (parts.length < 3) return dateStr;
  return `${parts[2]}/${parts[1]}`;
}

function defaultComputePreset(mode: DateRangeMode): { from: string; to: string } {
  const now = new Date();
  const to = formatLocalDate(now);
  if (mode === 'today') {
    return { from: to, to };
  }
  if (mode === '7d') {
    const fromDate = new Date(now);
    fromDate.setDate(now.getDate() - 6);
    return { from: formatLocalDate(fromDate), to };
  }
  if (mode === '30d') {
    const fromDate = new Date(now);
    fromDate.setDate(now.getDate() - 29);
    return { from: formatLocalDate(fromDate), to };
  }
  return { from: to, to };
}

/**
 * DateRangePillFilter: Selector canónico de rango de fechas mediante grupo de píldoras y modal con DatePicker.
 * Utilizado de manera homogénea en Dashboard, Campañas ejecutadas y grillas con filtrado temporal.
 */
export function DateRangePillFilter({
  mode,
  from,
  to,
  onModeChange,
  onFromChange,
  onToChange,
  onChange,
  getPresetRange,
  className,
  variant = 'default',
  modalTitle = 'Rango de fechas',
  modalSubtitle = 'Selecciona el período de análisis',
  maxVisible = 1,
  overflowIconOnly = false,
}: DateRangePillFilterProps) {
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [tempRange, setTempRange] = useState<DateRange | undefined>(undefined);

  const handleOpenModal = () => {
    setTempRange({
      from: from ? parseLocalDate(from) : new Date(),
      to: to ? parseLocalDate(to) : from ? parseLocalDate(from) : new Date(),
    });
    setIsModalOpen(true);
  };

  const handleApplyCustomRange = () => {
    if (!tempRange?.from) return;
    const fromStr = formatLocalDate(tempRange.from);
    const toStr = tempRange.to ? formatLocalDate(tempRange.to) : fromStr;

    onFromChange?.(fromStr);
    onToChange?.(toStr);
    onModeChange?.('custom');
    onChange?.({ mode: 'custom', from: fromStr, to: toStr });
    setIsModalOpen(false);
  };

  const customRangeDescription =
    mode === 'custom' && from && to
      ? from === to
        ? formatDisplayDate(from)
        : `${formatDisplayDate(from)} – ${formatDisplayDate(to)}`
      : 'Elegir fechas en calendario';

  const rangeOptions: readonly PillFilterOption[] = useMemo(
    () => [
      { label: 'Hoy', value: 'today' },
      { label: '7 días', value: '7d' },
      { label: '30 días', value: '30d' },
      {
        label: 'Rango',
        value: 'custom',
        icon: <CalendarIcon className="w-3.5 h-3.5" />,
        iconOnly: true,
        description: customRangeDescription,
        onClick: handleOpenModal,
      },
    ],
    [customRangeDescription, from, to]
  );

  const handleSelectMode = (val: string) => {
    const nextMode = val as DateRangeMode;
    if (nextMode === 'custom') {
      handleOpenModal();
      return;
    }

    onModeChange?.(nextMode);
    const preset = getPresetRange ? getPresetRange(nextMode) : defaultComputePreset(nextMode);
    onFromChange?.(preset.from);
    onToChange?.(preset.to);
    onChange?.({ mode: nextMode, from: preset.from, to: preset.to });
  };

  return (
    <>
      <div
        className={`flex items-center flex-nowrap shrink-0 ${className ?? ''}`}
        role="group"
        aria-label="Período de fechas"
      >
        <PillGroup
          variant={variant}
          className="!w-auto shrink-0"
          maxVisible={maxVisible}
          overflowIconOnly={overflowIconOnly}
          wrap={false}
          gap="gap-1"
          groups={{
            id: 'date-range-filter',
            options: rangeOptions,
            value: mode,
            overflowIconOnly: overflowIconOnly,
            onChange: handleSelectMode,
          }}
        />
      </div>

      {/* Modal con componente DatePicker para selección de rango */}
      <ModalDialog open={isModalOpen} onClose={() => setIsModalOpen(false)}>
        <div className="w-[380px] sm:w-[420px] max-w-[94vw] bg-[var(--background-color)] rounded-2xl border border-soft shadow-2xl p-5 flex flex-col gap-4 select-none outline-none animate-in fade-in zoom-in-95 duration-150">
          {/* Header del Modal */}
          <div className="flex items-center justify-between pb-3 border-b border-soft">
            <div className="flex flex-col min-w-0">
              <div className="flex items-center gap-2">
                <CalendarIcon className="w-4 h-4 text-primary-color shrink-0" />
                <Title size="base">{modalTitle}</Title>
              </div>
              <Subtitle size="xs" className="mt-0.5">
                {modalSubtitle}
              </Subtitle>
            </div>
            <Button variant="ghost" size="sm"
              type="button"
              onClick={() => setIsModalOpen(false)}
              className="p-1.5 rounded-lg text-secondary-color hover:text-primary-color hover:bg-zinc-100 dark:hover:bg-zinc-800 transition-colors cursor-pointer"
              aria-label="Cerrar"
            >
              <X className="w-4 h-4" />
            </Button>
          </div>

          {/* Componente DatePicker en modo range e inline */}
          <div className="flex justify-center">
            <DatePicker
              mode="range"
              inline={true}
              value={tempRange}
              onChange={setTempRange}
              className="w-full border-0 p-0 shadow-none"
            />
          </div>

          {/* Acciones de confirmación */}
          <div className="flex items-center justify-end gap-2 pt-3 border-t border-soft">
            <Button variant="ghost" size="sm"
              type="button"
              onClick={() => setIsModalOpen(false)}
              className="px-3.5 py-1.5 rounded-lg text-xs font-medium text-secondary-color hover:text-primary-color hover:bg-zinc-100 dark:hover:bg-zinc-800 transition-colors cursor-pointer"
            >
              Cancelar
            </Button>
            <Button variant="primary" size="sm"
              type="button"
              disabled={!tempRange?.from}
              onClick={handleApplyCustomRange}
              className="px-4 py-1.5 text-xs"
            >
              Aplicar período
            </Button>
          </div>
        </div>
      </ModalDialog>
    </>
  );
}

export default DateRangePillFilter;
