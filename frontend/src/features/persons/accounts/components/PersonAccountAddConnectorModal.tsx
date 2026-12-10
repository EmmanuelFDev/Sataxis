import { useEffect, useMemo, useRef, useState } from 'react';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { FormItem } from '@/shared/ui/FormLayout';
import { TechnicalPlatformSelect } from '@/features/technical-platforms/components/TechnicalPlatformSelect';
import { ConnectorSelect } from '@/features/connectors/components/ConnectorSelect';
import type { AccountConnectorRow, PersonAccountItem } from '../domain/personAccountRecipientTypes';
import { Switch } from '@/shared/ui/Switch';
import { AccountPreparationApplications } from './editor/AccountPreparationApplications';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';

export interface PersonAccountAddConnectorModalProps {
  open: boolean;
  onClose: () => void;
  account: PersonAccountItem | null;
  platformName?: string;
  selectedConnectorId: string;
  onConnectorChange: (connectorId: string) => void;
  reason: string;
  onReasonChange: (reason: string) => void;
  availableConnectors?: {
    connectorId: string;
    connectorName: string;
    connectorCode: string;
    platformId?: string;
    targets?: AccountConnectorRow['targets'];
  }[];
  preparationConnectors?: AccountConnectorRow[];
  excludeConnectorIds?: Set<string>;
  disabled?: boolean;
  busy?: boolean;
  onConfirm: (reason: string, applicationIds?: string[]) => Promise<void> | void;
  onPreviewApprovals: (account: PersonAccountItem, connectorId: string, applicationIds?: string[]) => Promise<ApprovalPreview>;
}

