import { Input } from '@/components/ui/input';
import { NotificationRecipientsSelector } from '@/features/approvals/NotificationRecipientsSelector';
import { TimePicker } from '@/components/ui/TimePicker';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { Switch } from '@/shared/ui/Switch/Switch';
import { FormLayout } from '@/shared/ui/FormLayout';
import { ChipSelector } from '@/shared/ui/ChipSelector';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { CalendarCheck } from 'lucide-react';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import {
  ConnectorSelect,
  type ConnectorOptionItem,
} from '@/features/connectors/components/ConnectorSelect';
import type {
  ScheduledJobFormValues,
  ScheduleType,
  WeekDay,
} from '../domain/scheduledJob.types';
import { weekDayOptions } from '../domain/scheduledJobPresentation';

export interface ScheduledJobFormProps {
  values: ScheduledJobFormValues;
  errors: Record<string, string>;
  disabled?: boolean;
  jobType?: string;
  scheduledJobId?: string;
  connectorSelectedOption?: ConnectorOptionItem | null;
  timeZoneLabel?: string;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  onNameChange: (value: string) => void;
  onNotificationRecipientChange?: (value: string[]) => void;
  onConnectorChange: (value: EntityId | '') => void;
  onScheduleTypeChange: (value: ScheduleType) => void;
  onEnabledChange: (value: boolean) => void;
  enabledChangeDisabled?: boolean;
  onStartDateChange: (value: string) => void;
  onStartTimeChange: (value: string) => void;
  onMonthDayChange: (value: string) => void;
  onToggleWeekDay: (day: WeekDay) => void;
}

const SCHEDULE_TYPE_OPTIONS: Array<{ value: ScheduleType; label: string }> = [
  { value: 'Manual', label: 'Manual' },
  { value: 'Once', label: 'Una vez' },
  { value: 'Hourly', label: 'Por hora' },
  { value: 'Daily', label: 'Diaria' },
  { value: 'Weekly', label: 'Semanal' },
  { value: 'Monthly', label: 'Mensual' },
  { value: 'Quarterly', label: 'Trimestral' },
];

