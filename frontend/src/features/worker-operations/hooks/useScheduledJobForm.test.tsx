// @vitest-environment jsdom
import { act, renderHook } from '@testing-library/react';
import { expect, it } from 'vitest';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { scheduledJobPatch } from '../api/scheduledJobUpdate';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import { useScheduledJobForm } from './useScheduledJobForm';

it('sólo protege el borrador cuando cambian los días o destinatarios efectivos', async () => {
  const job = {
    id: '11111111-1111-4111-8111-111111111111', rowVersion: 'version', name: 'Reporte',
    code: 'REPORTE', jobType: 'Report', scheduleType: 'Weekly', isEnabled: true,
    cronExpression: '0 2 * * MON,WED',
    parametersJson: '{"startDate":"2030-01-01","startTime":"02:00","daysOfWeek":["MON","WED"]}',
    notificationRecipientUserIds: ['a', 'b'],
  } as ScheduledJob;
  const systemTimeZone = { ianaId: 'UTC', localNow: '2030-01-01T00:00:00' };
  const { result } = renderHook(() => {
    const form = useScheduledJobForm({ initialJob: job, jobType: 'Report', systemTimeZone });
    const guard = useUnsavedChangesGuard(form.isDirty, false);
    return { form, guard };
  });
  const blocksReload = () => {
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  };

  act(() => result.current.form.setNotificationRecipientUserIds(['b', 'a']));
  expect(blocksReload()).toBe(false);
  act(() => result.current.form.toggleWeekDay('MON'));
  expect(blocksReload()).toBe(true);
  act(() => result.current.form.toggleWeekDay('MON'));
  expect(blocksReload()).toBe(false);
  expect(await result.current.guard.confirmDiscard()).toBe(true);
  expect(scheduledJobPatch(job, result.current.form.buildUpdateChanges(job))).toBeNull();

  act(() => result.current.form.setNotificationRecipientUserIds(['b']));
  expect(blocksReload()).toBe(true);
  expect(scheduledJobPatch(job, result.current.form.buildUpdateChanges(job))?.changes)
    .toEqual({ notificationRecipientUserIds: ['b'] });
  act(() => result.current.form.reset());
  expect(blocksReload()).toBe(false);
});
