import { Loader } from '@/components/ui/Loaders/Loader';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useSysUserForm } from '../hooks/useSysUserForm';
import { useSysUserFormDependencies } from '../hooks/useSysUserFormDependencies';
import type { SysUser, SysUserFormDependencies } from '../domain/sysUserTypes';
import { SysUserForm } from './SysUserForm';

export function SysUserCreate({ onCreated, onCancel }: {
  onCreated: (item: SysUser) => void | Promise<void>;
  onCancel: () => void;
}) {
  const dependencies = useSysUserFormDependencies();
  if (dependencies.isLoading) {
    return <CreateDetailPanel onCancel={onCancel} showFooter={false}><Loader /></CreateDetailPanel>;
  }
  if (!dependencies.data) {
    return (
      <CreateDetailPanel onCancel={onCancel} showFooter={false}>
        <p className="text-sm text-red-600">No se pudieron cargar los grupos y roles disponibles.</p>
      </CreateDetailPanel>
    );
  }
  return <LoadedSysUserCreate dependencies={dependencies.data} onCreated={onCreated} onCancel={onCancel} />;
}

function LoadedSysUserCreate({ dependencies, onCreated, onCancel }: {
  dependencies: SysUserFormDependencies;
  onCreated: (item: SysUser) => void | Promise<void>;
  onCancel: () => void;
}) {
  const form = useSysUserForm({ mode: 'create', dependencies, onSaved: onCreated });
  return (
    <CreateDetailPanel
      saveLabel="Crear usuario"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      onSave={form.handleSave}
      onCancel={onCancel}
      fillAvailableHeight
    >
      <SysUserForm form={form} dependencies={dependencies} disabled={form.isSaving} />
    </CreateDetailPanel>
  );
}
