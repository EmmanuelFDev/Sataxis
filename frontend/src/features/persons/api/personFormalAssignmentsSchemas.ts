import { z } from 'zod';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

const entityIdSchema = z.string().uuid();
const nullableEntityIdSchema = entityIdSchema.nullish().transform(value => value ?? null);
const nullableDateSchema = z.string().nullish().transform(value => value ?? null);

export const personOrganizationalAssignmentDetailSchema = z.object({
  id: entityIdSchema,
  positionId: entityIdSchema,
  name: z.string(),
  code: z.string(),
  isPrimary: z.boolean(),
  organizationUnitPositionId: entityIdSchema,
  organizationUnitId: entityIdSchema,
  organizationUnitCode: z.string(),
  organizationUnitName: z.string(),
  organizationUnitTypeCode: z.string(),
  organizationUnitTypeName: z.string(),
  status: z.string(),
  assignmentSource: z.string(),
  closureReason: z.string().nullish().transform(value => value ?? null),
  validFrom: z.string(),
  validTo: nullableDateSchema,
  criticality: z.string(),
  isHistorical: z.boolean(),
  organizationUnitPositionDeleted: z.boolean(),
  organizationUnitDeleted: z.boolean(),
  organizationUnitTypeDeleted: z.boolean(),
  positionDeleted: z.boolean(),
  deletionTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

export const personAdditionalLaborRoleAssignmentDetailSchema = z.object({
  id: entityIdSchema,
  laborRoleId: entityIdSchema,
  name: z.string(),
  code: z.string(),
  isPrimary: z.boolean(),
  personOrganizationalAssignmentId: nullableEntityIdSchema,
  status: z.string(),
  assignmentSource: z.string(),
  validFrom: nullableDateSchema,
  validTo: nullableDateSchema,
  criticality: z.string(),
  notes: z.string(),
  deletionTaskId: nullableEntityIdSchema,
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

export const personFormalAssignmentsSchema = z.object({
  personId: entityIdSchema,
  organizationalAssignments: z.array(personOrganizationalAssignmentDetailSchema),
  laborRoleAssignments: z.array(personAdditionalLaborRoleAssignmentDetailSchema),
});

export type PersonOrganizationalAssignmentDetail = z.infer<typeof personOrganizationalAssignmentDetailSchema>;
export type PersonAdditionalLaborRoleAssignmentDetail = z.infer<typeof personAdditionalLaborRoleAssignmentDetailSchema>;
export type PersonFormalAssignments = z.infer<typeof personFormalAssignmentsSchema>;
