import { useState } from 'react';

export type EntityDialogMode = 'closed' | 'create' | 'edit' | 'view';

export function useEntityDialog<TRecord>() {
  const [mode, setMode] = useState<EntityDialogMode>('closed');
  const [record, setRecord] = useState<TRecord | null>(null);

  function openCreate() {
    setRecord(null);
    setMode('create');
  }

  function openEdit(selected: TRecord) {
    setRecord(selected);
    setMode('edit');
  }

  function openView(selected: TRecord) {
    setRecord(selected);
    setMode('view');
  }

  function close() {
    setMode('closed');
    setRecord(null);
  }

  return { mode, record, openCreate, openEdit, openView, close };
}
