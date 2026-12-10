import type { ComponentType, Dispatch, ReactNode, SetStateAction } from 'react';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useDetailTitle } from '@/shared/ui/SplitLayout/useDetailTitle';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import type { AgileStructureFormComponentProps } from './AgileStructureCreatePanel';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';

export interface AgileStructureEditController<TForm> {
  formData: TForm;
  setFormData: Dispatch<SetStateAction<TForm>>;
  isEditing: boolean;
  setIsEditing: (value: boolean) => void;
  isSaving: boolean;
  fieldErrors: Record<string, string>;
  savePermissionDenied?: boolean;
  handleSave: () => boolean | void | Promise<boolean | void>;
  handleCancel: () => boolean | void | Promise<boolean | void>;
}

export function AgileStructureEditPanel<TDetail extends { id: EntityId; name: string }, TForm>({
  item,
  isLoading,
  isError,
  errorMessage,
  form,
  Form,
  renderForm,
  governedOperations,
  onDelete,
  onStartEditing,
  resource,
}: {
  item: TDetail | null | undefined;
  isLoading: boolean;
  isError: boolean;
  errorMessage: string;
  form: AgileStructureEditController<TForm>;
  Form: ComponentType<AgileStructureFormComponentProps<TForm>>;
  renderForm?: (props: AgileStructureFormComponentProps<TForm>) => ReactNode;
  governedOperations?: GovernedOperationSummary[];
  onDelete?: (item: TDetail) => void;
  onStartEditing?: () => void;
  resource: 'AgileTribe' | 'AgileSquad' | 'AgileChapter' | 'AgileGuild';
}) {
  const permissions = useCatalogPermissions(resource);
  const canEdit = permissions.update || permissions.updateValidity;
  useDetailTitle(item?.id, item?.name);
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
  });
  return (
    <EditableDetailPanel
      item={item}
      isLoading={isLoading}
      isError={isError}
      errorMessage={errorMessage}
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={canEdit && !editState.isBlocked}
      savePermissionDenied={form.savePermissionDenied ?? !canEdit}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación gobernada pendiente' : undefined}
      onIsEditingChange={next => next && onStartEditing ? onStartEditing() : editState.setEditing(next)}
      isSaving={form.isSaving}
      onSave={() => form.savePermissionDenied || !canEdit ? false : editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={permissions.delete ? onDelete : undefined}
      canDelete={!editState.isBlocked}
      deleteTooltip={editState.isBlocked ? 'Eliminación bloqueada por una operación gobernada pendiente' : undefined}
      fillAvailableHeight
    >
      {({ isEditing: activeEditing }) => {
        const renderProps = {
          values: form.formData,
          setValues: form.setFormData,
          isEditing: activeEditing && !editState.isBlocked,
          errors: form.fieldErrors,
        };
        if (renderForm) return renderForm(renderProps);
        return (
          <Form
            values={form.formData}
            setValues={form.setFormData}
            isEditing={activeEditing && !editState.isBlocked}
            errors={form.fieldErrors}
          />
        );
      }}
    </EditableDetailPanel>
  );
}
