import type { SelectionActionOption } from './SelectionActions.types';
import type { BulkActionDefinition } from './bulkActionTypes';

/**
 * Resuelve de forma pura el conjunto de acciones masivas que están habilitadas
 * para el 100% de los elementos seleccionados (intersección estricta).
 *
 * Si existe al menos un elemento seleccionado que no cumple el predicado `isEligible`
 * de una acción, dicha acción es excluida del conjunto resultante.
 */
export function resolveEligibleBulkActions<T, TId extends string | number = string | number>(
  selectedItems: T[],
  selectedIds: TId[],
  actions: readonly BulkActionDefinition<T, TId>[]
): SelectionActionOption[] {
  if (selectedItems.length === 0 || selectedIds.length === 0) {
    return [];
  }

  const eligibleOptions: SelectionActionOption[] = [];

  for (const action of actions) {
    // Intersección estricta: todos los elementos deben ser elegibles
    const isAllEligible = selectedItems.every((item) => action.isEligible(item));

    if (isAllEligible) {
      const resolvedLabel =
        typeof action.label === 'function'
          ? action.label(selectedItems)
          : action.label;

      const resolvedMessage =
        typeof action.confirmationMessage === 'function'
          ? action.confirmationMessage(selectedItems)
          : action.confirmationMessage;

      eligibleOptions.push({
        id: action.id,
        label: resolvedLabel,
        icon: action.icon,
        variant: action.variant ?? 'default',
        requiresConfirmation: action.requiresConfirmation,
        confirmationMode: action.confirmationMode,
        confirmationTitle: action.confirmationTitle,
        confirmationMessage: resolvedMessage,
        confirmLabel: action.confirmLabel,
        onClick: action.requiresConfirmation
          ? undefined
          : () => void action.onExecute(selectedItems, selectedIds),
        onConfirm: action.requiresConfirmation
          ? () => void action.onExecute(selectedItems, selectedIds)
          : undefined,
      });
    }
  }

  return eligibleOptions;
}
