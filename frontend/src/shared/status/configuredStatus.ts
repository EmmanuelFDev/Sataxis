export function isActiveConfiguredStatus(status: unknown) {
  const value = String(status ?? '').trim().toLocaleLowerCase('es-AR');
  return value === 'active' || value === 'activo' || value === 'temporal';
}

export function canToggleConfiguredStatus(status: unknown) {
  const value = String(status ?? '').trim().toLocaleLowerCase('es-AR');
  return value === 'active' || value === 'activo' || value === 'inactive' || value === 'inactivo';
}

export function configuredStatusActionLabel(status: unknown): 'Activar' | 'Desactivar' {
  return isActiveConfiguredStatus(status) ? 'Desactivar' : 'Activar';
}

export function configuredStatusFeedback(entity: string, activate: boolean, pending: boolean) {
  if (pending) return `Se solicitó ${activate ? 'activar' : 'desactivar'} ${entity}.`;
  return `Se cambió el estado configurado de ${entity} a ${activate ? 'Activo' : 'Inactivo'}.`;
}
