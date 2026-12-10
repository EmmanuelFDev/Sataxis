import { useState, useCallback, useMemo } from 'react';
import { z } from 'zod';
import type { CompanyForm } from '../domain/types/companyTypes';

/**
 * Esquema canónico Zod para validación del formulario de Empresa.
 * Nombre es el único dato editable obligatorio. Los demás campos admiten vacío.
 */
export const companyFormSchema: z.ZodType<CompanyForm> = z.object({
  name: z
    .string()
    .trim()
    .min(1, 'El nombre de la empresa es obligatorio.')
    .min(2, 'El nombre debe contener al menos 2 caracteres.')
    .max(150, 'El nombre no puede superar los 150 caracteres.'),
  legalName: z
    .string()
    .max(200, 'La razón social no puede superar los 200 caracteres.'),
  taxId: z
    .string()
    .trim()
    .max(30, 'La identificación fiscal no puede superar los 30 caracteres.'),
  description: z
    .string()
    .max(1000, 'La descripción no puede superar los 1000 caracteres.'),
});

export type CompanyFormSchema = z.infer<typeof companyFormSchema>;

/**
 * Hook de validación encapsulado para el formulario de empresa.
 * Administra el estado interno de fieldErrors y expone validación, limpieza y consultas.
 */
export function useCompanyFormValidation() {
  const schema = useMemo(() => companyFormSchema, []);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});

  const validate = useCallback(
    (data: unknown): boolean => {
      const result = schema.safeParse(data);
      if (!result.success) {
        const errors: Record<string, string> = {};
        for (const issue of result.error.errors) {
          const fieldKey = issue.path[0];
          if (fieldKey !== undefined && typeof fieldKey === 'string' && !errors[fieldKey]) {
            errors[fieldKey] = issue.message;
          }
        }
        setFieldErrors(errors);
        return false;
      }
      setFieldErrors({});
      return true;
    },
    [schema]
  );

  const clearFieldError = useCallback((field: string) => {
    setFieldErrors((prev) => {
      if (!prev[field]) return prev;
      const next = { ...prev };
      delete next[field];
      return next;
    });
  }, []);

  const clearErrors = useCallback(() => {
    setFieldErrors({});
  }, []);

  return {
    schema,
    fieldErrors,
    validate,
    clearFieldError,
    clearErrors,
  };
}
