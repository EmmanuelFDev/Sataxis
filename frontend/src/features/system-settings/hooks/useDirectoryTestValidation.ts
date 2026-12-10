import { useState } from 'react';

export type DirectoryTestField = 'connectionId' | 'searchBaseDn';
export type DirectoryTestErrors = Partial<Record<DirectoryTestField, string>>;

export function useDirectoryTestValidation(values: { connectionId: string; searchBaseDn: string }) {
  const [errors, setErrors] = useState<DirectoryTestErrors>({});
  function clearError(field: DirectoryTestField) {
    setErrors(current => current[field] ? { ...current, [field]: undefined } : current);
  }
  function validate() {
    const next: DirectoryTestErrors = {};
    if (!values.connectionId.trim()) next.connectionId = 'Seleccioná una Conexión Técnica AD.';
    if (!values.searchBaseDn.trim()) next.searchBaseDn = 'Ingresá la Base DN de búsqueda de usuarios.';
    setErrors(next);
    return Object.keys(next).length === 0;
  }
  return { errors, clearError, validate };
}
