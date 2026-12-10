import { z } from 'zod';
import { technicalAccessCatalogItemWireSchema } from '@/features/catalog/technicalAccessTypes';
import { governedModelTaskResultSchema, governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

const entityIdSchema = z.string().uuid();
const emptyEntityId = '00000000-0000-0000-0000-000000000000';
const nullableEntityIdSchema = entityIdSchema
  .nullish()
  .transform((value) => (value === emptyEntityId ? null : value ?? null));
const nullableDateSchema = z.string()
  .nullish()
  .transform((value) => value ?? null);

export const laborRoleListItemDtoSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
  description: z.string().default(''),
  criticality: z.string().default('Medium'),
  status: z.string().default('Active'),
  createdAt: z.string().optional(),
  createdBy: nullableEntityIdSchema.optional(),
  updatedAt: nullableDateSchema.optional(),
  updatedBy: nullableEntityIdSchema.optional(),
  deletedAt: nullableDateSchema.optional(),
  deletedBy: nullableEntityIdSchema.optional(),
  isDeleted: z.boolean().default(false),
  deletionPending: z.boolean().default(false),
  deletionTaskId: nullableEntityIdSchema,
  modelChangePending: z.boolean().default(false),
  modelChangeTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
  rowVersion: z.string().optional(),
});

export const laborRolePagedResponseSchema = z.object({
  items: z.array(laborRoleListItemDtoSchema),
  total: z.number(),
  page: z.number(),
  pageSize: z.number(),
});

export const organizationLaborRolePagedResponseSchema = laborRolePagedResponseSchema.extend({
  items: z.array(z.object({ definition: laborRoleListItemDtoSchema, source: z.string() })),
});

export const laborRoleModelDetailDtoSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
  description: z.string().default(''),
  criticality: z.string().default('Medium'),
  status: z.string().default('Active'),
  rowVersion: z.string(),
  technicalRoles: z.array(technicalAccessCatalogItemWireSchema).default([]),
  technicalPermissions: z.array(technicalAccessCatalogItemWireSchema).default([]),
  deletionPending: z.boolean().default(false),
  deletionTaskId: nullableEntityIdSchema,
  modelChangePending: z.boolean().default(false),
  modelChangeTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
  technicalRoleRemovalPendingIds: z.array(entityIdSchema).default([]),
  governedTask: governedModelTaskResultSchema.nullish(),
  technicalPermissionRemovalPendingIds: z.array(entityIdSchema).default([]),
});

export const saveLaborRoleModelRequestSchema = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio'),
  name: z.string().trim().min(1, 'El nombre es obligatorio'),
  description: z.string().nullable().default(null),
  criticality: z.string().nullable().default('Medium'),
  status: z.string().nullable().default('Active'),
  technicalRoleIds: z.array(entityIdSchema).default([]),
  technicalPermissionIds: z.array(entityIdSchema).default([]),
  rowVersion: z.string().nullable().default(null),
  reason: z.string().nullable().default(null),
});

export const deleteLaborRoleResponseSchema = z.object({
  deleted: z.boolean().optional(),
  jobType: z.string().optional(),
  id: z.string().optional(),
  taskId: z.string().optional(),
}).passthrough();

export type LaborRoleListItemDto = z.infer<typeof laborRoleListItemDtoSchema>;
export type LaborRolePagedResponseDto = z.infer<typeof laborRolePagedResponseSchema>;
export type LaborRoleModelDetailDto = z.infer<typeof laborRoleModelDetailDtoSchema>;
export type SaveLaborRoleModelRequest = z.infer<typeof saveLaborRoleModelRequestSchema>;
export type DeleteLaborRoleResponse = z.infer<typeof deleteLaborRoleResponseSchema>;
