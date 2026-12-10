import { useMemo, type ReactNode } from 'react';
import {
  Clock,
  Play,
  Repeat,
  Info,
  CheckCircle2,
} from 'lucide-react';
import { cn } from '@/lib/utils';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Switch } from '@/shared/ui/Switch';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { DatePicker, DateTimePicker } from '@/components/ui/DatePicker';
import { TimePicker } from '@/components/ui/TimePicker';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import type {
  ExecutionMode,
  RecurrenceDayMode,
  RecurrenceFrequency,
  RecurrenceWeekDay,
  RecurrenceWeekOrdinal,
} from '../../../certificationProcessModel';
import type {
  CertificationFormState,
  CertificationRecurrenceState,
} from '../../../domain/certificationDraftMapper';

function parseLocalDate(str?: string): Date | undefined {
  if (!str) return undefined;
  const parts = str.slice(0, 10).split('-');
  if (parts.length !== 3) return undefined;
  const year = parseInt(parts[0], 10);
  const month = parseInt(parts[1], 10) - 1;
  const day = parseInt(parts[2], 10);
  const d = new Date(year, month, day);
  return isNaN(d.getTime()) ? undefined : d;
}

function formatLocalDate(d?: Date): string {
  if (!d) return '';
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}

interface ModeOptionCardProps {
  icon: ReactNode;
  title: string;
  description: string;
  selected: boolean;
  variant?: 'black' | 'default';
  disabled?: boolean;
  onClick: () => void;
}

function ModeOptionCard({
  icon,
  title,
  description,
  selected,
  variant = 'default',
  disabled = false,
  onClick,
}: ModeOptionCardProps) {
  const isBlack = variant === 'black';

  return (
    <button
      type="button"
      disabled={disabled}
      onClick={disabled ? undefined : onClick}
      className={cn(
        'flex flex-col items-start gap-1 p-3.5 rounded-xl border text-left transition-all duration-150 cursor-pointer w-full',
        selected
          ? isBlack
            ? 'bg-zinc-900 border-zinc-900 text-white shadow-sm ring-1 ring-zinc-900 dark:bg-white dark:border-white dark:text-zinc-900 dark:ring-white'
            : 'bg-zinc-100 border-zinc-400 text-primary-color '
          : 'bg-white  border-soft text-primary-color hover:bg-zinc-50 dark:hover:bg-zinc-800/60',
        disabled && 'opacity-60 cursor-not-allowed pointer-events-none'
      )}
    >
      <div className="flex items-center gap-2">
        <div
          className={cn(
            'p-1.5 rounded-md',
            selected
              ? isBlack
                ? 'bg-zinc-800 text-white dark:bg-zinc-200 dark:text-zinc-900'
                : 'bg-zinc-200 text-primary-color dark:bg-zinc-700'
              : 'bg-zinc-100 text-secondary-color '
          )}
        >
          {icon}
        </div>
        <span className="text-xs font-bold">{title}</span>
      </div>
      <span
        className={cn(
          'text-[11px] leading-relaxed',
          selected
            ? isBlack
              ? 'text-zinc-300 dark:text-zinc-600'
              : 'text-secondary-color'
            : 'text-secondary-color'
        )}
      >
        {description}
      </span>
    </button>
  );
}

const weekDays: { value: RecurrenceWeekDay; label: string }[] = [
  { value: 'Sunday', label: 'Domingo' },
  { value: 'Monday', label: 'Lunes' },
  { value: 'Tuesday', label: 'Martes' },
  { value: 'Wednesday', label: 'Miércoles' },
  { value: 'Thursday', label: 'Jueves' },
  { value: 'Friday', label: 'Viernes' },
  { value: 'Saturday', label: 'Sábado' },
];

const months = [
  'Enero',
  'Febrero',
  'Marzo',
  'Abril',
  'Mayo',
  'Junio',
  'Julio',
  'Agosto',
  'Septiembre',
  'Octubre',
  'Noviembre',
  'Diciembre',
];

