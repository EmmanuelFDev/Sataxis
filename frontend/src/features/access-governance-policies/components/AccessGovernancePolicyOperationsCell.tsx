import { Check, Minus } from 'lucide-react';
import { IndicatorPill } from '@/shared/ui/IndicatorPill';

export interface AccessGovernancePolicyOperationsCellProps {
  operation: 'grant' | 'revoke';
  applies: boolean;
}

/** Presenta la aplicabilidad de una operación sin mezclar las columnas propias de la política. */
export function AccessGovernancePolicyOperationsCell({
  operation,
  applies,
}: AccessGovernancePolicyOperationsCellProps) {
  const operationLabel = operation === 'grant' ? 'el otorgamiento' : 'la revocación';
  return (
    <IndicatorPill
      label={applies ? 'Incluida' : 'No incluida'}
      title={applies
        ? `La política incluye ${operationLabel} de acceso`
        : `La política no incluye ${operationLabel} de acceso`}
      icon={applies
        ? <Check className="!size-3.5 text-blue-600" />
        : <Minus className="!size-3.5 text-secondary-color" />}
    />
  );
}
