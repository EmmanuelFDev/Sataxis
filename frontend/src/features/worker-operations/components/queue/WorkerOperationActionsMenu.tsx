import React from 'react';
import { ExternalLink, Eye, Pause, Play, RotateCw, XCircle, Search, Unlock } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { getWorkerItemCapabilities } from '../../domain/workerOperationCapabilities';

export interface WorkerOperationActionsMenuProps {
  item: WorkerQueueItem;
  onPause?: (item: WorkerQueueItem) => void;
  onResume?: (item: WorkerQueueItem) => void;
  onRetry?: (item: WorkerQueueItem) => void;
  onCancel?: (item: WorkerQueueItem) => void;
  onObserve?: (item: WorkerQueueItem) => void;
  onOpenDetail?: (item: WorkerQueueItem) => void;
  onCloseAdministrative?: (item: WorkerQueueItem) => void;
  onRecoverOperability?: (item: WorkerQueueItem) => void;
  onResolveExternalOutcome?: (item: WorkerQueueItem) => void;
  operationalTaskAction?: { label: string; onClick: () => void };
}

export const WorkerOperationActionsMenu: React.FC<WorkerOperationActionsMenuProps> = ({
  item,
  onPause,
  onResume,
  onRetry,
  onCancel,
  onObserve,
  onOpenDetail,
  onCloseAdministrative,
  onRecoverOperability,
  onResolveExternalOutcome,
  operationalTaskAction,
}) => {
  const closure = item.actionCapabilities?.canCloseAdministrative;
  const caps = getWorkerItemCapabilities(item);
  const actions: React.ReactNode[] = [];
  if (operationalTaskAction) {
    actions.push(
      <DropdownListItem
        key="operational-task"
        icon={<ExternalLink className="size-4 text-inherit" />}
        label={operationalTaskAction.label}
        onClick={operationalTaskAction.onClick}
      />
    );
  }
  if (closure?.visible && !item.actionCapabilities?.canRecoverOperability?.visible && onCloseAdministrative) actions.push(<DropdownListItem key="close-administrative"
    icon={<Eye className="size-4 text-inherit" />} label="Cerrar seguimiento" isDisabled={!closure.allowed}
    disabledReason={closure.blockReason} onClick={closure.allowed ? () => onCloseAdministrative(item) : undefined} />);
  if (item.actionCapabilities?.canRecoverOperability?.visible && onRecoverOperability) {
    const capability = item.actionCapabilities.canRecoverOperability;
    actions.push(<DropdownListItem key="recover-operability" icon={<Unlock className="size-4 text-inherit" />}
      label="Permitir nuevos cambios" isDisabled={!capability.allowed} disabledReason={capability.blockReason}
      onClick={capability.allowed ? () => onRecoverOperability(item) : undefined} />);
  }

  if (item.actionCapabilities?.canResolveExternalOutcome?.visible && onResolveExternalOutcome) {
    const capability = item.actionCapabilities.canResolveExternalOutcome;
    actions.push(<DropdownListItem key="resolve-outcome" icon={<Search className="size-4 text-inherit" />}
      label="Resolver reserva externa" isDisabled={!capability.allowed} disabledReason={capability.blockReason}
      onClick={capability.allowed ? () => onResolveExternalOutcome(item) : undefined} />);
  }

  if (onOpenDetail) {
    actions.push(
      <DropdownListItem
        key="view"
        icon={<Eye className="size-4 text-inherit" />}
        label="Ver detalle"
        onClick={() => onOpenDetail(item)}
      />
    );
  }

  if (caps.canPause && onPause) {
    actions.push(
      <DropdownListItem
        key="pause"
        icon={<Pause className="size-4 text-inherit" />}
        label="Pausar"
        onClick={() => onPause(item)}
      />
    );
  }

  if (caps.canResume && onResume) {
    actions.push(
      <DropdownListItem
        key="resume"
        icon={<Play className="size-4 text-inherit" />}
        label="Reanudar"
        onClick={() => onResume(item)}
      />
    );
  }

  if ((caps.canRetry || item.actionCapabilities?.canRetry.visible) && onRetry) {
    actions.push(
      <DropdownListItem
        key="retry"
        icon={<RotateCw className="size-4 text-inherit" />}
        label="Reintentar"
        isDisabled={!caps.canRetry}
        disabledReason={caps.retryBlockReason ?? undefined}
        onClick={caps.canRetry ? () => onRetry(item) : undefined}
      />
    );
  }

  const observeBlockedByPreflight = item.actionCapabilities?.canObserve?.visible === true
    && !caps.canObserve;

  if ((caps.canObserve || observeBlockedByPreflight) && onObserve) {
    actions.push(
      <DropdownListItem
        key="observe"
        icon={<Search className="size-4 text-inherit" />}
        label="Consultar sin modificar"
        isDisabled={!caps.canObserve}
        disabledReason={caps.observeBlockReason ?? undefined}
        onClick={caps.canObserve ? () => onObserve(item) : undefined}
      />
    );
  }

  if (caps.canCancel && onCancel) {
    actions.push(
      <DropdownListItem
        key="cancel"
        icon={<XCircle className="size-4 text-inherit text-rose-500" />}
        label="Cancelar"
        className="text-rose-500 hover:text-rose-600 "
        onClick={() => onCancel(item)}
      />
    );
  }

  return (
    <div
      className="flex shrink-0 items-center justify-end"
      onClick={(e) => e.stopPropagation()}
    >
      <TableButtonDropdown headerMode="none" buttons={actions} />
    </div>
  );
};
