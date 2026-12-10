import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import type { LabItemFormState } from '../types/labItem.types';

/**
 * Esquema Zod canónico para validación de LabItem (alta y edición).
 */
export const labItemFormSchema: z.ZodType<LabItemFormState> = z.object({
  title: z
    .string()
    .trim()
    .min(1, 'El título es obligatorio.')
    .max(120, 'El título no puede superar los 120 caracteres.'),
  subtitle: z
    .string()
    .max(200, 'El subtítulo no puede superar los 200 caracteres.'),
  description: z
    .string()
    .max(1000, 'La descripción no puede superar los 1000 caracteres.'),
  priority: z.enum(['Alta', 'Media', 'Baja'] as const, {
    required_error: 'La prioridad es obligatoria.',
  }),
  badge: z.string().min(1, 'La categoría es obligatoria.'),
  notifyTeam: z.boolean(),
  isCritical: z.boolean(),
  selectedPeopleIds: z.array(z.string()),
  selectedOrgIds: z.array(z.string()),
  selectedDualIds: z.array(z.string()),
});

export type LabItemFormSchema = z.infer<typeof labItemFormSchema>;

/**
 * Hook de validación reutilizable con Zod para el formulario de LabItem.
 * Centraliza la validación tanto para los flujos de alta como de edición.
 */
export function useLabItemValidation() {
  const schema = useMemo(() => labItemFormSchema, []);

  const validate = useCallback((data: unknown) => {
    return schema.safeParse(data);
  }, [schema]);

  const getFirstErrorMessage = useCallback((data: unknown): string | null => {
    const result = schema.safeParse(data);
    if (result.success) return null;
    return result.error.errors[0]?.message ?? 'Error de validación';
  }, [schema]);

  return {
    schema,
    validate,
    getFirstErrorMessage,
  };
}
