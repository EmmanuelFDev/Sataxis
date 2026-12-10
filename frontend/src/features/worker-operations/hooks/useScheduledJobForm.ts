import { useEffect, useRef, useState } from 'react';
import isEqual from 'lodash.isequal';
import type { EntityId } from '@/shared/entityId';
import type {
  ScheduledJob,
  ScheduledJobCreateRequest,
  ScheduledJobFormValues,
  ScheduleType,
  WeekDay,
} from '../domain/scheduledJob.types';
import {
  buildConnectorReadParameters,
  buildSchedulePayload,
  connectorIdFromParameters,
  cronForComparison,
  mergeParameters,
  safeJson,
  todayIsoDate,
  toLocalParts,
} from '../domain/scheduledJobSchedule';
import { definitionFor } from '../domain/scheduledJobPresentation';
import type { ScheduledJobConfiguration } from '../api/scheduledJobUpdate';

const scheduleSnapshot = (
  type: string,
  date: string,
  time: string,
  days: string[],
  day: string,
  cron: string,
) => JSON.stringify([type, date, time, [...days].sort(), day, cronForComparison(cron)]);

function editableScheduleValues(values: ScheduledJobFormValues): ScheduledJobFormValues {
  return {
    ...values,
    weekDays: [...values.weekDays].sort(),
    notificationRecipientUserIds: [...(values.notificationRecipientUserIds ?? [])].sort(),
    cronExpression: cronForComparison(values.cronExpression),
  };
}

export interface UseScheduledJobFormOptions {
  initialJob?: ScheduledJob | null;
  jobType?: string;
  initiallyEnabled?: boolean;
  systemTimeZone?: { ianaId: string; localNow: string } | null;
}

