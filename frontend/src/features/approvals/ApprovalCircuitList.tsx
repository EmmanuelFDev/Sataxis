import { Pencil, Plus, Trash2 } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { Button } from '@/components/ui/button';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { CompactItemSummary } from '@/shared/ui/OverflowItemListTooltip';
import type { ApprovalOperationOption } from './approvalCircuitModel';
import type { ApprovalPolicyFlow } from './approvalTypes';

interface Props {
  circuits: readonly ApprovalPolicyFlow[];
  operations: readonly ApprovalOperationOption[];
  lockedOperations: ReadonlySet<string>;
  disabled?: boolean;
  onCreate: () => void;
  onMove: (sourceId: string) => void;
  onDelete: (sourceId: string) => void;
}

export function ApprovalCircuitList({
  circuits,
  operations,
  lockedOperations,
  disabled,
  onCreate,
  onMove,
  onDelete,
}: Props) {
  const operationLabels = new Map(operations.map(operation => [operation.value, operation.label]));
  const creationSource = circuits.find(circuit => circuit.operations.length > 1
    && circuit.operations.some(operation => !lockedOperations.has(operation)));
  const creationDisabledReason = creationSource
    ? undefined
    : circuits.every(circuit => circuit.operations.length <= 1)
      ? 'Todas las operaciones ya pertenecen a circuitos individuales.'
      : 'Las operaciones disponibles tienen aprobaciones pendientes y no se pueden separar.';

  return <section aria-labelledby="approval-circuits-title" className="flex shrink-0 flex-col gap-2">
    <div className="flex items-center justify-between gap-3">
      <h3 id="approval-circuits-title" className="m-0 text-sm font-semibold text-primary-color">Circuitos de aprobación</h3>
      <UiTooltip text={creationDisabledReason ?? ''} disabled={!creationDisabledReason} triggerClassName="inline-flex">
        <span className="inline-flex">
          <Button
            type="button"
            variant="ghost"
            size="xs"
            disabled={disabled || !creationSource}
            onClick={onCreate}
          >
            <Plus aria-hidden="true" /> Crear nuevo circuito
          </Button>
        </span>
      </UiTooltip>
    </div>
    <div role="list" aria-label="Circuitos de aprobación" className="divide-y divide-[var(--border-soft)] overflow-hidden rounded-xl border border-soft bg-white">
      {circuits.map((circuit, index) => {
        const structureLocked = circuit.operations.some(operation => lockedOperations.has(operation));
        const primary = circuits[0];
        const canEdit = !disabled && index > 0 && !structureLocked;
        const primaryLocked = primary.operations.some(operation => lockedOperations.has(operation));
        const canDelete = !disabled && index > 0 && !structureLocked && !primaryLocked;
        const operationNames = circuit.operations.map(operation => operationLabels.get(operation) ?? operation);
        const title = index === 0
          ? 'Circuito primario'
          : <>Circuito para <CompactItemSummary items={operationNames} tooltipTitle="Operaciones del circuito" /></>;
        const subtitle = operationNames.length > 0
          ? operationNames.join(' · ')
          : 'Sin operaciones asignadas';

        return <div
          key={circuit.id}
          role="listitem"
          className="flex min-h-14 items-center gap-3 px-3 py-2 transition-colors hover:bg-[var(--background-muted)]/50"
        >
          <div className="min-w-0 flex-1 text-left">
            <div className="flex min-w-0 items-center gap-1 truncate text-sm font-semibold text-primary-color">{title}</div>
            <span className="mt-0.5 block truncate text-xs font-normal text-secondary-color">{subtitle}</span>
          </div>
          <div className="w-8 shrink-0">
            <TableButtonDropdown headerMode="none" buttons={[
              <DropdownListItem
                key="move"
                icon={<Pencil />}
                label="Cambiar operaciones"
                isDisabled={!canEdit}
                disabledReason={index === 0
                  ? 'Las operaciones del circuito primario se separan creando un nuevo circuito.'
                  : 'No se puede modificar mientras tenga aprobaciones pendientes.'}
                onClick={() => onMove(circuit.id)}
              />,
              ...(circuits.length > 1 ? [<DropdownListItem
                key="delete"
                icon={<Trash2 />}
                label="Eliminar circuito"
                isDanger
                isDisabled={!canDelete}
                disabledReason={index === 0
                  ? 'El circuito primario no se puede eliminar; es posible fusionarlo con otro circuito.'
                  : structureLocked || primaryLocked
                    ? 'No se puede eliminar mientras el circuito o el circuito primario tengan aprobaciones pendientes.'
                    : undefined}
                onClick={() => onDelete(circuit.id)}
              />] : []),
            ]} />
          </div>
        </div>;
      })}
    </div>
  </section>;
}
