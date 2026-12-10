import { useEffect, useMemo, useRef, useState } from 'react';
import { CircleHelp, Plus, Settings2 } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { PopoverModal } from '@/shared/ui/ItemListSelector/PopoverModal';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { ApprovalLevelsEditor } from './ApprovalLevelsEditor';
import { useApprovalResponsibilityOptions } from './useApprovalResponsibilityOptions';
import {
  approvalAssignees,
  approvalLevelsAreValid,
  hasContextualApprovers,
  sharedApprovalFlowId,
  type ApprovalLevelDefinition,
  type ApprovalPolicyFlow,
} from './approvalTypes';
import {
  approvalCircuitName,
  approvalCircuitOptionLabel,
  canSplitApprovalCircuit,
  deleteApprovalCircuit,
  replaceApprovalCircuitOperations,
  createApprovalCircuit,
} from './approvalCircuitModel';
import { ApprovalCircuitDialog, type ApprovalCircuitDialogRequest } from './ApprovalCircuitDialog';
import { ApprovalCircuitList } from './ApprovalCircuitList';
import type { ApprovalStructureLock } from './useApprovalStructureLocks';
import {
  CompactItemSummary,
  OverflowItemListContent,
  OverflowItemListTooltip,
} from '@/shared/ui/OverflowItemListTooltip';

interface Props {
  entityType: string;
  operations: { value: string; label: string }[];
  flows?: ApprovalPolicyFlow[];
  levels: ApprovalLevelDefinition[];
  disabled?: boolean;
  error?: string;
  validationAttempt?: number;
  structureLocks?: readonly ApprovalStructureLock[];
  onChange: (levels: ApprovalLevelDefinition[], flows?: ApprovalPolicyFlow[]) => void;
}

