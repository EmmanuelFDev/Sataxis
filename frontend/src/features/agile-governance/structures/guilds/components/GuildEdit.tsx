import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import { AgileStructureEditPanel } from '../../shared/components/AgileStructureEditPanel';
import type { GuildDetail } from '../domain/guild.types';
import { useGuildQuery } from '../hooks/useGuildQuery';
import { useGuildUpdate } from '../hooks/useGuildForm';
import { GuildForm } from './GuildForm';

interface GuildEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: GuildDetail) => void;
}

export function GuildEdit({
  id,
  isEditing,
  onIsEditingChange,
  onDelete,
}: GuildEditProps) {
  const query = useGuildQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  const form = useGuildUpdate(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = query.data?.governedOperations ?? [];
  return (
    <AgileStructureEditPanel
      resource="AgileGuild"
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la Guild. Es posible que haya sido eliminada."
      form={form}
      onStartEditing={() => { void fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)); }}
      Form={GuildForm}
      renderForm={props => (
        <GuildForm
          {...props}
          configurationContext={query.data ? {
            id: query.data.id,
            code: query.data.code,
            name: query.data.name,
            structureType: 'Guild',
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
