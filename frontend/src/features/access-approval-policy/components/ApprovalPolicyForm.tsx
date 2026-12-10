import { useContext, useEffect, useMemo, useRef, useState } from "react";
import isEqual from "lodash.isequal";
import { ShieldCheck } from "lucide-react";
import { ApprovalPolicyFlowsEditor } from '@/features/approvals/ApprovalPolicyFlowsEditor';
import {
  approvalCircuitDisplayName,
  approvalCircuitsRemovedBySelection,
  approvalFlowsAreValid,
  approvalFlowsValidationMessage,
  reconcileApprovalCircuits,
} from '@/features/approvals/approvalCircuitModel';
import { useApprovalStructureLocks } from '@/features/approvals/useApprovalStructureLocks';
import {
  approvalLevelKey,
  approvalLevelsAreValid,
  approvalLevelsHaveRepeatedUsers,
  MAX_APPROVAL_LEVELS,
} from '@/features/approvals/approvalTypes';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Switch } from '@/shared/ui/Switch';
import { Input } from "@/components/ui/input";
import { IconBadge } from "@/components/svgIcon/svgIcon";
import { CustomSelect } from "@/components/ui/selects/CustomSelect";
import { SingleSelectCombobox } from '@/shared/ui/SingleSelectCombobox';
import { MultiSelectCombobox } from '@/shared/ui/MultiSelectCombobox';
import { FormLayout } from "@/shared/ui/FormLayout";
import { PageHeader } from "@/shared/ui/PageHeader/PageHeader";
import { useUnsavedChangesGuard } from "@/shared/hooks/useUnsavedChangesGuard";
import useToastNotification from "@/shared/hooks/useToastNotification";
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { sataxisConfirm } from '@/features/dialogs/SataxisDialogs';
import { policyAdministrationReasonPolicy } from '@/shared/governed-operations/governancePolicyModel';
import { CreateDetailPanel } from "@/shared/ui/SplitLayout/CreateDetailPanel";
import { EditableDetailPanel } from "@/shared/ui/SplitLayout/EditableDetailPanel";
import { SplitLayoutContext } from "@/shared/ui/SplitLayout/SplitLayoutContext";
import type {
  ActionExecutionPolicy,
  ActionGovernancePolicy,
  SaveActionGovernancePolicyRequest,
  ActionOperationReasonMode,
  OperationReasonMode,
} from "../domain/accessApprovalPolicyTypes";
import { isPolicyOperationOwner, selectedPolicyOperations } from '../domain/accessApprovalPolicyTypes';
import {
  actionGovernanceEntityLabel,
  actionGovernanceOperationLabel,
} from "../domain/actionGovernancePresentation";
import { cn } from "@/lib/utils";
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

interface ApprovalPolicyFormProps {
  actionPolicies: ActionExecutionPolicy[];
  generalReasonMode?: OperationReasonMode;
  busy: boolean;
  operationBlocked?: boolean;
  initialPolicy?: ActionGovernancePolicy;
  onCancel?: () => void;
  onSavePolicy: (
    request: SaveActionGovernancePolicyRequest,
    original?: ActionGovernancePolicy,
  ) => Promise<boolean>;
  isEditing?: boolean;
  canEdit?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  beginEdit?: (
    prepare: (policy: ActionGovernancePolicy) => void,
    setEditing: (isEditing: boolean) => void,
  ) => Promise<boolean>;
  governedOperations?: readonly GovernedOperationSummary[];
  pendingOperations?: readonly GovernedOperationSummary[];
}

const MISSING_APPROVER_ERROR = "Debe asignar un aprobador en cada nivel.";

type Draft = SaveActionGovernancePolicyRequest & { operationTypes: string[] };

function selectOperations(draft: Draft, entityType: string, actions: ActionExecutionPolicy[]): Draft {
  const operationTypes = actions.map(action => action.operationType).sort();
  const operationOptions = actions.map(action => ({
    value: action.operationType,
    label: actionGovernanceOperationLabel(action.entityType, action.operationType, action.operationLabel),
  }));
  return {
    ...draft,
    entityType,
    operationType: operationTypes[0] ?? '',
    operationTypes,
    flows: reconcileApprovalCircuits(draft.flows, operationOptions),
  };
}

