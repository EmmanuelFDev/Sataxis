import { useId } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { FormItem } from '@/shared/ui/FormLayout';
import { Switch } from '@/shared/ui/Switch';
import type { AccountNamePolicy } from './accountPolicyTypes';
import { AccountPolicyHelp } from './AccountPolicyHelp';
import { AccountPolicyPreview } from './AccountPolicyPreview';

export function AccountPolicyEditor({ policy, onChange, disabled = false, hidePreview = false }: {
  policy: AccountNamePolicy;
  onChange?: (policy: AccountNamePolicy) => void;
  disabled?: boolean;
  hidePreview?: boolean;
}) {
  const id = useId();
  return (
    <div className="flex flex-col gap-3">
      <FormItem label="Expresión de coincidencia" htmlFor={`${id}-expression`} className="relative" labelClassName="pr-8">
        <AccountPolicyHelp />
        <Textarea
          id={`${id}-expression`}
          rows={2}
          maxLength={8192}
          value={policy.expression}
          placeholder="Ej: dominio\{{MainAccountName}}"
          className="bg-white font-mono text-[13px]"
          disabled={disabled || !onChange}
          onChange={(event) => onChange?.({ ...policy, expression: event.target.value })}
        />
      </FormItem>

      <div className="divide-y divide-slate-200/80 border-t border-soft">
        <div className="flex w-full min-w-0 items-center justify-between gap-4 py-2.5">
          <div className="min-w-0 pr-2">
            <label htmlFor={`${id}-case-sensitive`} className="block cursor-pointer text-xs font-semibold text-primary-color">
              Respetar mayúsculas y minúsculas
            </label>
            <p className="mt-0.5 text-xs text-secondary-color">
              Distingue mayúsculas y minúsculas al comparar nombres de cuenta.
            </p>
          </div>
          <div className="shrink-0">
            <Switch
              id={`${id}-case-sensitive`}
              checked={policy.caseSensitive}
              disabled={disabled || !onChange}
              onCheckedChange={(caseSensitive) => onChange?.({ ...policy, caseSensitive })}
              aria-label="Respetar mayúsculas y minúsculas"
            />
          </div>
        </div>

        {!hidePreview && (
          <div className="flex w-full min-w-0 items-center justify-between gap-4 pt-2.5">
            <div className="min-w-0 pr-2">
              <h4 className="text-xs font-semibold text-primary-color">Simulador de expresión</h4>
              <p className="mt-0.5 text-xs text-secondary-color">
                Probá la expresión con nombres de ejemplo sin consultar el Conector.
              </p>
            </div>
            <div className="shrink-0">
              <AccountPolicyPreview policy={policy} />
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
