import { z } from 'zod';
import type { OrgTreeNodeDto, OrgTreeResponseDto } from './orgTreeContracts';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

export const orgTreeEntityIdSchema = z.string().uuid();
export const orgTreeSourceTypeSchema = z.enum(['company', 'organizationUnit']);
export const orgTreeAgileStructureTypeSchema = z.enum(['Tribe', 'Squad', 'Chapter', 'Guild']);

export const orgTreeNodeCountsSchema = z.object({
  units: z.number().optional(),
  persons: z.number().optional(),
  children: z.number().optional(),
}).nullable();

export const orgTreeNodeSchema: z.ZodType<OrgTreeNodeDto, z.ZodTypeDef, unknown> = z.lazy(() =>
  z.object({
    key: z.string().min(1),
    id: orgTreeEntityIdSchema,
    parentKey: z.string().nullable(),
    sourceType: orgTreeSourceTypeSchema,
    type: z.string(),
    typeCode: z.string().nullable(),
    code: z.string(),
    name: z.string(),
    label: z.string(),
    status: z.string(),
    governedOperations: z.array(governedOperationSummarySchema).default([]),
    pendingOperations: z.array(governedOperationSummarySchema).optional(),
    counts: orgTreeNodeCountsSchema,
    children: z.array(orgTreeNodeSchema),
  })
);

export const orgTreeResponseSchema: z.ZodType<OrgTreeResponseDto, z.ZodTypeDef, unknown> = z.object({
  tree: z.array(orgTreeNodeSchema),
});
