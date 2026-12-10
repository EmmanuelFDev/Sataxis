import { useState } from 'react';
import { Plus } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import type { EntityId } from '@/shared/entityId';
import type { AgileExpirationPolicy, AgileExpirationSourceType } from '../agileExpirationPolicyTypes';
import { agileExpirationPolicyLabels, agileExpirationSourceLabels } from '../agileExpirationPolicyTypes';
import { SettingsMutedButton, SettingsPanel } from './SystemSettingsControls';
import { AgileExpirationPolicyDialog, type AgileExpirationDialogState } from './AgileExpirationPolicyDialog';

interface AgileExpirationPolicyPanelProps {
  policies: AgileExpirationPolicy[];
  busy: boolean;
  canManage?: boolean;
  onSave: (sourceType: AgileExpirationSourceType, sourceId: EntityId | null, policy: string, noticeDays: number, graceDays: number, before: AgileExpirationPolicy | null) => Promise<AgileExpirationPolicy | null>;
  onRemove: (sourceType: AgileExpirationSourceType, sourceId: EntityId) => Promise<boolean>;
}

function sourceLabel(policy: AgileExpirationPolicy) {
  const source = agileExpirationSourceLabels[policy.sourceType];
  return policy.isOverride ? `${source} · ${policy.sourceName || 'Entidad no disponible'}` : source;
}

function PolicyList({ policies, busy, onConfigure }: {
  policies: AgileExpirationPolicy[];
  busy: boolean;
  onConfigure?: (policy: AgileExpirationPolicy) => void;
}) {
  return (
    <div className="settingsCompactList">
      {policies.map(policy => (
        <div key={`${policy.sourceType}:${policy.sourceId ?? 'default'}`} className="settingsCompactRow">
          <div className="min-w-0 flex-1">
            <p className="text-sm font-semibold text-primary-color">{sourceLabel(policy)}</p>
            <p className="mt-0.5 text-xs text-subtitle-color">{agileExpirationPolicyLabels[policy.policy] ?? policy.policy}</p>
          </div>
          {onConfigure && <SettingsMutedButton disabled={busy} onClick={() => onConfigure(policy)}>Configurar</SettingsMutedButton>}
        </div>
      ))}
    </div>
  );
}

export function AgileExpirationPolicyPanel({ policies, busy, canManage = true, onSave, onRemove }: AgileExpirationPolicyPanelProps) {
  const [dialog, setDialog] = useState<AgileExpirationDialogState | null>(null);

  return (
    <>
      <SettingsPanel
        id="setting-panel-gov-agile-expiration"
        title="Políticas de vencimiento Agile"
        description="Valores predeterminados y excepciones por entidad."
        actions={canManage && (
          <Button type="button" variant="ghost" size="sm" disabled={busy} onClick={() => setDialog({ kind: 'create' })}>
            <Plus size={16} />Nueva excepción
          </Button>
        )}
        surface={false}
      >
        {policies.length > 0
          ? <PolicyList policies={policies} busy={busy} onConfigure={canManage ? policy => setDialog({ kind: 'edit', policy }) : undefined} />
          : <p className="text-sm text-secondary-color">Sin políticas configuradas.</p>}
      </SettingsPanel>
      {dialog && canManage && (
        <AgileExpirationPolicyDialog
          key={dialog.kind === 'edit' ? `${dialog.policy.sourceType}:${dialog.policy.sourceId ?? 'default'}` : 'create'}
          state={dialog}
          busy={busy}
          onClose={() => setDialog(null)}
          onSave={onSave}
          onRemove={onRemove}
        />
      )}
    </>
  );
}