export function ScheduledJobForm({
  values,
  errors,
  disabled = false,
  jobType = 'ConnectorRead',
  scheduledJobId,
  connectorSelectedOption = null,
  timeZoneLabel,
  governedOperations = [],
  pendingOperations,
  onNameChange,
  onNotificationRecipientChange,
  onConnectorChange,
  onScheduleTypeChange,
  onEnabledChange,
  enabledChangeDisabled,
  onStartDateChange,
  onStartTimeChange,
  onMonthDayChange,
  onToggleWeekDay,
}: ScheduledJobFormProps) {
  const isConnectorRead = jobType === 'ConnectorRead';
  const isCron = values.scheduleType === 'Cron';
  const showDateAndTime = values.scheduleType !== 'Manual' && !isCron;
  const isMonthOrQuarter = values.scheduleType === 'Monthly' || values.scheduleType === 'Quarterly';

  const selectScheduleOptions = isCron
    ? [...SCHEDULE_TYPE_OPTIONS, { value: 'Cron' as ScheduleType, label: 'Programación avanzada existente' }]
    : SCHEDULE_TYPE_OPTIONS;

  return (
    <div className="flex flex-col flex-1 min-h-0 w-full h-full">
      <FullscreenFormHeader
        title={values.name || 'Proceso programado'}
        description="Programación y ejecución recurrente de procesos del Worker."
        icon={<CalendarCheck size={20} />}
      />
      <Tabs defaultValue="general">
        <Tab name="general" label="General">
          <FormLayout>
            {/* Fila 1: Nombre y Tipo de programación estructurados en grid */}
            <FormLayout.Grid cols={2}>
              <FormLayout.Item
                label="Nombre"
                required
                htmlFor="job-name"
                error={errors.name}
              >
                <Input
                  id="job-name"
                  disabled={disabled}
                  value={values.name}
                  maxLength={150}
                  error={Boolean(errors.name)}
                  placeholder="Ej: Sincronización de Conector"
                  onChange={e => onNameChange(e.target.value)}
                />
              </FormLayout.Item>

              <FormLayout.Item
                label="Programación"
                required
                htmlFor="job-schedule-type"
              >
                <CustomSelect
                  name="scheduleType"
                  value={values.scheduleType}
                  options={selectScheduleOptions}
                  disabled={disabled}
                  placeholder="Seleccionar tipo..."
                  onChange={e => onScheduleTypeChange(e.target.value as ScheduleType)}
                />
              </FormLayout.Item>
            </FormLayout.Grid>

            {isConnectorRead && (
              <FormLayout.Grid cols={1}>
                <FormLayout.Item
                  label="Conector"
                  required
                  htmlFor="job-connector"
                  error={errors.connectorId}
                  hint="La sincronización leerá la plataforma y guardará evidencia de las Cuentas y accesos observados. No dará de alta Cuentas ni asignará o revocará accesos."
                >
                  <ConnectorSelect
                    name="connectorId"
                    value={values.connectorId}
                    selectedOption={connectorSelectedOption}
                    disabled={disabled}
                    placeholder="Seleccionar Conector..."
                    error={errors.connectorId}
                    onChange={connectorId => onConnectorChange((connectorId || '') as EntityId | '')}
                  />
                </FormLayout.Item>
              </FormLayout.Grid>
            )}



            {/* Fila 3: Fecha desde y Horario */}
            {showDateAndTime && (
              <FormLayout.Grid cols={isMonthOrQuarter ? 3 : 2}>
                <FormLayout.Item label="Fecha desde" htmlFor="job-start-date">
                  <Input
                    id="job-start-date"
                    type="date"
                    disabled={disabled}
                    value={values.startDate}
                    onChange={e => onStartDateChange(e.target.value)}
                  />
                </FormLayout.Item>

                <FormLayout.Item
                  label={`Horario${timeZoneLabel ? ` (${timeZoneLabel})` : ''}`}
                  htmlFor="job-start-time"
                >
                  <TimePicker
                    id="job-start-time"
                    disabled={disabled}
                    value={values.startTime}
                    onChange={onStartTimeChange}
                  />
                </FormLayout.Item>

                {isMonthOrQuarter && (
                  <FormLayout.Item label="Día del mes" htmlFor="job-month-day">
                    <Input
                      id="job-month-day"
                      type="number"
                      min={1}
                      max={31}
                      disabled={disabled}
                      value={values.monthDay}
                      onChange={e => onMonthDayChange(e.target.value)}
                    />
                  </FormLayout.Item>
                )}
              </FormLayout.Grid>
            )}

            {/* Fila 4: Días de la semana para frecuencia semanal */}
            {values.scheduleType === 'Weekly' && (
              <FormLayout.Item
                label="Días de la semana"
                required
                error={errors.weekDays}
              >
                <ChipSelector
                  className="pt-1"
                  disabled={disabled}
                  items={weekDayOptions}
                  value={values.weekDays}
                  onToggle={onToggleWeekDay}
                />
              </FormLayout.Item>
            )}

            {/* Fila 5: Switch de proceso habilitado */}
            <div className="rounded-lg border border-soft bg-background-muted p-3 mt-0">
              <Switch
                checked={values.isEnabled}
                onCheckedChange={onEnabledChange}
                disabled={disabled || enabledChangeDisabled}
                label="Proceso habilitado"
                description="Determina si el Worker ejecutará automáticamente este proceso según la planificación."
              />
            </div>

            {/* Fila 6: Alertas operativas y gobernadas al final del formulario */}
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </FormLayout>
        </Tab>
        <Tab name="recipients" label="Notificaciones" hidden={jobType !== 'Report'}>
          <p className="text-sm text-secondary-color mb-3">Cada ejecución automática envía su resultado a estos usuarios, si están activos y tienen permiso. Si ninguno puede recibirlo, no se deriva a otras personas.</p>
          <NotificationRecipientsSelector scheduledJobId={scheduledJobId} value={values.notificationRecipientUserIds ?? []} disabled={disabled}
            onChange={ids => onNotificationRecipientChange?.(ids)} />
        </Tab>
      </Tabs>
    </div>
  );
}
