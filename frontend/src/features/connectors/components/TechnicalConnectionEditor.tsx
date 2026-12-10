import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Input } from '@/components/ui/input';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { TechnicalPlatformSelect } from '@/features/technical-platforms/components/TechnicalPlatformSelect';
import { TechnicalRelationsTab } from '@/features/technical-relations';
import { FormGrid, FormItem, FormLayout, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Eye, EyeOff, Link2, Pencil, Trash2 } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import type { CatalogItem, ConnectorKind, TechnicalConnection, TechnicalConnectionForm } from '../connectorTypes';
import { hasActiveTechnicalCatalogWork } from '../governedConnectorState';
import { odbcCredentialRequirements, type TechnicalConnectionValidationErrors } from '../technicalConnectionValidation';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import './ConnectorEditorForm.css';
import { TechnicalConnectionFields } from './TechnicalConnectionFields';

export function TechnicalConnectionEditor({ form, selected, catalog, editing, loading, unavailable = false, authenticationPermissionMissing = false, errors = {}, beforeTaskNavigate, update, changeType, onSubmit, onEdit, onDelete, onCancel, onClose }: {
  form: TechnicalConnectionForm; selected?: TechnicalConnection; catalog: CatalogItem[];
  editing: boolean; loading: boolean; unavailable?: boolean; authenticationPermissionMissing?: boolean; errors?: TechnicalConnectionValidationErrors;
  update: <K extends keyof TechnicalConnectionForm>(key: K, value: TechnicalConnectionForm[K]) => void;
  changeType: (type: ConnectorKind) => void; onSubmit: (event: FormEvent) => void;
  beforeTaskNavigate?: () => boolean | Promise<boolean>;
  onEdit?: () => void; onDelete?: () => void; onCancel: () => void; onClose: () => void;
}) {
  const permissions = useCatalogPermissions('TechnicalConnection');
  const canRotate = useResourcePermission('TechnicalConnection.RotateCredentials');
  const canChangeAuthConnection = useResourcePermission('TechnicalConnection.UpdateAuthenticationConnection');
  const authenticationFieldsLocked = selected?.usedForAuthentication === true && !canChangeAuthConnection;
  const canReadConnectors = useResourcePermission('Connector.Read');
  const canReadApplications = useResourcePermission('BusinessApplication.Read');
  const canReadAccounts = useResourcePermission('Account.Read');
  const profileDisabled = !editing || loading || Boolean(form.id && !permissions.update);
  const [section, setSection] = useState('general');
  const [showPassword, setShowPassword] = useState(false);
  const pending = unavailable || hasActiveTechnicalCatalogWork(selected);
  const isOdbc = form.type === 'GenericOdbc';
  const useTechnicalCredentials = isOdbc || form.credentialSource === 'Manual';
  const odbcRequirements = odbcCredentialRequirements(form);
  const passwordConfigured = form.odbcPasswordConfigured
    || selected?.secretState?.keys?.some(key => key.toLowerCase() === 'password') === true;
  const noCredentials = form.type === 'ActiveDirectoryLdap' && form.ldapAuthentication === 'Anonymous'
    || form.type === 'SqlServer' && form.sqlIntegratedSecurity
    || form.type === 'GenericRestApi' && form.restAuthentication !== 'Basic';
  const selectedPlatform = selected?.technicalPlatformId === form.technicalPlatformId && selected.technicalPlatformName
    ? { id: form.technicalPlatformId, name: selected.technicalPlatformName, code: selected.technicalPlatformCode }
    : null;
  const actionsKey = [form.id || 'new', editing, loading, pending, selected?.rowVersion].join(':');
  const text = (key: keyof TechnicalConnectionForm, label: string, required = false) => <FormItem label={label} htmlFor={`technical-connection-${key}`} required={required} error={errors[key]}><Input id={`technical-connection-${key}`} type="text" autoComplete="off" required={required} aria-invalid={Boolean(errors[key])} value={String(form[key])} onChange={event => update(key, event.target.value)} /></FormItem>;

  useEffect(() => {
    if (!form.password) setShowPassword(false);
  }, [form.password]);

  const passwordField = (
    <FormItem label="Contraseña" htmlFor="technical-connection-password" required={isOdbc && odbcRequirements.password} error={errors.password}>
      <div className="relative flex w-full items-center">
        <Input
          id="technical-connection-password"
          type={showPassword ? 'text' : 'password'}
          autoComplete="new-password"
          required={isOdbc && odbcRequirements.password}
          aria-invalid={Boolean(errors.password)}
          value={form.password}
          placeholder={passwordConfigured ? '********' : 'Ingresar contraseña'}
          className="!pr-10"
          onChange={event => update('password', event.target.value)}
        />
        <button
          type="button"
          disabled={!form.password || loading}
          tabIndex={-1}
          className="absolute right-2 flex items-center justify-center rounded-md p-1 text-placeholder-color outline-none transition-colors hover:text-primary-color disabled:cursor-default disabled:opacity-50"
          title={showPassword ? 'Ocultar contraseña' : 'Ver contraseña'}
          aria-label={showPassword ? 'Ocultar contraseña' : 'Ver contraseña'}
          onClick={() => setShowPassword(current => !current)}
        >
          {showPassword
            ? <EyeOff className="size-4" aria-hidden="true" />
            : <Eye className="size-4" aria-hidden="true" />}
        </button>
      </div>
    </FormItem>
  );
  return <form className="connectorModalEditor" autoComplete="off" noValidate onSubmit={onSubmit}>
    <FullscreenFormHeader
      title={form.name || 'Conexión Técnica'}
      description="Parámetros de conexión, credenciales y plataforma asociada."
      icon={<Link2 size={20} />}
    />
    {selected?.usedForAuthentication && <p role="note" className="text-sm text-secondary-color px-4 py-2">
      Esta Conexión Técnica se utiliza para el ingreso a SATAxis. La validación AD está {selected.authenticationEnabled ? 'activa' : 'desactivada'}.
      {' '}No se puede desactivar ni eliminar mientras esté seleccionada en Directorio externo.
      {' '}Los cambios técnicos y de credenciales requieren el permiso Modificar la conexión usada para autenticar.
      {selected.authenticationEnabled && ' Al guardar se comprueba la conexión y se pausan los nuevos ingresos AD; cambiar sólo la contraseña conserva las sesiones.'}
    </p>}
    <SplitLayout.DetailActions key={actionsKey}>
      {!editing && <>
        {onEdit && <TooltipIconButton size="xs" tooltipText="Editar" disabled={loading || pending} onClick={onEdit}><Pencil className="size-4" /></TooltipIconButton>}
        {onDelete && <TooltipIconButton size="xs" tooltipText="Eliminar" disabled={loading || pending} onClick={onDelete}><Trash2 className="size-4" /></TooltipIconButton>}
      </>}
    </SplitLayout.DetailActions>
    <Tabs value={section} onValueChange={setSection} ariaLabel="Secciones de la Conexión" contentClassName="connectorModalContent flex-1 min-h-0 overflow-auto"
      validationErrors={errors} errorFieldsByTab={{
        general: ['name', 'code', 'type', 'technicalPlatformId', 'status', 'description'],
        connection: ['host', 'port', 'useSsl', 'ldapAuthentication', 'domainDns', 'domainNetbios',
          'sqlServer', 'sqlDatabase', 'requestTimeoutSeconds', 'accessToken', 'apiKey', 'apiKeyHeader',
          'connectionString', 'as400Dsn', 'sapConnectionMode', 'sapDestination', 'sapSystemNumber',
          'sapMessageServer', 'sapMessageServerService', 'sapSystemId', 'sapLogonGroup', 'sapClient', 'sapLanguage'],
        credentials: ['credentialSource', 'username', 'password', 'pamEndpoint'],
      }}>
      <Tab name="general" label="Datos generales">
        <FormLayout>
          <FormSection>
            <fieldset disabled={profileDisabled} className="flex flex-col gap-2.5">
              <FormGrid cols={2}>
                {text('name', 'Nombre', true)}{text('code', 'Código', true)}
                <FormItem label="Tipo" htmlFor="technical-connection-type" required error={errors.type}>
                  <CustomSelect id="technical-connection-type" name="type" ariaLabel="Tipo" value={form.type}
                    disabled={!editing || loading || selected?.usedForAuthentication} error={errors.type}
                    options={catalog.map(item => ({ value: item.type, label: item.label }))}
                    onChange={event => changeType(event.target.value as ConnectorKind)} />
                </FormItem>
                <FormItem label="Plataforma Técnica" required error={errors.technicalPlatformId}>
                  <TechnicalPlatformSelect value={form.technicalPlatformId} selectedOption={selectedPlatform}
                    disabled={!editing || loading} error={errors.technicalPlatformId}
                    allowEmpty emptyLabel="Seleccionar Plataforma Técnica"
                    onChange={platformId => update('technicalPlatformId', platformId)} />
                </FormItem>
                <FormItem label="Estado" htmlFor="technical-connection-status" required error={errors.status}>
                  <CustomSelect id="technical-connection-status" name="status" ariaLabel="Estado" value={form.status}
                    disabled={!editing || loading || selected?.usedForAuthentication} error={errors.status}
                    options={[{ value: 'Active', label: 'Activo' }, { value: 'Inactive', label: 'Inactivo' }]}
                    onChange={event => {
                      if (!form.id || (event.target.value === 'Active' ? permissions.activate : permissions.deactivate)) {
                        update('status', event.target.value);
                      }
                    }} />
                </FormItem>
              </FormGrid>
              <FormItem label="Descripción" htmlFor="connection-description" error={errors.description}><Textarea id="connection-description" aria-invalid={Boolean(errors.description)} value={form.description} onChange={event => update('description', event.target.value)} /></FormItem>
            </fieldset>
            <OperationalAlerts
              governedOperations={selected?.governedOperations ?? []}
              pendingOperations={selected?.pendingOperations}
              beforeNavigate={beforeTaskNavigate}
            />
          </FormSection>
        </FormLayout>
      </Tab>
      <Tab name="connection" label="Conexión">
        <fieldset disabled={profileDisabled || authenticationFieldsLocked}><FormSection ><TechnicalConnectionFields form={form} update={update} errors={errors} /></FormSection></fieldset>
      </Tab>
      <Tab name="credentials" label="Credenciales" hidden={noCredentials}>
        <fieldset disabled={!editing || loading || !canRotate || authenticationFieldsLocked}><FormLayout>
          <FormSection >
            <FormGrid cols={1} className='max-w-md'>
              {!isOdbc && <FormItem label="Origen" htmlFor="technical-connection-credential-source" error={errors.credentialSource}>
                <CustomSelect id="technical-connection-credential-source" name="credentialSource" ariaLabel="Origen de credencial"
                  value={form.credentialSource} disabled={profileDisabled} error={errors.credentialSource}
                  options={[{ value: 'Manual', label: 'Cuenta técnica' }, { value: 'PamWebService', label: 'PUM / PAM' }]}
                  onChange={event => update('credentialSource', event.target.value as TechnicalConnectionForm['credentialSource'])} />
              </FormItem>}
              {useTechnicalCredentials ? <>
                {text('username', form.type === 'ActiveDirectoryLdap' ? 'Usuario de conexión (UPN o DOMINIO\\usuario)' : 'Usuario técnico',
                  isOdbc && odbcRequirements.username || form.type === 'ActiveDirectoryLdap' && form.ldapAuthentication === 'Basic')}
                {passwordField}
              </> : text('pamEndpoint', 'Endpoint PUM/PAM')}
            </FormGrid>
            {(!isOdbc || form.odbcPasswordConfigured) && <p className="text-placeholder-color text-xs">{isOdbc
              ? 'Dejá la contraseña vacía para conservar la guardada.'
              : selected?.secretState?.configured ? 'Hay una credencial protegida configurada.' : !form.password && 'No hay una credencial protegida configurada.'}</p>}
          </FormSection>
        </FormLayout></fieldset>
      </Tab>
      <Tab name="connectors" label="Conectores" hidden={!form.id || !canReadConnectors}>
        {form.id && <TechnicalRelationsTab parentId={form.id} kind="connection-connectors" />}
      </Tab>
      <Tab name="applications" label="Aplicaciones" hidden={!form.id || !canReadApplications}>
        {form.id && <TechnicalRelationsTab parentId={form.id} kind="connection-applications" />}
      </Tab>
      <Tab name="accounts" label="Cuentas vinculadas" hidden={!form.id || !canReadAccounts}>
        {form.id && <TechnicalRelationsTab parentId={form.id} kind="connection-accounts" />}
      </Tab>
    </Tabs>
    {authenticationPermissionMissing && <p role="status" className="px-4 text-sm text-secondary-color">
      Ya no tenés permiso para modificar la conexión usada para autenticar. Se conserva el borrador.
    </p>}
    <SplitLayout.Detail.Footer
      onCancel={editing ? onCancel : onClose}
      cancelLabel={editing ? 'Cancelar' : 'Cerrar'}
      saveLabel={form.id ? 'Guardar' : 'Crear'}
      showSave={editing}
      isSaving={loading}
      disabled={loading || pending || authenticationPermissionMissing}
    />
  </form>;
}
