import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import type { EntityId } from '@/shared/entityId';
import type { OrganizationUnitTypeFormState } from '../types/organizationUnitType.types';

export const organizationUnitTypeFormSchema: z.ZodType<OrganizationUnitTypeFormState> = z.object({
  code: z
    .string()
    .trim()
    .min(1, 'El código es obligatorio.')
    .max(64, 'El código no puede superar los 64 caracteres.'),
  name: z
    .string()
    .trim()
    .min(1, 'El nombre es obligatorio.')
    .max(120, 'El nombre no puede superar los 120 caracteres.'),
  description: z.string().max(1000, 'La descripción no puede superar los 1000 caracteres.'),
  companyId: z.custom<EntityId>(
    (value) => typeof value === 'string' && z.string().uuid().safeParse(value).success,
    'La empresa seleccionada no tiene un identificador válido.'
  ).nullable(),
  status: z.enum(['Active', 'Inactive']),
  operationReason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.').optional(),
});

export function useOrganizationUnitTypeValidation() {
  const schema = useMemo(() => organizationUnitTypeFormSchema, []);

  const validate = useCallback(
    (data: unknown) => {
      return schema.safeParse(data);
    },
    [schema]
  );

  const getFirstErrorMessage = useCallback(
    (data: unknown): string | null => {
      const result = schema.safeParse(data);
      if (result.success) return null;
      return result.error.errors[0]?.message ?? 'Error de validación';
    },
    [schema]
  );

  const getFieldErrors = useCallback(
    (data: unknown): Record<string, string> => {
      const result = schema.safeParse(data);
      if (result.success) return {};
      const errors: Record<string, string> = {};
      for (const issue of result.error.errors) {
        const fieldKey = issue.path[0];
        if (fieldKey !== undefined && typeof fieldKey === 'string' && !errors[fieldKey]) {
          errors[fieldKey] = issue.message;
        }
      }
      return errors;
    },
    [schema]
  );

  return {
    schema,
    validate,
    getFirstErrorMessage,
    getFieldErrors,
  };
}
