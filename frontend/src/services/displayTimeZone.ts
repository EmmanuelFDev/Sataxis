import { useSystemTimeZone } from './systemTimeZone';

/** Zona de lectura de eventos. No modifica la zona de negocio usada para programar tareas. */
export function resolveDisplayTimeZone(systemIanaId = 'UTC', browserIanaId?: string): string {
  try {
    const candidate = browserIanaId ?? Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (candidate) {
      new Intl.DateTimeFormat('es-AR', { timeZone: candidate }).format(0);
      return candidate;
    }
  } catch {
    // Algunos navegadores no informan una zona IANA válida.
  }
  return systemIanaId || 'UTC';
}

export function useDisplayTimeZone(): string {
  const systemTimeZone = useSystemTimeZone();
  return resolveDisplayTimeZone(systemTimeZone.data?.ianaId);
}
