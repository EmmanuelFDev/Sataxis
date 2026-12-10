import { z } from 'zod';
import {
  costCenterEntityIdSchema,
  costCenterStatusSchema,
  personSummarySchema,
} from '../api/costCenterSchemas';

export const costCenterFormSchema = z.object({
  code: z
    .string()
    .trim()
    .min(1, 'El código es obligatorio.')
    .max(64, 'El código no puede superar los 64 caracteres.'),
  name: z
    .string()
    .trim()
    .min(1, 'El nombre es obligatorio.')
    .max(160, 'El nombre no puede superar los 160 caracteres.'),
  companyId: costCenterEntityIdSchema.nullable(),
  status: costCenterStatusSchema,
  selectedPersonIds: z.array(costCenterEntityIdSchema),
  selectedPersons: z.array(personSummarySchema),
  operationReason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.').optional(),
});

export type CostCenterFormState = z.infer<typeof costCenterFormSchema>;
