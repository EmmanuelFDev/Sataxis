import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import type { OrganizationUnitCreateProps } from '../domain/organizationUnitTypes';
import { useOrganizationUnitCreateForm } from '../hooks/useOrganizationUnitCreateForm';
import { OrganizationUnitForm } from './OrganizationUnitForm';

export function OrganizationUnitCreate({ onCreated, onCancel }: OrganizationUnitCreateProps) {
  const form = useOrganizationUnitCreateForm(onCreated);

  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      onSave={form.handleSave}
      onCancel={() => {
        void form.handleCancel().then((confirmed) => {
          if (confirmed) onCancel?.();
        });
      }}
    >
      <OrganizationUnitForm
        formData={form.formData}
        setFormData={form.setFormData}
        isEditing
        isSaving={form.isSaving}
        errors={form.fieldErrors}
        reasonPolicy={form.reasonPolicy}
        selectedPositionIds={form.selectedPositionIds}
        additionalRoleIdsByPositionId={form.additionalRoleIdsByPositionId}
        initialDiscoveredPositions={form.initialDiscoveredPositions}
        onPositionDiscovered={form.onPositionDiscovered}
        onSelectedPositionIdsChange={form.onSelectedPositionIdsChange}
        onAdditionalRolesChange={form.onAdditionalRolesChange}
      />
    </CreateDetailPanel>
  );
}
