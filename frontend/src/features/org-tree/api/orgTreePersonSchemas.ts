import { z } from 'zod';
import {
  orgTreeAgileStructureTypeSchema,
  orgTreeEntityIdSchema,
} from './orgTreeSchemas';

const nullableText = z.string().nullable();
const nullableDate = z.string().nullable();

const namedReferenceSchema = z.object({
  id: orgTreeEntityIdSchema,
  code: z.string(),
  name: z.string(),
});

export const orgTreePersonProfileSchema = z.object({
  person: z.object({
    id: orgTreeEntityIdSchema,
    company: namedReferenceSchema.nullable(),
  }),
  warnings: z.array(z.string()),
  totals: z.object({
    accounts: z.number(),
    positions: z.number(),
    organizationalAssignments: z.number(),
    laborRoles: z.number(),
    technicalRoles: z.number(),
    permissions: z.number(),
    personAgileRoleAssignments: z.number(),
  }),
});

export const orgTreePersonAccountSchema = z.object({
  id: orgTreeEntityIdSchema,
  username: z.string(),
  domain: nullableText,
  accountType: z.string(),
  status: z.string(),
  isPrivileged: z.boolean(),
  isTechnical: z.boolean(),
  isOrphan: z.boolean(),
  lastLoginAt: nullableDate,
  technicalPlatformId: orgTreeEntityIdSchema.nullish(),
  technicalPlatform: nullableText,
  application: nullableText,
});

export const orgTreePersonAccountsSchema = z.array(orgTreePersonAccountSchema);

export const orgTreePersonPositionSchema = z.object({
  id: orgTreeEntityIdSchema,
  positionId: orgTreeEntityIdSchema,
  name: z.string(),
  code: z.string(),
  isPrimary: z.boolean(),
  organizationUnitPositionId: orgTreeEntityIdSchema,
  organizationUnitId: orgTreeEntityIdSchema,
  organizationUnitCode: z.string(),
  organizationUnitName: z.string(),
  organizationUnitTypeCode: z.string(),
  organizationUnitTypeName: z.string(),
  status: z.string(),
  assignmentSource: z.string(),
  closureReason: nullableText,
  validFrom: z.string(),
  validTo: nullableDate,
  criticality: z.string(),
  isHistorical: z.boolean(),
  organizationUnitPositionDeleted: z.boolean(),
  organizationUnitDeleted: z.boolean(),
  organizationUnitTypeDeleted: z.boolean(),
  positionDeleted: z.boolean(),
  deletionTaskId: orgTreeEntityIdSchema.nullish(),
});

export const orgTreePersonPositionsSchema = z.array(orgTreePersonPositionSchema);

export const orgTreePersonLaborRoleSchema = z.object({
  id: orgTreeEntityIdSchema,
  laborRoleId: orgTreeEntityIdSchema,
  name: z.string(),
  code: z.string(),
  isPrimary: z.boolean(),
  personOrganizationalAssignmentId: orgTreeEntityIdSchema.nullish(),
  status: z.string(),
  assignmentSource: z.string(),
  validFrom: nullableDate,
  validTo: nullableDate,
  criticality: z.string(),
  notes: nullableText,
  deletionTaskId: orgTreeEntityIdSchema.nullish(),
});

export const orgTreePersonLaborRolesSchema = z.array(orgTreePersonLaborRoleSchema);

const accessOriginSchema = z.object({
  sourceType: z.string(),
  sourceName: z.string(),
  reason: z.string(),
  accountName: nullableText,
  validTo: nullableDate,
});

export const effectiveTechnicalAccessSchema = z.object({
  accessType: z.string(),
  id: orgTreeEntityIdSchema,
  code: z.string(),
  name: z.string(),
  technicalPlatformName: z.string(),
  applicationName: nullableText,
  expected: z.boolean(),
  observed: z.boolean(),
  classification: z.string(),
  expectedOrigins: z.array(accessOriginSchema),
  observedOrigins: z.array(accessOriginSchema),
});

const observedRoleSchema = z.object({
  technicalRoleId: orgTreeEntityIdSchema,
  accountId: orgTreeEntityIdSchema,
  name: z.string(),
  code: z.string(),
  status: z.string(),
  source: nullableText,
  account: z.string(),
  technicalPlatform: nullableText,
  application: nullableText,
});