function draftFrom(
  actionPolicies: ActionExecutionPolicy[],
  policy?: ActionGovernancePolicy,
): Draft {
  if (policy) {
    return {
      code: policy.code,
      name: policy.name,
      entityType: policy.entityType,
      operationType: policy.operationType,
      operationTypes: selectedPolicyOperations(policy),
      requiredApprovalCount: policy.requiredApprovalCount,
      approvalLevels: policy.approvalLevels ?? [],
      flows: policy.flows,
      status: policy.creationPending ? 'Inactive' : policy.status,
      operationReasonMode: policy.operationReasonMode ?? 'Inherit',
    };
  }
  const first = actionPolicies.find(isPolicyOperationOwner);
  return {
    code: "",
    name: "",
    entityType: first?.entityType ?? "",
    operationType: "",
    operationTypes: [],
    requiredApprovalCount: 0,
    approvalLevels: [],
    flows: undefined,
    status: "Active",
    operationReasonMode: 'Inherit',
  };
}

export function ApprovalPolicyForm({
  actionPolicies,
  generalReasonMode,
  busy,
  operationBlocked = false,
  initialPolicy,
  onCancel,
  onSavePolicy,
  isEditing,
  canEdit = true,
  onIsEditingChange,
  beginEdit,
  governedOperations = [],
  pendingOperations,
}: ApprovalPolicyFormProps) {
  const structureLocks = useApprovalStructureLocks('Model', initialPolicy?.id).data ?? [];
  const editing = useEditBaseline(initialPolicy, { isEditing, onIsEditingChange });
  const initialDraft = useMemo(
    () => draftFrom(actionPolicies, editing.baseline ?? undefined),
    [editing.baseline, actionPolicies],
  );
  const [draft, setDraft] = useState<Draft>(initialDraft);
  const prepareEditing = (policy: ActionGovernancePolicy) => {
    editing.prepareEditing(policy);
    setDraft(draftFrom(actionPolicies, policy));
  };
  useFreshExternalEdit(beginEdit ?? (async () => false), prepareEditing, () => false);
  useEffect(() => { if (initialPolicy && !editing.isEditing) setDraft(initialDraft); }, [initialDraft, initialPolicy, editing.isEditing]);
  const [errors, setErrors] = useState<{
    code?: string;
    name?: string;
    target?: string;
    requiredApprovalCount?: string;
    approvalLevels?: string;
  }>({});
  const [approvalValidationAttempt, setApprovalValidationAttempt] = useState(0);
  const [confirming, setConfirming] = useState(false);
  const confirmingRef = useRef(false);
  const [reconcilingOperations, setReconcilingOperations] = useState(false);
  const reconcilingOperationsRef = useRef(false);
  const { notifyError } = useToastNotification();
  const unsavedChanges = useUnsavedChangesGuard(
    !isEqual(draft, initialDraft),
    busy || confirming || reconcilingOperations,
  );
  const splitLayout = useContext(SplitLayoutContext);
  const isFullscreen = Boolean(splitLayout?.isNavigatedView || splitLayout?.isMaximized);
  const title = initialPolicy
    ? draft.name.trim() || "Política de aprobación"
    : "Alta de política de aprobación";

  const entities = useMemo(
    () => Array.from(new Set(actionPolicies.filter(isPolicyOperationOwner).map(item => item.entityType)))
      .sort((left, right) => actionGovernanceEntityLabel(left)
        .localeCompare(actionGovernanceEntityLabel(right), 'es', { sensitivity: 'base' })),
    [actionPolicies],
  );
  const operations = useMemo(
    () => actionPolicies.filter(item => item.entityType === draft.entityType && isPolicyOperationOwner(item))
      .sort((left, right) => actionGovernanceOperationLabel(
        left.entityType,
        left.operationType,
        left.operationLabel,
      ).localeCompare(actionGovernanceOperationLabel(
        right.entityType,
        right.operationType,
        right.operationLabel,
      ), 'es', { sensitivity: 'base' })),
    [actionPolicies, draft.entityType],
  );
  const selectedActions = operations.filter(item => draft.operationTypes.includes(item.operationType));
  const configuredReasonMode = draft.operationReasonMode ?? 'Inherit';
  const proposedReasonMode = draft.requiredApprovalCount > 0
    ? 'Required' : configuredReasonMode === 'Inherit' ? generalReasonMode : configuredReasonMode;
  const reasonModeLabel = proposedReasonMode === 'Required' ? 'obligatorio' : proposedReasonMode === 'Optional' ? 'opcional'
    : proposedReasonMode === 'Hidden' ? 'oculto' : null;

  const changeOperations = async (entityType: string, actions: ActionExecutionPolicy[]) => {
    if (reconcilingOperationsRef.current) return;
    const nextOperationTypes = actions.map(action => action.operationType);
    const nextOperationSet = new Set(nextOperationTypes);
    const removedOperationTypes = draft.operationTypes.filter(operation => !nextOperationSet.has(operation));
    const removedOperationSet = new Set(removedOperationTypes);
    const affectedCircuits = draft.flows?.filter(circuit =>
      circuit.operations.some(operation => removedOperationSet.has(operation))) ?? [];
    const removedCircuits = approvalCircuitsRemovedBySelection(draft.flows, nextOperationTypes);
    if (affectedCircuits.length > 0) {
      reconcilingOperationsRef.current = true;
      setReconcilingOperations(true);
      try {
        const operationNames = new Intl.ListFormat('es', { style: 'long', type: 'conjunction' }).format(
          removedOperationTypes.map(operationType => {
            const action = operations.find(item => item.operationType === operationType);
            return actionGovernanceOperationLabel(
              draft.entityType,
              operationType,
              action?.operationLabel,
            );
          }),
        );
        const circuitNames = removedCircuits
          .map(circuit => approvalCircuitDisplayName(circuit, draft.flows?.[0]?.id === circuit.id))
          .map(name => name.charAt(0).toLocaleLowerCase('es') + name.slice(1));
        const approvalLevelCount = removedCircuits.reduce((total, circuit) => total + circuit.levels.length, 0);
        const operationSubject = removedOperationTypes.length === 1 ? 'La operación' : 'Las operaciones';
        const operationVerb = removedOperationTypes.length === 1 ? 'dejará' : 'dejarán';
        const circuitImpact = removedCircuits.length > 0
          ? `${removedCircuits.length === 1 ? 'Se eliminará' : 'Se eliminarán'} ${new Intl.ListFormat('es', { style: 'long', type: 'conjunction' }).format(circuitNames)} porque ${removedCircuits.length === 1 ? 'quedará' : 'quedarán'} sin operaciones. `
          + (approvalLevelCount > 0
            ? `También se ${approvalLevelCount === 1 ? 'descartará' : 'descartarán'} ${approvalLevelCount} ${approvalLevelCount === 1 ? 'nivel de aprobación' : 'niveles de aprobación'}.`
            : 'No se descartarán niveles de aprobación.')
          : `${affectedCircuits.length === 1 ? 'El circuito afectado se actualizará' : 'Los circuitos afectados se actualizarán'} sin perder sus niveles de aprobación.`;
        const confirmed = await sataxisConfirm(
          `${operationSubject} ${operationNames} ${operationVerb} de estar gobernada por esta política. ${circuitImpact}`,
          {
            title: 'Actualizar operaciones de la política',
            confirmLabel: 'Actualizar operaciones',
            cancelLabel: 'Cancelar',
            tone: 'danger',
          },
        );
        if (!confirmed) return;
      } finally {
        reconcilingOperationsRef.current = false;
        setReconcilingOperations(false);
      }
    }
    setDraft(current => selectOperations(current, entityType, actions));
  };

  async function save() {
    if (!canEdit) return false;
    if (confirmingRef.current || busy || operationBlocked) return false;
    const { operationReason: _reason, ...definition } = draft;
    const { operationReason: _initialReason, ...initialDefinition } = initialDraft;
    const hasDefinitionChanges = !editing.baseline || editing.baseline.creationPending || !isEqual(definition, initialDefinition);
    const nextErrors: {
      code?: string;
      name?: string;
      target?: string;
      requiredApprovalCount?: string;
      approvalLevels?: string;
    } = {
      code: draft.code.trim() ? undefined : "El código es obligatorio.",
      name: draft.name.trim() ? undefined : "El nombre es obligatorio.",
      target: selectedActions.length > 0 && selectedActions.length === draft.operationTypes.length
        ? undefined
        : "Debe seleccionar una entidad y al menos una operación.",
      requiredApprovalCount: (!Number.isFinite(draft.requiredApprovalCount)
          || !Number.isInteger(draft.requiredApprovalCount)
          || draft.requiredApprovalCount < 0)
        ? "Debe ingresar una cantidad de aprobaciones válida."
        : undefined,
      approvalLevels: undefined,
    };
    if (draft.requiredApprovalCount > 0) {
      const approvalLevels = draft.approvalLevels ?? [];
      if (draft.flows?.some(flow => flow.operations.length)) {
        if (!approvalFlowsAreValid(draft.flows, draft.operationTypes)) {
          nextErrors.approvalLevels = approvalFlowsValidationMessage(draft.flows, draft.operationTypes);
        }
      } else if (approvalLevels.length > MAX_APPROVAL_LEVELS) {
        nextErrors.approvalLevels = `Se pueden configurar hasta ${MAX_APPROVAL_LEVELS} niveles de aprobación.`;
      } else if (!approvalLevels.length || approvalLevels.some(level => !approvalLevelKey(level))) {
        nextErrors.approvalLevels = MISSING_APPROVER_ERROR;
      } else if (approvalLevelsHaveRepeatedUsers(approvalLevels)) {
        nextErrors.approvalLevels = "El mismo usuario no puede asignarse a más de un nivel.";
      }
    }
    setErrors(nextErrors);
    const firstError = Object.values(nextErrors).find((message): message is string => Boolean(message));
    if (firstError) {
      if (nextErrors.approvalLevels) setApprovalValidationAttempt(current => current + 1);
      notifyError(firstError);
      return false;
    }
    if (!hasDefinitionChanges) {
      // Volver al snapshot original es una salida limpia. Un Motivo pendiente
      // sigue siendo un borrador y conserva su validación y protección de cierre.
      if (isEqual(draft, initialDraft)) return true;
      notifyError('No hay cambios para guardar.');
      return false;
    }
    confirmingRef.current = true;
    setConfirming(true);
    try {
      const { status: _status, ...attributes } = definition;
      const { status: _initialStatus, ...initialAttributes } = initialDefinition;
      const administrativeOperations = !editing.baseline || editing.baseline.creationPending ? ['Create'] : [
        ...(!isEqual(attributes, initialAttributes) ? ['UpdateAttributes'] : []),
        ...(draft.status !== initialDraft.status ? [draft.status === 'Active' ? 'Activate' : 'Deactivate'] : []),
      ];
      const administrationPolicy = policyAdministrationReasonPolicy(actionPolicies, 'ActionGovernancePolicy', administrativeOperations, generalReasonMode);
      if (!administrationPolicy) {
        notifyError('No se pudo consultar la política de Motivo de esta operación. Reintente cuando finalice la consulta.');
        return false;
      }
      const operationReason = await confirmOperationReason(initialPolicy ? 'edit' : 'create',
        administrationPolicy, draft.operationReason ?? '',
        value => setDraft(current => ({ ...current, operationReason: value })));
      if (operationReason === null) return false;
      const saved = await onSavePolicy({
        code: draft.code.trim(),
        name: draft.name.trim(),
        entityType: draft.entityType,
        operationType: draft.operationType,
        operationTypes: draft.operationTypes,
        requiredApprovalCount: Math.max((draft.approvalLevels ?? []).length, ...(draft.flows ?? []).map(flow => flow.levels.length)),
        approvalLevels: draft.approvalLevels ?? [],
        flows: draft.flows,
        status: draft.status,
        operationReasonMode: draft.operationReasonMode ?? 'Inherit',
        operationReason: operationReason.trim() || null,
      }, editing.baseline ?? undefined);
      if (saved) unsavedChanges.markSaved();
      return saved;
    } finally { confirmingRef.current = false; setConfirming(false); }
  }

  async function cancelEdit() {
    const confirmed = await unsavedChanges.confirmDiscard();
    if (!confirmed) return false;
    setDraft(initialDraft);
    setErrors({});
    return true;
  }

  const renderFields = (editable: boolean) => {
    const controlsDisabled = busy || confirming || reconcilingOperations || operationBlocked || !editable;
    return (
      <div className={cn("flex flex-1 min-h-0 flex-col gap-3 w-full pt-0 ",
/*         !draft.requiredApprovalCount && !isFullscreen ? "border-t border-soft mt-1" : ""
 */      )}>
        {isFullscreen && (
          <div className="shrink-0 mb-2">
            <PageHeader
              BorderBottom={false}
              className="px-4"
              title={title}
              description="Define cómo se ejecutan y aprueban las operaciones gobernadas de la aplicación."
              icon={<IconBadge icon={<ShieldCheck size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
            />
          </div>
        )}

        <Tabs
          ariaLabel="Secciones de la política"
          alwaysShowHeader
          validationErrors={errors}
          errorFieldsByTab={{ general: ['code', 'name', 'target'], approval: ['approvalLevels', 'requiredApprovalCount'] }}
          contentClassName="overflow-hidden"
        ><Tab name="general" label="Datos generales"><FormLayout className="flex-1 min-h-0 gap-4 overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar">

          <FormLayout.Grid cols={2}>
            <FormLayout.Item label="Código" required htmlFor="approval-policy-code" error={errors.code}>
              <Input
                id="approval-policy-code"
                disabled={controlsDisabled}
                value={draft.code}
                maxLength={128}
                error={errors.code}
                onChange={event => setDraft(current => ({ ...current, code: event.target.value }))}
              />
            </FormLayout.Item>
            <FormLayout.Item label="Nombre" required htmlFor="approval-policy-name" error={errors.name}>
              <Input
                id="approval-policy-name"
                disabled={controlsDisabled}
                value={draft.name}
                maxLength={256}
                error={errors.name}
                onChange={event => setDraft(current => ({ ...current, name: event.target.value }))}
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          <FormLayout.Grid cols={2}>
            <FormLayout.Item label="Entidad" required htmlFor="approval-policy-entity" error={!draft.entityType ? errors.target : undefined}>
              <SingleSelectCombobox
                title="Entidad"
                disabled={controlsDisabled}
                value={draft.entityType}
                options={entities.map(value => ({ value, label: actionGovernanceEntityLabel(value) }))}
                searchPlaceholder="Buscar entidad..."
                onValueChange={entityType => {
                  if (draft.entityType !== entityType) void changeOperations(entityType, []);
                }}
              />
            </FormLayout.Item>
            <FormLayout.Item label="Operaciones" required error={draft.entityType ? errors.target : undefined}>
              <MultiSelectCombobox
                title="Operaciones"
                disabled={controlsDisabled || !draft.entityType}
                value={draft.operationTypes}
                placeholder="Seleccionar operaciones"
                showSelectedOnly
                maxVisibleTags="auto"
                options={operations.map(item => ({
                  value: item.operationType,
                  label: actionGovernanceOperationLabel(
                    item.entityType,
                    item.operationType,
                    item.operationLabel,
                  ),
                }))}
                searchPlaceholder="Buscar operación..."
                onChange={values => void changeOperations(
                  draft.entityType,
                  operations.filter(action => values.includes(action.operationType)),
                )}
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          <FormLayout.Grid cols={2}>
            <FormLayout.Item label="Estado" htmlFor="approval-policy-status">
              <CustomSelect
                id="approval-policy-status"
                name="approval-policy-status"
                size="full"
                value={draft.status ?? "Inactive"}
                disabled={controlsDisabled}
                options={[
                  { value: "Active", label: "Activa" },
                  { value: "Inactive", label: "Inactiva" },
                ]}
                onChange={event => {
                  setDraft(current => ({
                    ...current,
                    status: event.target.value as Draft["status"],
                  }));
                }}
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          {editable && !generalReasonMode && <p className="text-sm text-secondary-color">No se pudo consultar la regla general de Motivo.</p>}
          {selectedActions.length > 0 && <FormLayout.Item label="Modo de Motivo" htmlFor="approval-policy-reason-mode"
            hint={reasonModeLabel ? `Al aplicar esta política, Motivo será ${reasonModeLabel}.${draft.requiredApprovalCount > 0 ? ' La aprobación exige Motivo.' : ''}`
              : 'No se pudo consultar el modo general para resolver la herencia.'}>
            <CustomSelect id="approval-policy-reason-mode" name="approval-policy-reason-mode" size="full"
              disabled={controlsDisabled} value={draft.operationReasonMode ?? 'Inherit'}
              options={[{ value: 'Inherit', label: 'Heredar modo general' }, { value: 'Hidden', label: 'Oculto' },
              { value: 'Optional', label: 'Opcional' }, { value: 'Required', label: 'Obligatorio' }]}
              onChange={event => setDraft(current => ({ ...current, operationReasonMode: event.target.value as ActionOperationReasonMode }))} />
          </FormLayout.Item>}

          <FormLayout.Item label="Aprobación" error={errors.requiredApprovalCount}>
            <Switch label="Requiere aprobación" checked={draft.requiredApprovalCount > 0} disabled={controlsDisabled || structureLocks.length > 0}
              onCheckedChange={checked => {
                setDraft(current => ({ ...current, requiredApprovalCount: checked ? 1 : 0, flows: undefined, approvalLevels: checked ? [{ userId: null, groupId: null, label: '' }] : [] }));
                setErrors(current => ({ ...current, requiredApprovalCount: undefined, approvalLevels: undefined }));
              }} />
          </FormLayout.Item>
          <OperationalAlerts
            governedOperations={governedOperations}
            pendingOperations={pendingOperations}
          />
        </FormLayout></Tab>
          <Tab name="approval" label="Aprobación" hidden={selectedActions.length === 0
            || draft.requiredApprovalCount === 0}>
            <FormLayout className="flex-1 min-h-0 overflow-hidden"><FormLayout.Item
              className="flex-1 min-h-0 overflow-hidden"
              error={errors.approvalLevels === MISSING_APPROVER_ERROR ? undefined : errors.approvalLevels}
            >
              <ApprovalPolicyFlowsEditor
                entityType={draft.entityType}
                operations={selectedActions.map(action => ({ value: action.operationType, label: action.operationLabel ?? action.operationType }))}
                flows={draft.flows}
                levels={draft.approvalLevels ?? []}
                disabled={controlsDisabled}
                error={errors.approvalLevels}
                validationAttempt={approvalValidationAttempt}
                structureLocks={structureLocks}
                onChange={(approvalLevels, flows) => {
                  setDraft(current => ({ ...current, approvalLevels, flows, requiredApprovalCount: Math.max(1, approvalLevels.length, ...(flows ?? []).map(flow => flow.levels.length)) }));
                  if (approvalLevelsAreValid(approvalLevels)) {
                    setErrors(current => ({ ...current, approvalLevels: undefined, requiredApprovalCount: undefined }));
                  }
                }} />
            </FormLayout.Item></FormLayout>
          </Tab></Tabs>
      </div>
    );
  };

  if (initialPolicy) {
    return (
      <EditableDetailPanel
        item={editing.baseline ?? initialPolicy}
        isEditing={editing.isEditing}
        onIsEditingChange={value => {
          if (value && !editing.isEditing && beginEdit) {
            void beginEdit(prepareEditing, editing.onIsEditingChange);
          } else {
            if (value && !editing.isEditing) setDraft(draftFrom(actionPolicies, editing.baseline ?? initialPolicy));
            editing.onIsEditingChange(value);
          }
        }}
        isSaving={busy || confirming}
        canEdit={canEdit}
        editDisabled={operationBlocked}
        canSave={canEdit && !operationBlocked}
        onSave={save}
        onCancel={cancelEdit}
        saveLabel="Guardar"
        showFooter
      >
        {({ isEditing: activeEditing }) => renderFields(activeEditing && canEdit)}
      </EditableDetailPanel>
    );
  }

  return (
    <CreateDetailPanel
      onSave={save}
      onCancel={onCancel}
      isSaving={busy || confirming}
      saveLabel="Crear"
    >
      {renderFields(true)}
    </CreateDetailPanel>
  );
}
