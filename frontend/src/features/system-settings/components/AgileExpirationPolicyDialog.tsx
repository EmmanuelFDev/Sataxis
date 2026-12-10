import { useState } from 'react';
import isEqual from 'lodash.isequal';
import Button from '@/components/ui/AxisButton/Button';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import type { EntityId } from '@/shared/entityId';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import type { AgileExpirationPolicy, AgileExpirationSourceOption, AgileExpirationSourceType } from '../agileExpirationPolicyTypes';
import { agileExpirationPolicyLabels, agileExpirationSourceLabels } from '../agileExpirationPolicyTypes';
import { AgileExpirationSourceSelector } from './AgileExpirationSourceSelector';
import { SettingsNumberInput } from './SystemSettingsControls';

export type AgileExpirationDialogState =
  | { kind: 'create' }
  | { kind: 'edit'; policy: AgileExpirationPolicy };

const emptyDraft = {
  sourceType: 'AgileTribe' as AgileExpirationSourceType,
  policy: 'ReviewBeforeExpiration',
  noticeDays: 15,
  graceDays: 3,
};

export function AgileExpirationPolicyDialog({ state, busy, onClose, onSave, onRemove }: {
  state: AgileExpirationDialogState;
  busy: boolean;
  onClose: () => void;
  onSave: (sourceType: AgileExpirationSourceType, sourceId: EntityId | null, policy: string, noticeDays: number, graceDays: number, before: AgileExpirationPolicy | null) => Promise<AgileExpirationPolicy | null>;
  onRemove: (sourceType: AgileExpirationSourceType, sourceId: EntityId) => Promise<boolean>;
}) {
  const baseline = state.kind === 'edit' ? state.policy : null;
  const [draft, setDraft] = useState(() => baseline ? {
    sourceType: baseline.sourceType,
    policy: baseline.policy,
    noticeDays: baseline.noticeDays,
    graceDays: baseline.graceDays,
  } : emptyDraft);
  const [selectedSource, setSelectedSource] = useState<AgileExpirationSourceOption | null>(null);
  const timeZone = useDisplayTimeZone();
  const dirty = baseline
    ? !isEqual(draft, { sourceType: baseline.sourceType, policy: baseline.policy, noticeDays: baseline.noticeDays, graceDays: baseline.graceDays })
    : !isEqual(draft, emptyDraft) || selectedSource !== null;
  const guard = useUnsavedChangesGuard(dirty, busy, { blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false });
  const close = () => { void guard.discardThen(onClose); };
  const submit = async () => {
    const sourceId = baseline?.sourceId ?? selectedSource?.id ?? null;
    if (state.kind === 'create' && !sourceId) return;
    const saved = await onSave(draft.sourceType, sourceId, draft.policy, draft.noticeDays, draft.graceDays, baseline);
    if (saved) { guard.markSaved(); onClose(); }
  };
  const remove = async () => {
    if (!baseline?.sourceId) return;
    const removed = await onRemove(baseline.sourceType, baseline.sourceId);
    if (!removed) return;
    guard.markSaved();
    onClose();
  };
  const title = state.kind === 'create' ? 'Nueva excepción de vencimiento' : `Configurar ${agileExpirationSourceLabels[draft.sourceType]}`;

  return (
    <ActionModalLayout open onClose={close} title={title}
      subtitle={baseline?.sourceName || (baseline?.isOverride ? 'Entidad no disponible' : 'Valor predeterminado')}
      modalWidth="compact" modalHeight="auto" isSubmitting={busy}
      footer={(
        <div className="flex w-full items-center justify-between gap-3">
          <div>{baseline?.isOverride && <Button type="button" variant="ghost" size="md" className="text-destructive" disabled={busy} onClick={() => void remove()}>Quitar excepción</Button>}</div>
          <div className="flex items-center gap-2">
            <Button type="button" variant="ghost" size="md" disabled={busy} onClick={close}>Cancelar</Button>
            <Button type="button" variant="primary" size="md" disabled={busy || (state.kind === 'create' && !selectedSource)} onClick={() => void submit()}>Aceptar</Button>
          </div>
        </div>
      )}>
      <FormGrid cols={2}>
        {state.kind === 'create' && (
          <FormItem label="Fuente">
            <CustomSelect name="expiration-source-type" value={draft.sourceType} onChange={event => {
              setDraft(current => ({ ...current, sourceType: event.target.value as AgileExpirationSourceType }));
              setSelectedSource(null);
            }} options={Object.entries(agileExpirationSourceLabels).map(([value, label]) => ({ value, label }))} />
          </FormItem>
        )}
        <FormItem label="Política" className={state.kind === 'create' ? undefined : 'sm:col-span-2'}>
          <CustomSelect name="expiration-policy" value={draft.policy} onChange={event => setDraft(current => ({ ...current, policy: event.target.value }))}
            options={Object.entries(agileExpirationPolicyLabels).map(([value, label]) => ({ value, label }))} />
        </FormItem>
        <FormItem label="Aviso" hint="Días de anticipación para notificar.">
          <SettingsNumberInput min={0} max={365} unit="días" value={draft.noticeDays} onChange={event => setDraft(current => ({ ...current, noticeDays: Number(event.target.value) }))} />
        </FormItem>
        <FormItem label="Gracia" hint="No posterga la fecha autorizada.">
          <SettingsNumberInput disabled min={0} max={90} unit="días" value={draft.graceDays} />
        </FormItem>
      </FormGrid>
      {state.kind === 'create' && (
        <FormItem label={agileExpirationSourceLabels[draft.sourceType]}>
          <AgileExpirationSourceSelector sourceType={draft.sourceType} selected={selectedSource} onChange={setSelectedSource} />
        </FormItem>
      )}
      {baseline && (
        <div className="grid gap-2 border-t border-soft pt-3 text-xs text-secondary-color sm:grid-cols-2">
          <span>Creación: {baseline.createdAt ? formatUtcInSystemTimeZone(baseline.createdAt, timeZone) : 'Sin registro'}</span>
          <span>Modificación: {baseline.updatedAt ? formatUtcInSystemTimeZone(baseline.updatedAt, timeZone) : 'Sin registro'}</span>
        </div>
      )}
    </ActionModalLayout>
  );
}
