import { createContext, useContext, useEffect } from 'react';
import { type GovernedOperationSummary } from './governedOperationSchema';
import { useGovernedTerminalTransition } from './useGovernedTerminalTransition';

export const GovernedOperationFeedbackContext = createContext<(
  operations: readonly GovernedOperationSummary[], terminalTaskIds?: readonly string[],
) => void>(() => {});

/** Registra operaciones activas conocidas por la vista; el proveedor delimita sesión y navegación. */
export function useWatchGovernedOperationFeedback(operations: readonly GovernedOperationSummary[]) {
  const watch = useContext(GovernedOperationFeedbackContext);
  useGovernedTerminalTransition(operations, operation => watch([], [operation.taskId]));
  useEffect(() => { watch(operations); }, [watch, operations]);
}
