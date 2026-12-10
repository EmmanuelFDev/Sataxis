import { z } from 'zod';
import { organizationUnitPositionEditorSnapshotSchema } from '@/features/organization-unit-positions/api/organizationUnitPositionSchemas';
import { governedModelTaskResultSchema, governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

export const organizationUnitEntityIdSchema = z.string().uuid();

const nullableEntityIdSchema = organizationUnitEntityIdSchema
  .nullish()
  .transform((value) => value ?? null);

const nullableDateSchema = z.string().nullish().transform((value) => value ?? null);

export const organizationUnitStatusSchema = z.enum(['Active', 'Inactive']);

export const organizationUnitOptionSchema = z.object({
  id: organizationUnitEntityIdSchema, code: z.string(), name: z.string(), status: organizationUnitStatusSchema,
});
export type OrganizationUnitOption = z.infer<typeof organizationUnitOptionSchema>;
export const organizationUnitOptionsPageSchema = z.object({
  items: z.array(organizationUnitOptionSchema), total: z.number().int().nonnegative(),
  page: z.number().int().positive(), pageSize: z.number().int().positive(),
});

const organizationUnitTypeStatusSchema = z
  .enum(['', 'Active', 'Enabled', 'Activo', 'Activa', 'Inactive', 'Inactivo', 'Inactiva'])
  .transform((value) => ['Inactive', 'Inactivo', 'Inactiva'].includes(value) ? 'Inactive' as const : 'Active' as const);

export const organizationUnitDtoSchema = z.object({
  id: organizationUnitEntityIdSchema,
  code: z.string(),
  name: z.string(),
  organizationUnitTypeId: organizationUnitEntityIdSchema,
  typeCode: z.string(),
  typeName: z.string(),
  parentOrganizationUnitId: nullableEntityIdSchema,
  companyId: nullableEntityIdSchema,
  responsiblePersonId: nullableEntityIdSchema,
  status: organizationUnitStatusSchema,
  description: z.string(),
  createdAt: z.string(),
  createdBy: nullableEntityIdSchema,
  updatedAt: nullableDateSchema,
  updatedBy: nullableEntityIdSchema,
  deletedAt: nullableDateSchema,
  deletedBy: nullableEntityIdSchema,
  isDeleted: z.boolean(),
  deletionPending: z.boolean(),
  creationPending: z.boolean().optional(),
  deletionTaskId: nullableEntityIdSchema,
  reconciliationTaskId: nullableEntityIdSchema.optional(),
  rowVersion: z.string(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
  pendingOperations: z.array(governedOperationSummarySchema).optional(),
});

/** Proyección liviana devuelta por la búsqueda dinámica de relaciones. */
export const organizationUnitRelatedListItemSchema = z.object({
  id: organizationUnitEntityIdSchema,
  code: z.string(),
  name: z.string(),
  organizationUnitTypeId: organizationUnitEntityIdSchema,
  status: organizationUnitStatusSchema,
  description: z.string(),
});

export const organizationUnitRelatedSearchResponseSchema = z.object({
  records: z.array(organizationUnitRelatedListItemSchema).default([]),
  paginationInfo: z.object({
    page: z.number().int().positive().optional(),
    size: z.number().int().positive().optional(),
    pageCount: z.number().int().nonnegative().nullish(),
    recordCount: z.number().int().nonnegative().nullish(),
  }).optional(),
});

export const organizationUnitTypeOptionSchema = z.object({
  id: organizationUnitEntityIdSchema,
  code: z.string(),
  name: z.string(),
  description: z.string(),
  companyId: nullableEntityIdSchema,
  status: organizationUnitTypeStatusSchema,
});

export const organizationUnitCompanyOptionSchema = z.object({
  id: organizationUnitEntityIdSchema,
  code: z.string(),
  name: z.string(),
});

export const organizationUnitPersonOptionSchema = z.object({
  id: organizationUnitEntityIdSchema,
  code: z.string(),
  name: z.string(),
  label: z.string(),
  email: z.string(),
});

export const organizationUnitCatalogSchema = z.object({
  companies: z.array(organizationUnitCompanyOptionSchema),
  unitTypes: z.array(organizationUnitTypeOptionSchema),
  units: z.array(organizationUnitDtoSchema),
  persons: z.array(organizationUnitPersonOptionSchema),
});

export const organizationUnitTablePageSchema = z.object({
  items: z.array(organizationUnitDtoSchema), total: z.number(), page: z.number(), pageSize: z.number(), totalCount: z.number(),
  persons: z.array(organizationUnitPersonOptionSchema),
});

export const saveOrganizationUnitRequestSchema = z.object({
  code: z.string().trim().min(1).max(64),
  name: z.string().trim().min(1).max(220),
  organizationUnitTypeId: organizationUnitEntityIdSchema,
  parentOrganizationUnitId: organizationUnitEntityIdSchema.nullable(),
  companyId: organizationUnitEntityIdSchema.nullable(),
  responsiblePersonId: organizationUnitEntityIdSchema.nullable(),
  status: organizationUnitStatusSchema,
  description: z.string().trim().max(1000),
  positions: z.array(z.object({ positionId: organizationUnitEntityIdSchema, laborRoleIds: z.array(organizationUnitEntityIdSchema) })).optional(),
  positionVersions: z.array(z.object({ id: organizationUnitEntityIdSchema, rowVersion: z.string() })).optional(),
  operationReason: z.string().max(4000).nullish(),
});

export const organizationUnitSaveResultSchema = z.object({
  saved: z.boolean(),
  governedTask: governedModelTaskResultSchema.nullish(),
  positionSnapshot: organizationUnitPositionEditorSnapshotSchema.nullish(),
  type: z.string(),
  id: organizationUnitEntityIdSchema,
  reconciliationTaskId: nullableEntityIdSchema.optional(),
});

export const organizationUnitDeleteResultSchema = z.object({
  deleted: z.boolean().optional(),
}).passthrough();

export type OrganizationUnitDto = z.infer<typeof organizationUnitDtoSchema>;
export type OrganizationUnitRelatedListItem = z.infer<typeof organizationUnitRelatedListItemSchema>;
export type OrganizationUnitRelatedSearchResponse = z.infer<typeof organizationUnitRelatedSearchResponseSchema>;
export type OrganizationUnitTypeOption = z.infer<typeof organizationUnitTypeOptionSchema>;
export type OrganizationUnitCompanyOption = z.infer<typeof organizationUnitCompanyOptionSchema>;
export type OrganizationUnitPersonOption = z.infer<typeof organizationUnitPersonOptionSchema>;
export type OrganizationUnitCatalog = z.infer<typeof organizationUnitCatalogSchema>;
export type SaveOrganizationUnitRequest = z.infer<typeof saveOrganizationUnitRequestSchema>;
export type OrganizationUnitSaveResult = z.infer<typeof organizationUnitSaveResultSchema>;
export type OrganizationUnitDeleteResult = z.infer<typeof organizationUnitDeleteResultSchema>;
