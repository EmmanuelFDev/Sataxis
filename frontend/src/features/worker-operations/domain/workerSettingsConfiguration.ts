import type { WorkerSettings } from '../workerOperationsTypes';

export function workerSettingsConfiguration(value: WorkerSettings) {
  return {
    threads: value.threads, pollIntervalSeconds: value.pollIntervalSeconds, lockMinutes: value.lockMinutes,
    logLevel: value.logLevel,
    queues: value.queues.map(queue => ({ queueName: queue.queueName, enabled: queue.enabled,
      maxConcurrency: queue.maxConcurrency, priorityWeight: queue.priorityWeight, maxAttempts: queue.maxAttempts,
      retryDelaySeconds: queue.retryDelaySeconds, timeoutMinutes: queue.timeoutMinutes }))
      .sort((left, right) => left.queueName.localeCompare(right.queueName)),
  };
}
