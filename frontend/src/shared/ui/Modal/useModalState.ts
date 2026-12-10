import { useState, useCallback } from 'react';

export function useModalState<T = string>(initialValue: T | null = null) {
  const [selected, setSelected] = useState<T | null>(initialValue);

  const open = useCallback((item: T) => {
    setSelected(item);
  }, []);

  const close = useCallback(() => {
    setSelected(null);
  }, []);

  return {
    isOpen: selected !== null,
    selected,
    open,
    close,
    setSelected,
  };
}

export default useModalState;
