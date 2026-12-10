import type { EntityId } from '@/shared/entityId';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { useFreshDetailForEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { useGovernedResourceState } from '@/shared/governed-operations/useGovernedResourceState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type {
  ActionExecutionPolicy,
  ActionGovernancePolicy,
  SaveActionGovernancePolicyRequest,
  OperationReasonMode,
} from '../domain/accessApprovalPolicyTypes';
import { useActionGovernancePolicyQuery } from '../hooks/useActionGovernancePolicyQuery';
import { ApprovalPolicyForm } from './ApprovalPolicyForm';

interface ApprovalPolicyEditorProps {
  id: EntityId;
  placeholder?: ActionGovernancePolicy;
  actionPolicies: ActionExecutionPolicy[];
  generalReasonMode?: OperationReasonMode;
  busy: boolean;
  onCancel: () => void;
  onSavePolicy: (
    request: SaveActionGovernancePolicyRequest,
    original?: ActionGovernancePolicy,
  ) => Promise<boolean>;
  isEditing?: boolean;
  canEdit?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
}

export function ApprovalPolicyEditor({
  id,
  placeholder,
  actionPolicies,
  generalReasonMode,
  busy,
  onCancel,
  onSavePolicy,
  isEditing,
  canEdit = true,
  onIsEditingChange,
}: ApprovalPolicyEditorProps) {
  const query = useActionGovernancePolicyQuery(id, placeholder);
  const fresh = useFreshDetailForEdit(String(id), query);
  const resource = useGovernedResourceState({ entityType: 'ActionGovernancePolicy', entityId: id });
  const blocked = resource.isFetching || resource.isError || resource.data.isDeleted
    || resource.data.governedOperations.some(hasActiveGovernedOperationWork);

  if (fresh.isLoading || resource.isPending || (!fresh.item && !fresh.isError)) {
    return <DetailPanelLoading message="Cargando política de aprobación..." />;
  }
  if (fresh.isError || !fresh.item || resource.isError && resource.dataUpdatedAt === 0) {
    return <DetailPanelError message="No se pudo cargar la política de aprobación. Es posible que haya sido eliminada." />;
  }

  return (
    <ApprovalPolicyForm
      actionPolicies={actionPolicies}
      generalReasonMode={generalReasonMode}
      busy={busy}
      operationBlocked={blocked}
      governedOperations={resource.data.governedOperations}
      pendingOperations={resource.data.pendingOperations}
      initialPolicy={{ ...fresh.item, creationPending: resource.data.creationPending ?? fresh.item.creationPending }}
      onCancel={onCancel}
      onSavePolicy={onSavePolicy}
      isEditing={isEditing}
      canEdit={canEdit}
      onIsEditingChange={onIsEditingChange}
      beginEdit={async (prepare, setEditing) => {
        if (blocked || !canEdit) return false;
        return fresh.beginEdit(value => prepare({ ...value, creationPending: resource.data.creationPending ?? value.creationPending }), setEditing, () => false);
      }}
    />
  );
}
