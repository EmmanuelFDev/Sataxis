import { Textarea } from '@/components/ui/textarea';
import { FormItem } from '@/shared/ui/FormLayout';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { ReactNode } from 'react';

export function OperationReasonField({
  id,
  mode,
  requiredByApproval,
  value,
  onChange,
  error,
  disabled,
  placeholder,
  maxLength = 4000,
  rows = 3,
  autoFocus,
  hint,
}: {
  id: string;
  mode: OperationReasonMode;
  requiredByApproval: boolean;
  value: string;
  onChange: (value: string) => void;
  error?: string;
  disabled?: boolean;
  placeholder?: string;
  maxLength?: number;
  rows?: number;
  autoFocus?: boolean;
  hint?: ReactNode;
}) {
  if (mode === 'Hidden') return null;
  const label = mode === 'Optional'
    ? <>Motivo<span className="ml-1 font-normal text-secondary-color">(opcional)</span></>
    : 'Motivo';
  const effectiveHint = requiredByApproval ? 'La aprobación requiere un motivo.' : hint;
  return <FormItem label={label} required={mode === 'Required'} htmlFor={id} hint={effectiveHint} error={error}>
    <Textarea id={id} aria-label={mode === 'Optional' ? 'Motivo (opcional)' : undefined}
      rows={rows} maxLength={maxLength} value={value} error={Boolean(error)} disabled={disabled}
      placeholder={placeholder} autoFocus={autoFocus}
      onChange={event => onChange(event.target.value)} />
  </FormItem>;
}
