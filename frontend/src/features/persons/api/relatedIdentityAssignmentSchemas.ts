import { z } from 'zod';

const entityIdSchema = z.string().uuid();
const nullableDateSchema = z.string().nullish().transform((value) => value ?? null);

const relatedIdentityPersonSchema = z.object({
  id: entityIdSchema,
  employeeNumber: z.string(),
  firstName: z.string(),
  lastName: z.string(),
  email: z.string(),
});

const relatedIdentityPositionSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
});

const relatedIdentityOrganizationUnitSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
});

const relatedIdentityOrganizationUnitPositionSchema = z.object({
  id: entityIdSchema,
  organizationUnitId: entityIdSchema,
  positionId: entityIdSchema,
  position: relatedIdentityPositionSchema.nullish().transform((value) => value ?? null),
  organizationUnit: relatedIdentityOrganizationUnitSchema
    .nullish()
    .transform((value) => value ?? null),
});

export const relatedIdentityAssignmentSchema = z.object({
  id: entityIdSchema,
  personId: entityIdSchema,
  organizationUnitPositionId: entityIdSchema,
  isPrimary: z.boolean(),
  validFrom: z.string(),
  validTo: nullableDateSchema,
  assignmentSource: z.string(),
  person: relatedIdentityPersonSchema,
  organizationUnitPosition: relatedIdentityOrganizationUnitPositionSchema,
});

export const relatedIdentityAssignmentSearchResponseSchema = z.object({
  records: z.array(relatedIdentityAssignmentSchema).default([]),
  paginationInfo: z.object({
    page: z.number().int().positive().optional(),
    size: z.number().int().positive().optional(),
    pageCount: z.number().int().nonnegative().nullish(),
    recordCount: z.number().int().nonnegative().nullish(),
  }).optional(),
});

export type RelatedIdentityAssignment = z.infer<typeof relatedIdentityAssignmentSchema>;
