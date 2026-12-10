import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import React from 'react';
import {
  Eye,
  Check,
  X,
  Calendar,
  Play,
  RotateCcw,
  RotateCw,
  Clock,
  CheckCheck,
} from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { AccessChangeTask } from '../../domain/accessChangeTask.types';
import { evaluateModelTaskCapabilities } from '../../domain/accessChangeTask.capabilities';
import { resolveModelChangeLifecycleStatus } from '../../domain/accessChangeTask.presentation';

export interface AccessChangeTaskActionsMenuProps {
  task: AccessChangeTask;
  currentSysUserCanApprove?: boolean;
  onOpenDetail?: (task: AccessChangeTask) => void;
  onApprove?: (task: AccessChangeTask) => void;
  onReject?: (task: AccessChangeTask) => void;
  onSchedule?: (task: AccessChangeTask) => void;
  onApplyNow?: (task: AccessChangeTask) => void;
  onRevert?: (task: AccessChangeTask) => void;
  onRetryDispatch?: (task: AccessChangeTask) => void;
  onRetryDerivedFailures?: (task: AccessChangeTask) => void;
  onExtendExpiration?: (task: AccessChangeTask) => void;
  onAcknowledgeExpiration?: (task: AccessChangeTask) => void;
}

export const AccessChangeTaskActionsMenu: React.FC<AccessChangeTaskActionsMenuProps> = ({
  task,
  currentSysUserCanApprove = false,
  onOpenDetail,
  onApprove,
  onReject,
  onSchedule,
  onApplyNow,
  onRevert,
  onRetryDispatch,
  onRetryDerivedFailures,
  onExtendExpiration,
  onAcknowledgeExpiration,
}) => {
  const caps = evaluateModelTaskCapabilities(task, currentSysUserCanApprove);
  const isPendingApproval = resolveModelChangeLifecycleStatus(task) === 'PendingApproval';
  const actions: React.ReactNode[] = [];

  if (onOpenDetail) {
    actions.push(
      <DropdownListItem
        key="detail"
        icon={<Eye className="size-4 text-inherit" />}
        label="Ver detalle"
        onClick={() => onOpenDetail(task)}
      />
    );
  }

  // Aprobar
  if (isPendingApproval && onApprove) {
    actions.push(
      <DropdownListItem
        key="approve"
        icon={<Check className="size-4 text-secondary-color" />}
        label="Aprobar"
        isDisabled={!caps.canApprove.allowed}
        disabledReason={caps.canApprove.blockReason}
        onClick={() => onApprove(task)}
      />
    );
  }

  // Rechazar
  if (isPendingApproval && onReject) {
    actions.push(
      <DropdownListItem
        key="reject"
        icon={<X className="size-4 text-secondary-color" />}
        label="Rechazar"
        isDisabled={!caps.canReject.allowed}
        disabledReason={caps.canReject.blockReason}
        onClick={() => onReject(task)}
      />
    );
  }

  // Programar
  if (caps.canSchedule.allowed && onSchedule) {
    actions.push(
      <DropdownListItem
        key="schedule"
        icon={<Calendar className="size-4 text-inherit" />}
        label="Programar"
        onClick={() => onSchedule(task)}
      />
    );
  }

  // Aplicar inmediatamente
  if (caps.canApply.allowed && onApplyNow) {
    actions.push(
      <DropdownListItem
        key="apply"
        icon={<Play className="size-4 text-inherit" />}
        label="Aplicar ahora"
        onClick={() => onApplyNow(task)}
      />
    );
  }

  // Reintentar despacho
  if (caps.canRetryDispatch.allowed && onRetryDispatch) {
    actions.push(
      <DropdownListItem
        key="retryDispatch"
        icon={<RotateCw className="size-4 text-inherit" />}
        label={task.executor === 'Api' ? 'Reintentar aplicación' : 'Reintentar despacho'}
        onClick={() => onRetryDispatch(task)}
      />
    );
  }

  if (getDerivedFailureCounts(task.childSummary).attention > 0 && onRetryDerivedFailures) {
    actions.push(
      <DropdownListItem
        key="retryDerivedFailures"
        icon={<RotateCw className="size-4 text-inherit" />}
        label="Reintentar trabajos derivados"
        className="hover:!bg-muted hover:!text-primary-color"
        onClick={() => onRetryDerivedFailures(task)}
      />
    );
  }

  // Revertir propuesta
  if (caps.canRevert.allowed && onRevert) {
    actions.push(
      <DropdownListItem
        key="revert"
        icon={<RotateCcw className="size-4 text-inherit" />}
        label={task.executor === 'Api' ? 'Retirar propuesta' : 'Revertir propuesta'}
        onClick={() => onRevert(task)}
      />
    );
  }

  // Agile: Prorrogar
  if (caps.canExtendExpiration.allowed && onExtendExpiration) {
    actions.push(
      <DropdownListItem
        key="extend"
        icon={<Clock className="size-4 text-inherit" />}
        label="Prorrogar"
        onClick={() => onExtendExpiration(task)}
      />
    );
  }

  // Agile: Reconocer / Confirmar
  if (caps.canAcknowledgeExpiration.allowed && onAcknowledgeExpiration) {
    actions.push(
      <DropdownListItem
        key="acknowledge"
        icon={<CheckCheck className="size-4 text-emerald-600" />}
        label="Confirmar"
        className="text-emerald-600 hover:text-emerald-700 "
        onClick={() => onAcknowledgeExpiration(task)}
      />
    );
  }

  return (
    <div
      className="flex w-full justify-end"
      onClick={(e) => e.stopPropagation()}
    >
      <TableButtonDropdown headerMode="none" buttons={actions} />
    </div>
  );
};
