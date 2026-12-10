import { t } from '../../../utils/display';
import type { CertificationAccessSourceDto } from '@/features/certification-process/domain/certificationExecution.types';

export function certificationAccessLabel(displayName: string, code: string): string {
  const name = displayName.trim();
  const identifier = code.trim();
  if (!name) return identifier;
  return !identifier || name === identifier ? name : `${name} (${identifier})`;
}

export function certificationExplanation(value: string): string {
  // Traduce sólo etiquetas de origen en explicaciones guardadas. Los códigos,
  // referencias externas y la evidencia persistida conservan su valor original.
  return value.replace(/(^|(?:Esperado por |requerido por |definido por |mediante |Política: |Evidencia: |prohibido: |; ))(PlatformConnector|PlatformAccount|FormalPositionRole|FormalContextualRole|FormalAdditionalRole|PersonAgileRoleAssignment|AuthorizedException|ObservedRoleAssignment|ObservedPermissionAssignment|DirectAssignment|LaborRole|AgileRole)(?=:\s)/g,
    (_, prefix: string, source: string) => prefix + t(source));
}

export function certificationExpectedSourceLabel(source: CertificationAccessSourceDto): string {
  const translatedType = t(source.sourceType);
  const typeLabel = !source.sourceType || translatedType === source.sourceType ? 'origen registrado' : translatedType;
  // Algunas capturas guardan el tipo como código de origen. No es un código funcional.
  const code = source.sourceCode === source.sourceType ? '' : source.sourceCode;
  const name = certificationAccessLabel(source.sourceName, code);
  const stateLabel = source.expectedState === 'Required' ? 'Requerido'
    : source.expectedState === 'Allowed' ? 'Permitido'
      : source.expectedState === 'Forbidden' ? 'Prohibido' : 'Estado no informado';
  return `${typeLabel} · ${name} · ${stateLabel}`;
}
