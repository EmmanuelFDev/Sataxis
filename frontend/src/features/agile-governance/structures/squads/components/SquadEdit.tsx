import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import { AgileStructureEditPanel } from '../../shared/components/AgileStructureEditPanel';
import type { SquadDetail } from '../domain/squad.types';
import { useSquadQuery } from '../hooks/useSquadQuery';
import { useSquadUpdate } from '../hooks/useSquadForm';
import { SquadForm } from './SquadForm';

interface SquadEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: SquadDetail) => void;
}

export function SquadEdit({ id, isEditing, onIsEditingChange, onDelete }: SquadEditProps) {
  const query = useSquadQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  const form = useSquadUpdate(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = query.data?.governedOperations ?? [];
  return (
    <AgileStructureEditPanel
      resource="AgileSquad"
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la Squad. Es posible que haya sido eliminada."
      form={form}
      onStartEditing={() => { void fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)); }}
      Form={SquadForm}
      renderForm={props => (
        <SquadForm
          {...props}
          configurationContext={query.data ? {
            id: query.data.id,
            code: query.data.code,
            name: query.data.name,
            structureType: 'Squad',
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
