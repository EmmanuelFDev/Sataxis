import { useState } from 'react';

export type SplitPanelMode = 'none' | 'view' | 'edit' | 'create';

export function useSplitPanel<T = any>(initialMode: SplitPanelMode = 'none', initialSelected: T | null = null) {
  const [selected, setSelected] = useState<T | null>(initialSelected);
  const [mode, setMode] = useState<SplitPanelMode>(initialMode);

  const openView = (item: T) => {
    setSelected(item);
    setMode('view');
  };

  const openEdit = (item: T) => {
    setSelected(item);
    setMode('edit');
  };

  const openCreate = () => {
    setSelected(null);
    setMode('create');
  };

  const close = () => {
    setSelected(null);
    setMode('none');
  };

  const setIsEditing = (editing: boolean) => {
    if (editing) {
      if (selected) setMode('edit');
    } else {
      if (selected) setMode('view');
    }
  };

  return {
    selected,
    mode,
    isViewing: mode === 'view',
    isEditing: mode === 'edit',
    isCreating: mode === 'create',
    isOpen: mode !== 'none',
    openView,
    openEdit,
    openCreate,
    close,
    setIsEditing,
    setSelected,
  };
}
