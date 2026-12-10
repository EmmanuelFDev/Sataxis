import { z } from 'zod';
import type { AgileRoleFormValues } from './agileRole.types';
import {
  agileStatusSchema,
  agileValiditySchema,
  reasonSchema,
} from '../../structures/shared/domain/agileStructureFormSupport';

export const agileRoleFormSchema: z.ZodType<AgileRoleFormValues> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(64),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(180),
  description: z.string().max(1000),
  status: agileStatusSchema,
  validity: agileValiditySchema,
  reason: reasonSchema,
});
