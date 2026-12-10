import { Button } from '@/components/ui/button';
import { Loader } from '@/components/ui/Loaders/Loader';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import { useAgileRoleConfigurationDetail } from '../hooks/useAgileRoleConfigurationDetail';
import { useAgileRoleConfigurationUpdateForm } from '../hooks/useAgileRoleConfigurationForm';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { AgileRoleConfigurationForm } from './AgileRoleConfigurationForm';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { useAgileConfigurationPermissions } from '../../shared/hooks/useAgileConfigurationPermissions';

export interface AgileRoleConfigurationEditModalProps {
  open: boolean;
  item: AgileRoleConfigurationSummary;
  onClose: () => void;
}

function EditModalContent({
  item,
  onClose,
}: Omit<AgileRoleConfigurationEditModalProps, 'open'>) {
  const detailQuery = useAgileRoleConfigurationDetail(item);
  const form = useAgileRoleConfigurationUpdateForm(detailQuery.data, { isEditing: true, blockStateChanges: true });
  const permissions = useAgileConfigurationPermissions();
  const permissionDenied = form.savePermissionDenied || !(permissions.update || permissions.activate || permissions.deactivate);
  const governedOperations = detailQuery.data?.governedOperations ?? item.governedOperations;
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
  });

  const handleClose = async () => {
    if (await form.handleCancel()) onClose();
  };

  const handleSave = async () => {
    if (editState.isBlocked || permissionDenied) return;
    if (await form.handleSave()) onClose();
  };

  return (
    <ActionModalLayout
      open
      hasTabs
      modalMinHeight="compact"
      modalHeight="auto"
      modalWidth="medium"
      className="shrink-0"
      bodyClassName="flex flex-col flex-1 min-h-0 overflow-hidden"
      onClose={() => { void handleClose(); }}
      title="Editar configuración técnica"
      subtitle={`${item.agileRoleName} en ${item.structureName}`}
      isSubmitting={form.isSaving}
      footer={(
        <>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={form.isSaving}
            onClick={() => { void handleClose(); }}
          >
            Cancelar
          </Button>
          {!permissionDenied && <Button
            type="button"
            variant="default"
            size="sm"
            disabled={!editState.isEditing || editState.isBlocked || form.isSaving || detailQuery.isLoading || detailQuery.isError}
            onClick={() => { void handleSave(); }}
          >
            Guardar cambios
          </Button>}
        </>
      )}
    >
      {permissionDenied && <p role="status" className="shrink-0 px-4 py-2 text-sm text-secondary-color">
        Ya no tenés permiso para guardar estos cambios. El borrador se conserva.
      </p>}
      {detailQuery.isLoading ? (
        <div className="flex min-h-[420px] items-center justify-center">
          <Loader type="spinner" size={28} withWrapper={false} />
        </div>
      ) : detailQuery.isError || !detailQuery.data ? (
        <div role="alert" className="flex min-h-[180px] items-center justify-center text-sm text-secondary-color">
          No se pudo cargar la composición técnica de la configuración.
        </div>
      ) : (
        <AgileRoleConfigurationForm
          values={form.formData}
          setValues={form.setFormData}
          isEditing={editState.isEditing && !editState.isBlocked}
          isCreate={false}
          baselineStatus={form.baselineStatus}
          lockAgileRole
          governedOperations={governedOperations}
          pendingOperations={detailQuery.data?.pendingOperations ?? item.pendingOperations}
          errors={form.fieldErrors}
        />
      )}
    </ActionModalLayout>
  );
}

export function AgileRoleConfigurationEditModal(props: AgileRoleConfigurationEditModalProps) {
  if (!props.open) return null;

  return (
    <SplitLayoutContext.Provider value={null}>
      <EditModalContent item={props.item} onClose={props.onClose} />
    </SplitLayoutContext.Provider>
  );
}
