import { Loader } from '@/components/ui/Loaders/Loader';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useSysGroupForm } from '../hooks/useSysGroupForm';
import { useSysGroupFormDependencies } from '../hooks/useSysGroupFormDependencies';
import type { SysGroup, SysGroupFormDependencies } from '../sysGroupTypes';
import { SysGroupForm } from './SysGroupForm';

export function SysGroupCreate({ onCreated, onCancel }: {
  onCreated: (item: SysGroup) => void | Promise<void>;
  onCancel: () => void;
}) {
  const dependencies = useSysGroupFormDependencies();
  if (dependencies.isLoading) {
    return <CreateDetailPanel onCancel={onCancel} showFooter={false}><Loader /></CreateDetailPanel>;
  }
  if (!dependencies.data) {
    return (
      <CreateDetailPanel onCancel={onCancel} showFooter={false}>
        <p className="text-sm text-red-600">No se pudieron cargar los roles disponibles.</p>
      </CreateDetailPanel>
    );
  }
  return <LoadedSysGroupCreate dependencies={dependencies.data} onCreated={onCreated} onCancel={onCancel} />;
}

function LoadedSysGroupCreate({ dependencies, onCreated, onCancel }: {
  dependencies: SysGroupFormDependencies;
  onCreated: (item: SysGroup) => void | Promise<void>;
  onCancel: () => void;
}) {
  const form = useSysGroupForm({ mode: 'create', dependencies, onSaved: onCreated });
  return (
    <CreateDetailPanel
      saveLabel="Crear grupo"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      onSave={form.handleSave}
      onCancel={onCancel}
      fillAvailableHeight
    >
      <SysGroupForm form={form} dependencies={dependencies} disabled={form.isSaving} />
    </CreateDetailPanel>
  );
}
