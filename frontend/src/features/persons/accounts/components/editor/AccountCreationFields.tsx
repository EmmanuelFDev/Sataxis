import { useId } from 'react';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout';
import { Switch } from '@/shared/ui/Switch';
import type { PersonAccountDraft, PersonAccountDraftField } from '../../domain/accountEditorTypes';

interface AccountCreationFieldsProps {
  draft: PersonAccountDraft;
  disabled: boolean;
  onDraftChange: <Field extends PersonAccountDraftField>(field: Field, value: PersonAccountDraft[Field]) => void;
}

export function AccountCreationIdentityFields({ draft, disabled, onDraftChange }: AccountCreationFieldsProps) {
  const usernameId = useId();
  const domainId = useId();
  return (
    <FormGrid cols={2}>
      <FormItem label="Nombre de cuenta" htmlFor={usernameId} required>
        <Input
          id={usernameId}
          disabled={disabled}
          value={draft.username}
          onChange={(event) => onDraftChange('username', event.target.value)}
          placeholder="BD0001, jgarcia, cuenta SAP..."
          className="h-10 text-sm"
        />
      </FormItem>
      <FormItem label="Dominio / ámbito" htmlFor={domainId}>
        <Input
          id={domainId}
          disabled={disabled}
          value={draft.domain}
          onChange={(event) => onDraftChange('domain', event.target.value)}
          placeholder="CORP, SAP300, instancia SQL..."
          className="h-10 text-sm"
        />
      </FormItem>
    </FormGrid>
  );
}

export function AccountCreationOptions({ draft, disabled, onDraftChange, multiple = false }:
  AccountCreationFieldsProps & { multiple?: boolean }) {
  const notesId = useId();
  return <>
    <FormItem label="Observaciones" htmlFor={notesId}>
      <Textarea
        id={notesId}
        disabled={disabled}
        value={draft.notes}
        onChange={(event) => onDraftChange('notes', event.target.value)}
        placeholder="Información adicional de la Cuenta"
        className="min-h-[80px] resize-y text-sm"
      />
    </FormItem>
    <FormGrid cols={2} className="mt-3">
    <div className="rounded-lg border border-soft p-3"><Switch
      checked={draft.isPrivileged}
      onCheckedChange={(checked) => onDraftChange('isPrivileged', checked)}
      disabled={disabled}
      label="Cuenta privilegiada"
      description="Cuenta con privilegios elevados o acceso sensible."
    /></div>
    <div className="rounded-lg border border-soft p-3"><Switch
      checked={!multiple && Boolean(draft.isMainAccount)}
      onCheckedChange={(checked) => onDraftChange('isMainAccount', checked)}
      disabled={disabled || multiple}
      label="Cuenta principal"
      description={multiple ? 'La creación múltiple no elige una principal. Puede seleccionarla después.'
        : 'Su nombre se utiliza como referencia en las reglas de nombres que dependen de la Cuenta principal.'}
    /></div>
    </FormGrid>
  </>;
}
