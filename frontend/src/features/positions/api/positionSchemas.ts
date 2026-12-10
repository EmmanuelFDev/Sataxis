import { z } from 'zod';
import { governedModelTaskResultSchema, governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

const entityIdSchema = z.string().uuid();
const emptyEntityId = '00000000-0000-0000-0000-000000000000';
const nullableEntityIdSchema = entityIdSchema
  .nullish()
  .transform((value) => (value === emptyEntityId ? null : value ?? null));
const nullableDateSchema = z.string()
  .nullish()
  .transform((value) => value ?? null);

export const positionLaborRoleLookupItemDtoSchema = z.object({
  id: entityIdSchema,
  relationId: entityIdSchema,
  code: z.string(),
  name: z.string(),
  secondary: z.string().default(''),
  description: z.string().default(''),
  status: z.string().default('Active'),
  kind: z.string().default('LaborRole'),
  deletionPending: z.boolean().default(false),
  deletionTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

export const positionListItemDtoSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
  description: z.string().default(''),
  criticality: z.string().default('Medium'),
  responsiblePersonId: nullableEntityIdSchema.optional(),
  responsiblePersonName: z.string().nullish(),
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

export const positionPagedResponseSchema = z.object({
  items: z.array(positionListItemDtoSchema),
  total: z.number(),
  page: z.number(),
  pageSize: z.number(),
});

export const organizationPositionPagedResponseSchema = positionPagedResponseSchema.extend({
  items: z.array(z.object({
    definition: positionListItemDtoSchema,
    persons: z.number(),
  })),
});

export const positionDetailDtoSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
  description: z.string().default(''),
  criticality: z.string().default('Medium'),
  responsiblePersonId: nullableEntityIdSchema.optional(),
  responsiblePersonName: z.string().nullish(),
  status: z.string().default('Active'),
  rowVersion: z.string(),
  laborRoles: z.array(positionLaborRoleLookupItemDtoSchema).default([]),
  impactedPeople: z.number().default(0),
  pendingChanges: z.number().default(0),
  governedTask: governedModelTaskResultSchema.nullish(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
  relationshipGovernedOperations: z.array(governedOperationSummarySchema).default([]),
  reconciliationTaskId: nullableEntityIdSchema,
});

export const savePositionRequestSchema = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio')
    .max(64, 'El código no puede superar los 64 caracteres.'),
  name: z.string().trim().min(1, 'El nombre es obligatorio')
    .max(180, 'El nombre no puede superar los 180 caracteres.'),
  description: z.string().nullable().default(null),
  criticality: z.string().nullable().default('Medium'),
  responsiblePersonId: nullableEntityIdSchema.optional(),
  status: z.string().nullable().default('Active'),
  laborRoleIds: z.array(entityIdSchema).default([]),
  rowVersion: z.string().nullable().default(null),
  operationReason: z.string().max(4000).nullable().default(null),
});

export const deletePositionResponseSchema = z.object({
  deleted: z.boolean().optional(),
  jobType: z.string().optional(),
  id: z.string().optional(),
  taskId: z.string().optional(),
}).passthrough();

export type PositionLaborRoleLookupItemDto = z.infer<typeof positionLaborRoleLookupItemDtoSchema>;
export type PositionListItemDto = z.infer<typeof positionListItemDtoSchema>;
export type PositionPagedResponseDto = z.infer<typeof positionPagedResponseSchema>;
export type PositionDetailDto = z.infer<typeof positionDetailDtoSchema>;
export type SavePositionRequest = z.infer<typeof savePositionRequestSchema>;
export type DeletePositionResponse = z.infer<typeof deletePositionResponseSchema>;
