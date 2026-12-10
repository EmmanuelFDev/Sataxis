import { useCallback, useMemo } from "react";
import { z } from "zod";

export const loginFormSchema = z.object({
  email: z
    .string()
    .trim()
    .min(1, "Ingrese usuario o correo.")
    .max(100, "El usuario o correo no puede superar 100 caracteres."),
  password: z
    .string()
    .min(1, "Ingrese la contraseña.")
    .min(8, "La contraseña debe contener al menos 8 caracteres.")
    .max(128, "La contraseña no puede superar 128 caracteres."),
});

export type LoginFormData = z.infer<typeof loginFormSchema>;

export function useLoginFormValidation() {
  const schema = useMemo(() => loginFormSchema, []);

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
      return result.error.errors[0]?.message ?? "Error de validación";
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
        if (fieldKey !== undefined && typeof fieldKey === "string" && !errors[fieldKey]) {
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
