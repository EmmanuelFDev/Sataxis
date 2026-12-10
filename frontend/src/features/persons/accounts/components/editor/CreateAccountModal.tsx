import { UiTooltip } from '@/components/tooltip/tooltip';
import { Button } from '@/components/ui/button';
import { AccountCreationIdentityFields, AccountCreationOptions } from './AccountCreationFields';
import { ConnectorSelect } from '@/features/connectors/components/ConnectorSelect';
import { TechnicalPlatformSelect } from '@/features/technical-platforms/components/TechnicalPlatformSelect';
import { FormItem } from '@/shared/ui/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { Switch } from '@/shared/ui/Switch';
import { Info } from 'lucide-react';
import type {
  AccountCreateMode,
  DerivedAccessGroup,
  PersonAccountDraft,
  PersonAccountDraftField,
} from '../../domain/accountEditorTypes';
import { AccountDerivedAccessAccordion } from './AccountDerivedAccessAccordion';
import { AccountReplicationSection } from './AccountReplicationSection';
import { AccountPreparationApplications } from './AccountPreparationApplications';
import { useEffect, useRef, useState } from 'react';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies, confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';
import { notifyError } from '@/shared/hooks/useToastNotification';

export function CreateAccountModal({
  open,
  onClose,
  disabled,
  busy,
  draft,
  onDraftChange,
  mode,
}: {
  open: boolean;
  onClose: () => void;
  disabled: boolean;
  busy: boolean;
  draft: PersonAccountDraft;
  onDraftChange: <Field extends PersonAccountDraftField>(field: Field, value: PersonAccountDraft[Field]) => void;
  mode: AccountCreateMode;
}) {
  const [initialMainAccount, setInitialMainAccount] = useState(Boolean(draft.isMainAccount));
  const preparation = mode.preparation;
  const selectedApplications = preparation?.applicationIds ?? null;
  const prepareOnly = selectedApplications !== null;
  const [initialPrepareOnly, setInitialPrepareOnly] = useState(prepareOnly);
  const [confirming, setConfirming] = useState(false);
  const confirmationInProgress = useRef(false);
  useEffect(() => {
    if (open) {
      setInitialMainAccount(Boolean(draft.isMainAccount));
      setInitialPrepareOnly(prepareOnly);
    }
  }, [open]);
  const dirty = Boolean(draft.username || draft.domain || draft.source || draft.isPrivileged || draft.notes
    || Boolean(draft.isMainAccount) !== initialMainAccount || mode.reason || mode.firstConnectorId
    || mode.replicate || Object.keys(mode.decisions).length || prepareOnly !== initialPrepareOnly
    || selectedApplications?.length);
  const guard = useUnsavedChangesGuard(open && dirty, open && (busy || confirming), { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };
  const createPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'Create' });
  const connectorsPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'UpdateConnectors' });
  const needsCreate = mode.includedRows.some(row => (mode.decisions[row.connectorId]?.action ?? 'Create') === 'Create');
  const needsReuse = mode.includedRows.some(row => mode.decisions[row.connectorId]?.action === 'UseExisting');
  const reasonPolicy = combineOperationReasonPolicies([
    ...(needsCreate ? [createPolicy] : []), ...(needsReuse ? [connectorsPolicy] : []),
  ]);
  const submit = async () => {
    if (!reasonPolicy || confirmationInProgress.current) return;
    confirmationInProgress.current = true;
    setConfirming(true);
    try {
      const message = prepareOnly ? '¿Crear la Cuenta y preparar sus Aplicaciones?' : '¿Crear las Cuentas y asignar sus Conectores?';
      const preview = reasonPolicy.requiredByApproval && mode.onPreviewApprovals
        ? approvalPreviewConfirmation(await mode.onPreviewApprovals(), message) : undefined;
      const reason = await confirmOperationReason('create', reasonPolicy, mode.reason, mode.onReasonChange,
        { title: 'Crear Cuentas', message: preview?.message ?? message, confirmLabel: 'Crear' });
      if (reason !== null) await mode.onConfirm(reason);
    } catch (error) {
      notifyError(error instanceof Error ? error.message : 'No se pudo consultar la aprobación del alta de Cuentas.');
    } finally {
      confirmationInProgress.current = false;
      setConfirming(false);
    }
  };
  const firstConnectorIsAvailable = mode.firstConnectorOptions.some(
    (row) => row.connectorId === mode.firstConnectorId,
  );
  const hasIncompleteReuse = mode.includedRows.some((row) => (
    mode.decisions[row.connectorId]?.action === 'UseExisting'
    && !mode.decisions[row.connectorId]?.accountId
  ));
  const submitDisabled = disabled
    || busy
    || confirming
    || !draft.username.trim()
    || !reasonPolicy
    || !draft.source
    || !mode.firstConnectorId
    || !firstConnectorIsAvailable
    || (prepareOnly && selectedApplications.length === 0)
    || hasIncompleteReuse;
  const allRequiredConnectorsCovered = mode.expectedConnectorCount > 0 && mode.connectorRows.length === 0;
  const additionalConnectorCount = mode.connectorRows.filter(
    (row) => row.connectorId !== mode.firstConnectorId,
  ).length;
  const locked = busy || confirming;
  const replicationDisabled = disabled || locked || additionalConnectorCount === 0;
  const replicationTooltip = busy
    ? 'Hay una operación en curso...'
    : additionalConnectorCount === 0
      ? 'No hay otros Conectores requeridos pendientes donde replicar esta Cuenta.'
      : disabled
        ? 'La edición no está disponible en este momento.'
        : undefined;
  const firstRow = mode.orderedRows[0];
  const derivedGroups: DerivedAccessGroup[] = firstRow ? [{
    connectorId: firstRow.connectorId,
    connectorName: firstRow.connectorName,
    targets: firstRow.targets.map((target) => ({
      id: String(target.businessApplicationId),
      applicationName: target.applicationName,
      accessNames: (target.access ?? []).map((access) => access.name).filter(Boolean),
    })),
  }] : [];

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Crear Cuenta"
      subtitle={prepareOnly
        ? "Seleccioná las Aplicaciones donde quedará preparada la Cuenta. La preparación no concede permisos."
        : "Las Aplicaciones se derivan del acceso esperado. Se define qué Cuenta atiende cada Conector."}
      maxWidth="w-[580px] min-w-[580px] max-w-3xl"
      isSubmitting={locked}
      disabled={disabled}
      bodyClassName="max-h-[70vh] overflow-y-auto sataxis-custom-scrollbar"
      footer={(
        <>
          <Button type="button" variant="ghost" size="sm" disabled={locked} onClick={close}>
            Cancelar
          </Button>
          <Button type="button" variant="default" size="sm" disabled={submitDisabled} onClick={() => void submit()}>
            {busy ? 'Procesando…' : 'Crear'}
          </Button>
        </>
      )}
    >
      <div className="flex flex-col gap-4">
        <AccountCreationIdentityFields draft={draft} onDraftChange={onDraftChange} disabled={disabled || locked} />

        {preparation?.canUseExpected && (
          <Switch
            checked={prepareOnly}
            onCheckedChange={(checked) => preparation.onChange(checked ? [] : null)}
            disabled={disabled || locked}
            label="Preparar la Cuenta para Aplicaciones seleccionadas"
            description="Permite elegir Aplicaciones aunque la Identidad todavía no tenga acceso esperado."
          />
        )}

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <FormItem label="Plataforma Técnica" required>
            <TechnicalPlatformSelect
              value={draft.source}
              availablePlatforms={mode.platforms}
              onChange={(platformId) => {
                onDraftChange('source', platformId);
                mode.onFirstConnectorChange('');
                mode.onReplicateChange(false);
                if (prepareOnly) preparation?.onChange([]);
              }}
              disabled={disabled || locked || mode.platforms.length === 0}
              placeholder={mode.platforms.length > 0
                ? 'Filtrar por Plataforma'
                : allRequiredConnectorsCovered
                  ? 'Todos los conectores ya están asignados'
                  : 'Sin plataformas requeridas'}
            />
          </FormItem>
          <FormItem label={prepareOnly ? "Conector" : "Conector requerido"} required>
            <ConnectorSelect
              platformId={draft.source}
              value={mode.firstConnectorId}
              availableConnectors={mode.firstConnectorOptions.map((row) => ({
                connectorId: row.connectorId,
                connectorName: row.connectorName,
                connectorCode: row.connectorCode,
                platformId: row.platformId,
              }))}
              onChange={(connectorId) => {
                mode.onFirstConnectorChange(connectorId);
                if (prepareOnly) preparation?.onChange([]);
                if (connectorId) mode.onDecisionChange(connectorId, { action: 'Create', accountId: '' });
              }}
              disabled={disabled || locked || !draft.source}
              placeholder={prepareOnly ? 'Seleccionar Conector' : mode.platforms.length > 0
                ? 'Seleccionar conector requerido'
                : allRequiredConnectorsCovered
                  ? 'Todos los conectores ya están asignados'
                  : 'Sin conectores requeridos'}
            />
          </FormItem>
        </div>

        {preparation && prepareOnly && firstRow && (
          <AccountPreparationApplications
            targets={firstRow.targets}
            selected={selectedApplications}
            disabled={disabled || locked}
            onChange={preparation.onChange}
          />
        )}

        {!prepareOnly && <UiTooltip
          text={mode.platforms.length > 0
            ? 'Los conectores requeridos se calculan desde los puestos, Roles Laborales, asignaciones Agile y accesos directos de la Identidad. Otros conectores activos no se muestran.'
            : allRequiredConnectorsCovered
              ? 'El acceso esperado de la Identidad ya está cubierto por sus Cuentas y conectores actuales.'
              : 'El acceso esperado se deriva de puestos, Roles Laborales, asignaciones Agile y accesos directos.'}
          side="bottom"
          align="start"
        >
          <div className="inline-flex items-center gap-1.5 text-xs text-secondary-color">
            <Info className="size-3.5 shrink-0" aria-hidden="true" />
            <span>
              {draft.source
                ? `${mode.firstConnectorOptions.length} ${mode.firstConnectorOptions.length === 1 ? 'conector requerido encontrado' : 'conectores requeridos encontrados'}.`
                : allRequiredConnectorsCovered
                  ? 'Todos los conectores requeridos ya tienen una Cuenta asignada. No quedan cuentas por crear.'
                  : mode.platforms.length > 0
                    ? 'Seleccioná una plataforma para ver sus conectores requeridos.'
                    : 'No hay conectores para asignar. Primero asigná un puesto, Rol Laboral, Rol Agile o acceso directo que requiera una cuenta.'}
            </span>
          </div>
        </UiTooltip>}

        {!prepareOnly && <AccountDerivedAccessAccordion groups={derivedGroups} title="Aplicaciones y acceso derivados" />}

        {!prepareOnly && mode.connectorRows.length > 1 && (
          <>
            <UiTooltip
              text={replicationTooltip}
              disabled={!replicationDisabled || !replicationTooltip}
              side="top"
              align="start"
              triggerClassName="w-full inline-block"
            >
              <Switch
                checked={mode.replicate}
                onCheckedChange={(checked) => {
                  if (checked && !mode.firstConnectorId) {
                    const row = mode.firstConnectorOptions[0] ?? mode.connectorRows[0];
                    if (row) {
                      if (draft.source !== row.platformId) onDraftChange('source', row.platformId);
                      mode.onFirstConnectorChange(row.connectorId);
                      mode.onDecisionChange(row.connectorId, { action: 'Create', accountId: '' });
                    }
                  }
                  mode.onReplicateChange(checked);
                }}
                disabled={replicationDisabled}
                label="Replicar en el resto de conectores requeridos"
                description="Permite crear o reutilizar una Cuenta para cada conector pendiente."
              />
            </UiTooltip>
            {mode.replicate && (
              <AccountReplicationSection mode={mode} disabled={disabled} busy={locked} username={draft.username} />
            )}
          </>
        )}

        <AccountCreationOptions draft={draft} onDraftChange={onDraftChange} disabled={disabled || locked} multiple={mode.replicate} />
      </div>
    </ActionModalLayout>
  );
}