export function PersonAccountAddConnectorModal({
  open,
  onClose,
  account,
  platformName,
  selectedConnectorId,
  onConnectorChange,
  reason,
  onReasonChange,
  availableConnectors = [],
  preparationConnectors = [],
  excludeConnectorIds,
  disabled = false,
  busy: saving = false,
  onConfirm,
  onPreviewApprovals,
}: PersonAccountAddConnectorModalProps) {
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [manualPreparation, setManualPreparation] = useState(false);
  const [selectedApplications, setSelectedApplications] = useState<string[]>([]);
  const prepareOnly = preparationConnectors.length > 0 && (manualPreparation || availableConnectors.length === 0);
  useEffect(() => {
    if (open) {
      setManualPreparation(false);
      setSelectedApplications([]);
    }
  }, [open]);
  useEffect(() => { setError(null); }, [open, selectedConnectorId]);
  const confirming = useRef(false);
  const busy = saving || checking;
  const guard = useUnsavedChangesGuard(open && Boolean(selectedConnectorId || reason || manualPreparation || selectedApplications.length), open && busy,
    { registerBeforeClose: false, blockStateChanges: true, preventExitWhileSaving: true });
  const close = () => { void guard.discardThen(onClose); };
  const policy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'UpdateConnectors' });
  const submit = async () => {
    if (confirming.current || !account || !selectedConnectorId || !policy.isReady || !policy.operationReasonMode
      || (prepareOnly && selectedApplications.length === 0)) return;
    confirming.current = true;
    setChecking(true);
    setError(null);
    try {
      const message = prepareOnly ? '¿Preparar la Cuenta para las Aplicaciones seleccionadas?' : '¿Agregar el Conector a esta Cuenta?';
      const applicationIds = prepareOnly ? selectedApplications : undefined;
      const preview = policy.requiredApprovalCount ? await onPreviewApprovals(account, selectedConnectorId, applicationIds) : null;
      const confirmedReason = await confirmOperationReason('edit', {
        mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true,
      }, reason, onReasonChange, {
        title: 'Agregar Conector', message, confirmLabel: 'Agregar',
        ...(preview ? approvalPreviewConfirmation(preview, message) : undefined),
      });
      if (confirmedReason !== null) await onConfirm(confirmedReason, applicationIds);
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'No se pudieron consultar los aprobadores.');
    } finally {
      confirming.current = false;
      setChecking(false);
    }
  };
  const accountUsername = account?.username ?? '';
  const accountPlatformId = account?.technicalPlatformId ? String(account.technicalPlatformId) : '';
  const accountPlatformName = platformName?.trim() || account?.technicalPlatform?.trim() || 'Plataforma no disponible';

  const platformConnectors = useMemo(() => {
    const validConnectors = prepareOnly ? preparationConnectors
      : availableConnectors.filter(c => !c.targets || c.targets.some(t => (t.access ?? []).length > 0));

    if (!accountPlatformId) return validConnectors;
    return validConnectors.filter(
      (c) => !c.platformId || String(c.platformId) === String(accountPlatformId),
    );
  }, [availableConnectors, preparationConnectors, prepareOnly, accountPlatformId]);
  const selectedConnector = platformConnectors.find(connector => connector.connectorId === selectedConnectorId);

  const isSubmitDisabled =
    disabled ||
    busy ||
    !selectedConnectorId ||
    !policy.isReady ||
    !account ||
    !selectedConnector ||
    (prepareOnly && selectedApplications.length === 0);

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Agregar Conector"
      subtitle={prepareOnly ? "La preparación vincula la Cuenta con las Aplicaciones seleccionadas."
        : "El Conector otorga acceso gobernado a las Plataformas asociadas."}
      maxWidth="w-full max-w-lg"
      isSubmitting={busy}
      disabled={disabled}
      footer={
        <>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={busy}
            onClick={close}
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="default"
            size="sm"
            disabled={isSubmitDisabled}
            onClick={() => void submit()}
          >
            Agregar
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        <FormItem label="Nombre de cuenta" required>
          <Input
            disabled
            value={accountUsername}
            className="bg-gray-50/80 font-mono text-xs"
            placeholder="Sin nombre de cuenta"
          />
        </FormItem>

        <FormItem label="Plataforma Técnica">
          <TechnicalPlatformSelect
            value={accountPlatformId}
            selectedOption={accountPlatformId ? { id: accountPlatformId, name: accountPlatformName } : null}
            onChange={() => { }}
            disabled={true}
            size="full"
            className="!bg-gray-50/80 !cursor-default"
            placeholder="Plataforma de la cuenta"
          />
        </FormItem>

        {preparationConnectors.length > 0 && availableConnectors.length > 0 && (
          <Switch
            checked={manualPreparation}
            onCheckedChange={(checked) => {
              setManualPreparation(checked);
              setSelectedApplications([]);
              onConnectorChange("");
            }}
            disabled={disabled || busy}
            label="Preparar la Cuenta para Aplicaciones seleccionadas"
          />
        )}

        <FormItem label="Conector" required>
          <ConnectorSelect
            platformId={accountPlatformId || undefined}
            value={selectedConnectorId}
            onChange={(id) => {
              onConnectorChange(id);
              setSelectedApplications([]);
            }}
            availableConnectors={platformConnectors.map(({ connectorId, connectorName, connectorCode, platformId }) => ({
              connectorId, connectorName, connectorCode, platformId,
            }))}
            excludeIds={prepareOnly ? undefined : excludeConnectorIds}
            disabled={disabled || busy || platformConnectors.length === 0}
            emptyLabel={platformConnectors.length > 0 ? "Seleccionar Conector" : "Sin conectores requeridos disponibles"}
            searchPlaceholder="Buscar Conector..."
            size="full"
          />
        </FormItem>

        {prepareOnly && selectedConnector?.targets && (
          <AccountPreparationApplications
            targets={selectedConnector.targets}
            selected={selectedApplications}
            disabled={disabled || busy}
            onChange={setSelectedApplications}
          />
        )}

        {error && <InlineCallout tone="danger" size="sm">{error}</InlineCallout>}
        {platformConnectors.length === 0 && (
          <InlineCallout tone="warning" size="sm">
            No se detectaron Conectores con acceso esperado pendientes para esta Cuenta.
          </InlineCallout>
        )}
      </div>
    </ActionModalLayout>
  );
}

export default PersonAccountAddConnectorModal;
