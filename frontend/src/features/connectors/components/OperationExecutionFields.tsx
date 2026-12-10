import './OperationExecutionFields.css';
import { useId } from 'react';
import { Input } from '@/components/ui/input';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import type { OperationExecutionSettings } from '../operationExecutionPolicy';

export function OperationExecutionFields({ value, nativeIdempotency, disabled = false, inherited = false, unavailable = false, onChange }: {
  value: { timeoutSeconds?: number | null; maxRetries?: number | null; idempotencyMode?: string | null };
  nativeIdempotency: boolean;
  disabled?: boolean;
  inherited?: boolean;
  unavailable?: boolean;
  onChange: (change: Partial<OperationExecutionSettings>) => void;
}) {
  const id = useId();
  if (unavailable) return null;
  const idempotent = nativeIdempotency || value.idempotencyMode === 'Executor';
  const timeout = value.timeoutSeconds ?? 60;
  const retries = idempotent ? value.maxRetries ?? 0 : 0;
  if (inherited && (value.timeoutSeconds == null || value.maxRetries == null || value.idempotencyMode == null))
    return <p className="text-xs text-subtitle-color col-span-full">Se usarán los ajustes de ejecución del Conector y del mecanismo seleccionado.</p>;
  if (inherited) return <p className="text-xs text-subtitle-color col-span-full">
    Heredado: tiempo máximo de {timeout} segundos por intento. {idempotent ? `Idempotente; ${retries} reintentos.` : 'Sin reintentos automáticos.'}
  </p>;
  return (
    <div className="operationExecutionFields col-span-full flex flex-col gap-2">
      <div className={`grid grid-cols-1 gap-3 ${!nativeIdempotency ? 'sm:grid-cols-3' : 'sm:grid-cols-2'}`}>
        <FormItem label="Tiempo máximo (segundos)" htmlFor={`${id}-timeout`}>
          <Input
            id={`${id}-timeout`}
            aria-describedby={`${id}-timeout-help`}
            type="number"
            min={5}
            max={3600}
            required
            disabled={disabled}
            value={timeout}
            onChange={event => onChange({ timeoutSeconds: Number(event.target.value) })}
          />
        </FormItem>

        {!nativeIdempotency && (
          <FormItem label="Idempotencia" htmlFor={`${id}-idempotency`}>
            <Select
              value={idempotent ? 'Executor' : 'None'}
              disabled={disabled}
              onValueChange={idempotencyMode => onChange({ idempotencyMode, maxRetries: 0 })}
            >
              <SelectTrigger id={`${id}-idempotency`} aria-label="Idempotencia"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="None">No idempotente</SelectItem>
                <SelectItem value="Executor">Idempotente</SelectItem>
              </SelectContent>
            </Select>
          </FormItem>
        )}

        {idempotent && (
          <FormItem label="Reintentos" htmlFor={`${id}-retries`}>
            <Input
              id={`${id}-retries`}
              type="number"
              min={0}
              max={10}
              required
              disabled={disabled}
              value={retries}
              onChange={event => onChange({ maxRetries: Number(event.target.value), idempotencyMode: 'Executor' })}
            />
          </FormItem>
        )}
      </div>
      <p id={`${id}-timeout-help`} className="text-[11px] text-placeholder-color">
        Límite por intento. {!nativeIdempotency && 'Una operación idempotente puede repetirse sin duplicar efectos; al cambiar el comando, confirmá esta propiedad.'}
      </p>
    </div>
  );
}
