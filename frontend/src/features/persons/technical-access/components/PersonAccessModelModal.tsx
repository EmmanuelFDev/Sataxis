import { useEffect, useRef, useState } from 'react';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { Button } from '@/components/ui/button';
import { Label } from '@/components/ui/label';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { RadioGroup, RadioGroupItem } from '@/components/ui/radio-group';
import { ListSelector } from '@/shared/ui/ItemListSelector/ListSelector';
import { approvalPreviewConfirmation, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { confirmFormSubmission } from '@/shared/forms/confirmFormSubmission';
import type {
  PersonAccessSynchronizationAccount, PersonAccessSynchronizationRequest,
  PersonAccessSynchronizationScope
} from '../domain/personAccessSynchronization';

export interface PersonAccessModelModalProps {
  isOpen: boolean;
  onClose: () => void;
  personName: string;
  isSubmitting: boolean;
  accounts: PersonAccessSynchronizationAccount[];
  isLoadingAccounts?: boolean;
  accountsError?: Error | null;
  onConfirm: (request: PersonAccessSynchronizationRequest) => Promise<boolean>;
  onPreviewApprovals?: (request: PersonAccessSynchronizationRequest) => Promise<ApprovalPreview>;
}

export function PersonAccessModelModal({
  isOpen,
  onClose,
  personName,
  isSubmitting,
  onConfirm,
  onPreviewApprovals,
  accounts,
  isLoadingAccounts = false,
  accountsError = null,
}: PersonAccessModelModalProps) {
  const [reason, setReason] = useState('');
  const policy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'SynchronizeAccess' });
  const reasonMode = policy.operationReasonMode;
  const [applicationScope, setApplicationScope] = useState<PersonAccessSynchronizationScope>('LinkedApplications');
  const [accountMode, setAccountMode] = useState<'all' | 'selected'>('all');
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [checkingApprovals, setCheckingApprovals] = useState(false);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const busy = isSubmitting || checkingApprovals;
  const isDirty = Boolean(reason) || applicationScope !== 'LinkedApplications' || accountMode !== 'all' || selectedIds.length > 0;
  const guard = useUnsavedChangesGuard(isOpen && isDirty, isOpen && busy,
    { registerBeforeClose: false, blockStateChanges: true, preventExitWhileSaving: true });
  const close = () => { void guard.discardThen(onClose); };
  const submitting = useRef(false);
  const submit = async () => {
    if (submitting.current || !policy.isReady) return;
    submitting.current = true;
    try {
      const draft = { reason: reasonMode === 'Hidden' ? '' : reason.trim(), applicationScope,
        accountIds: accountMode === 'all' ? null : selectedIds };
      setPreviewError(null);
      if (policy.requiredApprovalCount && onPreviewApprovals) {
        setCheckingApprovals(true);
        try {
          const confirmation = approvalPreviewConfirmation(await onPreviewApprovals(draft), '¿Solicitar la sincronización del alcance elegido?');
          if (confirmation && !await confirmFormSubmission('edit', {
            ...confirmation, title: 'Confirmar sincronización', confirmLabel: 'Sincronizar', cancelLabel: 'Volver',
          })) return;
        } catch (error) {
          setPreviewError(error instanceof Error ? error.message : 'No se pudieron consultar los aprobadores.');
          return;
        } finally { setCheckingApprovals(false); }
      }
      if (await onConfirm(draft)) {
        guard.markSaved();
        onClose();
      }
    } finally {
      submitting.current = false;
    }
  };

  useEffect(() => {
    if (isOpen) {
      setReason('');
      setApplicationScope('LinkedApplications');
      setAccountMode('all');
      setSelectedIds([]);
      setPreviewError(null);
    }
  }, [isOpen]);

  return (
    <ActionModalLayout
      open={isOpen}
      onClose={close}
      title="Sincronizar accesos"
      subtitle={personName}
      maxWidth="w-full max-w-2xl"
      modalHeight="max-h-[72vh]"
      bodyClassName="overflow-y-auto sataxis-custom-scrollbar"
      isSubmitting={busy}
      footer={<>
        <Button type="button" variant="ghost" size="sm" onClick={close} disabled={busy}>Cancelar</Button>
        <Button type="button" variant="default" size="sm"
          disabled={busy || !policy.isReady || !reasonMode || reasonMode === 'Required' && !reason.trim()
            || accountMode === 'selected' && (selectedIds.length === 0 || isLoadingAccounts || Boolean(accountsError))}
          onClick={() => void submit()}>
          Sincronizar
        </Button>
      </>}
    >
      <div className="flex flex-col gap-3">
        <p className="text-xs text-secondary-color leading-relaxed background-muted p-3 rounded-lg border border-soft">
          Elija qué sincronizar. Al confirmar se consultarán las plataformas y se ajustarán los accesos
          al modelo vigente, con las validaciones y aprobaciones correspondientes.
          No necesita una certificación previa.
        </p>
        <div className="flex flex-col gap-2">
          <Label className="text-xs text-secondary-color">Aplicaciones</Label>
          <RadioGroup value={applicationScope} disabled={busy} aria-label="Alcance de Aplicaciones"
            onValueChange={(value) => {
              if (value === 'LinkedApplications' || value === 'ConnectorApplications') setApplicationScope(value);
            }}>
            <div className="flex items-center gap-2">
              <RadioGroupItem id="sync-linked-applications" value="LinkedApplications" />
              <Label htmlFor="sync-linked-applications">Aplicaciones vinculadas</Label>
            </div>
            <div className="flex items-center gap-2">
              <RadioGroupItem id="sync-connector-applications" value="ConnectorApplications" />
              <Label htmlFor="sync-connector-applications">Todas las aplicaciones de sus Conectores</Label>
            </div>
          </RadioGroup>
          <p className="text-xs text-subtitle-color">
            El alcance ampliado incluye aplicaciones sin una relación explícita con la Cuenta,
            dentro de sus Conectores vinculados.
          </p>
        </div>
        <div className="flex flex-col gap-2">
          <Label className="text-xs text-secondary-color">Cuentas</Label>
          <RadioGroup value={accountMode} disabled={busy} aria-label="Cuentas para sincronizar"
            onValueChange={(value) => {
              if (value !== 'all' && value !== 'selected') return;
              setAccountMode(value);
              if (value === 'all') setSelectedIds([]);
            }}>
            <div className="flex items-center gap-2">
              <RadioGroupItem id="sync-all-accounts" value="all" />
              <Label htmlFor="sync-all-accounts">Todas las Cuentas</Label>
            </div>
            <div className="flex items-center gap-2">
              <RadioGroupItem id="sync-selected-accounts" value="selected" />
              <Label htmlFor="sync-selected-accounts">Elegir Cuentas</Label>
            </div>
          </RadioGroup>
          {accountMode === 'selected' && <ListSelector label="Cuentas seleccionadas" required
            items={accounts.map((account) => ({
              id: account.id, name: account.username,
              secondaryText: account.technicalPlatform ?? 'Sin Plataforma'
            }))}
            selectedIds={selectedIds} onSelectionChange={setSelectedIds}
            disabled={busy} isLoading={isLoadingAccounts} error={accountsError}
            searchPlaceholder="Buscar Cuenta…" maxHeight={200} minHeight="compact" />}
        </div>
        {reasonMode && <OperationReasonField id="person-access-model-reason" mode={reasonMode}
          requiredByApproval={policy.operationReasonRequiredByApproval === true} value={reason}
          onChange={setReason} disabled={busy} />}
        {previewError && <p role="alert" className="text-sm text-destructive">{previewError}</p>}
        {policy.error && <p role="alert" className="text-sm text-destructive">{policy.error.message}</p>}
        <p className="text-xs text-secondary-color">
          Si la consulta detecta un cambio que requiere aprobación y falta el Motivo, la tarea esperará que se registre.
        </p>
      </div>
    </ActionModalLayout>
  );
}
