import { z } from 'zod';

export const positionFormSchema = z.object({
  code: z
    .string()
    .trim()
    .min(1, 'El código es obligatorio.')
    .max(64, 'El código no puede superar los 64 caracteres.'),
  name: z
    .string()
    .trim()
    .min(1, 'El nombre es obligatorio.')
    .max(180, 'El nombre no puede superar los 180 caracteres.'),
  description: z.string(),
  criticality: z.string().min(1, 'Debe seleccionar una criticidad.'),
  responsiblePersonId: z.string().uuid().nullish(),
  responsiblePersonName: z.string().nullish(),
  status: z.string().min(1, 'Debe seleccionar un estado.'),
  laborRoleIds: z.array(z.string().uuid()),
  reason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.'),
});

export type PositionFormState = z.infer<typeof positionFormSchema>;
