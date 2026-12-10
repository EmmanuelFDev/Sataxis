import type { FormEvent } from 'react';
import { Input } from '@/components/ui/input';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { SecondaryButton } from '@/shared/ui/Buttons';
import { FormGrid } from '@/shared/ui/FormLayout/FormLayout';
import type { ExternalDirectoryStatus } from '@/features/configuration/configurationTypes';
import { SettingsActionRow, SettingsColumn, SettingsColumns, SettingsField, SettingsPanel, SettingsSwitch } from './SystemSettingsControls';
import { useDirectoryTestValidation } from '../hooks/useDirectoryTestValidation';
import { useDirectoryConnectionsSelect } from '../hooks/useDirectoryConnectionsSelect';

export interface SystemSettingsDirectorySectionProps {
  value: (key: string) => string;
  setValue: (key: string, value: string) => void;
  setBoolean: (key: string, value: boolean) => void;
  status?: ExternalDirectoryStatus;
  busyAction: string | null;
  canManage: boolean;
  onTestDirectory: (event: FormEvent) => void;
}

export function SystemSettingsDirectorySection({ value, setValue, setBoolean, status, busyAction, canManage, onTestDirectory }: SystemSettingsDirectorySectionProps) {
  const connections = useDirectoryConnectionsSelect(canManage);
  const connectionId = value('ExternalDirectoryTechnicalConnectionId');
  const availableConnections = canManage ? connections.data ?? [] : [];
  const selected = availableConnections.find(connection => connection.id === connectionId);
  const enabled = value('ActiveDirectoryAuthentication').toLowerCase() === 'true';
  const validation = useDirectoryTestValidation({ connectionId, searchBaseDn: value('ExternalDirectorySearchBaseDn') });
  const summary = selected ?? (status?.technicalConnectionId === connectionId
    ? { server: status.server, port: status.port, useSsl: status.useSsl, domain: status.defaultDomain,
      authenticationType: '', credentialConfigured: status.bindCredentialConfigured } : null);
  return (
    <section className="settingsSection">
      <SettingsColumns>
        <SettingsColumn>
          <SettingsPanel id="setting-panel-directory-connection" title="Conexión de Active Directory" description="Servidor, transporte y credenciales se administran en el catálogo de Conexiones Técnicas.">
            <FormGrid cols={1} className="settingsFieldList">
              <SettingsField label="Conexión Técnica AD" htmlFor="directory-technical-connection" required error={validation.errors.connectionId}
                description={connections.isError ? 'No se pudieron cargar las Conexiones Técnicas AD.' : 'Puede compartirse con Conectores.'} wide>
                <CustomSelect id="directory-technical-connection" ariaLabel="Conexión Técnica AD" name="directory-technical-connection" size="full" value={connectionId}
                  disabled={!canManage || connections.isPending || busyAction !== null}
                  options={[{ value: '', label: 'Sin conexión seleccionada' }, ...(!canManage && connectionId ? [{ value: connectionId, label: 'Conexión configurada' }] : []), ...availableConnections.map(connection => ({
                    value: connection.id, label: `${connection.name} · ${connection.code}`,
                  }))]} onChange={event => { validation.clearError('connectionId'); setValue('ExternalDirectoryTechnicalConnectionId', event.target.value); }} />
              </SettingsField>
              {summary && <>
                <SettingsField label="Servidor"><Input value={summary.server} readOnly /></SettingsField>
                <SettingsField label="Transporte"><Input value={`${summary.useSsl ? 'LDAPS' : 'LDAP'} · ${summary.port}${summary.authenticationType ? ` · ${summary.authenticationType}` : ''}`} readOnly /></SettingsField>
                <SettingsField label="Dominio técnico"><Input value={summary.domain || 'Identidad de Windows'} readOnly /></SettingsField>
                <SettingsField label="Credencial técnica"><Input value={summary.credentialConfigured ? 'Configurada' : 'Pendiente de configurar'} readOnly /></SettingsField>
              </>}
            </FormGrid>
          </SettingsPanel>
          <SettingsPanel id="setting-panel-directory-auth" title="Autenticación externa" description="Ingreso mediante el directorio corporativo.">
            <SettingsSwitch checked={enabled} onChange={next => {
              setBoolean('ActiveDirectoryAuthentication', next);
              if (next) setBoolean('AllowExternalUsers', true);
            }} label="Validar usuarios con Active Directory"
              description="Al desactivarlo, cierra las sesiones AD y mantiene disponible el acceso interno." />
          </SettingsPanel>
          <SettingsPanel id="setting-panel-directory-search" title="Búsqueda y autorización" description="Alcance y grupos utilizados para autorizar Usuarios.">
            <SettingsField label="Base DN" htmlFor="directory-search-base" required error={validation.errors.searchBaseDn}
              description="Punto inicial de búsqueda. Ej.: DC=empresa,DC=local.">
              <Input id="directory-search-base" value={value('ExternalDirectorySearchBaseDn')} maxLength={1024}
                error={Boolean(validation.errors.searchBaseDn)} onChange={event => {
                  validation.clearError('searchBaseDn'); setValue('ExternalDirectorySearchBaseDn', event.target.value);
                }} />
            </SettingsField>
            <div className="settingsSwitchList">
              <SettingsSwitch checked={value('ResolveExternalGroups').toLowerCase() !== 'false'}
                onChange={next => setBoolean('ResolveExternalGroups', next)} label="Resolver grupos externos"
                description="Incorpora grupos AD directos; no expande grupos anidados." />
              <SettingsSwitch checked={value('ExternalDirectoryAutoProvisionUsers').toLowerCase() === 'true'}
                onChange={next => setBoolean('ExternalDirectoryAutoProvisionUsers', next)} label="Aprovisionamiento automático"
                description="Crea el Usuario del Sistema tras validarlo en AD; el ingreso requiere Roles activos." />
            </div>
          </SettingsPanel>
        </SettingsColumn>
        <SettingsColumn>
          <SettingsPanel id="setting-panel-directory-test" title="Prueba de conexión" description="Diagnóstico sin cambios persistentes.">
            <form onSubmit={event => { event.preventDefault(); if (validation.validate()) onTestDirectory(event); }}>
              <SettingsActionRow
                title="Configuración actual"
                description="Valida la cuenta técnica y la Base DN; no crea usuarios ni sesiones."
                action={<SecondaryButton type="submit" disabled={busyAction !== null || connections.isPending} loading={busyAction === 'directory-test'}>Probar</SecondaryButton>}
              />
            </form>
          </SettingsPanel>
        </SettingsColumn>
      </SettingsColumns>
    </section>
  );
}
