import { UiTooltip } from '@/components/tooltip/tooltip';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Accordion } from '@/shared/ui/Accordion';
import { FormItem } from '@/shared/ui/FormLayout';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { AccountCreateMode } from '../../domain/accountEditorTypes';
import { AccountDerivedAccessList } from './AccountDerivedAccessList';

function isActiveStatus(status?: string | null) {
  return !status || ['', 'Active', 'Activo', 'Approved', 'Aprobado'].includes(status);
}

export function AccountReplicationSection({
  mode,
  disabled,
  busy,
  username,
}: {
  mode: AccountCreateMode;
  disabled: boolean;
  busy: boolean;
  username: string;
}) {
  const activeRows = mode.includedRows.slice(1);
  const additionalConnectorCount = activeRows.length + mode.omittedRows.length;

  return (
    <Accordion
      title="Conectores adicionales"
      description={`Se aplicará el nombre de cuenta ${username || 'indicado arriba'} en cada relación incluida.`}
      badge={<Pill variant="slate" type="muted" size="xs">{additionalConnectorCount}</Pill>}
      defaultOpen
    >
      {activeRows.length > 0 && (
        <div className="max-h-64 overflow-y-auto sataxis-custom-scrollbar rounded-lg border border-soft divide-y divide-[var(--border-soft)]"
        >
          {activeRows.map((row) => {
            const decision = mode.decisions[row.connectorId] ?? { action: 'Create' as const, accountId: '' };
            const existingAccounts = mode.visibleAccounts.filter(
              (account) => isActiveStatus(account.status)
                && String(account.technicalPlatformId ?? '') === row.platformId,
            );
            const firstRow = mode.orderedRows[0];
            const canUseFirst = firstRow?.platformId === row.platformId;
            const rowTargets = row.targets.map((target) => ({
              id: String(target.businessApplicationId),
              applicationName: target.applicationName,
              accessNames: (target.access ?? []).map((access) => access.name).filter(Boolean),
            }));

            return (
              <div
                key={row.connectorId}
                className="flex flex-col gap-2 p-2.5 bg-white"
              >
                <div className="grid grid-cols-1 sm:grid-cols-[minmax(0,1fr)_minmax(180px,220px)_auto] items-center gap-1.5">
                  <div className="min-w-0">
                    <p className="truncate text-xs font-semibold text-primary-color">{row.connectorName}</p>
                    <p className="truncate text-[11px] text-secondary-color">
                      {row.platformName} · {row.connectorCode}
                    </p>
                  </div>

                  <FormItem labelClassName="text-xs">
                    {mode.allowAccountReuse ? (
                      <Select
                        disabled={disabled || busy}
                        value={decision.action}
                        onValueChange={(action) => mode.onDecisionChange(row.connectorId, {
                          action: action as 'Create' | 'UseFirst' | 'UseExisting',
                          accountId: '',
                        })}
                      >
                        <SelectTrigger className="w-full h-8 text-xs">
                          <SelectValue placeholder="Seleccionar acción" />
                        </SelectTrigger>
                        <SelectContent>
                          <SelectItem value="Create">Crear Cuenta</SelectItem>
                          {canUseFirst ? (
                            <SelectItem value="UseFirst">Utilizar la Cuenta principal</SelectItem>
                          ) : (
                            <UiTooltip
                              text={`No se puede reutilizar: la Cuenta principal pertenece a ${firstRow?.platformName || 'otra Plataforma'} y este Conector pertenece a ${row.platformName}.`}
                              side="right"
                              align="center"
                              triggerClassName="flex w-full cursor-help"
                            >
                              <SelectItem value="UseFirst" disabled>Utilizar la Cuenta principal</SelectItem>
                            </UiTooltip>
                          )}
                          {existingAccounts.length > 0 ? (
                            <SelectItem value="UseExisting">Utilizar una Cuenta existente</SelectItem>
                          ) : (
                            <UiTooltip
                              text={`No hay Cuentas activas de esta Identidad en ${row.platformName} para reutilizar.`}
                              side="right"
                              align="center"
                              triggerClassName="flex w-full cursor-help"
                            >
                              <SelectItem value="UseExisting" disabled>Utilizar una Cuenta existente</SelectItem>
                            </UiTooltip>
                          )}
                        </SelectContent>
                      </Select>
                    ) : (
                      <Input disabled value="Crear Cuenta" className="h-8 text-xs" />
                    )}
                  </FormItem>

                  <div className="flex h-8 items-center justify-center">
                    <Button
                      type="button"
                      variant="ghost"
                      size="xs"
                      className="text-destructive"
                      disabled={disabled || busy}
                      onClick={() => mode.onDecisionChange(row.connectorId, { action: 'Omit', accountId: '' })}
                    >
                      Omitir
                    </Button>
                  </div>

                  {decision.action === 'UseExisting' && mode.allowAccountReuse && (
                    <FormItem label="Cuenta existente" labelClassName="text-xs" className="sm:col-start-2 sm:col-span-2">
                      <Select
                        disabled={disabled || busy}
                        value={decision.accountId}
                        onValueChange={(accountId) => mode.onDecisionChange(row.connectorId, {
                          action: 'UseExisting',
                          accountId,
                        })}
                      >
                        <SelectTrigger className="w-full h-8 text-xs">
                          <SelectValue placeholder="Seleccionar Cuenta" />
                        </SelectTrigger>
                        <SelectContent>
                          {existingAccounts.map((account) => (
                            <SelectItem key={String(account.id)} value={String(account.id)}>
                              {account.username}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    </FormItem>
                  )}
                </div>

                {rowTargets.length > 0 && (
                  <div className=" border-t border-soft mt-1 pt-3 pl-1">
                    <AccountDerivedAccessList targets={rowTargets} />
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}

      {mode.omittedRows.length > 0 && (
        <div className="rounded-lg border border-soft bg-muted/30 flex flex-col gap-1.5  min-h-4 p-2.5 opacity-80">
          {mode.omittedRows.map((row) => (
            <div key={row.connectorId} className="flex items-center justify-between gap-3 text-xs">
              <div className="min-w-0">
                <p className="truncate text-xs font-semibold text-primary-color">{row.connectorName}</p>
                <p className="truncate text-[11px] text-secondary-color">
                  {row.platformName} · {row.connectorCode}
                </p>
              </div>
              <span className="text-xs font-semibold text-secondary-color">Conectores omitidos</span>
              <Button
                type="button"
                variant="ghost"
                size="xs"
                disabled={disabled || busy}
                onClick={() => mode.onDecisionChange(row.connectorId, { action: 'Create', accountId: '' })}
              >
                Incluir
              </Button>
            </div>
          ))}
        </div>
      )}
    </Accordion>
  );
}