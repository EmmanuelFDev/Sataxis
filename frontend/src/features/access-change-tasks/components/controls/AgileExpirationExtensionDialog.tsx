import React from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { InstantPicker } from '@/components/ui/InstantPicker';
import { CalendarClock } from 'lucide-react';
import { isExactInstant } from '@/services/exactSystemTime';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export interface AgileExpirationExtensionDialogProps {
  isOpen: boolean;
  title: string;
  subtitle?: string;
  businessTimeZone?: string;
  expirationAt: string;
  reason: string;
  reasonMode: OperationReasonMode | null;
  isProcessing?: boolean;
  onExpirationChange: (value: string) => void;
  onReasonChange: (value: string) => void;
  onCancel: () => void;
  onSubmit: () => void | Promise<void>;
}

export const AgileExpirationExtensionDialog: React.FC<AgileExpirationExtensionDialogProps> = ({
  isOpen,
  title,
  subtitle,
  expirationAt,
  reason,
  reasonMode,
  isProcessing = false,
  onExpirationChange,
  onReasonChange,
  onCancel,
  onSubmit,
}) => {
  if (!isOpen) return null;

  const canSubmit = isExactInstant(expirationAt) && Boolean(reasonMode)
    && (reasonMode !== 'Required' || Boolean(reason.trim())) && reason.length <= 4000;

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4 animate-in fade-in duration-150"
      onClick={onCancel}
    >
      <div
        className="w-full max-w-lg rounded-xl border border-soft bg-background p-6 shadow-2xl flex flex-col gap-4 animate-in zoom-in-95 duration-150"
        onClick={(e) => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
      >
        <div className="space-y-1">
          <div className="flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wider text-secondary-color">
            <CalendarClock className="size-3.5 text-secondary-color" />
            <span>Vencimiento Agile</span>
          </div>
          <h3 className="text-base font-bold text-primary-color">Prorrogar vigencia</h3>
          <p className="text-xs text-secondary-color break-words">{title}</p>
          {subtitle && (
            <p className="text-xs text-secondary-color break-words">{subtitle}</p>
          )}
        </div>

        <div className="space-y-4">
          <div className="space-y-2">
            <span className="text-xs font-medium text-primary-color">Nueva fecha y hora de vencimiento</span>
            <InstantPicker
              value={expirationAt}
              onChange={onExpirationChange}
              disabled={isProcessing}
              required
            />
          </div>

          {reasonMode
            ? <OperationReasonField id="agile-expiration-extension-reason" mode={reasonMode}
                requiredByApproval={false} value={reason} onChange={onReasonChange} disabled={isProcessing} />
            : <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo.</p>}
        </div>

        <div className="flex items-center justify-end gap-2 pt-2">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={onCancel}
            disabled={isProcessing}
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={() => void onSubmit()}
            disabled={isProcessing || !canSubmit}
            loading={isProcessing}
          >
            Guardar
          </Button>
        </div>
      </div>
    </div>
  );
};

export default AgileExpirationExtensionDialog;
