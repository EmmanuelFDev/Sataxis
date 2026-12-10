import type { EntityId } from '@/shared/entityId';

export interface WorkerOperationNavigationState {
  itemId: string;
  status?: string;
}

export function workerOperationNavigation(
  jobId: EntityId,
  options?: { status?: string },
): {
  to: '/worker-operations';
  state: WorkerOperationNavigationState;
  replace: false;
} {
  return {
    to: '/worker-operations',
    // React Router reemplaza por defecto los Links al mismo pathname.
    // Estos enlaces forman una traza navegable entre trabajos y deben crear
    // una entrada nueva para que Atrás rehidrate el trabajo anterior.
    replace: false,
    state: {
      itemId: String(jobId),
      ...(options?.status ? { status: options.status } : {}),
    },
  };
}
