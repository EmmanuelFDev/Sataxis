import { useState } from 'react';
import { ChevronDown, ListChecks } from 'lucide-react';
import { UiTooltip } from '@/components/tooltip/tooltip';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import { DropdownListBody, DropdownListContainer } from '@/components/ui/DropdownListLayout';
import { Pill } from '@/shared/ui/Pill/Pill';
import { actionGovernanceOperationLabel } from '../domain/actionGovernancePresentation';
import {
  ActionGovernanceOperationIcon,
  ActionGovernanceOperationPill,
} from './ActionGovernanceOperationPill';

export function ActionGovernanceOperationsCell({ entityType, operationTypes, labels }: {
  entityType: string;
  operationTypes: string[];
  labels: ReadonlyMap<string, string>;
}) {
  const [open, setOpen] = useState(false);

  if (operationTypes.length === 0) return null;

  if (operationTypes.length === 1) {
    const operationType = operationTypes[0];
    return (
      <div className="flex min-w-0 items-center py-1">
        <ActionGovernanceOperationPill
          entityType={entityType}
          operationType={operationType}
          operationLabel={labels.get(`${entityType}/${operationType}`)}
        />
      </div>
    );
  }

  const operationLabels = operationTypes.map(operationType => actionGovernanceOperationLabel(
    entityType,
    operationType,
    labels.get(`${entityType}/${operationType}`),
  ));

  return (
    <div
      className="flex min-w-0 items-center py-1"
      onClick={event => event.stopPropagation()}
    >
      <DropdownMenu open={open} onOpenChange={setOpen}>
        <UiTooltip
          text={operationLabels.join(' · ')}
          disabled={open}
          suppressAfterClick
          side="top"
          align="start"
        >
          <DropdownMenuTrigger asChild>
            <button
              type="button"
              className="inline-flex max-w-full overflow-hidden rounded-md border-0 bg-transparent p-0"
              aria-label={`${operationTypes.length} operaciones`}
            >
              <Pill size="sm" variant="slate" className="flex items-center justify-start gap-2">
                <ListChecks className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
                <span className="whitespace-nowrap text-xs font-medium">
                  {operationTypes.length} operaciones
                </span>
                <ChevronDown className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
              </Pill>
            </button>
          </DropdownMenuTrigger>
        </UiTooltip>
        <DropdownMenuContent
          align="start"
          sideOffset={4}
          aria-label="Operaciones incluidas"
          className="max-h-80 max-w-80 min-w-[100px] w-fit overflow-y-auto overscroll-contain border-none bg-transparent p-0 shadow-lg"
          onClick={event => event.stopPropagation()}
        >
          <DropdownListContainer>
            <DropdownListBody>
              {operationTypes.map((operationType, index) => {
                const label = operationLabels[index];
                return (
                  <DropdownMenuItem
                    key={operationType}
                    className="w-full gap-2 rounded-md px-3 py-1.5 text-secondary-color focus:bg-zinc-100 focus:text-zinc-900"
                  >
                    <ActionGovernanceOperationIcon operationType={operationType} />
                    <span className="whitespace-normal">{label}</span>
                  </DropdownMenuItem>
                );
              })}
            </DropdownListBody>
          </DropdownListContainer>
        </DropdownMenuContent>
      </DropdownMenu>
    </div>
  );
}
