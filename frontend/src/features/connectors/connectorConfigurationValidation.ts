import type { ConnectorForm } from './connectorTypes';
import { recipientRetentionModeSchema } from '@/features/accounts/domain/recipientRetentionPolicy';
import type { AccountPolicyView } from '../account-discovery/accountPolicyTypes';
import { canGenerateSqlInventory, customizeMechanismOperations, mechanismKinds, mechanismNameError, mechanismOperationLabels, requiresMechanismCommand } from './connectorMechanisms';

export type ConnectorFormValidationErrors = Partial<Record<keyof ConnectorForm, string>>;

export const MISSING_GLOBAL_ACCOUNT_POLICY_MESSAGE =
  'La política global no está definida. Configúrala, utiliza una política personalizada o selecciona «No inferir nombres».';

export const CONNECTOR_ERROR_FIELDS_BY_TAB = {
  general: ['name', 'code', 'technicalConnectionId'],
  configuration: ['lookupByNameCommandTemplate', 'lookupByExternalIdCommandTemplate',
    'recipientRetentionMode', 'accountTableSchema', 'accountTable', 'accountIdColumn', 'accountNameColumn',
    'accessQuery', 'scopedAccessQuery'],
  'account-policy': ['accountNamePolicyMode'],
  operations: ['mechanisms'],
} as const;

export function validateGlobalAccountPolicyAvailability(
  mode: ConnectorForm['accountNamePolicyMode'],
  policy: AccountPolicyView,
): string | null {
  return mode === 'Global' && !policy.policy ? MISSING_GLOBAL_ACCOUNT_POLICY_MESSAGE : null;
}

function setFirstError(errors: ConnectorFormValidationErrors, field: keyof ConnectorForm, message: string) {
  if (!errors[field]) errors[field] = message;
}