function generateScheduleDescription(rec: CertificationRecurrenceState): string {
  const time = rec.startLocal ? rec.startLocal.slice(11, 16) || '09:00' : '09:00';

  if (rec.frequency === 'Daily') {
    return `Se ejecutará todos los días a las ${time} hs.`;
  }

  if (rec.frequency === 'Weekly') {
    const dayName = weekDays.find((d) => d.value === rec.weekDay)?.label || 'lunes';
    return `Se ejecutará todas las semanas los días ${dayName} a las ${time} hs.`;
  }

  if (rec.frequency === 'Monthly') {
    const intervalText =
      rec.monthInterval === 1
        ? 'cada mes'
        : rec.monthInterval === 2
          ? 'cada 2 meses (bimestral)'
          : rec.monthInterval === 3
            ? 'cada 3 meses (trimestral)'
            : rec.monthInterval === 6
              ? 'cada 6 meses (semestral)'
              : `cada ${rec.monthInterval} meses`;

    if (rec.dayMode === 'DayOfMonth') {
      return `Se ejecutará ${intervalText} el día ${rec.dayOfMonth} a las ${time} hs.`;
    }

    const ordinals: Record<string, string> = {
      First: 'primer',
      Second: 'segundo',
      Third: 'tercer',
      Fourth: 'cuarto',
      Last: 'último',
    };
    const ordText = ordinals[rec.weekOrdinal] || 'primer';
    const dayName = weekDays.find((d) => d.value === rec.weekDay)?.label.toLowerCase() || 'lunes';
    return `Se ejecutará ${intervalText} el ${ordText} ${dayName} a las ${time} hs.`;
  }

  if (rec.frequency === 'Annual') {
    const monthName = months[(rec.month || 1) - 1];
    if (rec.dayMode === 'DayOfMonth') {
      return `Se ejecutará anualmente cada ${rec.dayOfMonth} de ${monthName} a las ${time} hs.`;
    }
    const ordinals: Record<string, string> = {
      First: 'primer',
      Second: 'segundo',
      Third: 'tercer',
      Fourth: 'cuarto',
      Last: 'último',
    };
    const ordText = ordinals[rec.weekOrdinal] || 'primer';
    const dayName = weekDays.find((d) => d.value === rec.weekDay)?.label.toLowerCase() || 'lunes';
    return `Se ejecutará anualmente el ${ordText} ${dayName} de ${monthName} a las ${time} hs.`;
  }

  return 'Programación activa configurada.';
}

export interface SchedulingStepProps {
  formState: CertificationFormState;
  formErrors?: Record<string, boolean>;
  disabled?: boolean;
  onExecutionModeChange: (mode: ExecutionMode) => void;
  onDueDateChange: (dateStr: string) => void;
  onRequireFullDecisionChange: (require: boolean) => void;
  onRecurrenceChange: <K extends keyof CertificationRecurrenceState>(
    key: K,
    value: CertificationRecurrenceState[K]
  ) => void;
}

