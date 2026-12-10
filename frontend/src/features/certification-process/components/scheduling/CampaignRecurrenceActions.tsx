import { useEffect, useRef, useState } from 'react';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import Button from '@/components/ui/AxisButton/Button';
import { Input } from '@/components/ui/input';
import { LocalDateTimePicker } from '@/components/ui/LocalDateTimePicker';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import {
  useSystemTimeZone,
  utcToSystemDateTimeInput,
  systemTimeZoneLabel,
} from '@/services/systemTimeZone';
import type {
  CampaignRow,
  RecurrenceDayMode,
  RecurrenceFrequency,
  RecurrenceWeekDay,
  RecurrenceWeekOrdinal,
} from '../../certificationProcessModel';
import type { ReprogramRecurrenceRequest } from '../../services/certificationScheduleApi';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export interface ReprogramRecurrenceDialogProps {
  open: boolean;
  campaign: CampaignRow | null;
  onClose: () => void;
  onConfirm: (campaign: CampaignRow, request: ReprogramRecurrenceRequest) => Promise<void>;
  isProcessing?: boolean;
}

const FREQUENCY_OPTIONS = [
  { value: 'Daily', label: 'Diaria' },
  { value: 'Weekly', label: 'Semanal' },
  { value: 'Monthly', label: 'Mensual' },
  { value: 'Annual', label: 'Anual' },
];

const WEEK_DAY_OPTIONS = [
  { value: 'Monday', label: 'Lunes' },
  { value: 'Tuesday', label: 'Martes' },
  { value: 'Wednesday', label: 'Miércoles' },
  { value: 'Thursday', label: 'Jueves' },
  { value: 'Friday', label: 'Viernes' },
  { value: 'Saturday', label: 'Sábado' },
  { value: 'Sunday', label: 'Domingo' },
];

const DAY_MODE_OPTIONS = [
  { value: 'DayOfMonth', label: 'Día fijo del mes' },
  { value: 'Relative', label: 'Día relativo' },
];

const WEEK_ORDINAL_OPTIONS = [
  { value: 'First', label: 'Primera' },
  { value: 'Second', label: 'Segunda' },
  { value: 'Third', label: 'Tercera' },
  { value: 'Fourth', label: 'Cuarta' },
  { value: 'Last', label: 'Última' },
];

const MONTH_INTERVAL_OPTIONS = [
  { value: 1, label: 'Cada 1 mes (Mensual)' },
  { value: 2, label: 'Cada 2 meses (Bimestral)' },
  { value: 3, label: 'Cada 3 meses (Trimestral)' },
  { value: 4, label: 'Cada 4 meses (Cuatrimestral)' },
  { value: 6, label: 'Cada 6 meses (Semestral)' },
];

const MONTH_OPTIONS = [
  { value: 1, label: 'Enero' },
  { value: 2, label: 'Febrero' },
  { value: 3, label: 'Marzo' },
  { value: 4, label: 'Abril' },
  { value: 5, label: 'Mayo' },
  { value: 6, label: 'Junio' },
  { value: 7, label: 'Julio' },
  { value: 8, label: 'Agosto' },
  { value: 9, label: 'Septiembre' },
  { value: 10, label: 'Octubre' },
  { value: 11, label: 'Noviembre' },
  { value: 12, label: 'Diciembre' },
];

