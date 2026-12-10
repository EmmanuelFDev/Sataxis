import { useState } from 'react';
import type { AccountNamePolicy } from '../../account-discovery/accountPolicyTypes';
import { useAccountDiscoveryPermissions } from '../../account-discovery/useAccountDiscoveryPermissions';
import { SettingsActionRow, SettingsMutedButton, SettingsPanel } from './SystemSettingsControls';
import { SecondaryButton } from '@/shared/ui/Buttons';
import { useRefreshResourcePermissionsWhileEditing, useResourcePermission } from '@/features/auth/AuthContext';
import { AccountPolicyPreviewDialog } from './AccountPolicyPreviewDialog';
import { GlobalAccountPolicyDialog } from './GlobalAccountPolicyDialog';

export function SystemSettingsAccountDiscoverySection({ value, setValue }: {
  value: (key: string) => string; setValue: (key: string, value: string) => void;
}) {
  const expression = value('AccountDiscovery.GlobalExpression');
  const policy: AccountNamePolicy = { expression, caseSensitive: value('AccountDiscovery.GlobalCaseSensitive') === 'true' };
  const configured = Boolean(expression.trim());
  const [dialog, setDialog] = useState<'configure' | 'preview' | null>(null);
  const canConfigure = useResourcePermission('Configuration.UpdateGeneral');
  useRefreshResourcePermissionsWhileEditing(dialog === 'configure');
  const { canEvaluate } = useAccountDiscoveryPermissions();
  const applyPolicy = (next: AccountNamePolicy) => {
    setValue('AccountDiscovery.GlobalExpression', next.expression);
    setValue('AccountDiscovery.GlobalCaseSensitive', String(next.caseSensitive));
  };

  return <section>
    <SettingsPanel id="setting-panel-gov-account-discovery" title="Política global de nombres de cuenta"
      description="Regla predeterminada para los Conectores que no definen una política propia.">
      <div className="settingsActionList">
        <SettingsActionRow
          title="Identificación por nombre de cuenta"
          description={configured
            ? `Expresión global activa · ${policy.caseSensitive ? 'Distingue' : 'Ignora'} mayúsculas y minúsculas`
            : 'Sin inferencia global · sólo Cuentas catalogadas'}
          action={canConfigure ? <SettingsMutedButton onClick={() => setDialog('configure')}>Configurar</SettingsMutedButton> : undefined}
        />
        {canEvaluate && <SettingsActionRow
          title="Prueba de coincidencia"
          description={configured ? 'Comprueba la regla sin consultar Conectores ni asignar titulares.' : 'Requiere una expresión global.'}
          action={<SecondaryButton disabled={!configured} onClick={() => setDialog('preview')}>Probar</SecondaryButton>}
        />}
      </div>
    </SettingsPanel>
    {dialog === 'configure' && <GlobalAccountPolicyDialog policy={policy} canAccept={canConfigure} onAccept={applyPolicy} onClose={() => setDialog(null)} />}
    {dialog === 'preview' && canEvaluate && <AccountPolicyPreviewDialog policy={policy} onClose={() => setDialog(null)} />}
  </section>;
}
