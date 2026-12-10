import Button from '@/components/ui/AxisButton/Button';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import type { AccountNamePolicy } from '../../account-discovery/accountPolicyTypes';
import { AccountPolicyPreview } from '../../account-discovery/AccountPolicyPreview';

export function AccountPolicyPreviewDialog({ policy, onClose }: {
  policy: AccountNamePolicy;
  onClose: () => void;
}) {
  return (
    <ActionModalLayout
      open
      onClose={onClose}
      title="Probar política global"
      subtitle="Comprueba la expresión sin consultar Conectores ni guardar cambios."
      modalWidth="md"
      modalHeight="auto"
      footer={<Button type="button" variant="noStyle" size="md" onClick={onClose}>Cerrar</Button>}
    >
      <AccountPolicyPreview policy={policy} />
    </ActionModalLayout>
  );
}
