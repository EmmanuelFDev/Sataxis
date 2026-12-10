import { useEffect, useRef } from 'react';
import './ConnectorOperationsLayout.css';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import type { ConnectorKind } from '../connectorTypes';
import { customizeMechanismOperations, defaultMechanismOperation, mechanismOperationLabels, requiresMechanismCommand, type ConnectorMechanism } from '../connectorMechanisms';
import { mechanismSqlExample } from '../connectorSqlExamples';
import { changedOperationCommand } from '../operationExecutionPolicy';
import { ConnectorCommandEditor } from './ConnectorCommandEditor';
import { OperationExecutionFields } from './OperationExecutionFields';

export function ConnectorMechanismOperationsEditor({ type, value, disabled, onChange }: {
  type: ConnectorKind | ''; value: ConnectorMechanism; disabled: boolean;
  onChange: (operations: ConnectorMechanism['operations']) => void;
}) {
  const draft = useRef<ConnectorMechanism['operations']>([]);
  const commands = useRef<Record<string, string>>({});
  useEffect(() => { draft.current = []; commands.current = {}; }, [disabled, value.id]);
  const required = value.kind === 'SqlCustomCommand' || value.kind === 'PlatformPermission';
  const customized = required || value.operations.length > 0;
  function toggle(customize: boolean) {
    if (!customize) { draft.current = value.operations; onChange([]); }
    else onChange(draft.current.length ? draft.current : customizeMechanismOperations(value));
  }
  function update(operationType: keyof typeof mechanismOperationLabels, change: Partial<ConnectorMechanism['operations'][number]>) {
    const operations = customizeMechanismOperations(value);
    onChange(operations.map(operation => operation.operationType === operationType
      ? { ...operation, ...change } : operation));
  }
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-col gap-0.5">
        <h4 className="text-xs font-semibold text-primary-color">Operaciones</h4>
        {required && (
          <p className="text-xs text-secondary-color">
            Este mecanismo requiere comandos propios para cada operación disponible. No tiene comandos estándar.
          </p>
        )}
      </div>

      {!required && (
        <FormItem label="Personalizar operaciones">
          <Select disabled={disabled} value={customized ? 'yes' : 'no'} onValueChange={next => toggle(next === 'yes')}>
            <SelectTrigger aria-label={`Personalizar operaciones de ${value.name}`}><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="no">No personalizar</SelectItem>
              <SelectItem value="yes">Personalizar</SelectItem>
            </SelectContent>
          </Select>
        </FormItem>
      )}

      {!customized && (
        <p className="text-xs text-secondary-color">
          Se usan los comandos estándar, 60 segundos por intento y 1 reintento. {value.kind === 'SqlEntitlementTable' && 'La reversión requiere un comando propio y permanece no disponible.'}
        </p>
      )}

      {customized && (
        <div className="divide-y divide-zinc-200/70 border-t border-zinc-200/70">
          {(Object.entries(mechanismOperationLabels) as Array<[keyof typeof mechanismOperationLabels, string]>).map(([operationType, label]) => {
            const saved = value.operations.find(operation => operation.operationType === operationType);
            const operation = saved ?? {
              ...defaultMechanismOperation(operationType, value.kind),
              ...(disabled && required ? { executionMode: 'Unavailable' as const } : {}),
            };
            const commandRequired = requiresMechanismCommand(value.kind, operationType);
            const customCommand = commandRequired || operation.commandTemplate != null;
            const commandKey = operationType;
            const isAutomatic = operation.executionMode === 'Automatic';

            return (
              <div key={operationType} className="flex flex-col gap-3 py-4 first:pt-3 last:pb-0">
                <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                  <span className="text-xs font-semibold text-zinc-900">{label}</span>
                  <div className="w-full sm:w-48">
                    <Select
                      disabled={disabled}
                      value={operation.executionMode}
                      onValueChange={executionMode => update(operationType, { executionMode: executionMode as 'Automatic' | 'Unavailable' })}
                    >
                      <SelectTrigger aria-label={`${label}: modo`}><SelectValue /></SelectTrigger>
                      <SelectContent>
                        <SelectItem value="Automatic">Automática</SelectItem>
                        <SelectItem value="Unavailable">No disponible</SelectItem>
                      </SelectContent>
                    </Select>
                  </div>
                </div>

                {isAutomatic && (
                  <div className="flex flex-col gap-3 pt-1">
                    <OperationExecutionFields value={operation} disabled={disabled} nativeIdempotency={false} onChange={change => update(operationType, change)} />

                    {!commandRequired && (
                      <div className="flex items-center justify-between gap-2 text-xs text-secondary-color">
                        <span>{customCommand ? 'Usando comando personalizado' : 'Usando comando estándar'}</span>
                        {!disabled && (
                          <Button
                            type="button"
                            variant="ghost"
                            size="xs"
                            aria-label={`${label}: ${customCommand ? 'usar comando estándar' : 'personalizar comando'}`}
                            onClick={() => {
                              if (customCommand) {
                                commands.current[commandKey] = operation.commandTemplate ?? '';
                                update(operationType, { commandTemplate: null });
                              } else update(operationType, changedOperationCommand(commands.current[commandKey] ?? ''));
                            }}
                          >
                            {customCommand ? 'Usar comando estándar' : 'Personalizar comando'}
                          </Button>
                        )}
                      </div>
                    )}

                    {customCommand && (
                      <ConnectorCommandEditor
                        type={type}
                        disabled={disabled}
                        required
                        label={`${label}: comando`}
                        value={operation.commandTemplate ?? ''}
                        onChange={commandTemplate => update(operationType, changedOperationCommand(commandTemplate))}
                        sqlExample={['SqlServer', 'GenericOdbc'].includes(type) ? mechanismSqlExample(value, operationType, 'SELECT', value.kind === 'SqlCustomCommand') : undefined}
                        sqlHelp={value.kind === 'SqlCustomCommand'
                          ? "Ejemplo con ámbito: adaptá Ambito a tu repositorio y usá @ResourceExternalScope en las cinco operaciones. Vacío identifica únicamente accesos sin ámbito. Si ningún destino usa ámbito, podés retirar esa columna y su filtro. El inventario debe devolver ExternalScope cuando existan destinos con ámbito."
                          : "Adaptá el ejemplo a tu aplicación. Un comando personalizado no puede quedar vacío."}
                      />
                    )}

                    {value.kind === 'SqlEntitlementTable' && operationType === 'Rollback' && (
                      <p className="text-xs text-secondary-color">La reversión necesita un comando propio basado en la evidencia anterior.</p>
                    )}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}
