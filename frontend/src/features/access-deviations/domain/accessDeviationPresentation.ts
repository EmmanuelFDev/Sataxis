import { riskClass, t } from "../../../utils/display";
import { formatUtcInSystemTimeZone } from "../../../services/systemTimeZone";
import type { AccessDeviation } from './accessDeviationTypes';

/** En el seguimiento operativo se identifica el caso; cada detección conserva su número histórico. */
export function accessDeviationTitle(deviation: Pick<AccessDeviation, 'caseNumber' | 'deviationNumber'>): string {
  return deviation.caseNumber?.trim() || deviation.deviationNumber.trim();
}
export function formatDeviationDate(value: string | null | undefined, timeZone: string): string {
  return value ? formatUtcInSystemTimeZone(value, timeZone) : 'Sin dato';
}

export function translateDeviationValue(value: string | null | undefined): string {
  return t(value);
}

/** Compatibilidad temporal para la tabla anterior; el catálogo activo usa CriticidadIndicator. */
export function deviationRiskClass(value: string | null | undefined): string {
  return riskClass(value);
}
