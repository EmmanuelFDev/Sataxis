import type { EntityId } from '@/shared/entityId';
import { api } from '@/services/api';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { usePersonSynchronizationAccounts } from '../hooks/usePersonSynchronizationAccounts';
import { PersonAccessModelModal, type PersonAccessModelModalProps } from './PersonAccessModelModal';

interface PersonAccessSynchronizationModalProps extends Omit<PersonAccessModelModalProps,
  'accounts' | 'isLoadingAccounts' | 'accountsError' | 'onPreviewApprovals'> {
  personId: EntityId | null;
}

export function PersonAccessSynchronizationModal({ personId, ...props }: PersonAccessSynchronizationModalProps) {
  return props.isOpen ? <OpenSynchronizationModal personId={personId} {...props} /> : null;
}

function OpenSynchronizationModal({ personId, ...props }: PersonAccessSynchronizationModalProps) {
  const accounts = usePersonSynchronizationAccounts(personId, props.isOpen);
  return <PersonAccessModelModal {...props} accounts={accounts.data ?? []}
    onPreviewApprovals={personId ? ({ applicationScope, accountIds }) =>
      api.post<ApprovalPreview>(`/api/persons/${personId}/applyaccessmodel/approval-preview`, { applicationScope, accountIds }, { query: true }) : undefined}
    isLoadingAccounts={accounts.isLoading} accountsError={accounts.error} />;
}
