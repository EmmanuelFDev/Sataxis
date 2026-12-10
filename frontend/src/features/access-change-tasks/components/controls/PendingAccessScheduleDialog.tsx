import React, { useMemo } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { DateTimePicker } from '@/components/ui/DatePicker';
import { CalendarClock } from 'lucide-react';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export interface PendingAccessScheduleDialogProps {
  isOpen: boolean;
  title: string;
  subtitle?: string;
  helperText?: string;
  businessTimeZone?: string;
  value: string;
  reason: string;
  reasonMode?: OperationReasonMode;
  onReasonChange: (value: string) => void;
  isProcessing?: boolean;
  onChange: (value: string) => void;
  onCancel: () => void;
  onSubmit: () => void | Promise<void>;
}

function parseDateTime(val?: string): { date?: Date; time: string } {
  if (!val || !val.trim()) {
    return { date: undefined, time: '09:00' };
  }
  const d = new Date(val);
  if (isNaN(d.getTime())) {
    return { date: undefined, time: '09:00' };
  }
  const hours = String(d.getHours()).padStart(2, '0');
  const minutes = String(d.getMinutes()).padStart(2, '0');
  return { date: d, time: `${hours}:${minutes}` };
}

function formatDateTime(date?: Date, timeStr: string = '09:00'): string {
  if (!date) return '';
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  const [hours = '09', minutes = '00'] = timeStr.split(':');
  return `${year}-${month}-${day}T${hours.padStart(2, '0')}:${minutes.padStart(2, '0')}:00`;
}

export const PendingAccessScheduleDialog: React.FC<PendingAccessScheduleDialogProps> = ({
  isOpen,
  title,
  subtitle,
  helperText = 'La operación permanecerá en estado Programada hasta alcanzar la fecha y hora seleccionada, momento en el que se despachará automáticamente al Worker.',
  businessTimeZone = 'UTC',
  value,
  reason,
  reasonMode,
  onReasonChange,
  isProcessing = false,
  onChange,
  onCancel,
  onSubmit,
}) => {
  const { date, time } = useMemo(() => parseDateTime(value), [value]);
  if (!isOpen) return null;

  const handleDateChange = (newDate: Date | undefined) => {
    onChange(formatDateTime(newDate, time));
  };

  const handleTimeChange = (newTime: string) => {
    onChange(formatDateTime(date, newTime));
  };

  const canSubmit = Boolean(date && reasonMode && (reasonMode !== 'Required' || reason.trim()) && reason.length <= 4000);

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4 animate-in fade-in duration-150"
      onClick={onCancel}
    >
      <div
        className="w-full max-w-lg rounded-xl border border-soft bg-background p-6 shadow-2xl flex flex-col gap-4 animate-in zoom-in-95 duration-150"
        onClick={(e) => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
      >
        <div className="space-y-1">
          <div className="flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wider text-secondary-color">
            <CalendarClock className="size-3.5 text-secondary-color" />
            <span>Programar ejecución</span>
          </div>
          <h3 className="text-base font-bold text-primary-color">{title || 'Programar ejecución'}</h3>
          {subtitle && (
            <p className="text-xs text-secondary-color break-words">{subtitle}</p>
          )}
        </div>

        {helperText && (
          <div className="rounded-lg border border-soft bg-background-muted/40 p-3 text-xs text-secondary-color leading-relaxed">
            {helperText}
          </div>
        )}

        <div className="space-y-2">
          <div className="flex items-center justify-between text-xs text-secondary-color">
            <span className="font-medium text-primary-color">Fecha y hora diferida</span>
            <span className="text-[11px] text-secondary-color/80">Zona: {businessTimeZone}</span>
          </div>

          <DateTimePicker
            date={date}
            onDateChange={handleDateChange}
            time={time}
            onTimeChange={handleTimeChange}
            datePlaceholder="Seleccionar fecha"
            fromDate={new Date()}
            disabled={isProcessing}
            required
          />
        </div>
        {reasonMode ? <OperationReasonField id="schedule-dispatch-reason" mode={reasonMode} requiredByApproval={false}
          value={reason} onChange={onReasonChange} disabled={isProcessing} />
          : <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo.</p>}

        <div className="flex items-center justify-end gap-2 pt-2">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={onCancel}
            disabled={isProcessing}
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={() => void onSubmit()}
            disabled={isProcessing || !canSubmit}
            loading={isProcessing}
          >
            Programar
          </Button>
        </div>
      </div>
    </div>
  );
};

export default PendingAccessScheduleDialog;
