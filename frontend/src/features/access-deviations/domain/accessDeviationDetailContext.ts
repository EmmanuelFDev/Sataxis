import type { EntityId } from '@/shared/entityId';

export interface AccessDeviationCertificationContext {
  runId: EntityId;
  itemId: EntityId;
  employeeNumber: string;
  accessDisplayName: string;
  accessCode: string;
  findingType: string;
  justification: string;
  resultTitle: string;
  explanation: string;
  recommendationLabel: string;
  historicalPersonName: string;
  historicalAccountName: string;
  historicalPlatformName: string;
  historicalApplicationName: string;
  historicalRoleName: string;
  historicalPermissionName: string;
}

export function certificationFindingResultLabel(findingType: string): string {
  switch (findingType.trim().toLocaleLowerCase('es-AR')) {
    case 'missing':
    case 'missingrequiredaccess':
      return 'Faltante';
    case 'excess':
    case 'unauthorizedaccess':
      return 'Excedente';
    case 'forbidden':
    case 'forbiddenaccess':
      return 'Prohibido';
    case 'orphan':
    case 'orphanaccount':
      return 'Sin titular identificado';
    case 'unmapped':
    case 'unmappedaccess':
      return 'Sin mapear';
    default:
      return 'Desvío detectado';
  }
}
