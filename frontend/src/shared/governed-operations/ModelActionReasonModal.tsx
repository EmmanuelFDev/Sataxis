import { useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { approvalPreviewText, readCatalogApprovalPreview } from './approvalPreview';

export function ModelActionReasonModal<T extends { id?: string; name: string; status: string; rowVersion?: string | null; creationPending?: boolean }>({ item, entityType, entityLabel, entityArticle = 'el', action = 'Status', onClose, onSave, onSuccess }: {
  item: T;
  entityType: string;
  entityLabel: string;
  entityArticle?: 'el' | 'la';
  action?: 'Status' | 'Delete';
  onClose: () => void;
  onSave: (item: T, reason: string | null) => Promise<boolean>;
  onSuccess?: () => void;
}) {
  const [original] = useState(item);
  const [reason, setReason] = useState('');
  const [saving, setSaving] = useState(false);
  const submitting = useRef(false);
  const activating = original.status !== 'Active';
  const label = action === 'Delete' ? 'Eliminar' : activating ? 'Activar' : 'Desactivar';
  const operation = action === 'Delete' ? 'Delete' : activating ? 'Activate' : 'Deactivate';
  const pendingCreation = action !== 'Delete' && (original.creationPending || original.status === 'Pending');
  const policy = useActionExecutionPolicy({ entityType,
    operationType: pendingCreation ? 'Create' : operation });
  const showPreview = Boolean(original.id && !pendingCreation && policy.isReady && policy.requiredApprovalCount);
  const preview = useQuery({
    queryKey: ['modelApprovalPreview', entityType, original.id, operation, original.rowVersion],
    queryFn: ({ signal }) => readCatalogApprovalPreview(entityType, original.id!, operation, original.rowVersion, signal),
    enabled: showPreview,
    retry: false,
  });
  const previewPending = showPreview && (preview.isFetching || !preview.isSuccess);
  const guard = useUnsavedChangesGuard(reason !== '', saving, {
    registerBeforeClose: false, blockStateChanges: true, blockSearchChanges: true, preventExitWhileSaving: true,
  });
  const close = () => { void guard.discardThen(onClose); };
  const submit = async () => {
    if (submitting.current || !policy.isReady || !policy.operationReasonMode || previewPending
      || (policy.operationReasonMode === 'Required' && !reason.trim())) return;
    submitting.current = true;
    setSaving(true);
    try {
      if (await onSave(original, reason.trim() || null)) { guard.markSaved(); onClose(); onSuccess?.(); }
    } finally { submitting.current = false; setSaving(false); }
  };
  return <ActionModalLayout open title={`${label} ${entityLabel}`} onClose={close} isSubmitting={saving}
    footer={<>
      <Button type="button" variant="ghost" onClick={close} disabled={saving}>Cancelar</Button>
      <Button type="button" onClick={() => void submit()} disabled={saving || !policy.isReady || !policy.operationReasonMode || previewPending
        || (policy.operationReasonMode === 'Required' && !reason.trim())}>{label}</Button>
    </>}>
    <p className="text-sm text-primary-color">¿{label} {entityArticle} {entityLabel} "{original.name}"?</p>
    {action === 'Delete' && policy.mode === 'Governed' && <p className="text-sm text-secondary-color">
      {policy.requiredApprovalCount ? 'Seguirá vigente hasta completar las aprobaciones y hasta que el Worker aplique la tarea.'
        : 'Seguirá vigente hasta que el Worker aplique la tarea.'}
    </p>}
    {showPreview && (preview.isFetching
      ? <p className="text-sm text-secondary-color" role="status">Consultando aprobadores...</p>
      : preview.isError
        ? <div role="alert" className="text-sm text-secondary-color">
          <p>{preview.error instanceof Error ? preview.error.message : 'No se pudieron consultar los aprobadores.'}</p>
          <Button type="button" variant="ghost" onClick={() => void preview.refetch()}>Reintentar</Button>
        </div>
        : preview.data && <p className="whitespace-pre-line text-sm text-secondary-color">{approvalPreviewText(preview.data)}</p>)}
    {policy.operationReasonMode
      ? <OperationReasonField id="out-status-reason" mode={policy.operationReasonMode}
        requiredByApproval={policy.operationReasonRequiredByApproval === true} value={reason}
        onChange={setReason} disabled={saving || !policy.isReady} />
      : <p className="text-sm text-secondary-color">
        {policy.isLoading ? 'Consultando la regla de Motivo...' : 'No se pudo consultar la regla de Motivo.'}
      </p>}
  </ActionModalLayout>;
}