export function SchedulingStep({
  formState,
  formErrors,
  disabled = false,
  onExecutionModeChange,
  onDueDateChange,
  onRequireFullDecisionChange,
  onRecurrenceChange,
}: SchedulingStepProps) {
  const systemTimeZoneQuery = useSystemTimeZone();
  const timeZoneLabel = systemTimeZoneQuery.data?.ianaId || 'Zona horaria del sistema';

  const rec = formState.recurrence;
  const recurrenceStartDate = rec.startLocal.slice(0, 10);
  const recurrenceStartTime = rec.startLocal.slice(11, 16) || '09:00';

  const scheduleOnceDate = useMemo(
    () => parseLocalDate(rec.startLocal),
    [rec.startLocal]
  );
  const scheduleOnceTime = rec.startLocal.slice(11, 16) || '09:00';

  const handleScheduleOnceDateChange = (newDate: Date | undefined) => {
    const datePart = formatLocalDate(newDate);
    const timePart = scheduleOnceTime || '09:00';
    onRecurrenceChange('startLocal', datePart ? `${datePart}T${timePart}` : '');
    onDueDateChange(datePart);
  };

  const handleScheduleOnceTimeChange = (newTime: string) => {
    const datePart = rec.startLocal.slice(0, 10) || formatLocalDate(new Date());
    onRecurrenceChange('startLocal', `${datePart}T${newTime || '00:00'}`);
  };

  const recurrenceStartDateObj = useMemo(
    () => parseLocalDate(recurrenceStartDate),
    [recurrenceStartDate]
  );
  const recurrenceEndDateObj = useMemo(
    () => parseLocalDate(rec.endLocalDate),
    [rec.endLocalDate]
  );

  const handleDatePartChange = (newDate: string) => {
    const time = recurrenceStartTime || '09:00';
    onRecurrenceChange('startLocal', newDate ? `${newDate}T${time}` : '');
    onDueDateChange(newDate);
  };

  const handleTimePartChange = (newTime: string) => {
    const date = recurrenceStartDate || formatLocalDate(new Date());
    onRecurrenceChange('startLocal', `${date}T${newTime || '00:00'}`);
  };

  return (
    <div className="flex flex-col gap-6">
      <div className="flex flex-col gap-2.5">
        <Label className="text-xs font-bold uppercase tracking-wider text-secondary-color">
          Modo de Ejecución Previsto
        </Label>
        <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
          <ModeOptionCard
            icon={<Play className="size-3.5 shrink-0" />}
            title="Lanzar de Inmediato"
            description="Ejecuta la evaluación y genera órdenes de revisión de inmediato."
            selected={formState.executionMode === 'RunNow'}
            disabled={disabled}
            variant="black"
            onClick={() => onExecutionModeChange('RunNow')}
          />

          <ModeOptionCard
            icon={<Clock className="size-3.5 shrink-0" />}
            title="Programar una vez"
            description="Se activa en una fecha y hora exacta planificada."
            selected={formState.executionMode === 'ScheduleOnce'}
            disabled={disabled}
            variant="black"
            onClick={() => onExecutionModeChange('ScheduleOnce')}
          />

          <ModeOptionCard
            icon={<Repeat className="size-3.5 shrink-0" />}
            title="Ejecución recurrente"
            description="Ciclos periódicos continuos con intervalos y días configurables."
            selected={formState.executionMode === 'Recurring'}
            disabled={disabled}
            variant="black"
            onClick={() => onExecutionModeChange('Recurring')}
          />
        </div>
      </div>

      {formState.executionMode === 'ScheduleOnce' && (
        <div className="p-4.5 rounded-xl bg-white  flex flex-col gap-4 shadow-2xs">
          <div className="flex items-center gap-2 pb-2.5">
            <Clock className="size-4 text-primary-color" />
            <span className="text-xs font-bold text-primary-color">
              Programación de Ejecución Única
            </span>
          </div>

          <FormLayout.Grid cols={1}>
            <FormLayout.Item
              label="Fecha y hora prevista de lanzamiento"
              required
            >
              <div className="max-w-md">
                <DateTimePicker
                  date={scheduleOnceDate}
                  onDateChange={handleScheduleOnceDateChange}
                  time={scheduleOnceTime}
                  onTimeChange={handleScheduleOnceTimeChange}
                  disabled={disabled}
                  datePlaceholder="Seleccionar fecha de lanzamiento..."
                  error={Boolean(formErrors?.startLocal || formErrors?.dueDate || formErrors?.recurrenceStartLocal)}
                />
              </div>
              <span className="text-[11px] text-secondary-color mt-1">
                Zona horaria de referencia: <strong>{timeZoneLabel}</strong>.
              </span>
            </FormLayout.Item>
          </FormLayout.Grid>
        </div>
      )}

      {formState.executionMode === 'Recurring' && (
        <div className="p-4.5 rounded-xl bg-white flex flex-col gap-5">
          <div className="flex items-center justify-between pb-2.5">
            <div className="flex items-center gap-2">
              <Repeat className="size-4 text-primary-color" />
              <span className="text-xs font-bold text-primary-color">
                Periodicidad y Parámetros de Recurrencia
              </span>
            </div>
          </div>

          <FormLayout>
            <FormLayout.Grid cols={3}>
              {/* Frecuencia Principal */}
              <FormLayout.Item label="Frecuencia">
                <CustomSelect
                  name="frequency"
                  size="full"
                  disabled={disabled}
                  value={rec.frequency}
                  options={[
                    { value: 'Daily', label: 'Diario' },
                    { value: 'Weekly', label: 'Semanal' },
                    { value: 'Monthly', label: 'Mensual' },
                    { value: 'Annual', label: 'Anual' },
                  ]}
                  onChange={(e) =>
                    onRecurrenceChange('frequency', e.target.value as RecurrenceFrequency)
                  }
                  error={formErrors?.recurrenceFrequency ? true : null}
                />
              </FormLayout.Item>

              {/* Si es Semanal: Día de la semana */}
              {rec.frequency === 'Weekly' && (
                <FormLayout.Item label="Día de la semana">
                  <CustomSelect
                    name="weekDay"
                    size="full"
                    disabled={disabled}
                    value={rec.weekDay}
                    options={weekDays.map((d) => ({ value: d.value, label: d.label }))}
                    onChange={(e) =>
                      onRecurrenceChange('weekDay', e.target.value as RecurrenceWeekDay)
                    }
                  />
                </FormLayout.Item>
              )}

              {/* Si es Mensual: Intervalo */}
              {rec.frequency === 'Monthly' && (
                <FormLayout.Item label="Intervalo mensual">
                  <CustomSelect
                    name="monthInterval"
                    size="full"
                    disabled={disabled}
                    value={rec.monthInterval}
                    options={[
                      { value: 1, label: 'Mensual (cada 1 mes)' },
                      { value: 2, label: 'Bimestral (cada 2 meses)' },
                      { value: 3, label: 'Trimestral (cada 3 meses)' },
                      { value: 4, label: 'Cuatrimestral (cada 4 meses)' },
                      { value: 6, label: 'Semestral (cada 6 meses)' },
                    ]}
                    onChange={(e) =>
                      onRecurrenceChange('monthInterval', Number(e.target.value))
                    }
                    error={formErrors?.recurrenceMonthInterval ? true : null}
                  />
                </FormLayout.Item>
              )}

              {/* Si es Mensual con intervalo > 1: Mes de inicio */}
              {rec.frequency === 'Monthly' && rec.monthInterval > 1 && (
                <FormLayout.Item label="Mes de inicio">
                  <CustomSelect
                    name="month"
                    size="full"
                    disabled={disabled}
                    value={rec.month}
                    options={months.map((m, idx) => ({ value: idx + 1, label: m }))}
                    onChange={(e) => onRecurrenceChange('month', Number(e.target.value))}
                  />
                </FormLayout.Item>
              )}

              {/* Si es Anual: Mes */}
              {rec.frequency === 'Annual' && (
                <FormLayout.Item label="Mes del año">
                  <CustomSelect
                    name="annualMonth"
                    size="full"
                    disabled={disabled}
                    value={rec.month}
                    options={months.map((m, idx) => ({ value: idx + 1, label: m }))}
                    onChange={(e) => onRecurrenceChange('month', Number(e.target.value))}
                  />
                </FormLayout.Item>
              )}

              {/* Si es Mensual o Anual: Forma de elegir el día */}
              {(rec.frequency === 'Monthly' || rec.frequency === 'Annual') && (
                <FormLayout.Item label="Forma de elegir el día">
                  <CustomSelect
                    name="dayMode"
                    size="full"
                    disabled={disabled}
                    value={rec.dayMode}
                    options={[
                      { value: 'DayOfMonth', label: 'Día calendario fijo' },
                      { value: 'Relative', label: 'Día relativo de la semana' },
                    ]}
                    onChange={(e) =>
                      onRecurrenceChange('dayMode', e.target.value as RecurrenceDayMode)
                    }
                  />
                </FormLayout.Item>
              )}

              {/* Día del mes fijo */}
              {(rec.frequency === 'Monthly' || rec.frequency === 'Annual') &&
                rec.dayMode === 'DayOfMonth' && (
                  <FormLayout.Item label="Día del mes (1 al 31)">
                    <Input
                      type="number"
                      min={1}
                      max={31}
                      disabled={disabled}
                      error={Boolean(formErrors?.recurrenceDayOfMonth)}
                      value={rec.dayOfMonth || ''}
                      onChange={(e) => {
                        const raw = e.target.value;
                        if (raw === '') {
                          onRecurrenceChange('dayOfMonth', '' as unknown as number);
                          return;
                        }
                        const n = parseInt(raw, 10);
                        if (!isNaN(n)) {
                          if (n > 31) {
                            onRecurrenceChange('dayOfMonth', 31);
                          } else if (n < 1) {
                            onRecurrenceChange('dayOfMonth', 1);
                          } else {
                            onRecurrenceChange('dayOfMonth', n);
                          }
                        }
                      }}
                      onBlur={() => {
                        if (!rec.dayOfMonth || rec.dayOfMonth < 1) {
                          onRecurrenceChange('dayOfMonth', 1);
                        } else if (rec.dayOfMonth > 31) {
                          onRecurrenceChange('dayOfMonth', 31);
                        }
                      }}
                    />
                  </FormLayout.Item>
                )}

              {/* Día relativo: Semana + Día de la semana */}
              {(rec.frequency === 'Monthly' || rec.frequency === 'Annual') &&
                rec.dayMode === 'Relative' && (
                  <>
                    <FormLayout.Item label="Semana del mes">
                      <CustomSelect
                        name="weekOrdinal"
                        size="full"
                        disabled={disabled}
                        value={rec.weekOrdinal}
                        options={[
                          { value: 'First', label: 'Primer' },
                          { value: 'Second', label: 'Segundo' },
                          { value: 'Third', label: 'Tercer' },
                          { value: 'Fourth', label: 'Cuarto' },
                          { value: 'Last', label: 'Último' },
                        ]}
                        onChange={(e) =>
                          onRecurrenceChange(
                            'weekOrdinal',
                            e.target.value as RecurrenceWeekOrdinal
                          )
                        }
                      />
                    </FormLayout.Item>

                    <FormLayout.Item label="Día relativo">
                      <CustomSelect
                        name="relativeWeekDay"
                        size="full"
                        disabled={disabled}
                        value={rec.weekDay}
                        options={weekDays.map((d) => ({ value: d.value, label: d.label }))}
                        onChange={(e) =>
                          onRecurrenceChange(
                            'weekDay',
                            e.target.value as RecurrenceWeekDay
                          )
                        }
                      />
                    </FormLayout.Item>
                  </>
                )}
            </FormLayout.Grid>

            {/* Rango y Horarios */}
            <div className="pt-3 border-t border-soft">
              <FormLayout.Grid cols={4}>
                <FormLayout.Item label="Hora de inicio">
                  <TimePicker
                    value={recurrenceStartTime || '09:00'}
                    disabled={disabled}
                    onChange={handleTimePartChange}
                    error={Boolean(formErrors?.recurrenceStartLocal)}
                  />
                </FormLayout.Item>

                <FormLayout.Item label="Fecha de inicio">
                  <DatePicker
                    value={recurrenceStartDateObj}
                    disabled={disabled}
                    onChange={(d) => handleDatePartChange(formatLocalDate(d))}
                    placeholder="Seleccionar fecha..."
                    formatPattern="d MMM yyyy"
                    error={Boolean(formErrors?.recurrenceStartLocal)}
                  />
                </FormLayout.Item>

                <FormLayout.Item label="Fecha de fin (opcional)">
                  <DatePicker
                    value={recurrenceEndDateObj}
                    disabled={disabled}
                    onChange={(d) => onRecurrenceChange('endLocalDate', formatLocalDate(d))}
                    placeholder="Sin fecha límite"
                    formatPattern="d MMM yyyy"
                    clearable
                    error={Boolean(formErrors?.recurrenceEndLocalDate)}
                  />
                </FormLayout.Item>

                <FormLayout.Item label="Límite máx. de ocurrencias">
                  <Input
                    type="number"
                    min={1}
                    max={1200}
                    disabled={disabled}
                    placeholder="Ilimitado"
                    error={Boolean(formErrors?.recurrenceMaxOccurrences)}
                    value={rec.maxOccurrences ?? ''}
                    onChange={(e) =>
                      onRecurrenceChange(
                        'maxOccurrences',
                        e.target.value ? Number(e.target.value) : undefined
                      )
                    }
                  />
                </FormLayout.Item>
              </FormLayout.Grid>
            </div>
          </FormLayout>

          {/* Banner de Resumen de Programación */}
          <div className="p-3.5 rounded-xl border border-soft bg-zinc-50/60 /40 flex items-start gap-3">
            <CheckCircle2 className="size-4 text-emerald-600  shrink-0 mt-0.5" />
            <div className="flex flex-col gap-0.5">
              <span className="text-[11px] font-bold text-primary-color uppercase tracking-wider">
                Definición de Programación Activa
              </span>
              <p className="text-xs font-semibold text-primary-color">
                {generateScheduleDescription(rec)}
              </p>
              <p className="text-[11px] text-secondary-color mt-1">
                La fecha inicial limita la primera ocurrencia. Los días 29, 30 y 31 usan el último día de los meses cortos.
                Durante una caída se ejecuta sólo la ocurrencia vencida más reciente y las anteriores quedan auditadas como omitidas.
              </p>
            </div>
          </div>
        </div>
      )}

      {/* 3. Políticas y Criterio de Gobierno */}
      <div className="p-4.5 rounded-xl bg-white flex flex-col gap-3 ">
        <div className="flex items-center gap-2  pb-2.5">
          <Info className="size-4 text-primary-color" />
          <span className="text-xs font-bold text-primary-color">
            Políticas de Cierre y Cumplimiento Normativo
          </span>
        </div>

        <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
          <div className="flex flex-col gap-1 max-w-xl">
            <span className="text-xs font-semibold text-primary-color">
              Requerir Decisión Completa para Cierre
            </span>
            <p className="text-[11px] text-secondary-color">
              Exige que cada permiso y rol evaluado sea ratificado o revocado formalmente por el
              responsable antes de permitir el cierre definitivo de la campaña.
            </p>
          </div>

          <div className="shrink-0">
            <Switch
              size="sm"
              disabled={disabled}
              checked={formState.requireFullDecision}
              onCheckedChange={onRequireFullDecisionChange}
            />
          </div>
        </div>
      </div>
    </div>
  );
}
