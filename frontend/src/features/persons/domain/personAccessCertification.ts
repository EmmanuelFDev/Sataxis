import type { PillVariant } from '@/shared/ui/Pill/Pill';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';

export const CERTIFIED_COMPARISON_LABELS: Record<string, string> = {
  Compliant: 'Correcto',
  Missing: 'Faltante',
  Excess: 'Excesivo',
  Forbidden: SHOW_FORBIDDEN_REFERENCES ? 'Prohibido' : 'Desvío registrado',
  Orphan: SHOW_ORPHAN_REFERENCES ? 'Huérfano' : 'Desvío registrado',
  Unmapped: 'Sin mapear',
  NotApplicable: 'No aplica',
  NotEvaluable: 'No evaluable',
};

export function certifiedComparisonVariant(result: string): PillVariant {
  if (result === 'Compliant') return 'emerald';
  if (result === 'Missing' || result === 'NotEvaluable') return 'amber';
  if (result === 'Excess' || result === 'Forbidden') return 'rose';
  return 'slate';
}
