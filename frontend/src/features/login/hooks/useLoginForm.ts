import { type FormEvent, useState } from "react";
import { useAuth } from "../../auth/AuthContext";
import { useToastNotification } from "@/shared/hooks/useToastNotification";
import { type LoginFormData, useLoginFormValidation } from "./useLoginFormValidation";

type LoginFieldErrors = Partial<Record<keyof LoginFormData, string>>;

export function useLoginForm() {
  const { login, sessionExpired, currentSysUser } = useAuth();
  const { notifyError } = useToastNotification();
  const validation = useLoginFormValidation();
  const [email, setEmail] = useState(sessionExpired ? currentSysUser?.username ?? '' : '');
  const [password, setPassword] = useState("");
  const [fieldErrors, setFieldErrors] = useState<LoginFieldErrors>({});
  const [isLoading, setIsLoading] = useState(false);

  function updateField(field: keyof LoginFormData, value: string) {
    if (field === "email") setEmail(value);
    else setPassword(value);

    if (!fieldErrors[field]) return;
    const nextData = {
      email: field === "email" ? value : email,
      password: field === "password" ? value : password,
    };
    const nextErrors = validation.getFieldErrors(nextData);
    setFieldErrors((current) => ({ ...current, [field]: nextErrors[field] }));
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    const result = validation.validate({ email, password });
    if (!result.success) {
      setFieldErrors(validation.getFieldErrors({ email, password }));
      return;
    }
    setFieldErrors({});
    setIsLoading(true);
    try {
      await login(result.data.email, result.data.password);
    } catch (err) {
      const msg = err instanceof Error ? err.message : "No se pudo iniciar sesión";
      notifyError(msg, "Error de autenticación");
    } finally {
      setIsLoading(false);
    }
  }

  return {
    email,
    fieldErrors,
    isLoading,
    password,
    setEmail: (value: string) => updateField("email", value),
    setPassword: (value: string) => updateField("password", value),
    submit,
  };
}
