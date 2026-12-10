import { Textarea } from '@/components/ui/textarea';
import { cn } from '@/lib/utils';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { SecondaryButton } from '@/shared/ui/Buttons';
import { FormItem } from '@/shared/ui/FormLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef } from 'react';
import { AccountDiscoveryExternalPreviewPanel } from '../../account-discovery/AccountDiscoveryExternalPreviewPanel';
import { AccountPolicyEditor } from '../../account-discovery/AccountPolicyEditor';
import { getAccountPolicy } from '../../account-discovery/accountPolicyRepository';
import { useAccountDiscoveryPermissions } from '../../account-discovery/useAccountDiscoveryPermissions';
import { accountEnumerationExample } from '../connectorSqlExamples';
import type { ConnectorForm } from '../connectorTypes';
import { ConnectorSqlExample } from './ConnectorSqlExample';

type PolicyMode = ConnectorForm['accountNamePolicyMode'];

const POLICY_MODE_OPTIONS: ReadonlyArray<{
  value: PolicyMode;
  title: string;
  description: string;
  pillLabel: string;
  pillGlow: 'info' | 'success' | 'warning';
}> = [
    {
      value: 'Global',
      title: 'Política global',
      description: 'Usa la regla general de Gobierno',
      pillLabel: 'Global',
      pillGlow: 'info',
    },
    {
      value: 'Custom',
      title: 'Política personalizada',
      description: 'Expresión propia de este Conector',
      pillLabel: 'Personalizada',
      pillGlow: 'success',
    },
    {
      value: 'Disabled',
      title: 'No inferir nombres',
      description: 'Sólo revisa cuentas catalogadas',
      pillLabel: 'Deshabilitada',
      pillGlow: 'warning',
    },
  ];

