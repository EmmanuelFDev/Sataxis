import { z } from 'zod';

const nullableEntityIdSchema = z.string().uuid().nullish().transform(value => value ?? null);

export const governedModelTaskResultSchema = z.object({
  id: z.string().uuid().optional(),
  executor: z.enum(['Api', 'Worker']).optional(),
  applicationStatus: z.enum(['Accepted', 'PendingReason', 'PendingApproval', 'Scheduled', 'Applied', 'Failed', 'Rejected', 'Withdrawn']).optional(),
  approvalStatus: z.enum(['NotRequired', 'Pending', 'Approved', 'Rejected', 'Withdrawn']).optional(),
  snapshot: z.object({ status: z.string() }).nullish(),
  workerDispatch: z.object({ status: z.string() }).nullish(),
});

export const governedOperationChildSummarySchema = z.object({
  total: z.number().int().nonnegative(),
  active: z.number().int().nonnegative(),
  failed: z.number().int().nonnegative(),
  completed: z.number().int().nonnegative(),
  cancelled: z.number().int().nonnegative(),
  rejected: z.number().int().nonnegative().default(0),
  verificationPending: z.number().int().nonnegative().default(0),
});

export const governedOperationWorkerDispatchSchema = z.object({
  group: z.string(),
  mode: z.string(),
  status: z.string(),
  blockReason: z.string().default(''),
  policy: z.string().default(''),
  approvalCount: z.number().int().nonnegative(),
  requiredApprovalCount: z.number().int().nonnegative(),
  decidedAt: z.string().nullish().transform(value => value ?? null),
  canRetry: z.boolean(),
});

export const governedOperationApprovalSummarySchema = z.object({
  entityType: z.string(),
  operationType: z.string(),
  operationLabel: z.string(),
  status: z.string(),
  requiredApprovalCount: z.number().int().nonnegative(),
  approvalCount: z.number().int().nonnegative(),
});
export type GovernedOperationApprovalSummary = z.infer<typeof governedOperationApprovalSummarySchema>;

export const governedOperationSummarySchema = z.object({
  taskId: z.string().uuid(),
  entityType: z.string(),
  entityId: nullableEntityIdSchema,
  operationType: z.string(),
  operationLabel: z.string().nullish(),
  actionLabel: z.string().nullish(),
  operationApprovals: z.array(governedOperationApprovalSummarySchema).optional(),
  canManageFromContext: z.boolean().default(true),
  elementLabel: z.string().nullish(),
  elementTypeLabel: z.string().nullish(),
  compactElementLabel: z.string().nullish(),
  compactSummary: z.string().nullish(),
  transitionLabel: z.string().nullish(),
  taskKind: z.enum(['ExecutionQueueItem', 'AccessRemediationTask', 'WorkerTask']).nullish(),
  blocksEntityOperations: z.boolean().optional(),
  allowsProfileEdit: z.boolean().optional(),
  administrativeClosure: z.object({
    version: z.number(), executionQueueItemId: z.string().uuid(), closedBySysUserId: z.string().uuid(),
    closedAt: z.string(), reason: z.string(), scopeVersion: z.string(), failedJobs: z.number().int().positive(),
  }).nullish(),
  operationalRecovery: z.object({
    version: z.number(),
    executionQueueItemId: z.string().uuid(),
    recoveredBySysUserId: z.string().uuid(),
    recoveredAt: z.string(),
    reason: z.string(),
    previousStatus: z.string(),
    incidentsRemainOpen: z.boolean(),
  }).nullish(),
  jobType: z.string(),
  status: z.string(),
  presentationState: z.string(),
  summary: z.string(),
  entitySequence: z.number().int().nullish().transform(value => value ?? null),
  predecessorTaskId: nullableEntityIdSchema,
  waitingReason: z.string().default(''),
  requestedAt: z.string(),
  availableAt: z.string(),
  startedAt: z.string().nullish().transform(value => value ?? null),
  finishedAt: z.string().nullish().transform(value => value ?? null),
  isPending: z.boolean(),
  isTerminal: z.boolean(),
  applied: z.boolean(),
  effectiveState: z.string(),
  errorMessage: z.string().default(''),
  workerDispatch: governedOperationWorkerDispatchSchema.nullish().transform(value => value ?? null),
  childSummary: governedOperationChildSummarySchema,
});

export type GovernedOperationSummary = z.infer<typeof governedOperationSummarySchema>;

export function hasActiveGovernedOperationWork(
  operation: GovernedOperationSummary,
): boolean {
  if (operation.administrativeClosure) return false;
  if (operation.blocksEntityOperations !== undefined) return operation.blocksEntityOperations;
  return operation.isPending || operation.childSummary.active > 0 || operation.childSummary.verificationPending > 0
    || operation.presentationState === 'RequiresAttention';
}

/** Trabajo visible que requiere actualización, aunque no bloquee la edición del propietario. */
export function hasPendingGovernedOperationWork(operation: GovernedOperationSummary): boolean {
  if (operation.administrativeClosure) return false;
  return operation.blocksEntityOperations === true || operation.isPending || operation.childSummary.active > 0 || operation.childSummary.verificationPending > 0
    || !operation.operationalRecovery && operation.presentationState === 'RequiresAttention';
}

export function hasVisibleGovernedOperation(operation: GovernedOperationSummary): boolean {
  if (operation.administrativeClosure) return false;
  return Boolean(operation.operationalRecovery) || hasPendingGovernedOperationWork(operation)
    || operation.taskKind === 'WorkerTask' && operation.status === 'Failed';
}
