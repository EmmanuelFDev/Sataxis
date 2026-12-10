import { z } from 'zod';
import type { SquadFormValues } from './squad.types';
import {
  agileEntityReferenceSchema,
  agileStatusSchema,
  agileValiditySchema,
  reasonSchema,
} from '../../shared/domain/agileStructureFormSupport';

export const squadFormSchema: z.ZodType<SquadFormValues> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(64),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(180),
  objective: z.string().max(1200),
  status: agileStatusSchema,
  tribe: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione una Tribe.'),
  productOwner: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione un Product Owner.'),
  technicalLead: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione un líder técnico.'),
  functionalOwner: agileEntityReferenceSchema.nullable(),
  validity: agileValiditySchema,
  reason: reasonSchema,
});
