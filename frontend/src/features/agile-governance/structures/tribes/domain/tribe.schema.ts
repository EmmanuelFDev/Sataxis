import { z } from 'zod';
import type { TribeFormValues } from './tribe.types';
import {
  agileStatusSchema,
  agileValiditySchema,
  agileEntityReferenceSchema,
  entityIdSchema,
  reasonSchema,
} from '../../shared/domain/agileStructureFormSupport';

export const tribeFormSchema: z.ZodType<TribeFormValues> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(64),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(160),
  description: z.string().max(1000),
  status: agileStatusSchema,
  owner: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione una identidad responsable.'),
  sponsorOrganizationUnit: agileEntityReferenceSchema.nullable(),
  businessProcessIds: z.array(entityIdSchema).max(500),
  validity: agileValiditySchema,
  reason: reasonSchema,
});
