import { useState, useCallback, useMemo, FormEvent } from "react";

export interface UseFormOptions<T extends Record<string, any>> {
  initialValues: T;
  onSubmit: (values: T) => void | Promise<void>;
  onNoChanges?: () => void;
}

export function useForm<T extends Record<string, any>>({
  initialValues,
  onSubmit,
  onNoChanges,
}: UseFormOptions<T>) {
  const [values, setValues] = useState<T>(initialValues);

  // Comparación de estado sucio (isDirty) contra valores iniciales
  const isDirty = useMemo(() => {
    return Object.keys(initialValues).some((key) => {
      const initial = initialValues[key] ?? "";
      const current = values[key] ?? "";
      return initial !== current;
    });
  }, [initialValues, values]);

  const setFieldValue = useCallback((field: keyof T, value: any) => {
    setValues((prev) => ({
      ...prev,
      [field]: value,
    }));
  }, []);

  const reset = useCallback(() => {
    setValues(initialValues);
  }, [initialValues]);

  const handleSubmit = useCallback(
    (e?: FormEvent) => {
      if (e) e.preventDefault();
      if (!isDirty) {
        if (onNoChanges) {
          onNoChanges();
        }
        return;
      }
      onSubmit(values);
    },
    [isDirty, onNoChanges, onSubmit, values]
  );

  return {
    values,
    setValues,
    setFieldValue,
    isDirty,
    reset,
    handleSubmit,
  };
}

export default useForm;
