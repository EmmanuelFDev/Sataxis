import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';

export interface ActionDisabledState {
  isDisabled: boolean;
  reason?: string;
}

/**
 * Evalúa de forma pura si una acción está deshabilitada según sus límites
 * declarativos (`maxSelections`, `minSelections`, `disabled`) y la cantidad de elementos seleccionados.
 */
export function getActionDisabledState(
  act: SelectionActionOption,
  selectedCount: number
): ActionDisabledState {
  if (act.disabled) {
    return { isDisabled: true, reason: act.disabledTooltip };
  }
  if (typeof act.maxSelections === 'number' && selectedCount > act.maxSelections) {
    return {
      isDisabled: true,
      reason:
        act.disabledTooltip ||
        `Máximo ${act.maxSelections} ${act.maxSelections === 1 ? 'elemento' : 'elementos'}`,
    };
  }
  if (typeof act.minSelections === 'number' && selectedCount < act.minSelections) {
    return {
      isDisabled: true,
      reason:
        act.disabledTooltip ||
        `Mínimo ${act.minSelections} ${act.minSelections === 1 ? 'elemento' : 'elementos'}`,
    };
  }
  return { isDisabled: false };
}
