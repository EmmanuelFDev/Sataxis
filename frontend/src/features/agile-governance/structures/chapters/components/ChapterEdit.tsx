import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import { AgileStructureEditPanel } from '../../shared/components/AgileStructureEditPanel';
import type { ChapterDetail } from '../domain/chapter.types';
import { useChapterQuery } from '../hooks/useChapterQuery';
import { useChapterUpdate } from '../hooks/useChapterForm';
import { ChapterForm } from './ChapterForm';

interface ChapterEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: ChapterDetail) => void;
}

export function ChapterEdit({ id, isEditing, onIsEditingChange, onDelete }: ChapterEditProps) {
  const query = useChapterQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  const form = useChapterUpdate(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = query.data?.governedOperations ?? [];
  return (
    <AgileStructureEditPanel
      resource="AgileChapter"
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar el Chapter. Es posible que haya sido eliminado."
      form={form}
      onStartEditing={() => { void fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)); }}
      Form={ChapterForm}
      renderForm={props => (
        <ChapterForm
          {...props}
          configurationContext={query.data ? {
            id: query.data.id,
            code: query.data.code,
            name: query.data.name,
            structureType: 'Chapter',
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
