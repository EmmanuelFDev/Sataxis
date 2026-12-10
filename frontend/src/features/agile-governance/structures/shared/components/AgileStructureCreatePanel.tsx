import type { ComponentType, Dispatch, SetStateAction } from 'react';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';

export interface AgileStructureFormComponentProps<TForm> {
  values: TForm;
  setValues: Dispatch<SetStateAction<TForm>>;
  isEditing: boolean;
  errors: Record<string, string>;
}

export interface AgileStructureCreateController<TForm> {
  formData: TForm;
  setFormData: Dispatch<SetStateAction<TForm>>;
  isSaving: boolean;
  fieldErrors: Record<string, string>;
  savePermissionDenied?: boolean;
  handleSave: () => boolean | void | Promise<boolean | void>;
}

export function AgileStructureCreatePanel<TForm>({
  form,
  Form,
  onCancel,
}: {
  form: AgileStructureCreateController<TForm>;
  Form: ComponentType<AgileStructureFormComponentProps<TForm>>;
  onCancel: () => void;
}) {
  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      savePermissionDenied={form.savePermissionDenied}
      onSave={form.handleSave}
      onCancel={onCancel}
    >
      <Form
        values={form.formData}
        setValues={form.setFormData}
        isEditing
        errors={form.fieldErrors}
      />
    </CreateDetailPanel>
  );
}
