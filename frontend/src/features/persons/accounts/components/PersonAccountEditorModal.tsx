import type { PersonAccountEditorModalProps } from '../domain/accountEditorTypes';
import { CreateAccountModal } from './editor/CreateAccountModal';
import { EditAccountModal } from './editor/EditAccountModal';

export type {
  AccountConnectorChangeReasons,
  PersonAccountDraft,
  PersonAccountEditorModalProps,
} from '../domain/accountEditorTypes';
export type { AccountConnectorRow } from '../domain/personAccountRecipientTypes';

export function PersonAccountEditorModal({
  open,
  onClose,
  disabled = false,
  busy = false,
  draft,
  onDraftChange,
  mode,
}: PersonAccountEditorModalProps) {
  const commonProps = { open, onClose, disabled, busy, draft, onDraftChange };

  return mode.type === 'create'
    ? <CreateAccountModal {...commonProps} mode={mode} />
    : <EditAccountModal key={String(mode.account.id)} {...commonProps} mode={mode} />;
}

export default PersonAccountEditorModal;
