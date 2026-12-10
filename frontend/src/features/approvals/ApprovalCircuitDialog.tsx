import { useEffect, useMemo, useState } from 'react';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { FormLayout } from '@/shared/ui/FormLayout';
import { PopoverModal } from '@/shared/ui/ItemListSelector/PopoverModal';
import { useRangeSelection } from '@/shared/ui/ItemListSelector/useRangeSelection';
import type { ApprovalPolicyFlow } from './approvalTypes';
import {
  approvalCircuitOptionLabel,
  replaceApprovalCircuitOperations,
  type ApprovalOperationOption,
} from './approvalCircuitModel';

export type ApprovalCircuitDialogRequest =
  | { kind: 'create'; returnToManager?: boolean }
  | { kind: 'move'; sourceId: string; returnToManager?: boolean }
  | { kind: 'delete'; sourceId: string; returnToManager?: boolean }
  | null;

interface Props {
  request: ApprovalCircuitDialogRequest;
  circuits: readonly ApprovalPolicyFlow[];
  operations: readonly ApprovalOperationOption[];
  lockedOperations: ReadonlySet<string>;
  onClose: () => void;
  onCreate: (operations: readonly string[]) => void;
  onMove: (sourceId: string, operations: readonly string[], removedOperationsTargetId?: string) => void;
  onDelete: (sourceId: string) => void;
}

export function ApprovalCircuitDialog({
  request,
  circuits,
  operations,
  lockedOperations,
  onClose,
  onCreate,
  onMove,
  onDelete,
}: Props) {
  const [sourceId, setSourceId] = useState('');
  const [selected, setSelected] = useState<string[]>([]);
  const initialSelection = request?.kind === 'move'
    ? circuits.find(circuit => circuit.id === request.sourceId)?.operations ?? []
    : [];
  const selectionChanged = selected.length !== initialSelection.length
    || selected.some(operation => !initialSelection.includes(operation));
  const hasDraft = selectionChanged;
  const draftGuard = useUnsavedChangesGuard(Boolean(request && hasDraft), false, {
    registerBeforeClose: false,
    blockSearchChanges: true,
    blockStateChanges: true,
  });

  useEffect(() => {
    if (!request) return;
    setSourceId(request.kind === 'create' ? '' : request.sourceId);
    setSelected(request.kind === 'move'
      ? [...(circuits.find(circuit => circuit.id === request.sourceId)?.operations ?? [])]
      : []);
  }, [circuits, lockedOperations, request]);

  const source = circuits.find(circuit => circuit.id === sourceId);
  const primaryCircuit = circuits[0];
  const sourceLabel = source
    ? approvalCircuitOptionLabel(source, circuits.indexOf(source) === 0)
    : 'el circuito de origen';
  const sourceReference = sourceLabel.charAt(0).toLocaleLowerCase('es') + sourceLabel.slice(1);
  const editableOperations = operations.filter(operation => source?.operations.includes(operation.value)
    || primaryCircuit?.operations.includes(operation.value));
  const removedOperations = source?.operations.filter(operation => !selected.includes(operation)) ?? [];
  const moveDisabledReason = (
    operation: ApprovalOperationOption,
    checked: boolean,
    selection: readonly string[],
  ) => {
    if (lockedOperations.has(operation.value)) return 'Tiene aprobaciones pendientes y no se puede reasignar.';
    if (checked && selection.length === 1) return 'El circuito debe conservar al menos una operación.';
    if (!checked && primaryCircuit?.operations.includes(operation.value)) {
      const selectedPrimaryOperations = selection.filter(value => primaryCircuit.operations.includes(value));
      if (selectedPrimaryOperations.length >= primaryCircuit.operations.length - 1) {
        return 'Debe quedar al menos una operación en el circuito primario.';
      }
    }
    return undefined;
  };
  const hasAvailableMove = editableOperations.some(operation => !moveDisabledReason(
    operation,
    selected.includes(operation.value),
    selected,
  ));
  const createIsValid = selected.length > 0
    && selected.every(operation => !lockedOperations.has(operation))
    && circuits.every(circuit => circuit.operations.some(operation => !selected.includes(operation)));
  const lockedMembershipChanged = [...lockedOperations].some(operation =>
    selected.includes(operation) !== Boolean(source?.operations.includes(operation)));
  const editIsValid = Boolean(source)
    && selectionChanged
    && !lockedMembershipChanged
    && replaceApprovalCircuitOperations(
      circuits,
      sourceId,
      selected,
      operations,
      removedOperations.length > 0 ? primaryCircuit?.id : undefined,
    ) !== null;
  const transferIsValid = request?.kind === 'move' ? editIsValid : createIsValid;

  const close = () => {
    void draftGuard.discardThen(onClose);
  };
  const confirmTransfer = () => {
    if (!request || request.kind === 'delete' || !transferIsValid) return;
    draftGuard.markSaved();
    if (request.kind === 'create') onCreate(selected);
    else onMove(sourceId, selected, removedOperations.length > 0 ? primaryCircuit?.id : undefined);
  };
  return <>
    <PopoverModal
      isOpen={request?.kind === 'create'}
      onOpenChange={open => { if (!open) close(); }}
      title="Crear nuevo circuito de aprobación"
      subtitle="Defina las operaciones del circuito. La asignación de aprobadores se iniciará desde cero."
      compact
      trapFocus
      maxWidthClass="max-w-lg"
      confirmLabel="Crear"
      confirmDisabled={!transferIsValid}
      onConfirm={confirmTransfer}
      closeOnConfirm={false}
    >
      {request?.kind === 'create' && <FormLayout className="gap-4">
        <OperationSelection
          operations={operations}
          selected={selected}
          disabledReason={(operation, checked, selection) => {
            if (lockedOperations.has(operation.value)) return 'Tiene aprobaciones pendientes y no se puede mover.';
            if (!checked) {
              const origin = circuits.find(circuit => circuit.operations.includes(operation.value));
              const selectedFromOrigin = selection.filter(value => origin?.operations.includes(value));
              if (origin && selectedFromOrigin.length >= origin.operations.length - 1) {
                return circuits.indexOf(origin) === 0
                  ? 'Debe quedar al menos una operación en el circuito primario.'
                  : 'Esta operación está siendo utilizada por otro circuito.';
              }
            }
            return undefined;
          }}
          legend="Operaciones del nuevo circuito"
          help="Debe seleccionar al menos una operación. Cada circuito existente debe conservar como mínimo una operación."
          onChange={setSelected}
        />
      </FormLayout>}
    </PopoverModal>

    <PopoverModal
      isOpen={request?.kind === 'move'}
      onOpenChange={open => { if (!open) close(); }}
      title="Cambiar operaciones"
      subtitle={`Seleccione las operaciones correspondientes a ${sourceReference}.`}
      compact
      trapFocus
      maxWidthClass="max-w-lg"
      confirmLabel="Guardar"
      confirmDisabled={!transferIsValid}
      onConfirm={confirmTransfer}
      closeOnConfirm={false}
    >
      {request?.kind === 'move' && <FormLayout className="gap-4">
        <OperationSelection
          operations={editableOperations}
          selected={selected}
          disabledReason={moveDisabledReason}
          legend="Operaciones del circuito"
          help={hasAvailableMove
            ? 'Permite incorporar operaciones disponibles del circuito primario. Las operaciones desmarcadas retornarán a dicho circuito.'
            : 'No hay operaciones disponibles para reasignar. Todas están asignadas y cada circuito debe conservar al menos una operación.'}
          onChange={setSelected}
        />
      </FormLayout>}
    </PopoverModal>

    <PopoverModal
      isOpen={request?.kind === 'delete'}
      onOpenChange={open => { if (!open) onClose(); }}
      title="Eliminar circuito"
      subtitle="Sus operaciones volverán al circuito primario y sus niveles de aprobación se descartarán."
      compact
      trapFocus
      maxWidthClass="max-w-md"
      confirmLabel="Eliminar"
      onConfirm={() => request?.kind === 'delete' && onDelete(request.sourceId)}
      closeOnConfirm={false}
    >
      <FormLayout className="gap-3">
        <p className="m-0 text-sm text-primary-color">
          Se eliminará <strong>{source ? approvalCircuitOptionLabel(source, false) : ''}</strong>.
          Sus operaciones pasarán al circuito primario sin conservar los niveles de este circuito.
        </p>
      </FormLayout>
    </PopoverModal>
  </>;
}

