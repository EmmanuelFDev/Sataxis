import { useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getDeviationRecipientAccounts, getDeviationRecipientCauses } from '../api/accessDeviationsRepository';
import type {
  AccessDeviation,
  ResolveRecipientAccountHandler,
} from '../domain/accessDeviationTypes';
import { hasPendingGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';

const ACTIVE_DEVIATION_STATUSES = new Set(['Open', 'InReview', 'PendingRemediation']);
const RECIPIENT_DEVIATION_TYPES = new Set(['MissingRecipientAccount', 'AmbiguousRecipientAccount']);

export function canResolveRecipientAccount(deviation: AccessDeviation): boolean {
  const recipientSelectionPending = (deviation.pendingOperations ?? []).some(operation =>
    operation.entityType === 'Account'
    && operation.jobType === 'AccessModelReconciliation'
    && hasPendingGovernedOperationWork(operation));
  return Boolean(
    !deviation.isDeleted && deviation.connectorId
    && RECIPIENT_DEVIATION_TYPES.has(deviation.deviationType)
    && ACTIVE_DEVIATION_STATUSES.has(deviation.status)
    && !recipientSelectionPending
  );
}

export interface FormErrors {
  version?: string;
  accountId?: string;
  reason?: string;
}

export interface UseAccessDeviationResolutionFormOptions {
  deviation: AccessDeviation;
  disabled?: boolean;
  onResolve: ResolveRecipientAccountHandler;
  onSuccess?: () => void;
}

export function useAccessDeviationResolutionForm({
  deviation,
  disabled = false,
  onResolve,
  onSuccess,
}: UseAccessDeviationResolutionFormOptions) {
  const submitting = useRef(false);
  const [accountId, setAccountId] = useState('');
  const [reason, setReason] = useState('');
  const [errors, setErrors] = useState<FormErrors>({});
  const accountsQuery = useQuery({ ...DOMAIN_QUERIES.accessDeviations.select,
    queryKey: [...DOMAIN_QUERIES.accessDeviations.keys.select, 'recipient-accounts', deviation.id],
    queryFn: ({ signal }) => getDeviationRecipientAccounts(deviation.id, signal),
    enabled: canResolveRecipientAccount(deviation),
    refetchOnMount: 'always', refetchOnWindowFocus: 'always', refetchOnReconnect: 'always',
  });
  const causesQuery = useQuery({ ...DOMAIN_QUERIES.accessDeviations.select,
    queryKey: [...DOMAIN_QUERIES.accessDeviations.keys.select, 'recipient-causes', deviation.id],
    queryFn: ({ signal }) => getDeviationRecipientCauses(deviation.id, signal),
    enabled: canResolveRecipientAccount(deviation),
    refetchOnMount: 'always',
  });

  const candidates = accountsQuery.data ?? [];

  const validate = (): boolean => {
    const newErrors: FormErrors = {};
    if (!deviation.rowVersion) newErrors.version = 'Vuelva a abrir la incidencia para obtener su versión antes de guardarla.';
    if (!accountId) {
      newErrors.accountId = 'Debe seleccionar una cuenta receptora.';
    }
    setErrors(newErrors);
    return Object.keys(newErrors).length === 0;
  };

  const handleAccountChange = (val: string) => {
    setAccountId(val);
    if (errors.accountId) {
      setErrors((prev) => ({ ...prev, accountId: undefined }));
    }
  };

  const handleReasonChange = (val: string) => {
    setReason(val);
    if (errors.reason) {
      setErrors((prev) => ({ ...prev, reason: undefined }));
    }
  };

  const handleSubmit = async (e?: React.FormEvent) => {
    if (e) e.preventDefault();
    if (disabled || submitting.current || causesQuery.isFetching || causesQuery.isError) return;
    if (!validate() || !deviation.rowVersion) return;

    const confirmed = await confirmOperationReason('edit', { mode: 'Required', requiredByApproval: false },
      reason, handleReasonChange, {
        message: '¿Querés resolver la cuenta receptora seleccionada?',
        confirmLabel: 'Guardar', cancelLabel: 'Volver',
      });
    if (confirmed === null) return;

    submitting.current = true;
    try {
      await onResolve(deviation.id, accountId, confirmed.trim(), deviation.rowVersion);
      setAccountId('');
      setReason('');
      setErrors({});
      onSuccess?.();
    } catch {
      // El controlador presenta el error operativo mediante el toast global.
    } finally { submitting.current = false; }
  };

  return {
    accountId,
    reason,
    errors,
    candidates,
    handleAccountChange,
    handleReasonChange,
    handleSubmit,
    canResolve: canResolveRecipientAccount(deviation),
    loadingCandidates: accountsQuery.isFetching,
    // Sólo la primera carga sin datos bloquea la UI; los refrescos posteriores son silenciosos.
    initialLoadingCandidates: accountsQuery.isPending,
    candidatesError: accountsQuery.error?.message,
    refreshCandidates: () => { if (!accountsQuery.isFetching) void accountsQuery.refetch(); },
    causes: causesQuery.data ?? [],
    loadingCauses: causesQuery.isFetching,
    initialLoadingCauses: causesQuery.isPending,
    causesError: causesQuery.isError,
    retryCauses: causesQuery.refetch,
  };
}
