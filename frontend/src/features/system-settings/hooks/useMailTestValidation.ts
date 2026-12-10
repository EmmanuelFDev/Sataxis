import { useState } from 'react';

export type MailTestField = 'host' | 'fromAddress' | 'recipient';
export type MailTestErrors = Partial<Record<MailTestField, string>>;

export function useMailTestValidation(values: { host: string; fromAddress: string; recipient: string }) {
  const [errors, setErrors] = useState<MailTestErrors>({});

  function clearError(field: MailTestField) {
    setErrors(current => current[field] ? { ...current, [field]: undefined } : current);
  }

  function validate() {
    const next: MailTestErrors = {};
    if (!values.host.trim()) next.host = 'Ingresá el servidor SMTP.';
    if (!values.fromAddress.trim()) next.fromAddress = 'Ingresá la dirección remitente.';
    if (!values.recipient.trim()) next.recipient = 'Ingresá el destinatario de la prueba.';
    else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(values.recipient.trim())) next.recipient = 'Ingresá una dirección de correo válida.';
    setErrors(next);
    return Object.keys(next).length === 0;
  }

  return { errors, clearError, validate };
}
