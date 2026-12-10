import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useSysRoleForm } from '../hooks/useSysRoleForm';
import type { SysRoleRow } from '../sysRolesModel';
import { SysRoleForm } from './SysRoleForm';

export function SysRoleCreate({ onCreated, onCancel }: {
  onCreated: (item: SysRoleRow) => void | Promise<void>;
  onCancel: () => void;
}) {
  const form = useSysRoleForm({ mode: 'create', onSaved: onCreated });
  return (
    <CreateDetailPanel
      saveLabel="Crear rol"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      onSave={form.handleSave}
      onCancel={onCancel}
      fillAvailableHeight
    >
      <SysRoleForm form={form} disabled={form.isSaving} />
    </CreateDetailPanel>
  );
}
