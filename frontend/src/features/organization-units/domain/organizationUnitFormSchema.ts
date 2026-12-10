import { z } from 'zod';
import {
  organizationUnitEntityIdSchema,
  organizationUnitStatusSchema,
} from '../api/organizationUnitSchemas';

export const organizationUnitFormSchema = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(
    64,
    'El código no puede superar los 64 caracteres.',
  ),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(
    220,
    'El nombre no puede superar los 220 caracteres.',
  ),
  organizationUnitTypeId: organizationUnitEntityIdSchema
    .nullable()
    .refine((value): boolean => value !== null, 'El tipo de unidad es obligatorio.'),
  parentOrganizationUnitId: organizationUnitEntityIdSchema.nullable(),
  companyId: organizationUnitEntityIdSchema.nullable(),
  responsiblePersonId: organizationUnitEntityIdSchema.nullable(),
  status: organizationUnitStatusSchema,
  description: z.string().trim().max(
    1000,
    'La descripción no puede superar los 1000 caracteres.',
  ),
  operationReason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.').optional(),
});

export type OrganizationUnitFormState = z.infer<typeof organizationUnitFormSchema>;
