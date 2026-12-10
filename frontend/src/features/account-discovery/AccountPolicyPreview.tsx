import { useState } from 'react';
import { CheckCircle2, XCircle } from 'lucide-react';
import { Textarea } from '@/components/ui/textarea';
import { Button } from '@/components/ui/button';
import { SecondaryButton } from '@/shared/ui/Buttons';
import { FormItem } from '@/shared/ui/FormLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { PopoverModal } from '@/shared/ui/ItemListSelector';
import { Pill } from '@/shared/ui/Pill/Pill';
import { PersonSelect } from '../persons/selectors/PersonSelect';
import { previewAccountPolicy } from './accountPolicyRepository';
import type { AccountNamePolicy, AccountPolicyPreview as AccountPolicyPreviewResult } from './accountPolicyTypes';

const POLICY_VARIABLE_LABELS: Record<string, string> = {
  mainaccountname: 'Cuenta principal de la Identidad',
  employeenumber: 'Legajo de la Identidad',
  firstname: 'Nombre de la Identidad',
  lastname: 'Apellido de la Identidad',
  email: 'Email de la Identidad',
};

function friendlyVariableLabel(variable: string): string {
  return POLICY_VARIABLE_LABELS[variable.trim().toLowerCase()] ?? variable;
}

function extractLiteralPrefix(expression: string): string {
  const idx = expression.indexOf('{{');
  if (idx <= 0) return '';
  const prefix = expression.slice(0, idx);
  return prefix.includes('*') || prefix.includes('?') ? '' : prefix;
}

function applyPrefixIfOmitted(name: string, literalPrefix: string): string {
  const trimmed = name.trim();
  if (!trimmed || !literalPrefix) return trimmed;
  if (trimmed.toLowerCase().startsWith(literalPrefix.toLowerCase())) return trimmed;
  // Si el prefijo incluye separador de dominio (\ o @) y el usuario ya ingresó otro dominio, respetar su entrada literal.
  const hasDomainSeparator = literalPrefix.includes('\\') || literalPrefix.includes('@');
  if (hasDomainSeparator && (trimmed.includes('\\') || trimmed.includes('@'))) return trimmed;
  return `${literalPrefix}${trimmed}`;
}