interface OperationSelectionProps {
  operations: readonly ApprovalOperationOption[];
  selected: readonly string[];
  disabledReason: (
    operation: ApprovalOperationOption,
    checked: boolean,
    selection: readonly string[],
  ) => string | undefined;
  legend: string;
  help: string;
  onChange: (operations: string[]) => void;
}

function OperationSelection({ operations, selected, disabledReason, legend, help, onChange }: OperationSelectionProps) {
  const operationById = useMemo(
    () => new Map(operations.map(operation => [operation.value, operation])),
    [operations],
  );
  const toggleOperation = useRangeSelection({
    orderedIds: operations.map(operation => operation.value),
    selectedIds: selected,
    onSelectionChange: onChange,
    isItemDisabled: (id, selection) => {
      const operation = operationById.get(id);
      return !operation || Boolean(disabledReason(operation, selection.includes(id), selection));
    },
  });

  return <fieldset className="m-0 min-w-0 border-0 p-0">
    <legend className="mb-2 p-0 text-sm font-semibold text-primary-color">{legend}</legend>
    <div className="max-h-64 overflow-y-auto divide-y divide-[var(--border-soft)] rounded-xl border border-soft sataxis-custom-scrollbar">
      {operations.map(operation => {
        const checked = selected.includes(operation.value);
        const reason = disabledReason(operation, checked, selected);
        return <LabeledCheckbox
          key={operation.value}
          label={operation.label}
          description={reason}
          checked={checked}
          disabled={Boolean(reason)}
          wrapperClassName="min-h-10 px-3 py-2.5"
          labelClassName="block text-sm leading-snug text-primary-color [overflow-wrap:anywhere]"
          onClick={event => toggleOperation(operation.value, event.shiftKey)}
        />;
      })}
    </div>
    <p className="mt-2 text-xs text-secondary-color">{help}</p>
  </fieldset>;
}
