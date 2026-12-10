import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { WorkerSettings } from '../workerOperationsTypes';
import { workerSettingsConfiguration } from '../domain/workerSettingsConfiguration';

export async function updateWorkerSettings(original: WorkerSettings, draft: WorkerSettings) {
  const patch = buildPartialUpdate(workerSettingsConfiguration(original), workerSettingsConfiguration(draft), original.rowVersion);
  if (!patch) return original;
  return api.raw<WorkerSettings>('/api/executionqueue/settings', {
    method: 'PATCH', body: JSON.stringify(patch),
  });
}
