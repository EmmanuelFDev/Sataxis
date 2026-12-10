import type { TechnicalPlatform, TechnicalPlatformStatus, PersonOption, SaveTechnicalPlatformRequest, TechnicalPlatformCriticality, TechnicalPlatformEnvironment } from '../api/technicalPlatformContracts';
import { responsiblePriorityLabel } from '@/features/responsibles/domain/responsiblePresentation';

export type TechnicalPlatformStatusFilter = 'All' | TechnicalPlatformStatus;
export type TechnicalPlatformSortColumn = 'code' | 'name' | 'type' | 'criticality' | 'technicalOwnerPersonId' | 'functionalOwnerPersonId' | 'securityOwnerPersonId' | 'status' | 'governance';
export type PlatformOwner = 'technical' | 'functional' | 'security';
export interface TechnicalPlatformDraft {
  code: string; name: string; type: string; description: string; criticality: TechnicalPlatformCriticality;
  technicalOwnerPersonId: string; functionalOwnerPersonId: string; securityOwnerPersonId: string;
  environment: TechnicalPlatformEnvironment; status: TechnicalPlatformStatus;
}
export const PLATFORM_TYPE_LABELS: Record<string, string> = {
  Directory: 'Directorio', Database: 'Base de datos', CoreBanking: 'Core bancario',
  Legacy: 'Sistema legado', Application: 'Aplicación', Infrastructure: 'Infraestructura',
};
export function technicalPlatformDraftFrom(platform?: TechnicalPlatform | null): TechnicalPlatformDraft {
  return {
    code: platform?.code ?? '', name: platform?.name ?? '', type: platform?.type ?? 'Application',
    description: platform?.description ?? '', criticality: platform?.criticality ?? 'Medium',
    technicalOwnerPersonId: platform?.technicalOwnerPersonId ?? '',
    functionalOwnerPersonId: platform?.functionalOwnerPersonId ?? '',
    securityOwnerPersonId: platform?.securityOwnerPersonId ?? '',
    environment: platform?.environment ?? 'Production', status: platform?.status ?? 'Active',
  };
}
export function technicalPlatformPayload(draft: TechnicalPlatformDraft): SaveTechnicalPlatformRequest {
  return { ...draft, code: draft.code.trim(), name: draft.name.trim(), type: draft.type.trim(), description: draft.description.trim(),
    technicalOwnerPersonId: draft.technicalOwnerPersonId || null,
    functionalOwnerPersonId: draft.functionalOwnerPersonId || null,
    securityOwnerPersonId: draft.securityOwnerPersonId || null };
}
export function technicalPlatformPayloadFrom(platform: TechnicalPlatform, changes: Partial<SaveTechnicalPlatformRequest> = {}): SaveTechnicalPlatformRequest {
  return { ...technicalPlatformPayload(technicalPlatformDraftFrom(platform)), ...changes };
}
export function technicalPlatformLabel(platform: TechnicalPlatform) { return `${platform.name} · ${platform.code}`; }
export function personLabel(person?: PersonOption | null) {
  return person ? [`${person.firstName} ${person.lastName}`.trim(), person.employeeNumber].filter(Boolean).join(' · ') : 'Sin responsable';
}
export function platformOwnerLabel(platform: TechnicalPlatform, owner: PlatformOwner, people?: Map<string, PersonOption>) {
  const id = platform[`${owner}OwnerPersonId`];
  if (!id) return 'Sin responsable';
  const name = platform[`${owner}OwnerName`];
  const employeeNumber = platform[`${owner}OwnerEmployeeNumber`];
  if (name !== undefined) return [name?.trim(), employeeNumber?.trim()].filter(Boolean).join(' · ') || 'Responsable no disponible';
  return people?.has(id) ? personLabel(people.get(id)) : 'Responsable no disponible';
}
export function criticalityLabel(value: TechnicalPlatformCriticality) { return responsiblePriorityLabel(value) || 'Sin dato'; }
export function platformTypeLabel(value: string) { return PLATFORM_TYPE_LABELS[value] ?? value; }
export function environmentLabel(value: TechnicalPlatformEnvironment) {
  return ({ Production: 'Producción', PreProduction: 'Preproducción', Validacion: 'Validación', Development: 'Desarrollo' } as const)[value];
}
