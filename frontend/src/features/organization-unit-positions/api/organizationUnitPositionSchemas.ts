import { z } from 'zod';
import { governedModelTaskResultSchema, governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

const entityIdSchema = z.string().uuid();
const emptyEntityId = '00000000-0000-0000-0000-000000000000';
const nullableEntityIdSchema = entityIdSchema
  .nullish()
  .transform((value) => value === emptyEntityId ? null : value ?? null);
const nullableDateSchema = z.string()
  .nullish()
  .transform((value) => value ?? null);

export const organizationUnitPositionDtoSchema = z.object({
  id: entityIdSchema,
  organizationUnitId: entityIdSchema,
  positionId: entityIdSchema,
  createdAt: z.string().optional(),
  createdBy: nullableEntityIdSchema.optional(),
  updatedAt: nullableDateSchema.optional(),
  updatedBy: nullableEntityIdSchema.optional(),
  deletedAt: nullableDateSchema.optional(),
  deletedBy: nullableEntityIdSchema.optional(),
  isDeleted: z.boolean().optional().default(false),
  deletionPending: z.boolean().optional().default(false),
  deletionTaskId: nullableEntityIdSchema.optional(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  rowVersion: z.string().optional(),
});

export const createOrganizationUnitPositionRequestSchema = z.object({
  organizationUnitId: entityIdSchema,
  positionId: entityIdSchema,
  operationReason: z.string().max(4000).nullish(),
});

export const createOrganizationUnitPositionResponseSchema = z.object({
  saved: z.boolean(),
  id: nullableEntityIdSchema,
  governedTask: governedModelTaskResultSchema.nullish(),
});

export const searchOrganizationUnitPositionItemSchema = z.object({
  id: entityIdSchema,
  organizationUnitId: entityIdSchema,
  positionId: entityIdSchema,
  deletionPending: z.boolean().optional().default(false),
  deletionTaskId: nullableEntityIdSchema.optional(),
  position: z.object({
    id: entityIdSchema,
    code: z.string().optional(),
    name: z.string(),
  }).optional(),
});

const relatedLaborRoleSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
});

const relatedPositionLaborRoleSchema = z.object({
  laborRoleId: entityIdSchema,
  status: z.string(),
  laborRole: relatedLaborRoleSchema.nullish().transform((value) => value ?? null),
});

const relatedContextLaborRoleSchema = z.object({
  laborRoleId: entityIdSchema,
  validFrom: nullableDateSchema,
  validTo: nullableDateSchema,
  status: z.string(),
  laborRole: relatedLaborRoleSchema.nullish().transform((value) => value ?? null),
});

export const organizationUnitPositionRelationSchema = z.object({
  id: entityIdSchema,
  organizationUnitId: entityIdSchema,
  positionId: entityIdSchema,
  organizationUnit: z.object({
    id: entityIdSchema,
    code: z.string(),
    name: z.string(),
  }).nullish().transform((value) => value ?? null),
  position: z.object({
    id: entityIdSchema,
    code: z.string(),
    name: z.string(),
    positionLaborRoles: z.array(relatedPositionLaborRoleSchema).default([]),
  }).nullish().transform((value) => value ?? null),
  laborRoleAssignments: z.array(relatedContextLaborRoleSchema).default([]),
});

export const organizationUnitPositionRelationSearchResponseSchema = z.object({
  records: z.array(organizationUnitPositionRelationSchema).default([]),
  paginationInfo: z.object({
    page: z.number().int().positive().optional(),
    size: z.number().int().positive().optional(),
    pageCount: z.number().int().nonnegative().nullish(),
    recordCount: z.number().int().nonnegative().nullish(),
  }).optional(),
});

export const contextLaborRoleLinkSchema = z.object({
  laborRoleId: entityIdSchema,
  code: z.string(),
  name: z.string(),
  validFrom: nullableDateSchema,
  validTo: nullableDateSchema,
  status: z.string(),
  deletionTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

export const contextLaborRoleModelSchema = z.object({
  organizationUnitPositionId: entityIdSchema,
  rowVersion: z.string().min(1),
  laborRoles: z.array(contextLaborRoleLinkSchema),
  reconciliationTaskId: nullableEntityIdSchema.optional(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

export const organizationUnitPositionEditorItemSchema = z.object({
  id: entityIdSchema,
  organizationUnitId: entityIdSchema,
  positionId: entityIdSchema,
  positionCode: z.string(),
  positionName: z.string(),
  rowVersion: z.string().min(1),
  deletionPending: z.boolean().default(false),
  deletionTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  laborRoles: z.array(contextLaborRoleLinkSchema),
});

export const organizationUnitPositionEditorSnapshotSchema = z.object({
  organizationUnitId: entityIdSchema,
  positions: z.array(organizationUnitPositionEditorItemSchema),
});

export const bulkCreateOrganizationUnitPositionsRequestSchema = z.object({
  organizationUnitId: entityIdSchema,
  positionIds: z.array(entityIdSchema).min(1, 'Debe seleccionar al menos una posición'),
  laborRoleIds: z.array(entityIdSchema).default([]),
  operationReason: z.string().max(4000).nullish(),
});

export const bulkCreateOrganizationUnitPositionsResponseSchema = z.object({
  saved: z.boolean(),
  requestedCount: z.number(),
  governedTask: governedModelTaskResultSchema.nullish(),
  createdCount: z.number(),
  laborRoleCount: z.number(),
  ids: z.array(entityIdSchema),
});

export const deleteOrganizationUnitPositionResponseSchema = z.object({
  deleted: z.boolean().optional(),
  jobType: z.string().optional(),
  id: z.string().optional(),
});

export type OrganizationUnitPositionDto = z.infer<typeof organizationUnitPositionDtoSchema>;
export type CreateOrganizationUnitPositionRequest = z.infer<typeof createOrganizationUnitPositionRequestSchema>;
export type CreateOrganizationUnitPositionResponse = z.infer<typeof createOrganizationUnitPositionResponseSchema>;
export type SearchOrganizationUnitPositionItem = z.infer<typeof searchOrganizationUnitPositionItemSchema>;
export type OrganizationUnitPositionRelation = z.infer<typeof organizationUnitPositionRelationSchema>;
export type ContextLaborRoleLinkDto = z.infer<typeof contextLaborRoleLinkSchema>;
export type ContextLaborRoleModelDto = z.infer<typeof contextLaborRoleModelSchema>;
export type OrganizationUnitPositionEditorSnapshotDto = z.infer<typeof organizationUnitPositionEditorSnapshotSchema>;
export type BulkCreateOrganizationUnitPositionsRequest = z.infer<typeof bulkCreateOrganizationUnitPositionsRequestSchema>;
export type BulkCreateOrganizationUnitPositionsResponse = z.infer<typeof bulkCreateOrganizationUnitPositionsResponseSchema>;
export type DeleteOrganizationUnitPositionResponse = z.infer<typeof deleteOrganizationUnitPositionResponseSchema>;
