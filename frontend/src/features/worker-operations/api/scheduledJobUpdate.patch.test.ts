import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { scheduledJobPatch, updateScheduledJob } from './scheduledJobUpdate';
import type { ScheduledJob } from '../domain/scheduledJob.types';

afterEach(() => vi.restoreAllMocks());

const original = { id: '11111111-1111-4111-8111-111111111111', code: 'JOB', name: 'Proceso',
  jobType: 'Report', scheduleType: 'Manual', cronExpression: '', parametersJson: '{}',
  isEnabled: true, notificationRecipientUserIds: ['b', 'a'], rowVersion: 'version' } as ScheduledJob;

it('ignora el orden de destinatarios sin generar un PATCH', async () => {
  const raw = vi.spyOn(api, 'raw');
  expect(await updateScheduledJob(original, { notificationRecipientUserIds: ['a', 'b'] })).toBe(original);
  expect(raw).not.toHaveBeenCalled();
});

it('envía sólo el nombre si los destinatarios son los mismos en otro orden', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, name: 'Proceso nuevo' });
  await updateScheduledJob(original, { name: 'Proceso nuevo', notificationRecipientUserIds: ['a', 'b'] }, 'Revisión de nombre');
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', changes: { name: 'Proceso nuevo' }, operationReason: 'Revisión de nombre',
  });
});

it('conserva el calendario ante permutaciones y envía los cambios de orden que afectan al reporte', () => {
  const scheduled = { ...original, cronExpression: '0 2 * * MON,WED', parametersJson: '{"daysOfWeek":["MON","WED"],"selectedColumns":"nombre,estado"}' };
  const equivalent = { cronExpression: '0 2 * * WED,MON', parametersJson: '{ "daysOfWeek": ["WED","MON"], "selectedColumns": "nombre,estado" }' };
  expect(scheduledJobPatch(scheduled, equivalent)).toBeNull();
  expect(scheduledJobPatch(scheduled, { ...equivalent, name: 'Nuevo' })?.changes).toEqual({ name: 'Nuevo' });
  const parametersJson = '{"daysOfWeek":["WED","MON"],"selectedColumns":"estado,nombre"}';
  expect(scheduledJobPatch(scheduled, { ...equivalent, parametersJson })?.changes).toEqual({ parametersJson });
  expect(scheduledJobPatch(scheduled, { cronExpression: '2 0 * * MON,WED' })?.changes).toEqual({ cronExpression: '2 0 * * MON,WED' });
});

it('envía duplicados para que el servidor los rechace', () => {
  const parametersJson = '{"daysOfWeek":["MON"],"daysOfWeek":["MON","WED"]}';
  const scheduled = { ...original, parametersJson: '{"daysOfWeek":["MON","WED"]}' };
  expect(scheduledJobPatch(scheduled, { parametersJson })?.changes).toEqual({ parametersJson });
  expect(scheduledJobPatch(scheduled, { notificationRecipientUserIds: ['a', 'a'] })?.changes)
    .toEqual({ notificationRecipientUserIds: ['a', 'a'] });
});
