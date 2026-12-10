import {
  BadgeCheck,
  CalendarPlus,
  Clock3,
  Link2,
  Move,
  Pencil,
  Plus,
  RefreshCw,
  Search,
  Settings2,
  ShieldCheck,
  ShieldX,
  Trash2,
  Unlink,
  Upload,
  type LucideIcon,
} from 'lucide-react';
import { IndicatorPill } from '@/shared/ui/IndicatorPill';
import { StatusIndicatorIcon } from '@/shared/ui/StatusIndicatorIcon';
import { actionGovernanceOperationLabel } from '../domain/actionGovernancePresentation';

interface OperationPresentation {
  Icon: LucideIcon;
}

const OPERATION_PRESENTATION: Record<string, OperationPresentation> = {
  Create: { Icon: Plus },
  UpdateAttributes: { Icon: Pencil },
  Move: { Icon: Move },
  Expire: { Icon: Clock3 },
  Delete: { Icon: Trash2 },
  AssignRelation: { Icon: Link2 },
  RemoveRelation: { Icon: Unlink },
  ChangeTechnicalComposition: { Icon: Settings2 },
  Reconcile: { Icon: RefreshCw },
  Grant: { Icon: ShieldCheck },
  Revoke: { Icon: ShieldX },
  Query: { Icon: Search },
  Verify: { Icon: BadgeCheck },
  PublishVersion: { Icon: Upload },
  ExtendValidity: { Icon: CalendarPlus },
};

function operationPresentation(operationType: string): OperationPresentation {
  return OPERATION_PRESENTATION[operationType]
    ?? { Icon: Settings2 };
}

function isDestructiveOperation(operationType: string) {
  return operationType === 'Delete';
}

export function ActionGovernanceOperationIcon({ operationType }: { operationType: string }) {
  if (operationType === 'Activate' || operationType === 'Deactivate') {
    return (
      <StatusIndicatorIcon
        tone={operationType === 'Activate' ? 'active' : 'neutral'}
        className="!size-3.5"
      />
    );
  }

  const { Icon } = operationPresentation(operationType);
  const colorClassName = isDestructiveOperation(operationType) ? 'text-rose-600' : 'text-secondary-color';
  return (
    <span className="inline-flex size-3.5 shrink-0 items-center justify-center" aria-hidden="true">
      <Icon className={`!size-3.5 ${colorClassName}`} />
    </span>
  );
}

export function ActionGovernanceOperationPill({
  entityType,
  operationType,
  operationLabel,
}: {
  entityType: string;
  operationType: string;
  operationLabel?: string | null;
}) {
  const label = actionGovernanceOperationLabel(entityType, operationType, operationLabel);
  return (
    <IndicatorPill
      label={label}
      title={label}
      icon={<ActionGovernanceOperationIcon operationType={operationType} />}
    />
  );
}
