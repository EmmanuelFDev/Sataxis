import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { FormItem } from '@/shared/ui/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { ConnectorSelect } from '@/features/connectors/components/ConnectorSelect';
import { Switch } from '@/shared/ui/Switch';
import { useEffect, useMemo, useRef, useState } from 'react';
import { uniqueConnectorIds } from '../../domain/accountConnectorChanges';
import type { AccountEditMode, AccountEditSubmission, PersonAccountDraft, PersonAccountDraftField } from '../../domain/accountEditorTypes';
import { useAccountConnectorDraft } from '../../hooks/useAccountConnectorDraft';
import { useAccountConnectorEditor } from '../../hooks/useAccountConnectorEditor';
import { AccountDerivedAccessAccordion } from './AccountDerivedAccessAccordion';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { combineOperationReasonPolicies, confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';

export function EditAccountModal({ open, onClose, disabled, busy, draft, onDraftChange, mode }: {
  open: boolean;
  onClose: () => void;
  disabled: boolean;
  busy: boolean;
  draft: PersonAccountDraft;
  onDraftChange: <Field extends PersonAccountDraftField>(field: Field, value: PersonAccountDraft[Field]) => void;
  mode: AccountEditMode;
}) {
  const canEditAttributes = useResourcePermission('Account.UpdateAttributes');
  const allowsConnectorUpdate = useResourcePermission('Account.UpdateConnectors');
  const allowsRecipientChanges = useResourcePermission('Account.ManageRecipients');
  const canEditConnectors = allowsConnectorUpdate && allowsRecipientChanges;
  const canSelectMain = useResourcePermission('Account.UpdateMainAccount');
  const [reason, setReason] = useState('');
  const [connectorError, setConnectorError] = useState<string | null>(null);
  const [confirming, setConfirming] = useState(false);
  const confirmationInProgress = useRef(false);
  const locked = busy || confirming;
  const identityLocked = disabled || locked || !canEditAttributes || mode.deletionPending || mode.account.canCorrectIdentity !== true;
  const identityHint = mode.account.canCorrectIdentity === true
    ? 'Puede corregir los datos de una Cuenta nunca resuelta. Después debe verificar la identidad externa y reintentar los accesos pendientes.'
    : 'La Cuenta conserva identidad externa, evidencia física o trabajos sin resolver. El nombre y el dominio están protegidos.';
  const originalConnectorIds = useMemo(
    () => uniqueConnectorIds(mode.accountItems.map((item) => String(item.connectorId))),
    [mode.accountItems],
  );
  const editor = useAccountConnectorEditor(open, mode);
  const connectorDraft = useAccountConnectorDraft({
    open,
    accountId: String(mode.account.id),
    originalConnectorIds,
    connectorNames: editor.connectorNames,
  });
  const initialDraft = useMemo<PersonAccountDraft>(() => ({
    username: mode.account.username ?? '',
    source: String(mode.account.technicalPlatformId ?? ''),
    domain: mode.account.domain ?? '',
    isPrivileged: Boolean(mode.account.isPrivileged),
    notes: mode.account.notes ?? '',
  }), [mode.account]);
  const derivedGroups = editor.getDerivedGroups(connectorDraft.selectedConnectorIds);
  const hasBaseChanges = (Object.keys(initialDraft) as PersonAccountDraftField[])
    .some((field) => draft[field] !== initialDraft[field]);
  const mainSource = mode.mainAccount;
  const mainAccountChanged = Boolean(draft.isMainAccount) !== Boolean(mode.account.isMainAccount);
  const mainAccountBlocked = disabled || locked || !canSelectMain || mode.deletionPending || mode.mainAccountStale || !mode.account.rowVersion
    || mode.account.accountType !== 'Named' || !mainSource
    || !['Available', 'MissingMainAccount', 'MainAccountIdentityConflict'].includes(mainSource.status)
    || mainSource.pendingTaskIds.length > 0
    || Boolean(mode.account.isMainAccount) !== (mainSource.accountId === String(mode.account.id));
  const hasChanges = hasBaseChanges || connectorDraft.changes.length > 0 || mainAccountChanged;
  const attributesPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'UpdateAttributes' });
  const connectorsPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'UpdateConnectors' });
  const mainPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'UpdateMainAccount' });
  const reasonPolicy = combineOperationReasonPolicies([
    ...(hasBaseChanges ? [attributesPolicy] : []),
    ...(connectorDraft.changes.length > 0 ? [connectorsPolicy] : []),
    ...(mainAccountChanged ? [mainPolicy] : []),
  ]);
  const guard = useUnsavedChangesGuard(open && (hasChanges || Boolean(reason)), open && locked, { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };
  const submitDisabled = disabled || locked || mode.deletionPending
    || (hasBaseChanges && !canEditAttributes)
    || (connectorDraft.changes.length > 0 && !canEditConnectors)
    || !draft.username.trim()
    || (originalConnectorIds.length > 0 && connectorDraft.selectedConnectorIds.length === 0)
    || (mainAccountChanged && mainAccountBlocked)
    || (hasChanges && !reasonPolicy);

  useEffect(() => {
    setReason('');
    setConnectorError(null);
  }, [open, mode.account.id]);

  const submitChanges = async () => {
    if (submitDisabled || confirmationInProgress.current) return;
    if (!hasChanges) {
      onClose();
      return;
    }

    if (!reasonPolicy) return;
    const submission = (operationReason: string): AccountEditSubmission => ({
      draft,
      connectorChanges: connectorDraft.changes.map((change) => ({
        ...change,
        reason: operationReason,
      })),
      baseChange: hasBaseChanges ? { reason: operationReason } : undefined,
      ...(mainAccountChanged && mainSource ? { mainAccountChange: {
        isMainAccount: Boolean(draft.isMainAccount), currentMainAccountId: mainSource.accountId,
        currentMainAccountRevision: mainSource.identityRevision, operationReason,
      } } : {}),
    });
    confirmationInProgress.current = true;
    setConfirming(true);
    setConnectorError(null);
    try {
      const message = '¿Guardar los cambios de la Cuenta?';
      const preview = reasonPolicy.requiredByApproval && mode.onPreviewApprovals
        ? approvalPreviewConfirmation(await mode.onPreviewApprovals(submission('')), message) : undefined;
      const confirmedReason = await confirmOperationReason('edit', reasonPolicy, reason, setReason,
        { title: 'Guardar Cuenta', message: preview?.message ?? message, confirmLabel: 'Guardar' });
      if (confirmedReason !== null) await mode.onConfirm(submission(confirmedReason.trim()));
    } catch (error) {
      setConnectorError(error instanceof Error ? error.message : 'No se pudo consultar la aprobación del cambio de Cuenta.');
    } finally {
      confirmationInProgress.current = false;
      setConfirming(false);
    }
  };

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Editar Cuenta"
      subtitle="Modificá los datos, conectores y la selección principal de esta Cuenta."
      maxWidth="w-[580px] max-w-3xl"
      isSubmitting={locked}
      disabled={disabled}
      bodyClassName="max-h-[70vh] overflow-y-auto sataxis-custom-scrollbar"
      footer={(
        <>
          <Button type="button" variant="ghost" size="sm" disabled={locked} onClick={close}>Cancelar</Button>
          <Button
            type="button"
            variant="default"
            size="sm"
            disabled={submitDisabled}
            onClick={() => void submitChanges()}
          >
            Guardar
          </Button>
        </>
      )}
    >
      <div className="flex flex-col gap-4">
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <FormItem required label="Nombre de cuenta" htmlFor="edit-account-username" hint={identityHint}>
            <Input
              id="edit-account-username"
              disabled={identityLocked}
              value={draft.username}
              onChange={(e) => onDraftChange('username', e.target.value)}
              className="h-9 text-xs"
            />
          </FormItem>
          <FormItem label="Dominio / ámbito" htmlFor="edit-account-domain" hint={identityHint}>
            <Input
              id="edit-account-domain"
              disabled={identityLocked}
              value={draft.domain}
              onChange={(e) => onDraftChange('domain', e.target.value)}
              className="h-9 text-xs"
            />
          </FormItem>
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <FormItem required label="Plataforma Técnica" hint="La Plataforma no se puede modificar desde la edición.">
            <Input disabled value={mode.account.technicalPlatform || mode.platformId || '—'} className="h-9 text-xs bg-muted/60" />
          </FormItem>
          <FormItem required label="Conector requerido">
            <ConnectorSelect
              multiple
              platformId={mode.platformId}
              value={connectorDraft.selectedConnectorIds}
              onMultipleChange={(values) => {
                setConnectorError(null);
                connectorDraft.requestSelectionChange(values);
              }}
              availableConnectors={editor.availableConnectors}
              disabled={disabled || locked || !canEditConnectors || mode.deletionPending}
              error={connectorError}
              placeholder="Seleccionar conectores requeridos"
              searchPlaceholder="Buscar conector..."
              maxVisibleTags={2}
              onOpenChange={(isOpen) => {
                if (isOpen) {
                  setConnectorError(null);
                }
              }}
            />
            {originalConnectorIds.length > 0 && connectorDraft.selectedConnectorIds.length === 0 && (
              <p role="alert" className="mt-1 text-[11px] text-destructive">La Cuenta debe conservar al menos un Conector vinculado.</p>
            )}
            {connectorError && (
              <p role="alert" className="mt-1 text-[11px] text-destructive">
                {connectorError}
              </p>
            )}
          </FormItem>
        </div>

        <AccountDerivedAccessAccordion groups={derivedGroups} title="Aplicaciones y accesos derivados" />

        <div className="flex flex-col gap-2">
          <Switch
            checked={Boolean(draft.isMainAccount)}
            onCheckedChange={(checked) => onDraftChange('isMainAccount', checked)}
            disabled={Boolean(mainAccountBlocked)}
            label="Cuenta principal"
            description="MainAccountName utiliza su nombre exacto. Desmarcarla deja a la Identidad sin principal."
          />
          <p className="text-xs text-secondary-color">
            {mode.mainAccountStale ? 'Principal al abrir el formulario' : 'Principal vigente'}: {mainSource?.username ?? (mainSource?.status === 'MissingMainAccount' ? 'Sin Cuenta principal' : 'Sin información disponible')}.
          </p>
          {mode.mainAccountStale && <p role="alert" className="text-xs text-destructive">La selección principal o sus solicitudes cambiaron. Cierre y vuelva a abrir el formulario antes de cambiarla.</p>}
          {mainSource?.accountStatus === 'Inactive' && <p className="text-xs text-secondary-color">La Cuenta principal está inactiva; conserva su selección.</p>}
          {mainAccountChanged && <p role="status" className="text-xs text-secondary-color">
            {draft.isMainAccount
              ? mainSource?.accountId ? `Al aplicarse el cambio, esta Cuenta reemplazará a ${mainSource.username} como principal.`
                : 'Al aplicarse el cambio, esta Cuenta será la principal.'
              : 'Al aplicarse el cambio, la Identidad quedará sin Cuenta principal.'}
          </p>}
          {mainSource?.error && <p role="status" className="text-xs text-secondary-color">{mainSource.error}</p>}
          {!mainSource && <p role="status" className="text-xs text-secondary-color">No se pudo consultar la selección principal. Cierre y vuelva a abrir el formulario para reintentar.</p>}
          {mainSource?.pendingChanges?.map(change => <div key={change.taskId} className="text-xs text-secondary-color">
            <p>{change.proposedIsMainAccount === true ? `Propuesta pendiente: ${change.proposedUsername}`
              : change.proposedIsMainAccount === false ? 'Propuesta pendiente: retirar la selección principal' : change.summary}</p>
            <p>Motivo: {change.reason || 'Sin motivo informado'}</p>
            <p>Solicitud: {change.taskId}</p>
          </div>)}
        </div>

        <FormItem label="Observaciones" htmlFor="edit-account-notes">
          <Textarea
            id="edit-account-notes"
            disabled={disabled || locked || !canEditAttributes}
            value={draft.notes}
            onChange={(event) => onDraftChange('notes', event.target.value)}
            className="text-xs resize-none min-h-[60px]"
          />
        </FormItem>


        <Switch
          checked={draft.isPrivileged}
          onCheckedChange={(checked) => onDraftChange('isPrivileged', checked)}
          disabled={disabled || locked || !canEditAttributes}
          label="Cuenta privilegiada"
          description="Cuenta con privilegios elevados o acceso sensible."
        />
      </div>
    </ActionModalLayout>
  );
}

export default EditAccountModal;