export function validateConnectorConfigurationFields(form: ConnectorForm): ConnectorFormValidationErrors {
  const errors: ConnectorFormValidationErrors = {};
  if (!recipientRetentionModeSchema.safeParse(form.recipientRetentionMode).success)
    errors.recipientRetentionMode = 'Seleccione una regla válida para los vínculos de Cuentas receptoras.';
  if (['SqlServer', 'GenericOdbc'].includes(form.type)
    && new Set(form.mechanisms.map(mechanism => mechanism.kind)).size !== form.mechanisms.length)
    setFirstError(errors, 'mechanisms', 'Este Conector admite una sola configuración por tipo de mecanismo.');
  for (const mechanism of form.mechanisms) {
    const error = mechanismNameError(mechanism, form.mechanisms);
    if (error) setFirstError(errors, 'mechanisms', `${error} Revisá «${mechanism.name.trim() || 'Sin nombre'}».`);
    if (mechanism.minimumAccessReference?.trim() && (form.type !== 'SqlServer' || mechanism.kind !== 'SqlEntitlementTable' || mechanism.statusColumn.trim()))
      setFirstError(errors, 'mechanisms', 'El perfil mínimo sólo se admite en una tabla SQL de perfil único sin columna de estado.');
    if (mechanism.statusColumn.trim() && (!mechanism.activeValue.trim() || !mechanism.revokedValue.trim()
      || mechanism.activeValue === mechanism.revokedValue))
      setFirstError(errors, 'mechanisms', `Completá valores de estado activo y revocado distintos para «${mechanism.name}».`);
    if ((mechanism.kind === 'SqlCustomCommand' || mechanism.kind === 'PlatformPermission' && ['PowerShell', 'CommandLine'].includes(form.type)) && mechanism.enabled && !mechanism.operations.length)
      setFirstError(errors, 'mechanisms', `Completá las operaciones de Permisos o Roles de «${mechanism.name}».`);
    for (const operation of mechanism.operations) {
      if (operation.executionMode !== 'Automatic') continue;
      if (operation.maxRetries > 0 && operation.idempotencyMode !== 'Executor')
        setFirstError(errors, 'mechanisms', `Los reintentos requieren idempotencia en «${mechanism.name}».`);
      if ((requiresMechanismCommand(mechanism.kind, operation.operationType) || operation.commandTemplate != null) && !operation.commandTemplate?.trim())
        setFirstError(errors, 'mechanisms', `Completá el comando de ${mechanismOperationLabels[operation.operationType]} en «${mechanism.name}», o elegí No disponible.`);
      if (['Grant', 'Revoke', 'Rollback'].includes(operation.operationType) && operation.commandTemplate?.trim()) {
        const resolved = customizeMechanismOperations(mechanism);
        if (resolved.some(row => ['Query', 'Verify'].includes(row.operationType) && (row.executionMode !== 'Automatic'
          || requiresMechanismCommand(mechanism.kind, row.operationType) && !row.commandTemplate?.trim())))
          setFirstError(errors, 'mechanisms', `Los comandos que modifican accesos requieren Consultar estado previo y Verificar resultado disponibles en «${mechanism.name}».`);
      }
    }
  }
  if (form.type !== 'SqlServer' && form.type !== 'GenericOdbc') return errors;
  if (form.accountSource === 'Custom' && !form.lookupByNameCommandTemplate.trim())
    setFirstError(errors, 'lookupByNameCommandTemplate', 'Completá la consulta de identificación por nombre.');
  if (form.accountSource === 'Custom' && !form.lookupByExternalIdCommandTemplate.trim())
    setFirstError(errors, 'lookupByExternalIdCommandTemplate', 'Completá la consulta de identificación por identificador externo.');
  if (form.accountSource === 'Custom' && !form.mechanisms.some(mechanism => mechanism.enabled))
    setFirstError(errors, 'mechanisms', 'Agregá un mecanismo de acceso habilitado con sus consultas de inventario.');
  if (form.accountSource === 'SqlTable') {
    if (!form.accountTableSchema.trim()) setFirstError(errors, 'accountTableSchema', 'Indicá el esquema de la tabla de cuentas.');
    if (!form.accountTable.trim()) setFirstError(errors, 'accountTable', 'Indicá la tabla de cuentas.');
    if (!form.accountIdColumn.trim()) setFirstError(errors, 'accountIdColumn', 'Indicá la columna del identificador.');
    if (!form.accountNameColumn.trim()) setFirstError(errors, 'accountNameColumn', 'Indicá la columna del nombre de usuario.');
  }
  const kinds = mechanismKinds(form.type, form.accountSource);
  for (const mechanism of form.mechanisms) {
    if (!kinds.includes(mechanism.kind))
      setFirstError(errors, 'mechanisms', `La configuración «${mechanism.name}» requiere usuarios de la base de datos. Revisá el origen de cuentas o retirala.`);
    const generated = canGenerateSqlInventory(form.accountSource, mechanism.kind);
    if (mechanism.enabled && (mechanism.inventoryMode === 'Custom' || !generated)) {
      if (!mechanism.accessQuery.trim())
        setFirstError(errors, 'mechanisms', `Completá la consulta de inventario de accesos de «${mechanism.name}».`);
      if (!mechanism.scopedAccessQuery.trim() || !mechanism.scopedAccessQuery.includes('{{SATAxisExternalAccountIdParameters}}'))
        setFirstError(errors, 'mechanisms', `Completá la consulta acotada por ID externo de «${mechanism.name}» con {{SATAxisExternalAccountIdParameters}}.`);
    }
    for (const operation of customizeMechanismOperations(mechanism)) {
      if (operation.executionMode === 'Automatic' && requiresMechanismCommand(mechanism.kind, operation.operationType) && !operation.commandTemplate?.trim())
        setFirstError(errors, 'mechanisms', `Completá el comando de ${mechanismOperationLabels[operation.operationType]} en «${mechanism.name}», o elegí No disponible.`);
    }
  }
  if (form.accountSource === 'SqlTable'
    && !form.mechanisms.some(mechanism => mechanism.enabled && mechanism.kind === 'SqlEntitlementTable'))
    setFirstError(errors, 'mechanisms', 'El origen de cuentas en tabla requiere una configuración habilitada de Tabla de accesos.');
  return errors;
}

export function validateConnectorConfiguration(form: ConnectorForm): string | null {
  const fields = validateConnectorConfigurationFields(form);
  const formOnlyFields = new Set<keyof ConnectorForm>([
    'accountTableSchema', 'accountTable', 'accountIdColumn', 'accountNameColumn',
  ]);
  return Object.entries(fields).find(([field]) => !formOnlyFields.has(field as keyof ConnectorForm))?.[1] ?? null;
}

export function validateConnectorForm(form: ConnectorForm): ConnectorFormValidationErrors {
  const errors: ConnectorFormValidationErrors = {};
  if (!form.name.trim()) errors.name = 'Indicá el nombre visible del Conector.';
  else if (form.name.trim().length > 180) errors.name = 'El nombre admite hasta 180 caracteres.';
  if (!form.code.trim()) errors.code = 'Indicá el código del Conector.';
  if (!form.technicalConnectionId) errors.technicalConnectionId = 'Seleccioná una Conexión Técnica.';
  return { ...errors, ...validateConnectorConfigurationFields(form) };
}
