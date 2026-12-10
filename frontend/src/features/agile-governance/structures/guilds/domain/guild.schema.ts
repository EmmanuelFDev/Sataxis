import { z } from 'zod';
import type { GuildFormValues } from './guild.types';
import { agileEntityReferenceSchema, agileStatusSchema, reasonSchema } from '../../shared/domain/agileStructureFormSupport';

export const guildFormSchema: z.ZodType<GuildFormValues> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(64),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(180),
  description: z.string().max(1000),
  status: agileStatusSchema,
  owner: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione una identidad responsable.'),
  reason: reasonSchema,
});