export function ConnectorAccountPolicySection({ form, disabled, onChange, previewConnectorId: connectorId, error }: {
  form: ConnectorForm;
  disabled: boolean;
  onChange: <K extends keyof ConnectorForm>(key: K, value: ConnectorForm[K]) => void;
  previewConnectorId?: string;
  error?: string;
}) {
  const { notifyError } = useToastNotification();
  const canManageGovernance = useResourcePermission('Configuration.ManageGovernance');
  const canReadConnector = useResourcePermission('Connector.Read');
  const canCreateConnector = useResourcePermission('Connector.Create');
  const canUpdateConnector = useResourcePermission('Connector.UpdateAttributes');
  const canReadGlobal = canManageGovernance || canReadConnector && (canCreateConnector || canUpdateConnector);
  const { canPreview, canEvaluate } = useAccountDiscoveryPermissions();
  const previewConnectorId = canPreview ? connectorId : undefined;
  const errorRef = useRef<HTMLDivElement>(null);
  const global = useQuery({
    queryKey: DOMAIN_QUERIES.accountPolicies.keys.item('global'), queryFn: ({ signal }) => getAccountPolicy(undefined, signal),
    ...DOMAIN_QUERIES.accountPolicies.item, enabled: canReadGlobal && form.accountNamePolicyMode === 'Global'
  });

  useEffect(() => {
    if (canReadGlobal && global.error) notifyError(global.error, 'No se pudo leer la política global de nombres de cuenta');
  }, [canReadGlobal, global.error, notifyError]);

  useEffect(() => {
    if (!error) return;
    const frame = requestAnimationFrame(() => errorRef.current?.focus());
    return () => cancelAnimationFrame(frame);
  }, [error]);

  const supported = form.type === 'SqlServer' || form.type === 'GenericOdbc' || form.type === 'ActiveDirectoryLdap'
    || form.type === 'SapRoles' || form.type === 'SapHana';
  const showIdentityQuery = ['SqlServer', 'GenericOdbc'].includes(form.type) && form.accountSource === 'Custom';

  return (
    <div className="flex flex-col gap-3.5">
      {/* Tarjeta 1: Política de identificación */}
      <section className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-soft px-4 py-3">
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <h4 className="text-sm font-semibold text-primary-color">Política de identificación</h4>
            </div>
            <p className="mt-0.5 text-xs text-secondary-color">
              Definí cómo asociar y proponer nombres de cuenta para este Conector.
            </p>
          </div>
        </div>

        <div className="flex flex-col gap-3.5 p-4">
          <div
            role="radiogroup"
            aria-label="Política de identificación"
            className="grid grid-cols-1 gap-2 sm:grid-cols-3"
          >
            {POLICY_MODE_OPTIONS.map((option) => {
              const selected = form.accountNamePolicyMode === option.value;
              return (
                <button
                  key={option.value}
                  type="button"
                  role="radio"
                  aria-checked={selected}
                  disabled={disabled}
                  onClick={() => onChange('accountNamePolicyMode', option.value)}
                  className={cn(
                    'flex min-w-0 items-start gap-2 rounded-lg border px-3 py-2.5 text-left transition-colors',
                    selected
                      ? 'border-slate-900 bg-slate-50 ring-1 ring-slate-900'
                      : 'border-soft bg-white hover:border-slate-400 hover:bg-gray-50/70',
                    disabled && 'cursor-default opacity-80',
                  )}
                >
                  <span
                    aria-hidden="true"
                    className={cn(
                      'mt-0.5 flex size-3.5 shrink-0 items-center justify-center rounded-full border',
                      selected ? 'border-slate-900 bg-slate-900' : 'border-slate-400 bg-white',
                    )}
                  >
                    {selected && <span className="size-1.5 rounded-full bg-white" />}
                  </span>
                  <span className="min-w-0">
                    <span className="block break-words text-xs font-semibold leading-snug text-primary-color">
                      {option.title}
                    </span>
                    <span className="mt-0.5 block break-words text-xs leading-snug text-secondary-color">
                      {option.description}
                    </span>
                  </span>
                </button>
              );
            })}
          </div>

          {form.accountNamePolicyMode === 'Disabled' && (
            <div className="rounded-lg border border-soft bg-gray-50/70 px-3.5 py-3 text-xs leading-relaxed text-secondary-color">
              Sólo se revisarán las Cuentas catalogadas. Las identidades externas desconocidas no se atribuyen a Identidades y no se demuestra su ausencia.
            </div>
          )}

          {canReadGlobal && form.accountNamePolicyMode === 'Global' && (global.isPending || global.data?.policy) && (
            <div className="flex flex-col gap-3 rounded-lg border border-soft bg-gray-50/70 p-3.5">
              {global.isPending && (
                <p role="status" className="text-xs text-secondary-color">Leyendo la política global…</p>
              )}
              {global.data?.policy && global.data.coverageMessage && (
                <p className="text-xs leading-relaxed text-secondary-color">
                  {global.data.coverageMessage}
                </p>
              )}
              {global.data?.policy && <AccountPolicyEditor policy={global.data.policy} hidePreview={!canEvaluate} />}
            </div>
          )}

          {canReadGlobal && form.accountNamePolicyMode === 'Global' && !global.isPending && (error || global.data && !global.data.policy) && (
            <div ref={errorRef} tabIndex={-1} className="outline-none">
              <InlineCallout tone="warning" size="sm">
                {error ?? <>La política global no está definida. Configúrala en <strong>Configuración → Gobierno → Política global de nombres de cuenta</strong>, utiliza una política personalizada o selecciona <strong>No inferir nombres</strong>.</>}
              </InlineCallout>
            </div>
          )}

          {form.accountNamePolicyMode === 'Custom' && (
            <div className="rounded-lg border border-soft bg-gray-50/70 p-3.5">
              <AccountPolicyEditor
                policy={{ expression: form.accountNamePolicyExpression, caseSensitive: form.accountNamePolicyCaseSensitive }}
                disabled={disabled}
                hidePreview={!canEvaluate}
                onChange={(policy) => {
                  onChange('accountNamePolicyExpression', policy.expression);
                  onChange('accountNamePolicyCaseSensitive', policy.caseSensitive);
                }}
              />
            </div>
          )}

          {!supported && form.accountNamePolicyMode !== 'Disabled' && (
            <InlineCallout tone="warning" size="sm" role="status">
              Este tipo de Conector todavía no puede enumerar identidades para inferir titulares. La cobertura quedará incompleta aunque haya una política.
            </InlineCallout>
          )}
        </div>
      </section>

      {/* Tarjeta 2: Consulta de todas las identidades */}
      {showIdentityQuery && (
        <section className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white">
          <div className="border-b border-soft bg-gray-50/70 px-4 py-3">
            <h4 className="text-sm font-semibold text-primary-color">Inventario de identidades</h4>
            <p className="mt-0.5 text-xs text-secondary-color">
              Consulta usada para listar todas las cuentas del origen antes de aplicar la regla de nombres.
            </p>
          </div>
          <div className="p-4">
            <FormItem
              label="Consulta de todas las identidades"
              htmlFor="connector-identity-query"
              className="relative"
              labelClassName="pr-8 min-h-6"
              hint="Debe devolver ExternalAccountId y AccountName para todas las cuentas del origen, sin filtrar Identidades, campañas ni permisos."
            >
              <ConnectorSqlExample
                label="Consulta de todas las identidades"
                query={accountEnumerationExample(form)}
                description="Adaptá la tabla y las columnas al origen. Devolvé todas las cuentas, incluso las que no tienen accesos, con los mismos identificadores y nombres que usan las consultas de identificación."
              />
              <Textarea
                id="connector-identity-query"
                disabled={disabled}
                rows={4}
                maxLength={32000}
                className="bg-white font-mono text-[13px]"
                value={form.accountEnumerationQuery}
                onChange={(event) => onChange('accountEnumerationQuery', event.target.value)}
              />
            </FormItem>
          </div>
        </section>
      )}

      {/* Tarjeta 3: Validación en el Conector */}
      {supported && (
        <section className="flex flex-wrap items-center justify-between gap-4 rounded-xl border border-soft bg-white px-4 py-3.5">
          <div className="min-w-0 flex-1">
            <h4 className="text-sm font-semibold text-primary-color">Validación en el Conector</h4>
            <p className="mt-0.5 text-xs text-secondary-color">
              {previewConnectorId
                ? 'Consultá el origen con la configuración guardada para verificar coincidencias sin aplicar cambios.'
                : 'Guardá los cambios del conector, no puede estar editando el formulario para habilitar la validación contra el origen.'}
            </p>
          </div>
          <div className="shrink-0">
            {previewConnectorId ? (
              <AccountDiscoveryExternalPreviewPanel key={previewConnectorId} connectorId={previewConnectorId} />
            ) : (
              <SecondaryButton type="button" disabled>
                Probar
              </SecondaryButton>
            )}
          </div>
        </section>
      )}
    </div>
  );
}
