import { z } from 'zod';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import {
  orgTreeAgileStructureTypeSchema,
  orgTreeEntityIdSchema,
  orgTreeSourceTypeSchema,
} from './orgTreeSchemas';

export const orgTreeDetailTabSchema = z.enum([
  'persons',
  'accounts',
  'positions',
  'laborRoles',
  'roles',
  'tribes',
]);

export const orgNodeHeaderSchema = z.object({
  id: orgTreeEntityIdSchema,
  sourceType: orgTreeSourceTypeSchema,
  code: z.string(),
  name: z.string(),
  typeName: z.string(),
});

export const orgTreePersonSchema = z.object({
  id: orgTreeEntityIdSchema,
  employeeNumber: z.string(),
  firstName: z.string(),
  lastName: z.string(),
  displayName: z.string(),
  email: z.string(),
  employmentStatus: z.string(),
  organizationUnit: z.string(),
  organizationUnitType: z.string(),
  position: z.string(),
  assignmentCount: z.number(),
});

export const orgTreeAccountSchema = z.object({
  id: orgTreeEntityIdSchema,
  username: z.string(),
  domain: z.string().nullable(),
  status: z.string(),
  accountType: z.string(),
  isPrivileged: z.boolean(),
  application: z.string().nullable(),
  technicalPlatform: z.string().nullable(),
});

export const orgTreePositionSchema = z.object({
  id: orgTreeEntityIdSchema,
  positionCode: z.string(),
  positionName: z.string(),
  criticality: z.string(),
  organizationUnitId: orgTreeEntityIdSchema,
  organizationUnitCode: z.string(),
  organizationUnitName: z.string(),
  organizationUnitTypeName: z.string(),
  persons: z.number(),
  governedOperations: z.array(governedOperationSummarySchema).default([]),
});

export const orgTreeAccessItemSchema = z.object({
  id: orgTreeEntityIdSchema,
  code: z.string(),
  name: z.string(),
  criticality: z.string(),
  source: z.string(),
});

export const orgTreeAgileAssignmentSchema = z.object({
  id: orgTreeEntityIdSchema,
  personId: orgTreeEntityIdSchema,
  employeeNumber: z.string().nullable(),
  personName: z.string().nullable(),
  agileRoleId: orgTreeEntityIdSchema,
  agileRoleCode: z.string().nullable(),
  agileRoleName: z.string().nullable(),
  structureType: orgTreeAgileStructureTypeSchema,
  assignmentMode: z.string(),
  tribeId: orgTreeEntityIdSchema.nullish(),
  tribeName: z.string().nullable(),
  squadId: orgTreeEntityIdSchema.nullish(),
  squadName: z.string().nullable(),
  chapterId: orgTreeEntityIdSchema.nullish(),
  chapterName: z.string().nullable(),
  guildId: orgTreeEntityIdSchema.nullish(),
  guildName: z.string().nullable(),
  status: z.string(),
  startDate: z.string().nullable(),
  endDate: z.string().nullable(),
});

export const orgTreeDetailCountsSchema = z.object({
  persons: z.number(),
  accounts: z.number(),
  positions: z.number(),
  laborRoles: z.number(),
  roles: z.number(),
  permissions: z.number(),
  tribes: z.number(),
});

export const orgNodeDetailResponseSchema = z.object({
  node: orgNodeHeaderSchema,
  counts: orgTreeDetailCountsSchema,
  persons: z.array(orgTreePersonSchema),
  accounts: z.array(orgTreeAccountSchema),
  positions: z.array(orgTreePositionSchema),
  laborRoles: z.array(orgTreeAccessItemSchema),
  roles: z.array(orgTreeAccessItemSchema),
  permissions: z.array(orgTreeAccessItemSchema),
  tribes: z.array(orgTreeAgileAssignmentSchema),
});

export type OrgTreeDetailTab = z.infer<typeof orgTreeDetailTabSchema>;
export type OrgNodeHeaderDto = z.infer<typeof orgNodeHeaderSchema>;
export type OrgTreePersonDto = z.infer<typeof orgTreePersonSchema>;
export type OrgTreeAccountDto = z.infer<typeof orgTreeAccountSchema>;
export type OrgTreePositionDto = z.infer<typeof orgTreePositionSchema>;
export type OrgTreeAccessItemDto = z.infer<typeof orgTreeAccessItemSchema>;
export type OrgTreeAgileAssignmentDto = z.infer<typeof orgTreeAgileAssignmentSchema>;
export type OrgTreeDetailCountsDto = z.infer<typeof orgTreeDetailCountsSchema>;
export type OrgNodeDetailDto = z.infer<typeof orgNodeDetailResponseSchema>;
