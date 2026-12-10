import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { useKeyboardShortcuts } from '@/shared/hooks/useKeyboardShortcuts';
import { PrimaryButton } from '@/shared/ui/Buttons/PrimaryButton';
import { FormGrid, FormItem, FormLayout, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { OperationalAlerts, type OperationalAlertItem } from '@/shared/ui/OperationalAlerts';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { Switch } from '@/shared/ui/Switch';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { AlertTriangle, Cable, LoaderCircle, Pencil, Trash2 } from 'lucide-react';
import { Pill } from '@/shared/ui/Pill/Pill';
import { cn } from '@/lib/utils';
import { useMemo, useState, type FormEventHandler } from 'react';
import { CONNECTOR_ERROR_FIELDS_BY_TAB, type ConnectorFormValidationErrors } from '../connectorConfigurationValidation';
import { supportsApplicationCode, typeLabel } from '../connectorModel';
import { accountLookupExample } from '../connectorSqlExamples';
import type {
  CatalogItem, Connector, ConnectorForm, ConnectorMode,
  ConnectorRun, EditorMode, TechnicalConnection,
} from '../connectorTypes';
import { hasActiveTechnicalCatalogWork } from '../governedConnectorState';
import type { useConnectorRuns } from '../hooks/useConnectorRuns';
import { ConnectorAccountPolicySection } from './ConnectorAccountPolicySection';
import { ConnectorRecipientRetentionSection } from './ConnectorRecipientRetentionSection';
import { ConnectorCommandEditor } from './ConnectorCommandEditor';
import './ConnectorEditorForm.css';
import { ConnectorMechanismsEditor } from './ConnectorMechanismsEditor';
import { ConnectorNativeOperationsEditor } from './ConnectorNativeOperationsEditor';
import { TechnicalConnectionSelect, type TechnicalConnectionOption } from './TechnicalConnectionSelect';
import { ConnectorRunsTable } from './ConnectorRunsTable';
import { TechnicalRelationsTab } from '@/features/technical-relations';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';

type UpdateConnectorForm = <K extends keyof ConnectorForm>(key: K, value: ConnectorForm[K]) => void;

interface ConnectorEditorFormProps {
  catalog: CatalogItem[];
  technicalConnections: TechnicalConnection[];
  selectedConnector?: Connector;
  editorMode: EditorMode;
  editorSubtitle: string;
  form: ConnectorForm;
  validationErrors?: ConnectorFormValidationErrors;
  runs: ConnectorRun[];
  runHistory?: ReturnType<typeof useConnectorRuns>;
  loading: boolean;
  testingConnection: boolean;
  onSubmit: FormEventHandler<HTMLFormElement>;
  onChooseTechnicalConnection: (id: string, option?: TechnicalConnectionOption) => void;
  onUpdate: UpdateConnectorForm;
  onTest?: () => void;
  onEdit?: () => void;
  onDelete?: () => void;
  onCancel: () => void;
  onClose: () => void;
  beforeTaskNavigate?: () => boolean | Promise<boolean>;
  onOpenRunDetail: (run: ConnectorRun) => void;
}

export function ConnectorEditorForm(props: ConnectorEditorFormProps) {
  const { editorMode, form, loading } = props;
  const canConfigureOperations = useResourcePermission('Connector.ConfigureOperations');
  const canCreate = useResourcePermission('Connector.Create');
  const canUpdate = useResourcePermission('Connector.UpdateAttributes');
  const canActivate = useResourcePermission('Connector.Activate');
  const canDeactivate = useResourcePermission('Connector.Deactivate');
  const canReadConnections = useResourcePermission('TechnicalConnection.Read');
  const canReadPerson = useResourcePermission('Person.Read');
  const canReadRuns = useResourcePermission('Connector.ReadExecutionDetails');
  const canReadApplications = useResourcePermission('BusinessApplication.Read');
  const canReadAccounts = useResourcePermission('Account.Read');
  const validationErrors = props.validationErrors ?? {};
  const viewing = editorMode === 'view';
  const profileEditable = form.id ? canUpdate : canCreate;
  const profileDisabled = viewing || loading || !profileEditable;
  const operationsEditable = canConfigureOperations && form.type === 'ActiveDirectoryLdap';
  const statusOptions = [{ value: 'Active', label: 'Activo' }, { value: 'Inactive', label: 'Inactivo' }]
    .filter(option => option.value === form.status || option.value === props.selectedConnector?.status
      || !form.id || (option.value === 'Active' ? canActivate : canDeactivate));
  const showApplicationCode = supportsApplicationCode(form.type);
  const hasAccountScopeConfig = form.type === 'ActiveDirectoryLdap'
    || form.type === 'SqlServer'
    || showApplicationCode
    || (['SqlServer', 'GenericOdbc', 'PowerShell', 'CommandLine'].includes(form.type) && form.accountSource === 'Custom');
  const deletionPending = Boolean(form.id && !props.selectedConnector) || hasActiveTechnicalCatalogWork(props.selectedConnector);
  const actionsKey = [viewing, loading, deletionPending, props.selectedConnector?.rowVersion].join(':');
  const governedOperations = props.selectedConnector?.governedOperations ?? [];
  const operationalAlertItems: OperationalAlertItem[] = deletionPending && governedOperations.length === 0
    ? [{
      id: 'connector-operation-pending',
      iconOrAbbreviation: <AlertTriangle className="h-3.5 w-3.5" />,
      title: 'Operación gobernada pendiente',
      variant: 'amber',
    }]
    : [];
  const [section, setSection] = useState('general');
  const relationSection = ['applications', 'roles', 'permissions', 'accounts'].includes(section);
  const fullHeightListSection = relationSection || section === 'operations';
  useKeyboardShortcuts(useMemo(() => ({ e: () => props.onEdit?.(), E: () => props.onEdit?.() }), [props.onEdit]), {
    enabled: Boolean(props.onEdit) && viewing && !loading && !deletionPending,
    ignoreWhenDialogOpen: false,
  });
  return (
    <form className="connectorModalEditor" autoComplete="off" noValidate onSubmit={props.onSubmit}>
      <FullscreenFormHeader
        title={form.name || 'Conector'}
        description="Integración técnica y operaciones disponibles para SATAxis."
        icon={<Cable size={20} />}
      />
      <SplitLayout.DetailActions key={actionsKey}>
        {viewing && <>
          {props.onEdit && <TooltipIconButton size="xs" tooltipText="Editar (E)" onClick={props.onEdit} disabled={loading || deletionPending}>
            <Pencil className="size-4 shrink-0" />
          </TooltipIconButton>}
          {props.onDelete && <TooltipIconButton size="xs" tooltipText={deletionPending ? 'Eliminación bloqueada por una eliminación pendiente en el Worker' : 'Eliminar conector'} onClick={props.onDelete} disabled={loading || deletionPending}>
            <Trash2 className="size-4 shrink-0" />
          </TooltipIconButton>}
        </>}
      </SplitLayout.DetailActions>
      <Tabs value={section} onValueChange={setSection} ariaLabel="Secciones del conector"
        contentClassName="connectorModalContent flex-1 min-h-0 overflow-hidden"
        tabClassName={section === 'history' || relationSection
          ? '!p-0 flex-1 min-h-0 overflow-hidden'
          : fullHeightListSection
            ? 'flex-1 min-h-0 overflow-hidden'
            : 'overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar'}
        validationErrors={validationErrors}
        errorFieldsByTab={CONNECTOR_ERROR_FIELDS_BY_TAB}>
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <fieldset disabled={profileDisabled}>
              <FormLayout>
                <FormSection>
                  <FormGrid cols={2}>
                    <FormItem label="Nombre visible" htmlFor="connector-name" required error={validationErrors.name}><Input id="connector-name" required aria-invalid={Boolean(validationErrors.name)} value={form.name} onChange={(event) => props.onUpdate('name', event.target.value)} /></FormItem>
                    <FormItem label="Código" htmlFor="connector-code" required error={validationErrors.code}><Input id="connector-code" required aria-invalid={Boolean(validationErrors.code)} value={form.code} onChange={(event) => props.onUpdate('code', event.target.value)} /></FormItem>
                    <FormItem label="Conexión Técnica" htmlFor="connector-connection" required error={validationErrors.technicalConnectionId}>
                      <TechnicalConnectionSelect
                        value={form.technicalConnectionId} disabled={profileDisabled || !canReadConnections}
                        error={validationErrors.technicalConnectionId}
                        selectedLabel={props.technicalConnections.find(connection => connection.id === form.technicalConnectionId)?.name}
                        onChange={props.onChooseTechnicalConnection} />
                    </FormItem>
                    <FormItem label="Tipo" htmlFor="connector-type"><Input id="connector-type" value={typeLabel(form.type, props.catalog)} readOnly /></FormItem>
                    <FormItem label="Ambiente" htmlFor="connector-environment">
                      <CustomSelect id="connector-environment" name="mode" value={form.mode}
                        disabled={profileDisabled} className="h-9"
                        options={[{ value: 'Production', label: 'Producción' }, { value: 'QA', label: 'Validación / QA' }]}
                        onChange={(event) => props.onUpdate('mode', event.target.value as ConnectorMode)} />
                    </FormItem>
                    <FormItem label="Estado" htmlFor="connector-status">
                      <CustomSelect id="connector-status" name="status" value={form.status}
                        disabled={profileDisabled || statusOptions.length < 2} className="h-9"
                        options={statusOptions}
                        onChange={(event) => props.onUpdate('status', event.target.value)} />
                    </FormItem>
                  </FormGrid>
                </FormSection>

                <FormItem label="Responsable técnico propio">
                  {canReadPerson
                    ? <PersonSelect value={form.technicalOwnerPersonId ?? ''} selectedLabel={form.technicalOwnerPersonName}
                      disabled={profileDisabled} onChange={(id, person) => { props.onUpdate('technicalOwnerPersonId', id); props.onUpdate('technicalOwnerPersonName', person ? `${person.firstName} ${person.lastName}` : ''); }} />
                    : <Input value={form.technicalOwnerPersonName || 'Sin asignar'} readOnly />}
                  <p className="text-xs text-secondary-color">También recibe avisos el responsable de la Plataforma. Si ninguno puede recibirlos, se usa el responsable general.</p>
                </FormItem>
                <FormItem label="Descripción" htmlFor="connector-description"><Textarea id="connector-description" value={form.description} onChange={(event) => props.onUpdate('description', event.target.value)} /></FormItem>
              </FormLayout>
            </fieldset>
            <OperationalAlerts
              items={operationalAlertItems}
              governedOperations={governedOperations}
              pendingOperations={props.selectedConnector?.pendingOperations}
              beforeNavigate={props.beforeTaskNavigate}
            />
          </FormLayout>
        </Tab>
        <Tab name="configuration" label="Configuración">
          <FormLayout>
            <fieldset disabled={profileDisabled}>
              <div className="flex flex-col gap-3.5">
                <ConnectorRecipientRetentionSection
                  value={form.recipientRetentionMode}
                  disabled={profileDisabled}
                  error={validationErrors.recipientRetentionMode}
                  onChange={value => props.onUpdate('recipientRetentionMode', value)}
                />

                {/* 1. Alcance y origen de cuentas */}
                {hasAccountScopeConfig && (
                  <section className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white">
                    <div className="flex flex-wrap items-center justify-between gap-2 border-b border-soft px-4 py-3">
                      <div className="min-w-0">
                        <div className="flex flex-wrap items-center gap-2">
                          <h4 className="text-sm font-semibold text-primary-color">Origen y alcance de cuentas</h4>
                          <Pill variant="slate" size="xs" showIcon glowColor="info">
                            {form.type === 'ActiveDirectoryLdap'
                              ? 'Active Directory'
                              : form.type === 'SqlServer'
                                ? form.accountSource === 'Native'
                                  ? 'Base de datos'
                                  : form.accountSource === 'SqlTable'
                                    ? 'Tabla propia'
                                    : 'Consultas SQL'
                                : typeLabel(form.type, props.catalog)}
                          </Pill>
                        </div>
                        <p className="mt-0.5 text-xs text-secondary-color">
                          Definí cómo este Conector localiza e identifica las cuentas en el origen.
                        </p>
                      </div>
                    </div>

                    <div className="flex flex-col gap-3.5 p-4">
                      {form.type === 'ActiveDirectoryLdap' && (
                        <div className="flex flex-col gap-2.5 rounded-lg border border-soft bg-gray-50/70 p-3.5">
                          <FormItem
                            label="Base de búsqueda (DN)"
                            htmlFor="connector-base-dn"
                            hint="Ejemplo: DC=empresa,DC=local. Limita dónde este Conector busca cuentas y grupos."
                          >
                            <Input
                              id="connector-base-dn"
                              disabled={profileDisabled}
                              maxLength={4000}
                              className="bg-white font-mono text-[13px]"
                              value={form.baseDn}
                              onChange={event => props.onUpdate('baseDn', event.target.value)}
                            />
                          </FormItem>
                          <p className="text-xs text-secondary-color">
                            Las cuentas se identifican por su SID en Active Directory y la membresía de grupos utiliza LDAP nativo.
                          </p>
                        </div>
                      )}

                      {form.type === 'SqlServer' && (
                        <div className="flex flex-col gap-2">
                          <span className="text-xs font-semibold text-primary-color">Origen de cuentas</span>
                          <div
                            role="radiogroup"
                            aria-label="Origen de cuentas"
                            className="grid grid-cols-1 gap-2 sm:grid-cols-3"
                          >
                            {([
                              {
                                value: 'Native' as const,
                                title: 'Usuarios de la base',
                                description: 'Catálogo estándar de SQL Server',
                              },
                              {
                                value: 'SqlTable' as const,
                                title: 'Tabla de la aplicación',
                                description: 'Esquema, tabla y columnas propias',
                              },
                              {
                                value: 'Custom' as const,
                                title: 'Consultas personalizadas',
                                description: 'Comandos SQL de identificación',
                              },
                            ]).map((option) => {
                              const selected = form.accountSource === option.value;
                              const isDisabled = profileDisabled;
                              return (
                                <button
                                  key={option.value}
                                  type="button"
                                  role="radio"
                                  aria-checked={selected}
                                  disabled={isDisabled}
                                  onClick={() => props.onUpdate('accountSource', option.value)}
                                  className={cn(
                                    'flex min-w-0 items-start gap-2 rounded-lg border px-3 py-2.5 text-left transition-colors',
                                    selected
                                      ? 'border-slate-900 bg-slate-50 ring-1 ring-slate-900'
                                      : 'border-soft bg-white hover:border-slate-400 hover:bg-gray-50/70',
                                    isDisabled && 'cursor-default opacity-80',
                                  )}
                                >
                                  <span
                                    aria-hidden="true"
                                    className={cn(
                                      'mt-0.5 flex size-3.5 shrink-0 items-center justify-center rounded-full border',
                                      selected ? 'border-slate-900 bg-slate-900' : 'border-slate-400 bg-white',
                                    )}
                                  >
                                    {selected && <span className="size-1.5 rounded-full bg-white" />}
                                  </span>
                                  <span className="min-w-0">
                                    <span className="block break-words text-xs font-semibold leading-snug text-primary-color">
                                      {option.title}
                                    </span>
                                    <span className="mt-0.5 block break-words text-xs leading-snug text-secondary-color">
                                      {option.description}
                                    </span>
                                  </span>
                                </button>
                              );
                            })}
                          </div>
                        </div>
                      )}

                      {form.type === 'SqlServer' && form.accountSource === 'Native' && (
                        <div className="rounded-lg border border-soft bg-gray-50/70 px-3.5 py-3 text-xs leading-relaxed text-secondary-color">
                          Consulta el catálogo estándar de SQL Server para identificar usuarios de esta base.
                        </div>
                      )}

                      {form.type === 'SqlServer' && form.accountSource === 'SqlTable' && (
                        <div className="rounded-lg border border-soft bg-gray-50/70 p-3.5">
                          <FormGrid cols={2}>
                            <FormItem label="Esquema" htmlFor="connector-account-schema" required error={validationErrors.accountTableSchema}>
                              <Input id="connector-account-schema" className="bg-white" disabled={profileDisabled} required aria-invalid={Boolean(validationErrors.accountTableSchema)} maxLength={128} value={form.accountTableSchema} onChange={event => props.onUpdate('accountTableSchema', event.target.value)} />
                            </FormItem>
                            <FormItem label="Tabla de cuentas" htmlFor="connector-account-table" required error={validationErrors.accountTable}>
                              <Input id="connector-account-table" className="bg-white" disabled={profileDisabled} required aria-invalid={Boolean(validationErrors.accountTable)} maxLength={128} value={form.accountTable} onChange={event => props.onUpdate('accountTable', event.target.value)} />
                            </FormItem>
                            <FormItem label="Columna del identificador" htmlFor="connector-account-id" required error={validationErrors.accountIdColumn} hint="Clave única que identifica cada fila de cuenta.">
                              <Input id="connector-account-id" className="bg-white" disabled={profileDisabled} required aria-invalid={Boolean(validationErrors.accountIdColumn)} maxLength={128} value={form.accountIdColumn} onChange={event => props.onUpdate('accountIdColumn', event.target.value)} />
                            </FormItem>
                            <FormItem label="Columna del nombre de usuario" htmlFor="connector-account-name" required error={validationErrors.accountNameColumn}>
                              <Input id="connector-account-name" className="bg-white" disabled={profileDisabled} required aria-invalid={Boolean(validationErrors.accountNameColumn)} maxLength={128} value={form.accountNameColumn} onChange={event => props.onUpdate('accountNameColumn', event.target.value)} />
                            </FormItem>
                          </FormGrid>
                        </div>
                      )}

                      {['SqlServer', 'GenericOdbc', 'PowerShell', 'CommandLine'].includes(form.type) && form.accountSource === 'Custom' && (
                        <div className="flex flex-col gap-3 rounded-lg border border-soft bg-gray-50/70 p-3.5">
                          <p className="text-xs leading-relaxed text-secondary-color">
                            La consulta por nombre usa <code className="rounded border border-soft bg-white px-1 py-0.5 font-mono text-[11px] text-primary-color">@UserName</code>; por identificador usa <code className="rounded border border-soft bg-white px-1 py-0.5 font-mono text-[11px] text-primary-color">@ExternalAccountId</code>. Ambas devuelven <code className="rounded border border-soft bg-white px-1 py-0.5 font-mono text-[11px] text-primary-color">ExternalAccountId</code> y <code className="rounded border border-soft bg-white px-1 py-0.5 font-mono text-[11px] text-primary-color">ResolvedAccountName</code>.
                          </p>
                          <ConnectorCommandEditor type={form.type} label="Buscar cuenta por nombre" required error={validationErrors.lookupByNameCommandTemplate} disabled={profileDisabled} value={form.lookupByNameCommandTemplate} onChange={value => props.onUpdate('lookupByNameCommandTemplate', value)} sqlExample={['SqlServer', 'GenericOdbc'].includes(form.type) ? accountLookupExample(form, false) : undefined} />
                          <ConnectorCommandEditor type={form.type} label="Comprobar cuenta por identificador" required error={validationErrors.lookupByExternalIdCommandTemplate} disabled={profileDisabled} value={form.lookupByExternalIdCommandTemplate} onChange={value => props.onUpdate('lookupByExternalIdCommandTemplate', value)} sqlExample={['SqlServer', 'GenericOdbc'].includes(form.type) ? accountLookupExample(form, true) : undefined} />
                        </div>
                      )}

                      {showApplicationCode && (
                        <div className="border-t border-soft pt-3">
                          <FormItem
                            label="Código de aplicación alternativo"
                            htmlFor="connector-application-code"
                            hint="Opcional. Sólo se usa si la operación no aporta una Aplicación catalogada."
                          >
                            <Input
                              id="connector-application-code"
                              disabled={profileDisabled}
                              maxLength={128}
                              className="bg-white"
                              value={form.applicationCode}
                              onChange={(event) => props.onUpdate('applicationCode', event.target.value)}
                            />
                          </FormItem>
                        </div>
                      )}
                    </div>
                  </section>
                )}

                {/* 2. Comportamiento operativo */}
                <section className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white">
                  <div className="border-b border-soft  px-4 py-3">
                    <h4 className="text-sm font-semibold text-primary-color">Comportamiento operativo</h4>
                    <p className="mt-0.5 text-xs text-secondary-color">
                      Controlá si el Conector puede ejecutar escrituras y corregir desvíos automáticamente.
                    </p>
                  </div>
                  <div className="divide-y divide-slate-100 px-4">
                    <div className="flex w-full min-w-0 items-center justify-between gap-4 py-3">
                      <div className="min-w-0 pr-2">
                        <label htmlFor="connector-read-only" className="block cursor-pointer text-xs font-semibold text-primary-color">
                          Solo lectura
                        </label>
                        <p className="mt-0.5 text-xs text-secondary-color">
                          Restringe el Conector a consultas e inventario sin ejecutar cambios sobre el origen.
                        </p>
                      </div>
                      <div className="shrink-0">
                        <Switch
                          id="connector-read-only"
                          checked={form.readOnlyMode}
                          disabled={profileDisabled}
                          onCheckedChange={checked => props.onUpdate('readOnlyMode', checked)}
                          aria-label="Solo lectura"
                        />
                      </div>
                    </div>
                    <div className={cn('flex w-full min-w-0 items-center justify-between gap-4 py-3', form.readOnlyMode && 'opacity-60')}>
                      <div className="min-w-0 pr-2">
                        <label htmlFor="connector-supports-remediation" className="block cursor-pointer text-xs font-semibold text-primary-color">
                          Soporta remediación
                        </label>
                        <p className="mt-0.5 text-xs text-secondary-color">
                          Habilita acciones automáticas de corrección de desvíos cuando el Conector permite escritura.
                        </p>
                      </div>
                      <div className="shrink-0">
                        <Switch
                          id="connector-supports-remediation"
                          checked={!form.readOnlyMode && form.supportsRemediation}
                          disabled={profileDisabled || form.readOnlyMode}
                          onCheckedChange={checked => props.onUpdate('supportsRemediation', checked)}
                          aria-label="Soporta remediación"
                        />
                      </div>
                    </div>
                  </div>
                </section>
              </div>
            </fieldset>
          </FormLayout>
        </Tab>
        <Tab name="account-policy" label="Nombres de cuentas">
          <FormLayout>
            <ConnectorAccountPolicySection form={form} disabled={profileDisabled} onChange={props.onUpdate}
              error={validationErrors.accountNamePolicyMode}
              previewConnectorId={viewing && !loading ? props.selectedConnector?.id : undefined} />
          </FormLayout>
        </Tab>
        <Tab name="operations" label="Mecanismos de acceso">
          {form.type === 'ActiveDirectoryLdap' &&
            <ConnectorNativeOperationsEditor form={form} disabled={viewing || loading || !operationsEditable} onChange={props.onUpdate} />}
          {form.type !== 'ActiveDirectoryLdap' && <ConnectorMechanismsEditor type={form.type} accountSource={form.accountSource} accountTable={form} value={form.mechanisms} disabled={profileDisabled}
            error={validationErrors.mechanisms}
            onOpenApplicationCode={showApplicationCode ? () => setSection('configuration') : undefined} onChange={value => props.onUpdate('mechanisms', value)} />}
        </Tab>
        <Tab name="history" label="Historial" hidden={!form.id || !canReadRuns}>
          <ConnectorRunsTable runs={props.runs} onOpenOutput={props.onOpenRunDetail}
            sort={props.runHistory?.sort} onSort={props.runHistory?.changeSort}
            search={props.runHistory?.search} onSearchChange={props.runHistory?.changeSearch}
            status={props.runHistory?.status} onStatusChange={props.runHistory?.changeStatus}
            loading={props.runHistory?.query.isPending || props.runHistory?.query.isPlaceholderData}
            pagination={props.runHistory && {
              page: props.runHistory.page, pageSize: props.runHistory.pageSize,
              total: props.runHistory.total, loading: props.runHistory.query.isFetching, onPageChange: props.runHistory.changePage
            }} />
        </Tab>
        <Tab name="applications" label="Aplicaciones" hidden={!form.id || !canReadApplications}>
          {form.id && <TechnicalRelationsTab parentId={form.id} kind="connector-applications" />}
        </Tab>
        <Tab name="roles" label="Roles técnicos" hidden={!form.id}>
          {form.id && <TechnicalRelationsTab parentId={form.id} kind="connector-roles" />}
        </Tab>
        <Tab name="permissions" label="Permisos técnicos" hidden={!form.id}>
          {form.id && <TechnicalRelationsTab parentId={form.id} kind="connector-permissions" />}
        </Tab>
        <Tab name="accounts" label="Cuentas vinculadas" hidden={!form.id || !canReadAccounts}>
          {form.id && <TechnicalRelationsTab parentId={form.id} kind="connector-accounts" />}
        </Tab>
      </Tabs >
      <div className="connectorModalFooter border-t border-soft">
        <div className="ml-auto flex flex-wrap items-center justify-end gap-2">
          {form.id && props.onTest && <Button type="button" size="sm" variant="ghost" onClick={props.onTest}
            disabled={loading || props.testingConnection || deletionPending} aria-busy={props.testingConnection}>
            {props.testingConnection && <LoaderCircle className="animate-spin" aria-hidden="true" />}
            <span>Probar conexión</span>
          </Button>}
          <Button type="button" size="sm" variant="ghost" onClick={viewing ? props.onClose : props.onCancel} disabled={loading}>{viewing ? 'Cerrar' : 'Cancelar'}</Button>
          {!viewing && <PrimaryButton type="submit" size="sm" label={form.id ? 'Guardar' : 'Crear'}
            disabled={loading || deletionPending || !(profileEditable || form.id && operationsEditable)} loading={loading} />}
        </div>
      </div>
    </form >
  );
}
