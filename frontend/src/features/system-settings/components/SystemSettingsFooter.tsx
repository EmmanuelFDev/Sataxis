import { PrimaryButton } from '@/shared/ui/Buttons';
import type { SystemSettingsController } from '../hooks/useSystemSettings';
import { Link } from 'react-router-dom';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';

export function SystemSettingsFooter({ controller: settings }: { controller: SystemSettingsController }) {
  return (
    <footer className="systemSettingsFooter shrink-0 border-t border-soft">
      <div className="systemSettingsFooterContent flex w-full items-center justify-end">
        {settings.retentionReviewReceipt && <Link className="mr-auto text-sm text-primary-color underline"
          {...workerOperationNavigation(settings.retentionReviewReceipt.id, { status: settings.retentionReviewReceipt.status })}>
          Ver revisión de vínculos
        </Link>}
        {!settings.canSave && settings.pendingWrite && <p role="status" className="text-sm text-secondary-color">
          Ya no tenés permiso para guardar todos los cambios. El borrador queda abierto.
        </p>}
        {settings.canSave && <PrimaryButton
          onClick={() => void settings.saveAll()}
          disabled={settings.busyAction !== null || !settings.pendingWrite}
          loading={settings.busyAction === 'save'}
        >
          Guardar
        </PrimaryButton>}
      </div>
    </footer>
  );
}
