import { useMemo, useState } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import Button from '@/components/ui/AxisButton/Button';
import { FormItem } from '@/shared/ui/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { AccountNamePolicy } from '../../account-discovery/accountPolicyTypes';
import { AccountPolicyHelp } from '../../account-discovery/AccountPolicyHelp';
import { SettingsSwitch } from './SystemSettingsControls';

type InferenceMode = 'Disabled' | 'Expression';

export function GlobalAccountPolicyDialog({ policy, canAccept = true, onAccept, onClose }: {
  policy: AccountNamePolicy;
  canAccept?: boolean;
  onAccept: (policy: AccountNamePolicy) => void;
  onClose: () => void;
}) {
  const initialMode: InferenceMode = policy.expression.trim() ? 'Expression' : 'Disabled';
  const [mode, setMode] = useState<InferenceMode>(initialMode);
  const [expression, setExpression] = useState(policy.expression);
  const [caseSensitive, setCaseSensitive] = useState(policy.caseSensitive);
  const [attempted, setAttempted] = useState(false);
  const nextPolicy = useMemo<AccountNamePolicy>(() => ({
    expression: mode === 'Expression' ? expression : '',
    caseSensitive,
  }), [caseSensitive, expression, mode]);
  const dirty = nextPolicy.expression !== policy.expression || nextPolicy.caseSensitive !== policy.caseSensitive;
  const guard = useUnsavedChangesGuard(dirty, false, {
    blockSearchChanges: true,
    blockStateChanges: true,
    registerBeforeClose: false,
  });
  const expressionRequired = mode === 'Expression' && !expression.trim();
  const close = () => { void guard.discardThen(onClose); };
  const accept = () => {
    if (!canAccept) return;
    if (expressionRequired) {
      setAttempted(true);
      return;
    }
    guard.markSaved();
    onAccept(nextPolicy);
    onClose();
  };

  return (
    <ActionModalLayout
      open
      onClose={close}
      title="Configurar política global"
      subtitle="Define cómo se infiere el nombre de Cuenta desde los datos de una Identidad."
      modalWidth="md"
      modalHeight="auto"
      footer={(
        <>
          <Button type="button" variant="noStyle" size="md" onClick={close}>Cancelar</Button>
          {canAccept && <Button type="button" variant="primary" size="md" onClick={accept}>Aceptar</Button>}
        </>
      )}
    >
      {!canAccept && <p role="status" className="text-sm text-secondary-color">Ya no tenés permiso para aplicar esta política. El borrador queda abierto.</p>}
      <fieldset disabled={!canAccept} className="contents">
      <FormItem label="Modo de inferencia" htmlFor="global-account-policy-mode">
        <CustomSelect
          id="global-account-policy-mode"
          name="global-account-policy-mode"
          value={mode}
          options={[
            { value: 'Disabled', label: 'No inferir nombres de cuenta' },
            { value: 'Expression', label: 'Utilizar una expresión global' },
          ]}
          onChange={event => {
            const value = event.target.value;
            if (value === 'Disabled' || value === 'Expression') {
              setMode(value);
              setAttempted(false);
            }
          }}
        />
      </FormItem>
      {mode === 'Expression' && <>
        <FormItem
          label="Expresión global"
          htmlFor="global-account-policy-expression"
          className="relative"
          labelClassName="pr-8"
          required
          error={attempted && expressionRequired ? 'Ingresá una expresión para activar la inferencia.' : undefined}
        >
          <AccountPolicyHelp />
          <Textarea
            id="global-account-policy-expression"
            rows={3}
            maxLength={8192}
            value={expression}
            placeholder="Ej.: {{Lower(Left(FirstName,1))}}{{Lower(LastName)}}"
            error={attempted && expressionRequired}
            onChange={event => {
              setExpression(event.target.value);
              setAttempted(false);
            }}
          />
        </FormItem>
        <SettingsSwitch
          label="Ignorar mayúsculas y minúsculas"
          description="Compara sin distinguir mayúsculas de minúsculas."
          checked={!caseSensitive}
          onChange={ignoreCase => setCaseSensitive(!ignoreCase)}
        />
      </>}
      </fieldset>
    </ActionModalLayout>
  );
}
