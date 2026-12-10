import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useEffect, useMemo, useRef, useState } from 'react';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import isEqual from 'lodash.isequal';
import type { EntityId } from '@/shared/entityId';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import type { SoDRule, SoDRuleTableRow } from '../api/sodRuleContracts';
import { sodRuleDraftFrom, type SoDRuleDraft } from '../domain/sodRuleModel';
import { useSoDRuleDetailQuery } from '../hooks/useSoDRuleDetailQuery';
import { useSoDRuleMutations } from '../hooks/useSoDRuleMutations';
import { useSoDRuleValidation } from '../hooks/useSoDRuleValidation';
import { SoDRuleForm } from './SoDRuleForm';

interface SoDRuleEditorProps {
  id?: EntityId | null;
  initialRule?: SoDRuleTableRow | null;
  creating?: boolean;
  isEditing?: boolean;
  onIsEditingChange?: (editing: boolean) => void;
  onClose: () => void;
}

const ignoreEditingChange = () => undefined;

export function SoDRuleEditor({
  id,
  initialRule,
  creating = false,
  isEditing = false,
  onIsEditingChange,
  onClose,
}: SoDRuleEditorProps) {
  const permissions = useCatalogPermissions('SoDRule');
  const initialStatus = useRef(permissions.activate ? 'Active' : 'Inactive').current;
  const timeZone = useSystemTimeZone();
  const timeZoneIanaId = timeZone.data?.ianaId;
  const detail = useSoDRuleDetailQuery(creating ? null : id, initialRule);
  const fresh = useFreshDetailForEdit(String(id ?? ''), detail.query);
  const mutations = useSoDRuleMutations();
  const { validate } = useSoDRuleValidation();
  const resolveReasonPolicies = useModelReasonPolicies('SoDRule');
  const layout = useSplitLayout();
  const rule = creating ? null : fresh.item ?? null;
  const { baseline, acceptSaved, prepareEditing } = useEditBaseline(rule, { isEditing });
  const blocked = (current: SoDRule) => Boolean(current.deletionPending)
    || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const prepareFreshEdit = (current: SoDRule) => {
    prepareEditing(current);
    setDraft(sodRuleDraftFrom(current, timeZoneIanaId));
  };
  useFreshExternalEdit(fresh.beginEdit, prepareFreshEdit, blocked);
  const [draft, setDraft] = useState<SoDRuleDraft>(() => sodRuleDraftFrom(timeZoneIanaId ? rule : null, timeZoneIanaId, initialStatus));
  const [submitted, setSubmitted] = useState(false);
  const [operationReason, setOperationReason] = useState('');

  useEffect(() => {
    if (!timeZoneIanaId) return;
    setDraft(sodRuleDraftFrom(baseline, timeZoneIanaId, initialStatus));
    setSubmitted(false);
  }, [baseline, initialStatus, timeZoneIanaId]);

  const errors = useMemo(() => submitted ? validate(draft) : {}, [draft, submitted, validate]);
  const isSaving = mutations.isCreating || mutations.isUpdating;
  const definitionDraft = { ...draft, firstTechnicalAccessPlatformId: undefined, secondTechnicalAccessPlatformId: undefined };
  const guard = useUnsavedChangesGuard(Boolean(timeZoneIanaId) && (creating || isEditing)
    && (!isEqual(definitionDraft, sodRuleDraftFrom(baseline, timeZoneIanaId, initialStatus)) || Boolean(operationReason)), isSaving, { blockStateChanges: creating });
  const editState = useGovernedEditState({
    operations: rule?.governedOperations,
    isEditing: !creating && isEditing,
    onEditingChange: onIsEditingChange ?? ignoreEditingChange,
    additionallyBlocked: Boolean(rule?.deletionPending),
  });

  const saveCreate = async () => {
    setSubmitted(true);
    if ((draft.status === 'Active' && !permissions.activate) || Object.keys(validate(draft)).length > 0) return false;
    const policy = resolveReasonPolicies(['Create']);
    if (!policy) return false;
    const reason = await confirmOperationReason('create', policy, operationReason, setOperationReason);
    if (reason === null) return false;
    try {
      await mutations.createRule({ draft, operationReason: reason });
      guard.markSaved();
      return true;
    } catch {
      // La mutación ya informa el error. El panel conserva el borrador.
      return false;
    }
  };
  const saveEdit = async (current: SoDRule) => {
    setSubmitted(true);
    if (Object.keys(validate(draft)).length > 0) return false;
    const originalDraft = sodRuleDraftFrom(current, timeZoneIanaId);
    const operations: ModelReasonOperation[] = [];
    if (!isEqual({ ...definitionDraft, status: originalDraft.status }, originalDraft)) operations.push('UpdateAttributes');
    if (draft.status !== current.status) operations.push(draft.status === 'Active' ? 'Activate' : 'Deactivate');
    const policy = resolveReasonPolicies(operations);
    if (!policy) return false;
    const reason = await confirmOperationReason('edit', policy, operationReason, setOperationReason);
    if (reason === null) return false;
    try {
      const saved = await mutations.updateRule({ draft, current, operationReason: reason });
      acceptSaved(saved);
      setOperationReason('');
      guard.markSaved();
      return true;
    } catch {
      return false;
    }
  };

  if (!timeZoneIanaId) {
    return <EditableDetailPanel item={null} isLoading={timeZone.isPending} isError={timeZone.isError}
      errorMessage="No se pudo cargar la zona horaria general. Vuelva a abrir la regla."
      isEditing={false} onIsEditingChange={ignoreEditingChange}>{() => null}</EditableDetailPanel>;
  }

  const form = (
    <SoDRuleForm
      draft={draft}
      setDraft={setDraft}
      disabled={isSaving || (!creating && (!editState.isEditing || editState.isBlocked))}
      disabledStatus={rule ? !(rule.status === 'Active' ? permissions.deactivate : permissions.activate) : false}
      allowActive={!creating || permissions.activate}
      errors={errors}
      rule={rule}
    />
  );

  if (creating) {
    return (
      <CreateDetailPanel
        onSave={saveCreate}
        onCancel={() => { void guard.discardThen(onClose); }}
        isSaving={isSaving}
        saveLabel="Crear"
        scrollable
        fillAvailableHeight
      >
        {form}
      </CreateDetailPanel>
    );
  }

  return (
    <EditableDetailPanel
      item={rule}
      isLoading={fresh.isLoading || (!fresh.item && !fresh.isError)}
      isError={fresh.isError || Boolean(detail.error) && !rule}
      errorMessage="No se pudo cargar la regla SoD."
      title={layout.isMaximized || layout.isNavigatedView ? rule?.name : undefined}
      subtitle={layout.isMaximized || layout.isNavigatedView ? rule?.code || 'Sin código' : undefined}
      isEditing={editState.isEditing}
      onIsEditingChange={value => {
        if (value && !permissions.update) return;
        if (value && !editState.isEditing) void fresh.beginEdit(prepareFreshEdit, editState.setEditing, blocked);
        else editState.setEditing(value);
      }}
        canEdit={permissions.update}
        editDisabled={editState.isBlocked}
      canSave={permissions.update && !editState.isBlocked}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación gobernada pendiente' : undefined}
      isSaving={isSaving}
      onSave={() => editState.guard(() => baseline ? saveEdit(baseline) : false)}
      onCancel={() => guard.discardThen(() => {
        setDraft(sodRuleDraftFrom(rule, timeZoneIanaId));
        setSubmitted(false);
        setOperationReason('');
      })}
      saveLabel="Guardar"
      scrollable
      fillAvailableHeight
    >
      {() => form}
    </EditableDetailPanel>
  );
}
