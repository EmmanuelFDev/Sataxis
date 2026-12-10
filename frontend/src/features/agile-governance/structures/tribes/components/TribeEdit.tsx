import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import { AgileStructureEditPanel } from '../../shared/components/AgileStructureEditPanel';
import type { TribeDetail } from '../domain/tribe.types';
import { useTribeQuery } from '../hooks/useTribeQuery';
import { useTribeUpdate } from '../hooks/useTribeForm';
import { TribeForm } from './TribeForm';

export function TribeEdit({
  id,
  isEditing,
  onIsEditingChange,
  onDelete,
}: {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: TribeDetail) => void;
}) {
  const query = useTribeQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  const form = useTribeUpdate(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = query.data?.governedOperations ?? [];
  return (
    <AgileStructureEditPanel
      resource="AgileTribe"
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la Tribe. Es posible que haya sido eliminada."
      form={form}
      onStartEditing={() => { void fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)); }}
      Form={TribeForm}
      renderForm={props => (
        <TribeForm
          {...props}
          configurationContext={query.data ? {
            id: query.data.id,
            code: query.data.code,
            name: query.data.name,
            structureType: 'Tribe',
          } : undefined}
          canManageConfigurations={!governedOperations.some(hasActiveGovernedOperationWork)}
          governedOperations={governedOperations}
          pendingOperations={query.data?.pendingOperations}
        />
      )}
      governedOperations={governedOperations}
      onDelete={onDelete}
    />
  );
}
