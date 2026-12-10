import { useCallback, useMemo } from 'react';
import {
  hasActiveGovernedOperationWork,
  type GovernedOperationSummary,
} from './governedOperationSchema';

export function useGovernedEditState({
  operations,
  isEditing,
  onEditingChange,
  additionallyBlocked = false,
}: {
  operations: readonly GovernedOperationSummary[] | undefined;
  isEditing: boolean;
  onEditingChange: (value: boolean) => void;
  additionallyBlocked?: boolean;
}) {
  const activeOperations = useMemo(
    () => operations?.filter(hasActiveGovernedOperationWork) ?? [],
    [operations],
  );
  // La API compara los campos al guardar. Las demás acciones siguen bloqueadas.
  const isBlocked = additionallyBlocked || activeOperations.some(operation => !operation.allowsProfileEdit);

  const setEditing = useCallback((value: boolean) => {
    if (!value || !isBlocked) onEditingChange(value);
  }, [isBlocked, onEditingChange]);

  const guard = useCallback(async <T,>(action: () => T | Promise<T>) => {
    if (isBlocked) return false;
    return action();
  }, [isBlocked]);

  return {
    activeOperations,
    isBlocked,
    // El bloqueo impide mutar; no autoriza descartar el borrador ni su versión.
    isEditing,
    setEditing,
    guard,
  } as const;
}
