import { z } from 'zod';

export const laborRoleFormSchema = z.object({
  code: z
    .string()
    .trim()
    .min(1, 'El código es obligatorio.')
    .max(50, 'El código no puede superar los 50 caracteres.'),
  name: z
    .string()
    .trim()
    .min(1, 'El nombre es obligatorio.')
    .max(100, 'El nombre no puede superar los 100 caracteres.'),
  description: z.string(),
  criticality: z.string().min(1, 'Debe seleccionar una criticidad.'),
  status: z.string().min(1, 'Debe seleccionar un estado.'),
  technicalRoleIds: z.array(z.string().uuid()),
  technicalPermissionIds: z.array(z.string().uuid()),
  reason: z.string(),
});

export type LaborRoleFormState = z.infer<typeof laborRoleFormSchema>;
