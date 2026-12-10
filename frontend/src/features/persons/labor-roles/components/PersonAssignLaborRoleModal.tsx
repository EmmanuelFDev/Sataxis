import React, { useState, useEffect, useCallback } from 'react';
import { Button } from '@/components/ui/button';
import { Label } from '@/components/ui/label';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { ActionModalLayout, type ActionModalStepView } from '@/shared/ui/Modal';
import { LaborRoleSelect, type LaborRoleOptionItem } from '@/features/labor-roles';
import { notifyError } from '@/shared/hooks/useToastNotification';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

export interface PersonAssignLaborRoleModalProps {
  open: boolean;
  onClose: () => void;
  disabled?: boolean;
  assignedLaborRoleIds?: string[];
  isSubmitting?: boolean;
  onSubmit: (role: LaborRoleOptionItem) => Promise<boolean | void> | boolean | void;
  className?: string;
  accountReviewControl?: React.ReactNode;
  accountResolutionDirty?: boolean;
  accountStepView?: ActionModalStepView | null;
}

export function PersonAssignLaborRoleModal({
  open,
  onClose,
  disabled = false,
  assignedLaborRoleIds = [],
  isSubmitting = false,
  onSubmit,
  className,
  accountReviewControl,
  accountResolutionDirty = false,
  accountStepView = null,
}: PersonAssignLaborRoleModalProps) {
  const [selectedLaborRole, setSelectedLaborRole] = useState<LaborRoleOptionItem | null>(null);
  const [formError, setFormError] = useState<string | undefined>();
  const [isLocalSubmitting, setIsLocalSubmitting] = useState(false);

  // Resetear estado al abrir el modal
  useEffect(() => {
    if (open) {
      setSelectedLaborRole(null);
      setFormError(undefined);
      setIsLocalSubmitting(false);
    }
  }, [open]);

  const isBusy = isSubmitting || isLocalSubmitting;
  const guard = useUnsavedChangesGuard(open && Boolean(selectedLaborRole || accountResolutionDirty), open && isBusy, { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };
  const isAddDisabled = !selectedLaborRole || disabled || isBusy;

  const handleSubmit = useCallback(
    async (e?: React.SyntheticEvent) => {
      e?.preventDefault();
      e?.stopPropagation();

      if (!selectedLaborRole || isAddDisabled) return;

      setFormError(undefined);
      setIsLocalSubmitting(true);

      try {
        const result = await onSubmit(selectedLaborRole);
        if (result !== false) {
          onClose();
        }
      } catch (err: unknown) {
        const errorMsg =
          err instanceof Error ? err.message : 'Ocurrió un error al asignar el rol laboral.';
        setFormError(errorMsg);
        notifyError(errorMsg);
      } finally {
        setIsLocalSubmitting(false);
      }
    },
    [selectedLaborRole, isAddDisabled, onSubmit, onClose],
  );

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Asignar rol laboral"
      subtitle="Asignación directa que complementa a los roles obtenidos por estructura."
      modalHeight="auto"
      activeStepView={accountStepView}
      disabled={disabled}
      isSubmitting={isBusy}
      className={className}
      onKeyDown={(e) => {
        if (e.key === 'Enter' && !isAddDisabled) {
          e.preventDefault();
          e.stopPropagation();
          void handleSubmit(e);
        }
      }}
      footer={
        <>
          {accountReviewControl}
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={(e) => {
              e.preventDefault();
              e.stopPropagation();
              close();
            }}
            disabled={isBusy}
            className="h-9 px-4"
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={(e) => {
              e.preventDefault();
              e.stopPropagation();
              void handleSubmit(e);
            }}
            disabled={isAddDisabled}
            className="h-9 px-4"
            data-testid="submit-assign-labor-role-btn"
          >
            {isBusy ? 'Asignando…' : 'Asignar'}
          </Button>
        </>
      }
    >
      {formError && (
        <InlineCallout tone="danger" size="sm">
          {formError}
        </InlineCallout>
      )}

      {/* Selector de Rol Laboral */}
      <div className="flex flex-col gap-1.5">
        <Label required>
          Rol laboral
        </Label>
        <LaborRoleSelect
          value={selectedLaborRole?.id}
          selectedOption={selectedLaborRole}
          excludeIds={assignedLaborRoleIds}
          disabled={disabled || isBusy}
          onChange={(_id, opt) => {
            setFormError(undefined);
            setSelectedLaborRole(opt ?? null);
          }}
          placeholder="Seleccionar rol laboral..."
        />
      </div>
    </ActionModalLayout>
  );
}

export default PersonAssignLaborRoleModal;
