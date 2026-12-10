import { z } from 'zod';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

export const costCenterEntityIdSchema = z.string().uuid();
const nullableCostCenterEntityIdSchema = costCenterEntityIdSchema
  .nullish()
  .transform((value) => value ?? null);

export const costCenterStatusSchema = z.enum(['Active', 'Inactive']);

export const personSummarySchema = z.object({
  id: costCenterEntityIdSchema,
  employeeNumber: z.string(),
  firstName: z.string(),
  lastName: z.string(),
  fullName: z.string(),
  email: z.string(),
  employmentStatus: z.string(),
});

export const costCenterDtoSchema = z.object({
  id: costCenterEntityIdSchema,
  code: z.string(),
  name: z.string(),
  companyId: nullableCostCenterEntityIdSchema,
  status: costCenterStatusSchema,
  createdAt: z.string(),
  createdBy: nullableCostCenterEntityIdSchema,
  updatedAt: z.string().nullable(),
  updatedBy: nullableCostCenterEntityIdSchema,
  deletedAt: z.string().nullable(),
  deletedBy: nullableCostCenterEntityIdSchema,
  isDeleted: z.boolean(),
  deletionPending: z.boolean(),
  creationPending: z.boolean().optional(),
  deletionTaskId: nullableCostCenterEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
  governedTask: z.object({
    snapshot: z.object({ status: z.string() }).nullish(),
    workerDispatch: z.object({ status: z.string() }).nullish(),
  }).nullish(),
  rowVersion: z.string(),
  persons: z.array(personSummarySchema).nullish(),
});

export const costCenterPagedResponseSchema = z.object({
  items: z.array(costCenterDtoSchema),
  total: z.number().int().nonnegative(),
  page: z.number().int().positive(),
  pageSize: z.number().int().positive(),
});

export const saveCostCenterRequestSchema = z.object({
  code: z.string().trim().min(1).max(64),
  name: z.string().trim().min(1).max(160),
  companyId: costCenterEntityIdSchema.nullable(),
  status: costCenterStatusSchema,
  personIds: z.array(costCenterEntityIdSchema).optional(),
  operationReason: z.string().max(4000).nullish(),
});

export const costCenterDeleteResultSchema = z.object({
  deleted: z.boolean().optional(),
}).passthrough();

export type PersonSummary = z.infer<typeof personSummarySchema>;
export type CostCenterDto = z.infer<typeof costCenterDtoSchema>;
export type SaveCostCenterRequest = z.infer<typeof saveCostCenterRequestSchema>;
export type CostCenterDeleteResult = z.infer<typeof costCenterDeleteResultSchema>;
