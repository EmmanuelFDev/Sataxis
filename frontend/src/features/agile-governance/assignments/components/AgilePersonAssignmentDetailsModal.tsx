import { AgilePersonAssignmentCreateModal, type AgilePersonAssignmentModalItem } from './AgilePersonAssignmentCreateModal';

export type AgilePersonAssignmentDetailsItem = AgilePersonAssignmentModalItem;

export interface AgilePersonAssignmentDetailsModalProps {
  open: boolean;
  item: AgilePersonAssignmentDetailsItem;
  onClose: () => void;
}

export function AgilePersonAssignmentDetailsModal({
  open,
  item,
  onClose,
}: AgilePersonAssignmentDetailsModalProps) {
  if (!open) return null;

  return (
    <AgilePersonAssignmentCreateModal
      open
      mode="view"
      assignment={item}
      target={{
        scope: 'role',
        role: {
          id: item.agileRoleId,
          code: item.agileRoleCode ?? '',
          name: item.agileRoleName,
        },
      }}
      isSubmitting={false}
      onClose={onClose}
    />
  );
}
