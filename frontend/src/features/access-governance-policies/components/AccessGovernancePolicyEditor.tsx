import { useContext, useEffect, useState } from 'react';
import isEqual from 'lodash.isequal';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useGovernedResourceState } from '@/shared/governed-operations/useGovernedResourceState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import { useAccessGovernancePolicyCatalogs } from '../hooks/useAccessGovernancePolicyCatalogs';
import { useAccessGovernancePolicyQuery } from '../hooks/useAccessGovernancePolicyQuery';
import {
  accessGovernancePolicyDraftFrom,
  accessGovernancePolicyDraftSchema,
  isGlobalAccessGovernancePolicy,
  type AccessGovernancePolicy,
  type AccessGovernancePolicyDraft,
} from '../domain/accessGovernancePolicyModel';
import { AccessGovernancePolicyForm } from './AccessGovernancePolicyForm';

interface AccessGovernancePolicyEditorProps {
  policyId?: EntityId | null;
  placeholder?: AccessGovernancePolicy;
  onSubmit: (
    draft: AccessGovernancePolicyDraft,
    original?: AccessGovernancePolicy,
  ) => Promise<AccessGovernancePolicy>;
  onClose: () => Promise<boolean>;
  isEditing?: boolean;
  canEdit?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
}

export function AccessGovernancePolicyEditor({
  policyId,
  placeholder,
  onSubmit,
  onClose,
  isEditing,
  canEdit = true,
  onIsEditingChange,
}: AccessGovernancePolicyEditorProps) {
  const query = useAccessGovernancePolicyQuery(policyId, placeholder);
  const fresh = useFreshDetailForEdit(String(policyId ?? ''), query);
  const resource = useGovernedResourceState({ entityType: 'AccessGovernancePolicy', entityId: policyId ?? '', enabled: Boolean(policyId) });
  const blocked = Boolean(policyId) && (resource.isFetching || resource.isError || resource.data.isDeleted
    || resource.data.governedOperations.some(hasActiveGovernedOperationWork));

  if (policyId && (fresh.isLoading || resource.isPending || (!fresh.item && !fresh.isError))) {
    return <DetailPanelLoading message="Cargando política de gobierno..." />;
  }
  if (policyId && (fresh.isError || !fresh.item || resource.isError && resource.dataUpdatedAt === 0)) {
    return <DetailPanelError message="No se pudo cargar la política de gobierno. Es posible que haya sido eliminada." />;
  }

  return (
    <ResolvedAccessGovernancePolicyEditor
      key={policyId ? String(policyId) : 'create'}
      policy={policyId && fresh.item ? { ...fresh.item, creationPending: resource.data.creationPending ?? fresh.item.creationPending } : null}
      operationBlocked={blocked}
      governedOperations={resource.data.governedOperations}
      pendingOperations={resource.data.pendingOperations}
      beginEdit={async (prepare, setEditing) => {
        if (blocked || !canEdit) return false;
        return fresh.beginEdit(value => prepare({ ...value, creationPending: resource.data.creationPending ?? value.creationPending }), setEditing, () => false);
      }}
      onSubmit={onSubmit}
      onClose={onClose}
      isEditing={isEditing}
      canEdit={canEdit}
      onIsEditingChange={onIsEditingChange}
    />
  );
}

