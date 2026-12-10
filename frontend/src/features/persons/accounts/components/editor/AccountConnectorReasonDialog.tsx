import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { FormItem } from '@/shared/ui/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal';
import type { AccountConnectorChange } from '../../domain/accountEditorTypes';

export function AccountConnectorReasonDialog({
  change,
  reason,
  onReasonChange,
  onCancel,
  onConfirm,
}: {
  change?: AccountConnectorChange;
  reason: string;
  onReasonChange: (reason: string) => void;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <ActionModalLayout
      open={Boolean(change)}
      onClose={onCancel}
      className="lg:w-[580px] max-w-xl"
      title={change?.action === 'remove'
        ? 'Justificar desvinculación'
        : 'Justificar alta de Conector'}
      subtitle={change
        ? `${change.action === 'remove' ? 'Se desvinculará' : 'Se vinculará'} ${change.connectorName} al guardar la Cuenta.`
        : undefined}
      maxWidth="w-full max-w-md"
      footer={(
        <>
          <Button type="button" variant="ghost" size="sm" onClick={onCancel}>
            Cancelar
          </Button>
          <Button
            type="button"
            variant="default"
            size="sm"
            disabled={!reason.trim()}
            onClick={onConfirm}
          >
            Confirmar cambio
          </Button>
        </>
      )}
    >
      <FormItem label="Motivo" required>
        <Textarea
          autoFocus
          value={reason}
          onChange={(event) => onReasonChange(event.target.value)}
          placeholder={change?.action === 'remove'
            ? 'Motivo de la desvinculación del Conector'
            : 'Motivo del alta del Conector'}
          className="min-h-[88px] text-xs"
        />
      </FormItem>
    </ActionModalLayout>
  );
}
