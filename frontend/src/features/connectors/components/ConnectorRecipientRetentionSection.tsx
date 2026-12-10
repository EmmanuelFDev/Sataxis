import { useQuery } from '@tanstack/react-query';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { FormItem, FormSection } from '@/shared/ui/FormLayout';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SecondaryButton } from '@/shared/ui/Buttons/SecondaryButton';
import { governedOperationDependencyRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  readRecipientRetentionDefaults, recipientRetentionModeLabel, recipientRetentionModeSchema,
} from '@/features/accounts/domain/recipientRetentionPolicy';
import type { ConnectorForm } from '../connectorTypes';

export function ConnectorRecipientRetentionSection({ value, disabled, error, onChange }: {
  value: ConnectorForm['recipientRetentionMode']; disabled: boolean; error?: string;
  onChange: (mode: ConnectorForm['recipientRetentionMode']) => void;
}) {
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.connectors.keys.recipientRetentionDefaults,
    queryFn: ({ signal }) => readRecipientRetentionDefaults(signal), refetchOnMount: 'always', staleTime: 0,
    meta: governedOperationDependencyRefreshQueryMeta('AccountRecipientRetentionPolicy'),
  });
  return <FormSection>
    <FormItem label="Cuando termina la necesidad de acceso" error={error}>
      <CustomSelect name="connector-recipient-retention" ariaLabel="Cuando termina la necesidad de acceso"
        value={value} disabled={disabled} onChange={event => {
          const parsed = recipientRetentionModeSchema.safeParse(event.target.value);
          if (parsed.success) onChange(parsed.data);
        }} options={[
          { value: 'Inherit', label: 'Usar configuración general' },
          { value: 'Retire', label: 'Retirar el vínculo con la Aplicación' },
          { value: 'Keep', label: 'Conservar el vínculo con la Aplicación' },
        ]} />
    </FormItem>
    {value === 'Inherit' && (query.isPending ? <p role="status" className="text-xs text-secondary-color">Leyendo la configuración general…</p>
      : query.isError ? <div className="flex flex-wrap items-center gap-2">
        <p role="alert" className="text-xs text-secondary-color">No se pudo leer la configuración general.</p>
        <SecondaryButton size="xs" label="Reintentar" onClick={() => void query.refetch()} />
      </div>
        : <>
          <dl className="flex flex-wrap items-baseline gap-x-3 gap-y-1 rounded-lg border border-soft bg-muted/30 px-3 py-2.5">
            <dt className="text-xs text-secondary-color">Comportamiento heredado</dt>
            <dd className="text-sm font-medium text-primary-color">{recipientRetentionModeLabel(query.data?.mode)}</dd>
          </dl>
          {query.data?.error && <p role="alert" className="text-xs text-secondary-color">{query.data.error}</p>}
        </>)}
  </FormSection>;
}
