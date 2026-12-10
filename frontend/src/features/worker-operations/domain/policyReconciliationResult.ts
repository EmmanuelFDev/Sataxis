import { z } from 'zod';
import { logicalAccountRequirementStatus } from '@/shared/governed-operations/logicalAccountRequirement';

const publicId = z.string().uuid().refine((value) => value !== '00000000-0000-0000-0000-000000000000');
const taskSchema = z.object({
  taskId: publicId, targetName: z.string().min(1), operation: z.string(),
  status: z.string(), created: z.boolean(),
});
const logicalAccountRequirementSchema = z.object({
  originTaskId: publicId, applicationId: publicId, connectorId: publicId,
  evaluatedAt: z.string(), status: logicalAccountRequirementStatus,
  grantRoleIds: z.array(publicId), grantPermissionIds: z.array(publicId),
});
const deviationSchema = z.object({
  deviationId: publicId, deviationNumber: z.string().min(1), deviationType: z.string(), status: z.string(),
  logicalAccountRequirement: logicalAccountRequirementSchema.optional().catch(undefined),
});
const resultSchema = z.object({
  personId: publicId, personName: z.string(), outcome: z.string(), message: z.string(),
  evaluatedRecipients: z.number().int().nonnegative(), generatedTasks: z.number().int().nonnegative(),
  reusedTasks: z.number().int().nonnegative(), missingRecipients: z.number().int().nonnegative(),
  physicalCoverage: z.string(), tasks: z.array(taskSchema), issues: z.array(z.string()),
  deviations: z.array(deviationSchema).default([]),
  generatedIdentityTasks: z.number().int().nonnegative().default(0),
});

function lowerInitialKeys(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(lowerInitialKeys);
  if (!value || typeof value !== 'object') return value;
  return Object.fromEntries(Object.entries(value).map(([key, item]) => [
    key.charAt(0).toLowerCase() + key.slice(1), lowerInitialKeys(item),
  ]));
}

export function readPolicyReconciliationResult(value: string) {
  try {
    const payload = lowerInitialKeys(JSON.parse(value)) as Record<string, unknown> | null;
    const result = resultSchema.safeParse(payload?.reconciliation);
    return result.success ? result.data : null;
  } catch { return null; }
}
