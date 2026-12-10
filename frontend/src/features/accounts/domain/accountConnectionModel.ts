import type { PillVariant } from '@/shared/ui/Pill/Pill';

export function externalAccountIdTypeLabel(type: string | null | undefined): string {
  switch (type) {
    case 'SqlDatabasePrincipal': return 'Identidad de base de datos SQL';
    case 'SqlTableKey': return 'Clave de tabla SQL';
    case 'ExternalId': return 'Identificador externo';
    case 'Login': return 'Nombre de inicio de sesión';
    default: return type || 'No informado';
  }
}

export function accountConnectionResolutionLabel(status: string): string {
  const labels: Record<string, string> = {
    PendingResolution: 'Pendiente de resolver identidad',
    NameMatched: 'Coincidencia por nombre',
    Verified: 'Verificada',
    NaturalKeyVerified: 'Verificada por clave natural',
    Conflict: 'En conflicto',
    NotFound: 'No encontrada',
    Recreated: 'Recreada',
    TechnicalError: 'Error técnico',
  };
  return labels[status] ?? (status ? `Estado no reconocido (${status})` : 'Sin estado registrado');
}

export function accountConnectionResolutionVariant(status: string): PillVariant {
  if (status === 'Verified' || status === 'NaturalKeyVerified') {
    return 'emerald';
  }
  if (status === 'NameMatched' || status === 'Recreated') return 'blue';
  if (status === 'Conflict' || status === 'NotFound' || status === 'TechnicalError') {
    return 'rose';
  }
  return 'amber';
}
