import { z } from 'zod';

const entityIdSchema = z.string().uuid();
const nullableDateSchema = z.string().nullish().transform((value) => value ?? null);
const emptyArray = <T extends z.ZodTypeAny>(schema: T) => z.array(schema).nullish().transform((value) => value ?? []);

const entityReferenceSchema = z.object({
  id: entityIdSchema,
  code: z.string().default(''),
  name: z.string().default(''),
});

export const laborRolePositionRelationSchema = z.object({
  id: entityIdSchema,
  positionId: entityIdSchema,
  laborRoleId: entityIdSchema,
  status: z.string().default(''),
  position: entityReferenceSchema.nullish().transform((value) => value ?? null),
});

const laborRoleLinkSchema = z.object({
  laborRoleId: entityIdSchema,
  status: z.string().default(''),
  validFrom: nullableDateSchema.optional().transform((value) => value ?? null),
  validTo: nullableDateSchema.optional().transform((value) => value ?? null),
});

const organizationUnitPositionSchema = z.object({
  id: entityIdSchema,
  organizationUnit: entityReferenceSchema.nullish().transform((value) => value ?? null),
  position: entityReferenceSchema.extend({
    positionLaborRoles: emptyArray(laborRoleLinkSchema),
  }).nullish().transform((value) => value ?? null),
  laborRoleAssignments: emptyArray(laborRoleLinkSchema),
});

export const laborRoleUnitPositionRelationSchema = z.object({
  // El read model de esta relación no siempre expone un Id propio. Dentro de
  // la ficha de un Rol laboral, OrganizationUnitPositionId identifica de forma
  // estable el contexto listado.
  id: entityIdSchema.optional(),
  organizationUnitPositionId: entityIdSchema,
  laborRoleId: entityIdSchema,
  validFrom: nullableDateSchema,
  validTo: nullableDateSchema,
  status: z.string().default(''),
  organizationUnitPosition: organizationUnitPositionSchema
    .nullish()
    .transform((value) => value ?? null),
}).transform((relation) => ({
  ...relation,
  id: relation.id ?? relation.organizationUnitPositionId,
}));

const personOrganizationalAssignmentSchema = z.object({
  id: entityIdSchema,
  validFrom: nullableDateSchema.optional().transform((value) => value ?? null),
  validTo: nullableDateSchema.optional().transform((value) => value ?? null),
  organizationUnitPosition: organizationUnitPositionSchema
    .nullish()
    .transform((value) => value ?? null),
});

const additionalLaborRoleAssignmentSchema = z.object({
  id: entityIdSchema,
  laborRoleId: entityIdSchema,
  personOrganizationalAssignmentId: entityIdSchema.nullish().transform((value) => value ?? null),
  assignmentSource: z.string().default(''),
  status: z.string().default(''),
  validFrom: nullableDateSchema,
  validTo: nullableDateSchema,
});

export const laborRoleIdentityRelationSchema = z.object({
  id: entityIdSchema,
  employeeNumber: z.string().default(''),
  firstName: z.string().default(''),
  lastName: z.string().default(''),
  email: z.string().default(''),
  organizationalAssignments: emptyArray(personOrganizationalAssignmentSchema),
  additionalLaborRoleAssignments: emptyArray(additionalLaborRoleAssignmentSchema),
});

export const laborRolePositionSearchResponseSchema = z.object({
  records: z.array(laborRolePositionRelationSchema).default([]),
  paginationInfo: z.object({
    page: z.number().optional(),
    size: z.number().optional(),
    recordCount: z.number().nullish(),
  }).optional(),
});

export const laborRoleUnitPositionSearchResponseSchema = z.object({
  records: z.array(laborRoleUnitPositionRelationSchema).default([]),
  paginationInfo: z.object({
    page: z.number().optional(),
    size: z.number().optional(),
    recordCount: z.number().nullish(),
  }).optional(),
});

export const laborRoleIdentitySearchResponseSchema = z.object({
  records: z.array(laborRoleIdentityRelationSchema).default([]),
  paginationInfo: z.object({
    page: z.number().optional(),
    size: z.number().optional(),
    recordCount: z.number().nullish(),
  }).optional(),
});

export type LaborRolePositionRelation = z.infer<typeof laborRolePositionRelationSchema>;
export type LaborRoleUnitPositionRelation = z.infer<typeof laborRoleUnitPositionRelationSchema>;
export type LaborRoleIdentityRelation = z.infer<typeof laborRoleIdentityRelationSchema>;