export function ReprogramRecurrenceDialog({
  open,
  campaign,
  onClose,
  onConfirm,
  isProcessing = false,
}: ReprogramRecurrenceDialogProps) {
  const systemTimeZoneQuery = useSystemTimeZone();
  const schedulePolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Schedule' });
  const systemTimeZone = systemTimeZoneQuery.data;

  const [frequency, setFrequency] = useState<RecurrenceFrequency>('Monthly');
  const [weekDay, setWeekDay] = useState<RecurrenceWeekDay>('Monday');
  const [dayMode, setDayMode] = useState<RecurrenceDayMode>('DayOfMonth');
  const [dayOfMonth, setDayOfMonth] = useState<number>(1);
  const [weekOrdinal, setWeekOrdinal] = useState<RecurrenceWeekOrdinal>('First');
  const [monthInterval, setMonthInterval] = useState<number>(1);
  const [month, setMonth] = useState<number>(1);
  const [startLocal, setStartLocal] = useState('');
  const [endLocalDate, setEndLocalDate] = useState('');
  const [maxOccurrences, setMaxOccurrences] = useState<string>('');
  const [reason, setReason] = useState('');
  const [error, setError] = useState('');
  const initial = useRef<{ campaign: CampaignRow; values: string } | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const submittingRef = useRef(false);
  const busy = isProcessing || submitting;
  const values = JSON.stringify({
    frequency, weekDay, dayMode, dayOfMonth, weekOrdinal,
    monthInterval, month, startLocal, endLocalDate, maxOccurrences
  });
  const dirty = Boolean(open && initial.current && (values !== initial.current.values || reason !== ''));
  const guard = useUnsavedChangesGuard(dirty, open && busy, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const requestClose = () => {
    if (!submittingRef.current && !isProcessing) void guard.discardThen(onClose);
  };

  useEffect(() => {
    if (!open) initial.current = null;
    if (open && campaign && systemTimeZone && !initial.current) {
      const draft = {
        frequency: campaign.recurrenceFrequency || 'Monthly',
        weekDay: campaign.recurrenceWeekDay || 'Monday',
        dayMode: campaign.recurrenceDayMode || 'DayOfMonth',
        dayOfMonth: campaign.recurrenceDayOfMonth || 1,
        weekOrdinal: campaign.recurrenceWeekOrdinal || 'First',
        monthInterval: campaign.recurrenceMonthInterval || 1,
        month: campaign.recurrenceMonth || 1,
        startLocal: campaign.recurrenceStartLocal || utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId),
        endLocalDate: campaign.recurrenceEndLocalDate || '',
        maxOccurrences: campaign.recurrenceMaxOccurrences != null ? String(campaign.recurrenceMaxOccurrences) : '',
      };
      initial.current = { campaign, values: JSON.stringify(draft) };
      setFrequency(draft.frequency);
      setWeekDay(draft.weekDay);
      setDayMode(draft.dayMode);
      setDayOfMonth(draft.dayOfMonth);
      setWeekOrdinal(draft.weekOrdinal);
      setMonthInterval(draft.monthInterval);
      setMonth(draft.month);
      setStartLocal(draft.startLocal);
      setEndLocalDate(draft.endLocalDate);
      setMaxOccurrences(draft.maxOccurrences);
      setReason('');
      setError('');
    }
  }, [open, campaign, systemTimeZone]);

  const selectedCampaign = initial.current?.campaign ?? campaign;
  if (!selectedCampaign) return null;

  const handleConfirm = async () => {
    if (!initial.current || isProcessing || submittingRef.current) return;
    if (!startLocal) {
      setError('Ingresá una fecha y hora de inicio.');
      return;
    }

    const max = maxOccurrences.trim() ? Number(maxOccurrences) : undefined;
    if (max !== undefined && (isNaN(max) || max < 1 || max > 1200)) {
      setError('Ingresá una cantidad de ocurrencias válida (entre 1 y 1200).');
      return;
    }

    if (!schedulePolicy.isReady || !schedulePolicy.operationReasonMode) return;
    const confirmedReason = await confirmOperationReason('edit', {
      mode: schedulePolicy.operationReasonMode,
      requiredByApproval: schedulePolicy.operationReasonRequiredByApproval === true,
    }, reason, setReason, {
      title: 'Confirmar reprogramación',
      message: `¿Reprogramar la recurrencia de ${selectedCampaign.name}?`,
      confirmLabel: 'Reprogramar',
    });
    if (confirmedReason === null) return;

    submittingRef.current = true;
    setSubmitting(true);
    try {
      await onConfirm(selectedCampaign, {
        recurrenceFrequency: frequency,
        recurrenceWeekDay: frequency === 'Weekly' || dayMode === 'Relative' ? weekDay : undefined,
        recurrenceDayMode: frequency === 'Monthly' || frequency === 'Annual' ? dayMode : undefined,
        recurrenceDayOfMonth:
          (frequency === 'Monthly' || frequency === 'Annual') && dayMode === 'DayOfMonth'
            ? dayOfMonth
            : undefined,
        recurrenceWeekOrdinal:
          (frequency === 'Monthly' || frequency === 'Annual') && dayMode === 'Relative'
            ? weekOrdinal
            : undefined,
        recurrenceMonthInterval: frequency === 'Monthly' ? monthInterval : 1,
        recurrenceMonth: frequency === 'Annual' || (frequency === 'Monthly' && monthInterval > 1) ? month : undefined,
        recurrenceStartLocal: startLocal,
        recurrenceEndLocalDate: endLocalDate || undefined,
        recurrenceMaxOccurrences: max,
        rowVersion: '',
        reason: confirmedReason,
      });
      guard.markSaved();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error al reprogramar la recurrencia.');
    } finally {
      submittingRef.current = false;
      setSubmitting(false);
    }
  };

  const tzNotice = systemTimeZone ? systemTimeZoneLabel(systemTimeZone) : 'la zona horaria del sistema';

  return (
    <ActionModalLayout
      open={open}
      onClose={requestClose}
      isSubmitting={busy}
      title="Reprogramar recurrencia"
      subtitle={`Campaña: ${selectedCampaign.name}`}
      modalWidth="lg"
      footer={
        <div className="flex items-center justify-end gap-2 w-full">
          <Button variant="ghost" onClick={requestClose} disabled={busy}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={() => void handleConfirm()} disabled={busy || !initial.current}>
            Reprogramar recurrencia
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-4 py-2">
        <p className="text-sm text-secondary-color">
          Configurá la nueva recurrencia en {tzNotice}.
        </p>

        <FormLayout>
          <FormLayout.Grid cols={2}>
            <FormLayout.Item label="Frecuencia" required>
              <CustomSelect
                disabled={busy || !initial.current}
                name="frequency"
                size="full"
                value={frequency}
                onChange={(e) => setFrequency(e.target.value as RecurrenceFrequency)}
                options={FREQUENCY_OPTIONS}
              />
            </FormLayout.Item>

            {frequency === 'Weekly' && (
              <FormLayout.Item label="Día de la semana" required>
                <CustomSelect
                  disabled={busy || !initial.current}
                  name="weekDay"
                  size="full"
                  value={weekDay}
                  onChange={(e) => setWeekDay(e.target.value as RecurrenceWeekDay)}
                  options={WEEK_DAY_OPTIONS}
                />
              </FormLayout.Item>
            )}

            {frequency === 'Monthly' && (
              <FormLayout.Item label="Intervalo mensual" required>
                <CustomSelect
                  disabled={busy || !initial.current}
                  name="monthInterval"
                  size="full"
                  value={monthInterval}
                  onChange={(e) => setMonthInterval(Number(e.target.value))}
                  options={MONTH_INTERVAL_OPTIONS}
                />
              </FormLayout.Item>
            )}

            {frequency === 'Monthly' && monthInterval > 1 && (
              <FormLayout.Item label="Mes de inicio" required>
                <CustomSelect
                  disabled={busy || !initial.current}
                  name="month"
                  size="full"
                  value={month}
                  onChange={(e) => setMonth(Number(e.target.value))}
                  options={MONTH_OPTIONS}
                />
              </FormLayout.Item>
            )}

            {frequency === 'Annual' && (
              <FormLayout.Item label="Mes del año" required>
                <CustomSelect
                  disabled={busy || !initial.current}
                  name="annualMonth"
                  size="full"
                  value={month}
                  onChange={(e) => setMonth(Number(e.target.value))}
                  options={MONTH_OPTIONS}
                />
              </FormLayout.Item>
            )}

            {(frequency === 'Monthly' || frequency === 'Annual') && (
              <FormLayout.Item label="Modo del día" required>
                <CustomSelect
                  disabled={busy || !initial.current}
                  name="dayMode"
                  size="full"
                  value={dayMode}
                  onChange={(e) => setDayMode(e.target.value as RecurrenceDayMode)}
                  options={DAY_MODE_OPTIONS}
                />
              </FormLayout.Item>
            )}

            {(frequency === 'Monthly' || frequency === 'Annual') && dayMode === 'DayOfMonth' && (
              <FormLayout.Item label="Día del mes (1 a 31)" required>
                <Input
                  disabled={busy || !initial.current}
                  type="number"
                  min={1}
                  max={31}
                  value={dayOfMonth}
                  onChange={(e) => setDayOfMonth(Math.max(1, Math.min(31, Number(e.target.value))))}
                />
              </FormLayout.Item>
            )}

            {(frequency === 'Monthly' || frequency === 'Annual') && dayMode === 'Relative' && (
              <>
                <FormLayout.Item label="Semana" required>
                  <CustomSelect
                    disabled={busy || !initial.current}
                    name="weekOrdinal"
                    size="full"
                    value={weekOrdinal}
                    onChange={(e) => setWeekOrdinal(e.target.value as RecurrenceWeekOrdinal)}
                    options={WEEK_ORDINAL_OPTIONS}
                  />
                </FormLayout.Item>
                <FormLayout.Item label="Día" required>
                  <CustomSelect
                    disabled={busy || !initial.current}
                    name="relativeWeekDay"
                    size="full"
                    value={weekDay}
                    onChange={(e) => setWeekDay(e.target.value as RecurrenceWeekDay)}
                    options={WEEK_DAY_OPTIONS}
                  />
                </FormLayout.Item>
              </>
            )}
            <FormLayout.Item label="Fecha y hora de inicio" required error={error}>
              <LocalDateTimePicker
                disabled={busy || !initial.current}
                value={startLocal}
                onChange={value => { setStartLocal(value); setError(''); }}
              />
            </FormLayout.Item>

            <FormLayout.Item label="Fecha límite opcional">
              <Input
                disabled={busy || !initial.current}
                type="date"
                value={endLocalDate}
                onChange={(e) => setEndLocalDate(e.target.value)}
              />
            </FormLayout.Item>

            <FormLayout.Item label="Máximo de ejecuciones" className="col-span-1 sm:col-span-2">
              <Input
                disabled={busy || !initial.current}
                type="number"
                placeholder="Ilimitado"
                value={maxOccurrences}
                onChange={(e) => setMaxOccurrences(e.target.value)}
              />
            </FormLayout.Item>
          </FormLayout.Grid>

        </FormLayout>
      </div>
    </ActionModalLayout>
  );
}

export interface PromptReasonDialogProps {
  open: boolean;
  title: string;
  subtitle?: string;
  confirmLabel: string;
  placeholder?: string;
  onClose: () => void;
  onConfirm: (reason: string) => Promise<void>;
  isProcessing?: boolean;
  maxLength?: number;
  reasonMode?: OperationReasonMode;
  policyReady?: boolean;
}

export function PromptReasonDialog({
  open,
  title,
  subtitle,
  confirmLabel,
  placeholder = 'Explicá el motivo...',
  onClose,
  onConfirm,
  isProcessing = false,
  maxLength,
  reasonMode = 'Required',
  policyReady = true,
}: PromptReasonDialogProps) {
  const [reason, setReason] = useState('');
  const [error, setError] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const submittingRef = useRef(false);
  const busy = isProcessing || submitting;
  const guard = useUnsavedChangesGuard(open && reason !== '', busy, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const requestClose = () => {
    if (!submittingRef.current && !isProcessing) void guard.discardThen(onClose);
  };

  useEffect(() => {
    if (open) {
      setReason('');
      setError('');
    }
  }, [open]);

  const handleConfirm = async () => {
    if (isProcessing || submittingRef.current || !policyReady) return;
    if (reasonMode === 'Required' && !reason.trim()) {
      setError('Ingresá un motivo.');
      return;
    }
    if (reason.trim().length > (maxLength ?? 4000)) {
      setError(`El motivo admite hasta ${maxLength ?? 4000} caracteres.`);
      return;
    }
    submittingRef.current = true;
    setSubmitting(true);
    try {
      await onConfirm(reason.trim());
      guard.markSaved();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error al procesar la operación.');
    } finally {
      submittingRef.current = false;
      setSubmitting(false);
    }
  };

  return (
    <ActionModalLayout
      open={open}
      onClose={requestClose}
      isSubmitting={busy}
      title={title}
      subtitle={subtitle}
      modalWidth="md"
      footer={
        <div className="flex items-center justify-end gap-2 w-full">
          <Button variant="ghost" onClick={requestClose} disabled={busy}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={() => void handleConfirm()} disabled={busy || !policyReady}>
            {confirmLabel}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-4 py-2">
        <FormLayout>
          <OperationReasonField id="campaign-recurrence-action-reason" mode={reasonMode}
            requiredByApproval={false} value={reason} onChange={value => { setReason(value); setError(''); }}
            placeholder={placeholder} maxLength={maxLength ?? 4000} disabled={busy} error={error} />
        </FormLayout>
      </div>
    </ActionModalLayout>
  );
}
