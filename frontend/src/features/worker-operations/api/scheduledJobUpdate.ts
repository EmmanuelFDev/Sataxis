import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { cronForComparison, safeJson } from '../domain/scheduledJobSchedule';
import type { ScheduledJob, ScheduleType } from '../domain/scheduledJob.types';

export interface ScheduledJobConfiguration {
  notificationRecipientUserIds: string[];
  code: string;
  name: string;
  jobType: string;
  scheduleType: ScheduleType | string;
  cronExpression: string;
  parametersJson: string;
  isEnabled: boolean;
}

export function scheduledJobConfiguration(job: ScheduledJob): ScheduledJobConfiguration {
  return {
    code: String(job.code ?? ''),
    name: String(job.name ?? ''),
    jobType: String(job.jobType ?? 'Report'),
    scheduleType: job.scheduleType ?? 'Manual',
    cronExpression: String(job.cronExpression ?? ''),
    parametersJson: String(job.parametersJson ?? '{}'),
    isEnabled: Boolean(job.isEnabled),
    notificationRecipientUserIds: [...(job.notificationRecipientUserIds ?? [])].sort(),
  };
}

export async function updateScheduledJob(
  original: ScheduledJob,
  changes: Partial<ScheduledJobConfiguration>,
  operationReason: string | null = null,
): Promise<ScheduledJob> {
  const patch = scheduledJobPatch(original, changes, operationReason);
  if (!patch) return original;
  return api.raw<ScheduledJob>(`/api/scheduledjobs/${original.id}`, {
    method: 'PATCH',
    body: JSON.stringify(patch),
  });
}

export function scheduledJobPatch(original: ScheduledJob, changes: Partial<ScheduledJobConfiguration>, operationReason: string | null = null) {
  const before = scheduledJobConfiguration(original);
  const after = { ...before, ...changes };
  if (typeof after.cronExpression === 'string'
    && cronForComparison(before.cronExpression) === cronForComparison(after.cronExpression))
    after.cronExpression = before.cronExpression;
  if (typeof after.parametersJson === 'string' && equivalentParameters(before.parametersJson, after.parametersJson))
    after.parametersJson = before.parametersJson;
  return buildPartialUpdate(
    before,
    { ...after, notificationRecipientUserIds:
      [...(changes.notificationRecipientUserIds === undefined
        ? before.notificationRecipientUserIds : (changes.notificationRecipientUserIds ?? []))].sort() },
    original.rowVersion,
    operationReason,
  );
}

function equivalentParameters(before: string, after: string) {
  if (before === after) return true;
  const project = (json: string) => {
    const value = safeJson(json);
    // Sólo comparamos JSON que vuelve a serializarse sin pérdida, salvo espacios entre tokens.
    // Así JSON.parse no puede ocultar propiedades repetidas antes de enviar la solicitud.
    const tokens = json.match(/"(?:[^"\\]|\\.)*"|[^\s"]/g)?.join('');
    if (JSON.stringify(value) !== tokens) return null;
    if (Array.isArray(value.daysOfWeek) && value.daysOfWeek.every(day => typeof day === 'string'))
      value.daysOfWeek = [...value.daysOfWeek].sort();
    return value;
  };
  const original = project(before);
  return original !== null && isDeepEqual(original, project(after));
}