export function AccountPolicyPreview({
  policy,
  mode = 'modal',
}: {
  policy: AccountNamePolicy;
  mode?: 'modal' | 'inline';
}) {
  const [open, setOpen] = useState(false);
  const [personId, setPersonId] = useState('');
  const [names, setNames] = useState('');
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState('');
  const [result, setResult] = useState<{ fingerprint: string; value: AccountPolicyPreviewResult }>();
  const literalPrefix = extractLiteralPrefix(policy.expression.trim());
  const rawNames = names.split(/\r?\n/).map(name => name.trim()).filter(name => name.length > 0);
  const evaluatedNames = rawNames.map(name => applyPrefixIfOmitted(name, literalPrefix));
  const fingerprint = JSON.stringify([personId, policy, evaluatedNames]);
  const currentResult = result?.fingerprint === fingerprint ? result.value : undefined;
  const canRun = !busy && Boolean(personId) && Boolean(policy.expression.trim()) && evaluatedNames.length > 0 && evaluatedNames.length <= 512;
  const previewWithPrefix = literalPrefix && evaluatedNames.length > 0 && evaluatedNames[0] !== rawNames[0]
    ? evaluatedNames[0]
    : '';

  async function preview() {
    if (!canRun) return;
    setBusy(true);
    setFailure('');
    setResult(undefined);
    try {
      setResult({ fingerprint, value: await previewAccountPolicy(personId, policy, evaluatedNames) });
    } catch (error) {
      setFailure(error instanceof Error ? error.message : 'No se pudo probar la expresión.');
    } finally {
      setBusy(false);
    }
  }

  const resolvedInputs = Object.entries(currentResult?.pattern?.inputs ?? {});

  const content = (
    <div className="flex flex-col gap-4">
      <FormItem label="Identidad">
        <PersonSelect value={personId} onChange={setPersonId} disabled={busy} placeholder="Seleccionar Identidad" />
      </FormItem>

      <div className="flex flex-col gap-1.5">
        <div className="flex items-center justify-between gap-2">
          <label htmlFor="account-policy-preview-names" className="text-[13px] font-medium text-primary-color">
            Nombres de cuenta a evaluar
          </label>
          {previewWithPrefix && (
            <span
              title={`Se evaluará como «${previewWithPrefix}»`}
              className="inline-flex max-w-[55%] items-center rounded-md border border-zinc-200/80 bg-[#f7f7f8] px-2 py-0.5 font-mono text-[11px] font-normal text-secondary-color"
            >
              <span className="truncate">{previewWithPrefix}</span>
            </span>
          )}
        </div>
        <Textarea
          id="account-policy-preview-names"
          rows={3}
          value={names}
          placeholder={literalPrefix ? `Un nombre por línea, ej: usuario (o ${literalPrefix}usuario)` : 'Un nombre por línea, ej: jgarcia'}
          className="font-mono text-[13px]"
          onChange={event => setNames(event.target.value)}
        />
      </div>

      {mode === 'inline' && (
        <div className="flex items-center justify-end">
          <Button type="button" variant="primary" size="sm" disabled={!canRun} onClick={() => void preview()}>
            {busy ? 'Probando…' : 'Probar expresión'}
          </Button>
        </div>
      )}

      {failure && (
        <InlineCallout tone="danger" size="sm">
          {failure}
        </InlineCallout>
      )}

      {currentResult && (
        <div role="status" className="flex flex-col gap-2.5 border-t border-zinc-200/70 pt-4 text-xs">
          {currentResult.error ? (
            <InlineCallout tone="danger" size="sm">{currentResult.error}</InlineCallout>
          ) : (
            <>
              <span className="font-semibold text-zinc-900">Resultado</span>

              <div className="divide-y divide-zinc-200/70 rounded-lg border border-zinc-200/80 bg-white overflow-hidden">
                {evaluatedNames.map((name, index) => {
                  const matched = currentResult.matchingAccountIndices.includes(index);
                  return (
                    <div key={index} className="flex items-center justify-between gap-3 px-3 py-2.5">
                      <div className="flex min-w-0 items-center gap-2">
                        {matched ? (
                          <CheckCircle2 className="size-4 shrink-0 text-emerald-600" />
                        ) : (
                          <XCircle className="size-4 shrink-0 text-zinc-400" />
                        )}
                        <code className="truncate font-mono text-[12px] text-zinc-900">{name}</code>
                      </div>
                      <Pill size="xs" variant={matched ? 'emerald' : 'default'}>
                        {matched ? 'Coincide' : 'No coincide'}
                      </Pill>
                    </div>
                  );
                })}
              </div>

              {resolvedInputs.length > 0 && (
                <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-[11px] text-secondary-color">
                  {resolvedInputs.map(([variable, input]) => (
                    <span key={variable}>
                      {friendlyVariableLabel(variable)}: <code className="font-mono text-zinc-900">{input}</code>
                    </span>
                  ))}
                </div>
              )}
            </>
          )}
        </div>
      )}
    </div>
  );

  if (mode === 'inline') {
    return (
      <div className="rounded-[20px] bg-[#f7f7f8] border border-zinc-200/80 shadow-[0_1px_2px_rgba(0,0,0,0.03)]">
        <div className="px-4 py-3 flex items-center justify-between gap-3">
          <span className="text-[14px] font-semibold text-zinc-900 truncate">Simulador de expresión</span>
          <span className="text-xs text-zinc-400 font-normal hidden sm:inline truncate">
            Probá la expresión con nombres de ejemplo sin consultar el Conector.
          </span>
        </div>
        <div className="bg-white rounded-t-[16px] rounded-b-[19px] border-t border-zinc-200/80 p-4">
          {content}
        </div>
      </div>
    );
  }

  return (
    <PopoverModal
      isOpen={open}
      onOpenChange={setOpen}
      title="Simulador de expresión"
      subtitle="Compará nombres de cuenta del origen contra el patrón generado para una Identidad, sin consultar el Conector."
      maxWidthClass="max-w-xl"
      compact
      confirmLabel={busy ? 'Probando…' : 'Probar'}
      confirmDisabled={!canRun}
      closeOnConfirm={false}
      onConfirm={() => void preview()}
      cancelLabel="Cerrar"
      trigger={
        <SecondaryButton
          type="button"
          disabled={!policy.expression.trim()}
        >
          Probar
        </SecondaryButton>
      }
    >
      {content}
    </PopoverModal>
  );
}
