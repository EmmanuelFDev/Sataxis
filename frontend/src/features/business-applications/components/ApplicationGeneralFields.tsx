import { useId } from 'react';
import { FormItem, FormLayout, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { t } from '@/utils/display';
import { criticalityOptions, statusOptions, type AppDraft } from '../domain/businessApplicationModel';
import type { ApplicationValidationErrors } from '../domain/applicationValidation';

export function ApplicationGeneralFields({ draft, onChange, disabled, errors = {} }: {
  draft: AppDraft; onChange: (draft: AppDraft) => void; disabled: boolean; errors?: ApplicationValidationErrors;
}) {
  const id = useId();
  return <FormLayout>
    <FormSection cols={2}>
      <FormItem label="Código" required error={errors.code} htmlFor={`${id}-code`}><Input id={`${id}-code`} aria-required aria-invalid={Boolean(errors.code)} disabled={disabled} value={draft.code} onChange={event => onChange({ ...draft, code: event.target.value })} /></FormItem>
      <FormItem label="Nombre" required error={errors.name} htmlFor={`${id}-name`}><Input id={`${id}-name`} aria-required aria-invalid={Boolean(errors.name)} disabled={disabled} value={draft.name} onChange={event => onChange({ ...draft, name: event.target.value })} /></FormItem>
      <FormItem label="Criticidad" htmlFor={`${id}-criticality`}><CustomSelect id={`${id}-criticality`} name="criticality" ariaLabel="Criticidad" disabled={disabled} value={draft.criticality} options={[...criticalityOptions].sort((a, b) => t(a).localeCompare(t(b), 'es')).map(option => ({ value: option, label: t(option) }))} onChange={event => onChange({ ...draft, criticality: event.target.value })} /></FormItem>
      <FormItem label="Estado" htmlFor={`${id}-status`}><CustomSelect id={`${id}-status`} name="status" ariaLabel="Estado" disabled={disabled} value={draft.status || 'Active'} options={statusOptions.map(option => ({ value: option, label: t(option) }))} onChange={event => onChange({ ...draft, status: event.target.value })} /></FormItem>
    </FormSection>
    <FormItem label="Descripción" htmlFor={`${id}-description`}><Textarea id={`${id}-description`} disabled={disabled} value={draft.description} onChange={event => onChange({ ...draft, description: event.target.value })} rows={3} /></FormItem>
  </FormLayout>;
}
