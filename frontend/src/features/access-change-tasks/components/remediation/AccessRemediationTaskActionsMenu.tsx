import React from 'react';
import { useNavigate } from 'react-router-dom';
import { Eye, ExternalLink } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { AccessRemediationActionKind, AccessRemediationTask } from '../../domain/accessRemediationTask.types';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import { accessRemediationActionItems } from './accessRemediationActionItems';

export interface AccessRemediationTaskActionsMenuProps {
  task: AccessRemediationTask;
  onOpenDetail?: (task: AccessRemediationTask) => void;
  onAction?: (action: AccessRemediationActionKind, task: AccessRemediationTask) => void;
}

export const AccessRemediationTaskActionsMenu: React.FC<AccessRemediationTaskActionsMenuProps> = ({ task, onOpenDetail, onAction }) => {
  const navigate = useNavigate();
  const actions: React.ReactNode[] = [];
  if (onOpenDetail) actions.push(<DropdownListItem key="detail" icon={<Eye className="size-4 text-inherit" />}
    label="Ver detalle" onClick={() => onOpenDetail(task)} />);
  if (onAction) for (const { action, label, Icon, disabled, tooltip, className } of accessRemediationActionItems(task)) {
    actions.push(<DropdownListItem key={action} icon={<Icon className="size-4 text-inherit" />}
      label={label} className={className} isDisabled={disabled} disabledReason={disabled ? tooltip : undefined}
      onClick={disabled ? undefined : () => onAction(action, task)} />);
  }
  if (task.executionQueueItemId) actions.push(<DropdownListItem key="worker-job" icon={<ExternalLink className="size-4 text-inherit" />}
    label="Ir a trabajo en cola" onClick={() => {
      const target = workerOperationNavigation(String(task.executionQueueItemId));
      navigate(target.to, { state: target.state });
    }} />);
  return <div className="flex w-full justify-end" onClick={event => event.stopPropagation()}>
    <TableButtonDropdown headerMode="none" buttons={actions} />
  </div>;
};