export function useScheduledJobForm(options: UseScheduledJobFormOptions) {
  const { initialJob, jobType = 'ConnectorRead', systemTimeZone, initiallyEnabled = true } = options;
  const initialScheduleRef = useRef('');

  const [values, setValues] = useState<ScheduledJobFormValues>(() => {
    const timeZoneId = systemTimeZone?.ianaId ?? 'UTC';
    const localNow = systemTimeZone?.localNow ?? new Date().toISOString();
    const parts = initialJob
      ? toLocalParts(initialJob.nextRunAt, timeZoneId, localNow)
      : { date: todayIsoDate(localNow), time: '02:00' };
    const params = safeJson(initialJob?.parametersJson);
    const days =
      Array.isArray(params.daysOfWeek) && params.daysOfWeek.length > 0
        ? (params.daysOfWeek.map(String) as WeekDay[])
        : (['MON'] as WeekDay[]);

    return {
      name: initialJob ? initialJob.name : 'Sincronización de Conector',
      notificationRecipientUserIds: initialJob?.notificationRecipientUserIds ?? [],
      connectorId: initialJob ? connectorIdFromParameters(initialJob.parametersJson) : '',
      scheduleType: (initialJob?.scheduleType as ScheduleType) ?? 'Manual',
      isEnabled: initialJob ? initialJob.isEnabled : initiallyEnabled,
      startDate: String(params.startDate ?? parts.date ?? todayIsoDate(localNow)),
      startTime: String(params.startTime ?? parts.time ?? '02:00'),
      weekDays: days,
      monthDay: String(params.dayOfMonth ?? '1'),
      cronExpression: String(initialJob?.cronExpression ?? ''),
    };
  });

  const [errors, setErrors] = useState<Record<string, string>>({});
  const [baseline, setBaseline] = useState(values);
  const dirtyRef = useRef(false);
  dirtyRef.current = !isEqual(values, baseline);

  // Sincronizar estado cuando se carga o cambia el initialJob
  useEffect(() => {
    if (dirtyRef.current) return;
    const timeZoneId = systemTimeZone?.ianaId ?? 'UTC';
    const localNow = systemTimeZone?.localNow ?? new Date().toISOString();
    if (initialJob) {
      const parts = toLocalParts(initialJob.nextRunAt, timeZoneId, localNow);
      const params = safeJson(initialJob.parametersJson);
      const days =
        Array.isArray(params.daysOfWeek) && params.daysOfWeek.length > 0
          ? (params.daysOfWeek.map(String) as WeekDay[])
          : (['MON'] as WeekDay[]);
      const startDate = String(params.startDate ?? parts.date ?? todayIsoDate(localNow));
      const startTime = String(params.startTime ?? parts.time ?? '02:00');
      const monthDay = String(params.dayOfMonth ?? '1');
      const cron = String(initialJob.cronExpression ?? '');
      const scheduleType = (initialJob.scheduleType as ScheduleType) ?? 'Manual';

      initialScheduleRef.current = scheduleSnapshot(
        scheduleType,
        startDate,
        startTime,
        days,
        monthDay,
        cron,
      );

      const next: ScheduledJobFormValues = {
        name: initialJob.name || definitionFor(initialJob).nombre,
        notificationRecipientUserIds: initialJob.notificationRecipientUserIds ?? [],
        connectorId: connectorIdFromParameters(initialJob.parametersJson),
        scheduleType,
        isEnabled: initialJob.isEnabled,
        startDate,
        startTime,
        weekDays: days,
        monthDay,
        cronExpression: cron,
      };
      setValues(next); setBaseline(next);
      setErrors({});
    } else {
      initialScheduleRef.current = '';
    }
  }, [initialJob, systemTimeZone]);

  const setName = (name: string) => {
    setValues(v => ({ ...v, name }));
    if (errors.name) setErrors(e => ({ ...e, name: '' }));
  };
  const setNotificationRecipientUserIds = (notificationRecipientUserIds: string[]) => setValues(value => ({ ...value, notificationRecipientUserIds }));

  const setConnectorId = (connectorId: EntityId | '') => {
    setValues(v => ({ ...v, connectorId }));
    if (errors.connectorId) setErrors(e => ({ ...e, connectorId: '' }));
  };

  const setScheduleType = (scheduleType: ScheduleType) => {
    setValues(v => ({ ...v, scheduleType }));
  };

  const setIsEnabled = (isEnabled: boolean) => {
    setValues(v => ({ ...v, isEnabled }));
  };

  const setStartDate = (startDate: string) => {
    setValues(v => ({ ...v, startDate }));
  };

  const setStartTime = (startTime: string) => {
    setValues(v => ({ ...v, startTime }));
  };

  const setMonthDay = (monthDay: string) => {
    setValues(v => ({ ...v, monthDay }));
  };

  const toggleWeekDay = (day: WeekDay) => {
    setValues(v => {
      const exists = v.weekDays.includes(day);
      const next = exists ? v.weekDays.filter(d => d !== day) : [...v.weekDays, day];
      return { ...v, weekDays: next };
    });
    setErrors(e => (e.weekDays ? { ...e, weekDays: '' } : e));
  };

  const validate = (): boolean => {
    const errs: Record<string, string> = {};
    if (!values.name.trim()) {
      errs.name = 'El nombre visible es requerido.';
    } else if (values.name.trim().length > 256) {
      errs.name = 'El nombre visible admite hasta 256 caracteres.';
    }
    if (jobType === 'ConnectorRead' && !values.connectorId) {
      errs.connectorId = 'Debes seleccionar un Conector para la sincronización.';
    }
    if (values.scheduleType === 'Weekly' && values.weekDays.length === 0) {
      errs.weekDays = 'Debes seleccionar al menos un día de la semana.';
    }
    setErrors(errs);
    return Object.keys(errs).length === 0;
  };

  const buildCreatePayload = (codePrefix = 'CONNECTOR_READ'): ScheduledJobCreateRequest => {
    if (!systemTimeZone) throw new Error('La zona horaria general no está disponible.');
    const schedule = buildSchedulePayload(
      values.scheduleType,
      values.startDate,
      values.startTime,
      values.weekDays,
      values.monthDay,
      values.cronExpression,
      systemTimeZone.ianaId,
      systemTimeZone.localNow,
    );

    let parametersJson = '{}';
    if (jobType === 'ConnectorRead') {
      const params = buildConnectorReadParameters(
        '{}',
        schedule.metadata,
        values.connectorId,
      );
      parametersJson = JSON.stringify(params);
    } else {
      parametersJson = JSON.stringify(mergeParameters('{}', schedule.metadata));
    }

    return {
      code: `${codePrefix}_${Date.now()}`,
      name: values.name.trim() || 'Sincronización de Conector',
      jobType,
      scheduleType: values.scheduleType,
      cronExpression: schedule.cronExpression,
      parametersJson,
      isEnabled: values.isEnabled,
      nextRunAt: schedule.nextRunAt,
      notificationRecipientUserIds: values.notificationRecipientUserIds ?? [],
    };
  };

  const buildUpdateChanges = (original: ScheduledJob): Partial<ScheduledJobConfiguration> => {
    if (!systemTimeZone) throw new Error('La zona horaria general no está disponible.');
    const currentSchedule = scheduleSnapshot(
      values.scheduleType,
      values.startDate,
      values.startTime,
      values.weekDays,
      values.monthDay,
      values.cronExpression,
    );
    const scheduleChanged = initialScheduleRef.current !== currentSchedule;

    const schedule = scheduleChanged
      ? buildSchedulePayload(
          values.scheduleType,
          values.startDate,
          values.startTime,
          values.weekDays,
          values.monthDay,
          values.cronExpression,
          systemTimeZone.ianaId,
          systemTimeZone.localNow,
        )
      : null;

    let parametersJson = String(original.parametersJson ?? '{}');
    const originalConnectorId = connectorIdFromParameters(parametersJson);
    const connectorChanged =
      jobType === 'ConnectorRead' && values.connectorId !== originalConnectorId;

    if (schedule || connectorChanged) {
      const metadata = schedule?.metadata ?? {};
      const params =
        jobType === 'ConnectorRead'
          ? buildConnectorReadParameters(parametersJson, metadata, values.connectorId)
          : mergeParameters(parametersJson, metadata);
      parametersJson = JSON.stringify(params);
    }

    const changes: Partial<ScheduledJobConfiguration> = {
      notificationRecipientUserIds: values.notificationRecipientUserIds ?? [],
      name: values.name.trim() || original.name,
      isEnabled: values.isEnabled,
      parametersJson,
    };

    if (schedule) {
      changes.scheduleType = values.scheduleType;
      changes.cronExpression = schedule.cronExpression;
    }

    return changes;
  };

  return {
    values,
    isDirty: !isEqual(editableScheduleValues(values), editableScheduleValues(baseline)),
    reset: () => { setValues(baseline); setErrors({}); },
    errors,
    setName,
    setNotificationRecipientUserIds,
    setConnectorId,
    setScheduleType,
    setIsEnabled,
    setStartDate,
    setStartTime,
    setMonthDay,
    toggleWeekDay,
    validate,
    buildCreatePayload,
    buildUpdateChanges,
  };
}