export function ApprovalPolicyFlowsEditor({
  entityType,
  operations,
  flows,
  levels,
  disabled,
  error,
  validationAttempt,
  structureLocks = [],
  onChange,
}: Props) {
  const shared: ApprovalPolicyFlow = {
    id: sharedApprovalFlowId,
    name: approvalCircuitName(operations.map(operation => operation.value), operations) || 'Operaciones',
    operations: operations.map(operation => operation.value),
    levels,
  };
  const explicit = flows?.some(flow => flow.id !== sharedApprovalFlowId) ?? false;
  const circuits = explicit ? flows! : [shared];
  const [selected, setSelected] = useState(circuits[0]?.id ?? sharedApprovalFlowId);
  const [dialog, setDialog] = useState<ApprovalCircuitDialogRequest>(null);
  const [managingCircuits, setManagingCircuits] = useState(false);
  const handledValidationRef = useRef<string | null>(null);
  const active = circuits.find(circuit => circuit.id === selected) ?? circuits[0];
  const operationLabelsByValue = new Map(operations.map(operation => [operation.value, operation.label]));
  const activeOperationLabels = active.operations.map(operation => operationLabelsByValue.get(operation) ?? operation);
  const invalidCircuit = error
    ? circuits.find(circuit => !approvalLevelsAreValid(circuit.levels))
    : undefined;
  const lockedOperations = useMemo(
    () => new Set(structureLocks.map(lock => lock.operation)),
    [structureLocks],
  );
  const activeLocks = structureLocks.filter(lock => active.operations.includes(lock.operation));
  const structureLocked = activeLocks.length > 0;
  const splitCandidates = circuits.filter(circuit => canSplitApprovalCircuit(circuit, lockedOperations));
  const canCreateCircuit = !disabled && operations.length > 1 && splitCandidates.length > 0;
  const createDisabledReason = canCreateCircuit
    ? undefined
    : circuits.every(circuit => circuit.operations.length <= 1)
      ? 'Todas las operaciones ya pertenecen a circuitos individuales.'
      : 'Las operaciones disponibles tienen aprobaciones pendientes y no se pueden separar.';
  const responsibilityOptions = useApprovalResponsibilityOptions({
    entityType,
    operations: active.operations,
    operationLabels: activeOperationLabels,
    flowName: active.name,
  }, active.levels.some(hasContextualApprovers));
  const invalidApprover = active.levels.flatMap(approvalAssignees).find(approver => {
    const source = approver.sourceId ?? (approver.sourcesByStructureType ? 'Structure.ByType' : undefined);
    return source && responsibilityOptions.data
      && !responsibilityOptions.data.some(option => option.id === source && !option.incompatibleReason);
  });
  const incompatibility = invalidApprover
    ? responsibilityOptions.data?.find(option => option.id === invalidApprover.sourceId)?.incompatibleReason
      ?? 'La responsabilidad elegida no está disponible para las operaciones del circuito.'
    : undefined;

  useEffect(() => {
    if (!circuits.some(circuit => circuit.id === selected)) setSelected(circuits[0]?.id ?? sharedApprovalFlowId);
  }, [circuits, selected]);

  useEffect(() => {
    if (!error) {
      handledValidationRef.current = null;
      return;
    }
    const validationKey = `${validationAttempt ?? 0}:${error}`;
    if (handledValidationRef.current === validationKey) return;
    handledValidationRef.current = validationKey;
    if (invalidCircuit && invalidCircuit.id !== selected) setSelected(invalidCircuit.id);
  }, [error, invalidCircuit, selected, validationAttempt]);

  const commit = (next: ApprovalPolicyFlow[], nextSelectedId?: string) => {
    const materialized = next.map(circuit => circuit.id === sharedApprovalFlowId
      ? { ...circuit, id: crypto.randomUUID() }
      : circuit);
    const requestedIndex = nextSelectedId ? next.findIndex(circuit => circuit.id === nextSelectedId) : -1;
    if (requestedIndex >= 0) setSelected(materialized[requestedIndex].id);
    else if (active.id === sharedApprovalFlowId) setSelected(materialized[0].id);
    onChange([], materialized);
  };

  const updateLevels = (next: ApprovalLevelDefinition[]) => {
    if (!explicit && !next.some(hasContextualApprovers)) {
      onChange(next);
      return;
    }
    commit(circuits.map(circuit => circuit.id === active.id ? { ...circuit, levels: next } : circuit));
  };

  const createCircuit = (selectedOperations: readonly string[]) => {
    const newId = crypto.randomUUID();
    const next = createApprovalCircuit(circuits, selectedOperations, newId, operations);
    if (!next) return;
    commit(next, newId);
    if (dialog?.returnToManager) setManagingCircuits(true);
    setDialog(null);
  };
  const changeOperations = (circuitId: string, selectedOperations: readonly string[], removedOperationsTargetId?: string) => {
    const next = replaceApprovalCircuitOperations(
      circuits,
      circuitId,
      selectedOperations,
      operations,
      removedOperationsTargetId,
    );
    if (!next) return;
    commit(next, circuitId);
    if (dialog?.returnToManager) setManagingCircuits(true);
    setDialog(null);
  };
  const deleteCircuit = (sourceId: string) => {
    const source = circuits.find(circuit => circuit.id === sourceId);
    const primary = circuits[0];
    if (!source || source.id === primary?.id || [...source.operations, ...primary.operations]
      .some(operation => lockedOperations.has(operation))) return;
    const next = deleteApprovalCircuit(circuits, sourceId, operations);
    if (!next) return;
    commit(next, next[0]?.id);
    if (dialog?.returnToManager) setManagingCircuits(true);
    setDialog(null);
  };

  return <div className="flex min-h-0 min-w-0 flex-1 flex-col gap-3">
    {incompatibility && <p role="alert" className="rounded-xl border border-soft background-muted px-3 py-2 text-sm text-primary-color">
      <strong>{invalidApprover?.label}.</strong> {incompatibility}
    </p>}

    <div className="flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden">
      <ApprovalLevelsEditor
        key={active.id}
        levels={active.levels}
        disabled={disabled}
        structureLocked={structureLocked}
        error={error}
        validationAttempt={validationAttempt}
        context={{
          entityType,
          operations: active.operations,
          operationLabels: activeOperationLabels,
          flowName: active.name,
        }}
        contextControl={circuits.length > 1 && <div className="flex shrink-0 flex-col gap-3 rounded-xl border border-soft px-3 py-2.5 sm:flex-row sm:items-center sm:justify-between">
          <div className="min-w-0">
            <div className="flex items-center gap-1">
              <p className="m-0 text-sm font-semibold text-primary-color">Circuito activo</p>
              <OverflowItemListTooltip items={activeOperationLabels} title="Operaciones del circuito activo">
                <span
                  tabIndex={0}
                  aria-label="Ver operaciones del circuito activo"
                  className="inline-flex size-3.5 cursor-help items-center justify-center rounded-full text-placeholder-color outline-none hover:text-secondary-color focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)]"
                >
                  <CircleHelp className="size-3 stroke-[1.5]" aria-hidden="true" />
                </span>
              </OverflowItemListTooltip>
            </div>
          </div>
          <div className="min-w-0 sm:w-[55%] sm:max-w-sm">
            <CustomSelect
              name="approval-circuit"
              ariaLabel="Circuito de aprobación"
              size="full"
              value={active.id}
              options={circuits.map((circuit, index) => ({
                value: circuit.id,
                label: approvalCircuitOptionLabel(circuit, index === 0),
                content: index === 0
                  ? 'Circuito primario'
                  : <span className="flex min-w-0 items-center gap-1">
                      Circuito para <CompactItemSummary
                        items={circuit.operations.map(operation => operations.find(option => option.value === operation)?.label ?? operation)}
                        tooltipTitle="Operaciones del circuito"
                        withTooltip={false}
                      />
                    </span>,
                tooltip: circuit.operations.length > 2
                  ? <OverflowItemListContent
                      items={circuit.operations.map(operation => operations.find(option => option.value === operation)?.label ?? operation)}
                      title="Operaciones del circuito"
                    />
                  : undefined,
              }))}
              onChange={event => setSelected(event.target.value)}
            />
          </div>
        </div>}
        headerActions={operations.length > 1 && <div className="size-7 shrink-0">
          <TableButtonDropdown triggerSize={28} headerMode="none" buttons={[
            <DropdownListItem
              key="create"
              icon={<Plus />}
              label="Crear nuevo circuito"
              isDisabled={!canCreateCircuit}
              disabledReason={createDisabledReason}
              onClick={() => setDialog({ kind: 'create' })}
            />,
            ...(circuits.length > 1 ? [<DropdownListItem
              key="manage"
              icon={<Settings2 />}
              label="Configurar circuitos"
              isDisabled={disabled}
              onClick={() => setManagingCircuits(true)}
            />] : []),
          ]} />
        </div>}
        onChange={updateLevels}
      />
    </div>

    <PopoverModal
      isOpen={managingCircuits}
      onOpenChange={setManagingCircuits}
      title="Configurar circuitos de aprobación"
      compact
      trapFocus
      maxWidthClass="max-w-2xl"
      cancelLabel="Cerrar"
    >
      <ApprovalCircuitList
        circuits={circuits}
        operations={operations}
        lockedOperations={lockedOperations}
        disabled={disabled}
        onCreate={() => {
          setManagingCircuits(false);
          setDialog({ kind: 'create', returnToManager: true });
        }}
        onMove={sourceId => {
          setManagingCircuits(false);
          setDialog({ kind: 'move', sourceId, returnToManager: true });
        }}
        onDelete={sourceId => {
          setManagingCircuits(false);
          setDialog({ kind: 'delete', sourceId, returnToManager: true });
        }}
      />
    </PopoverModal>

    <ApprovalCircuitDialog
      request={dialog}
      circuits={circuits}
      operations={operations}
      lockedOperations={lockedOperations}
      onClose={() => {
        const returnToManager = dialog?.returnToManager === true;
        setDialog(null);
        if (returnToManager) setManagingCircuits(true);
      }}
      onCreate={createCircuit}
      onMove={changeOperations}
      onDelete={deleteCircuit}
    />
  </div>;
}
