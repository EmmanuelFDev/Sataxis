import { Input } from '@/components/ui/input';
import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { NotificationSettingsFormController } from '@/features/notifications/useNotificationSettingsForm';
import { FormGrid } from '@/shared/ui/FormLayout/FormLayout';
import { SettingsField, SettingsPanel } from './SystemSettingsControls';

export function SystemSettingsNotificationCenterSection({ settings, disabled }: {
  settings: NotificationSettingsFormController; disabled: boolean;
}) {
  const canReadPeople = useResourcePermission('Person.Read');
  return <section className="settingsSection" aria-label="Centro de notificaciones">
    <SettingsPanel id="setting-panel-notification-center" title="Avisos dentro de SATAxis" description="Destino de respaldo y conservación de avisos.">
      {!settings.canManage ? <p className="text-sm text-secondary-color">La configuración del Centro de notificaciones requiere el permiso Modificar configuración de Administración de notificaciones.</p>
        : !settings.draft ? <p role={settings.query.isError ? 'alert' : 'status'} className="text-sm text-secondary-color">{settings.query.isError
          ? 'No se pudo consultar la configuración del Centro de notificaciones. Usá Actualizar configuración para volver a intentarlo.'
          : 'Cargando configuración del Centro de notificaciones…'}</p>
        : <FormGrid cols={1} className="settingsFieldList">
          <SettingsField label="Responsable técnico general" htmlFor="notification-general-owner"
            description="Recibe alertas de Conectores sin otro responsable disponible. Sin asignación, la alerta queda registrada sin destinatario alternativo.">
            {canReadPeople ? <PersonSelect id="notification-general-owner" value={settings.draft.generalTechnicalOwnerPersonId ?? ''}
              selectedLabel={settings.draft.generalTechnicalOwnerName} disabled={disabled}
              onChange={(id, person) => settings.setOwner(id, person ? `${person.firstName} ${person.lastName}` : '')} />
              : <Input id="notification-general-owner" value={settings.draft.generalTechnicalOwnerName || 'Sin asignar'} readOnly />}
          </SettingsField>
          <SettingsField label="Conservación de notificaciones leídas (días)" htmlFor="notification-retention-days" required
            error={settings.retentionError}
            description="Se cuenta desde la lectura. No elimina avisos no leídos ni aprobaciones pendientes.">
            <Input id="notification-retention-days" type="number" min={1} max={3650} required disabled={disabled}
              error={settings.retentionError} value={settings.draft.retentionDays}
              onChange={event => settings.setRetentionDays(event.target.value)} />
          </SettingsField>
        </FormGrid>}
    </SettingsPanel>
  </section>;
}
