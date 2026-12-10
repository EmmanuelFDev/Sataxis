import React, { useState } from 'react';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import type {
  AccessDeviation,
  AccessDeviationResolutionAction,
  ResolveRecipientAccountHandler,
} from '../domain/accessDeviationTypes';
import { AccessDeviationResolutionActions } from './AccessDeviationResolutionActions';
import { accessDeviationTitle } from '../domain/accessDeviationPresentation';

export interface AccessDeviationResolutionModalProps {
  open: boolean;
  deviation: AccessDeviation | null;
  disabled?: boolean;
  actionDisabled?: boolean;
  onResolve: ResolveRecipientAccountHandler;
  onApplyAction: (
    deviation: AccessDeviation,
    action: AccessDeviationResolutionAction,
    comment: string,
  ) => Promise<void>;
  onClose: () => void;
}

export const AccessDeviationResolutionModal: React.FC<AccessDeviationResolutionModalProps> = ({
  open,
  deviation,
  disabled = false,
  actionDisabled = false,
  onResolve,
  onApplyAction,
  onClose,
}) => {
  const [actionOpen, setActionOpen] = useState(false);
  if (!open || !deviation) return null;

  return (
    <ActionModalLayout
      open={open}
      onClose={() => { if (!actionOpen) onClose(); }}
      title={`Resolución de desvío · ${accessDeviationTitle(deviation) || 'Sin número'}`}
      subtitle="Elegí la acción según el hallazgo y documentá el motivo."
      maxWidth="w-[560px]"
    >
      <div className="flex flex-col gap-6 p-0 pb-2">
        <AccessDeviationResolutionActions deviation={deviation}
          disabled={disabled || actionDisabled} onApplyAction={onApplyAction} onResolve={onResolve}
          onOpenChange={setActionOpen} />
      </div>
    </ActionModalLayout>
  );
};

export default AccessDeviationResolutionModal;