const observedPermissionSchema = z.object({
  technicalPermissionId: orgTreeEntityIdSchema,
  name: z.string(),
  code: z.string(),
  criticality: z.string(),
  isCritical: z.boolean(),
});

export const orgTreePersonAccessSchema = z.object({
  totals: z.object({
    accounts: z.number(),
    roles: z.number(),
    directPermissions: z.number(),
    inheritedPermissions: z.number(),
    effectivePermissions: z.number(),
    expected: z.number(),
    observed: z.number(),
    ok: z.number(),
    missing: z.number(),
    excess: z.number(),
  }),
  roles: z.array(observedRoleSchema),
  directPermissions: z.array(observedPermissionSchema),
  inheritedPermissions: z.array(observedPermissionSchema),
  effectiveAccess: z.object({
    effectiveAt: z.string(),
    personIsActive: z.boolean(),
    roles: z.array(effectiveTechnicalAccessSchema),
    permissions: z.array(effectiveTechnicalAccessSchema),
  }).nullable(),
});

export const orgTreePersonAgileRawSchema = z.object({
  id: orgTreeEntityIdSchema,
  PersonId: orgTreeEntityIdSchema,
  EmployeeNumber: nullableText,
  PersonDisplayName: nullableText,
  OrganizationUnitName: nullableText,
  PositionName: nullableText,
  TribeId: orgTreeEntityIdSchema.nullish(),
  TribeCode: nullableText,
  TribeName: nullableText,
  SquadId: orgTreeEntityIdSchema.nullish(),
  SquadCode: nullableText,
  SquadName: nullableText,
  ChapterId: orgTreeEntityIdSchema.nullish(),
  ChapterCode: nullableText,
  ChapterName: nullableText,
  GuildId: orgTreeEntityIdSchema.nullish(),
  GuildCode: nullableText,
  GuildName: nullableText,
  AgileRoleId: orgTreeEntityIdSchema.nullish(),
  AgileRoleCode: nullableText,
  AgileRoleName: nullableText,
  StructureType: orgTreeAgileStructureTypeSchema,
  StartDate: nullableDate,
  EndDate: nullableDate,
  Status: z.string(),
});

export const orgTreePersonAgileRawListSchema = z.array(orgTreePersonAgileRawSchema);

export const orgTreePersonAgileAssignmentSchema = z.object({
  id: orgTreeEntityIdSchema,
  personId: orgTreeEntityIdSchema,
  employeeNumber: nullableText,
  personDisplayName: nullableText,
  organizationUnitName: nullableText,
  positionName: nullableText,
  tribeId: orgTreeEntityIdSchema.nullish(),
  tribeCode: nullableText,
  tribeName: nullableText,
  squadId: orgTreeEntityIdSchema.nullish(),
  squadCode: nullableText,
  squadName: nullableText,
  chapterId: orgTreeEntityIdSchema.nullish(),
  chapterCode: nullableText,
  chapterName: nullableText,
  guildId: orgTreeEntityIdSchema.nullish(),
  guildCode: nullableText,
  guildName: nullableText,
  agileRoleId: orgTreeEntityIdSchema.nullish(),
  agileRoleCode: nullableText,
  agileRoleName: nullableText,
  structureType: orgTreeAgileStructureTypeSchema,
  startDate: nullableDate,
  endDate: nullableDate,
  status: z.string(),
});

export type OrgTreePersonProfileDto = z.infer<typeof orgTreePersonProfileSchema>;
export type OrgTreePersonAccountDto = z.infer<typeof orgTreePersonAccountSchema>;
export type OrgTreePersonPositionDto = z.infer<typeof orgTreePersonPositionSchema>;
export type OrgTreePersonLaborRoleDto = z.infer<typeof orgTreePersonLaborRoleSchema>;
export type EffectiveTechnicalAccessDto = z.infer<typeof effectiveTechnicalAccessSchema>;
export type OrgTreePersonAccessDto = z.infer<typeof orgTreePersonAccessSchema>;
export type OrgTreePersonAgileRawDto = z.infer<typeof orgTreePersonAgileRawSchema>;
export type OrgTreePersonAgileAssignmentDto = z.infer<typeof orgTreePersonAgileAssignmentSchema>;
