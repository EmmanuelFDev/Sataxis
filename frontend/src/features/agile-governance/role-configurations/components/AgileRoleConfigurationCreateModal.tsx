import { useMemo } from 'react';
import { Button } from '@/components/ui/button';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import type { AgileEntityReference } from '../../shared/domain/agileCommon.types';
import { EMPTY_AGILE_ROLE_CONFIGURATION_FORM } from '../domain/agileRoleConfiguration.mappers';
import { useAgileRoleConfigurationCreateForm } from '../hooks/useAgileRoleConfigurationForm';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { AgileRoleConfigurationForm } from './AgileRoleConfigurationForm';

export interface AgileRoleConfigurationCreateModalProps {
  open: boolean;
  role: AgileEntityReference;
  onClose: () => void;
  onCreated?: () => void;
}

function CreateModalContent({
  role,
  onClose,
  onCreated,
}: Omit<AgileRoleConfigurationCreateModalProps, 'open'>) {
  const initialValues = useMemo(() => ({
    ...EMPTY_AGILE_ROLE_CONFIGURATION_FORM,
    validity: { ...EMPTY_AGILE_ROLE_CONFIGURATION_FORM.validity },
    technicalRoles: [],
    technicalPermissions: [],
    agileRole: role,
  }), [role]);

  const form = useAgileRoleConfigurationCreateForm(() => {
    onCreated?.();
    onClose();
  }, initialValues, { blockStateChanges: true });

  const handleClose = async () => {
    if (await form.handleCancel()) onClose();
  };

  return (
    <ActionModalLayout
      open
      hasTabs
      modalHeight="compact"
      modalWidth="medium"
      className="shrink-0"
      bodyClassName="flex flex-col flex-1 min-h-0 overflow-hidden"
      onClose={() => { void handleClose(); }}
      title={(
        <div className="flex flex-col gap-0.5">
          <h3 className="text-base font-semibold text-primary-color">
            {role.name} por estructura
          </h3>
        </div>
      )}
      subtitle="Cada relación define qué Rol Agile puede asignarse y qué Roles Técnicos o Permisos Técnicos aporta sólo dentro de esa estructura."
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
          {!form.savePermissionDenied && <Button
            type="button"
            variant="default"
            size="sm"
            disabled={form.isSaving}
            onClick={() => { void form.handleSave(); }}
          >
            Asignar
          </Button>}
        </>
      )}
    >
      {form.savePermissionDenied && <p role="status" className="shrink-0 px-4 py-2 text-sm text-secondary-color">
        Ya no tenés permiso para asignar con estos cambios. El borrador se conserva.
      </p>}
      <AgileRoleConfigurationForm
        values={form.formData}
        setValues={form.setFormData}
        isEditing
        isCreate
        lockAgileRole
        errors={form.fieldErrors}
      />
    </ActionModalLayout>
  );
}

export function AgileRoleConfigurationCreateModal(props: AgileRoleConfigurationCreateModalProps) {
  if (!props.open) return null;

  return (
    <SplitLayoutContext.Provider value={null}>
      <CreateModalContent
        role={props.role}
        onClose={props.onClose}
        onCreated={props.onCreated}
      />
    </SplitLayoutContext.Provider>
  );
}
