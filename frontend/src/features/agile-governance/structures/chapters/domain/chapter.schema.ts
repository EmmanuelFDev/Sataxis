import { z } from 'zod';
import type { ChapterFormValues } from './chapter.types';
import { agileEntityReferenceSchema, agileStatusSchema, reasonSchema } from '../../shared/domain/agileStructureFormSupport';

export const chapterFormSchema: z.ZodType<ChapterFormValues> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(64),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(180),
  description: z.string().max(1000),
  status: agileStatusSchema,
  owner: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione una identidad responsable.'),
  reason: reasonSchema,
});