function ResolvedAccessGovernancePolicyEditor({
  policy,
  onSubmit,
  onClose,
  isEditing,
  canEdit = true,
  onIsEditingChange,
  beginEdit,
  operationBlocked,
  governedOperations,
  pendingOperations,
}: Omit<AccessGovernancePolicyEditorProps, 'policyId' | 'placeholder'> & {
  policy: AccessGovernancePolicy | null;
  operationBlocked: boolean;
  beginEdit: (prepare: (policy: AccessGovernancePolicy) => void, setEditing: (editing: boolean) => void) => Promise<boolean>;
  governedOperations: readonly GovernedOperationSummary[];
  pendingOperations?: readonly GovernedOperationSummary[];
}) {
  const editSession = useEditBaseline(policy, { isEditing, defaultIsEditing: !policy, onIsEditingChange });
  const baseline = editSession.baseline;
  const [creationSaved, setCreationSaved] = useState(false);
  const resolveReasonPolicy = useModelReasonPolicies('AccessGovernancePolicy');
  const form = useEditableForm<AccessGovernancePolicyDraft>({
    initialValues: accessGovernancePolicyDraftFrom(baseline ?? undefined),
    onSubmit: async draft => {
      if (!canEdit) throw new Error('No tenés permiso para editar esta política.');
      if (operationBlocked) throw new Error('La política tiene un cambio pendiente o no se pudo verificar su estado.');
      const saved = await onSubmit(draft, baseline ?? undefined);
      editSession.acceptSaved(saved);
      if (!policy) setCreationSaved(true);
    },
    confirmSubmission: operationReasonConfirmation(draft => {
      if (!baseline || baseline.creationPending) {
        const creation = resolveReasonPolicy(['Create']);
        return creation && !creation.governed && draft.status === 'Active'
          ? resolveReasonPolicy(['Create', 'Activate']) : creation;
      }
      const { operationReason: _reason, status: _status, ...attributes } = draft;
      const { operationReason: _initialReason, status: _initialStatus, ...initialAttributes } = accessGovernancePolicyDraftFrom(baseline);
      const changed = !isEqual(attributes, initialAttributes);
      if (changed) {
        const update = resolveReasonPolicy(['UpdateAttributes']);
        if (!update || update.governed) return update;
      }
      const operations: ModelReasonOperation[] = [
        ...(changed ? ['UpdateAttributes' as const] : []),
        ...(draft.status !== baseline.status || changed && draft.status === 'Active'
          ? [draft.status === 'Active' ? 'Activate' as const : 'Deactivate' as const] : []),
      ];
      return resolveReasonPolicy(operations);
    },
      draft => draft.operationReason ?? '', (draft, operationReason) => ({ ...draft, operationReason }),
      draft => draft.status === 'Active' && isGlobalAccessGovernancePolicy(draft)
        ? { message: 'La política tiene alcance global. ¿Confirmás guardar esta definición y su activación cuando corresponda?' }
        : undefined),
    schema: accessGovernancePolicyDraftSchema,
    defaultIsEditing: !policy,
    isEditing: editSession.isEditing,
    onIsEditingChange: editSession.onIsEditingChange,
    mode: policy && !policy.creationPending ? 'edit' : 'create',
    registerBeforeClose: false,
  });
  const catalogs = useAccessGovernancePolicyCatalogs(form.formData);
  const prepareEditing = (value: AccessGovernancePolicy) => {
    editSession.prepareEditing(value);
    form.setFormData(accessGovernancePolicyDraftFrom(value));
  };
  useFreshExternalEdit(beginEdit, prepareEditing, () => false);
  const layout = useContext(SplitLayoutContext);

  useEffect(() => {
    layout?.registerBeforeClose(form.isSaving ? async () => false : form.handleCancel);
    return () => layout?.registerBeforeClose(null);
  }, [form.handleCancel, form.isSaving, layout]);

  // Cerrar después de que el formulario haya aceptado la respuesta y liberado el guardado.
  useEffect(() => {
    if (!creationSaved || form.isSaving) return;
    setCreationSaved(false);
    void onClose();
  }, [creationSaved, form.isSaving, onClose]);

  async function close() {
    if (form.isSaving) return;
    if (await form.handleCancel()) await onClose();
  }

  const formContent = (
    <AccessGovernancePolicyForm
      draft={form.formData}
      setDraft={form.setFormData}
      fieldErrors={form.fieldErrors}
      validationAttempt={form.validationAttempt}
      catalogs={catalogs}
      disabled={form.isSaving || operationBlocked || !form.isEditing}
      isCreate={!policy}
      policyId={policy?.id}
      governedOperations={governedOperations}
      pendingOperations={pendingOperations}
    />
  );

  if (policy) {
    return (
      <EditableDetailPanel
        item={policy}
        isEditing={form.isEditing}
        onIsEditingChange={next => {
          if (next) void beginEdit(prepareEditing, form.setIsEditing);
          else form.setIsEditing(false);
        }}
        isSaving={form.isSaving}
        canEdit={canEdit}
        editDisabled={operationBlocked}
        canSave={canEdit && !operationBlocked}
        onSave={() => form.handleSave()}
        onCancel={form.handleCancel}
        saveLabel="Guardar"
        showFooter
      >
        {() => formContent}
      </EditableDetailPanel>
    );
  }

  return (
    <CreateDetailPanel
      onSave={form.handleSave}
      onCancel={() => { void close(); }}
      isSaving={form.isSaving}
      saveLabel="Crear"
    >
      {formContent}
      {/* Previsualización deshabilitada temporalmente hasta redefinir su presentación y propósito. */}
    </CreateDetailPanel>
  );
}
