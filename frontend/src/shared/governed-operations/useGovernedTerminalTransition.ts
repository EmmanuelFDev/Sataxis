import { useEffect, useRef } from 'react';
import {
  hasActiveGovernedOperationWork,
  type GovernedOperationSummary,
} from './governedOperationSchema';

export function useGovernedTerminalTransition(
  operations: readonly GovernedOperationSummary[],
  onTerminal: (operation: GovernedOperationSummary) => void | Promise<unknown>,
) {
  const activeOperations = useRef(new Map<string, GovernedOperationSummary>());
  const refreshedTaskIds = useRef(new Set<string>());
  const onTerminalRef = useRef(onTerminal);

  useEffect(() => {
    onTerminalRef.current = onTerminal;
  }, [onTerminal]);

  useEffect(() => {
    const currentTaskIds = new Set(operations.map(operation => operation.taskId));
    for (const operation of operations) {
      if (hasActiveGovernedOperationWork(operation)) {
        refreshedTaskIds.current.delete(operation.taskId);
        activeOperations.current.set(operation.taskId, operation);
        continue;
      }
      if (!activeOperations.current.delete(operation.taskId)
          || refreshedTaskIds.current.has(operation.taskId)) {
        continue;
      }
      refreshedTaskIds.current.add(operation.taskId);
      void onTerminalRef.current(operation);
    }
    for (const [taskId, previousOperation] of activeOperations.current) {
      if (currentTaskIds.has(taskId)) continue;
      activeOperations.current.delete(taskId);
      if (refreshedTaskIds.current.has(taskId)) continue;
      refreshedTaskIds.current.add(taskId);
      void onTerminalRef.current(previousOperation);
    }
  }, [operations]);
}
