import { z } from 'zod';
import {
  governedOperationSummarySchema,
  hasActiveGovernedOperationWork,
  hasVisibleGovernedOperation,
  type GovernedOperationSummary,
} from './governedOperationSchema';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';

export const governedEntityStateSchema = z.object({
  entityId: z.string().uuid(),
  isDeleted: z.boolean(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
  creationPending: z.boolean().optional(),
});

export type GovernedEntityState = z.infer<typeof governedEntityStateSchema>;

export type GovernedQueryReadiness = 'loading' | 'error' | 'ready';

/** La recuperación de trabajo pendiente conserva filas sin acreditar todavía su estado. */
export function governedQueryReadiness(query: { isPending: boolean; isFetching: boolean; isPlaceholderData: boolean; isFetchedAfterMount: boolean; isError: boolean }): GovernedQueryReadiness {
  if (query.isError) return 'error';
  return query.isPending || query.isPlaceholderData || (!query.isFetchedAfterMount && query.isFetching) ? 'loading' : 'ready';
}

/** Contrato canónico de la metadata operativa en respuestas de catálogos legacy. */
export const entityOperationMetadataSchema = governedEntityStateSchema.pick({ governedOperations: true, pendingOperations: true });

export interface GovernedEntityRecord {
  id?: unknown;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  stateChangePending?: boolean;
  stateChangeTaskId?: string | null;
  pendingStateOperation?: string | null;
  modelChangePending?: boolean;
  modelChangeTaskId?: string | null;
  pendingChanges?: number;
  creationPending?: boolean;
}

const governedEntityMetadataKeys = [
  'governedOperations',
  'pendingOperations',
  'deletionPending',
  'deletionTaskId',
  'stateChangePending',
  'stateChangeTaskId',
  'pendingStateOperation',
  'modelChangePending',
  'modelChangeTaskId',
  'pendingChanges',
  'creationPending',
] as const satisfies readonly (keyof GovernedEntityRecord)[];

/**
 * Fusiona datos funcionales sin permitir que una lectura de detalle, que no es
 * la fuente de verdad de la actividad operativa, borre la proyección gobernada
 * que ya entregó el endpoint de estados.
 */
export function mergePreservingGovernedEntityMetadata<T extends GovernedEntityRecord>(
  current: T,
  fresh: T,
): T {
  const merged = { ...current, ...fresh } as T;
  governedEntityMetadataKeys.forEach(key => {
    if (current[key] !== undefined) {
      (merged as GovernedEntityRecord)[key] = current[key] as never;
    }
  });
  return isDeepEqual(fresh, merged) ? fresh : merged;
}

export function visibleEntityOperations(record: Pick<GovernedEntityRecord, 'pendingOperations' | 'governedOperations'> | null | undefined): GovernedOperationSummary[] {
  const operations = record?.pendingOperations ?? record?.governedOperations ?? [];
  return operations.every(hasVisibleGovernedOperation) ? operations : operations.filter(hasVisibleGovernedOperation);
}

export function hasActiveGovernedEntityWork(
  record: GovernedEntityRecord | null | undefined,
): boolean {
  if (record?.governedOperations?.some(hasActiveGovernedOperationWork)) return true;
  const entityId = typeof record?.id === 'string' ? record.id : null;
  if (entityId && record?.pendingOperations?.some(operation =>
    operation.entityId === entityId && hasActiveGovernedOperationWork(operation))) return true;
  return Boolean(
    record?.deletionPending
    || record?.stateChangePending
    || record?.modelChangeTaskId
    || (record?.pendingChanges ?? 0) > 0,
  );
}

export function applyGovernedEntityStates<T extends GovernedEntityRecord>(
  records: readonly T[],
  states: readonly GovernedEntityState[] | undefined,
): T[] {
  if (!states?.length) return records as T[];
  const stateById = new Map(states.map(state => [state.entityId, state]));
  let changed = false;
  const nextRecords = records.flatMap(record => {
    const state = stateById.get(String(record.id ?? ''));
    if (!state) return [record];
    if (state?.isDeleted) return [];
    const governedOperations = state?.governedOperations ?? [];
    const activeOperations = governedOperations.filter(hasActiveGovernedOperationWork);
    const pendingDeletion = activeOperations.find(operation => operation.operationType === 'Delete');
    const pendingState = activeOperations.find(operation =>
      operation.operationType === 'Activate' || operation.operationType === 'Deactivate');
    const pendingModel = activeOperations.find(operation =>
      operation.jobType === 'RoleModelApplication'
      || operation.jobType === 'LaborRoleModelApplication'
      || operation.jobType === 'PermissionModelApplication'
      || operation.jobType === 'AgileRoleModelApplication');
    const updated = {
      ...record,
      governedOperations,
      ...(state?.creationPending !== undefined ? { creationPending: state.creationPending } : {}),
      ...(state?.pendingOperations !== undefined || record.pendingOperations !== undefined
        ? { pendingOperations: state?.pendingOperations ?? [] } : {}),
      deletionPending: Boolean(pendingDeletion),
      deletionTaskId: pendingDeletion?.taskId ?? null,
      stateChangePending: Boolean(pendingState),
      stateChangeTaskId: pendingState?.taskId ?? null,
      pendingStateOperation: pendingState?.operationType ?? null,
      modelChangePending: Boolean(pendingModel),
      modelChangeTaskId: pendingModel?.taskId ?? null,
      pendingChanges: activeOperations.length,
    } as T;
    if (isDeepEqual(record, updated)) return [record];
    changed = true;
    return [updated];
  });
  if (nextRecords.length !== records.length) changed = true;
  return changed ? nextRecords : records as T[];
}
