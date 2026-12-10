import { useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Loader2 } from 'lucide-react';
import {
  getDeferredLogicalAccountRequirement,
  resolveDeferredLogicalAccountRequirement,
} from '@/features/access-deviations/api/accessDeviationsRepository';
import { FormalLogicalAccountReview } from '@/features/persons/organization/components/FormalLogicalAccountReview';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

interface PersonDeferredLogicalAccountResolutionProps {
  deviationId: string;
  onClose: () => void;
}

export function PersonDeferredLogicalAccountResolution({
  deviationId,
  onClose,
}: PersonDeferredLogicalAccountResolutionProps) {
  const client = useQueryClient();
  const [submitting, setSubmitting] = useState(false);
  const handledError = useRef(false);
  const { notifyError, notifySuccess } = useToastNotification();
  const query = useQuery({
    queryKey: ['logical-account-requirement-resolution', deviationId],
    queryFn: ({ signal }) => getDeferredLogicalAccountRequirement(deviationId, signal),
    enabled: Boolean(deviationId),
    retry: false,
  });

  useEffect(() => {
    if (!query.error || handledError.current) return;
    handledError.current = true;
    notifyError(query.error, 'No se pudo abrir la resolución de Cuenta');
    onClose();
  }, [notifyError, onClose, query.error]);

  const submitDecisions = async (decisions: LogicalAccountRequirementDecision[]): Promise<boolean> => {
    const decision = decisions[0];
    if (!decision || submitting) return false;
    setSubmitting(true);
    try {
      await resolveDeferredLogicalAccountRequirement(deviationId, decision);
      await Promise.all([
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }),
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain }),
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accountsTabPrefix }),
      ]);
      notifySuccess('Se registró la resolución de la Cuenta. SATAxis continuará los accesos pendientes.');
      return true;
    } catch (error) {
      notifyError(error, 'No se pudo resolver la Cuenta pendiente');
      return false;
    } finally {
      setSubmitting(false);
    }
  };

  if (query.isPending) {
    return <ActionModalLayout
      open
      onClose={onClose}
      title="Cuenta para los accesos"
      ariaLabel="Cargando resolución de Cuenta"
      modalWidth="compact"
      modalHeight="auto"
      modalMinHeight={420}
    >
      <div className="flex min-h-36 items-center justify-center" role="status">
        <Loader2 className="size-5 animate-spin text-secondary-color" aria-hidden="true" />
      </div>
    </ActionModalLayout>;
  }

  if (!query.data) return null;
  return <FormalLogicalAccountReview
    rows={[query.data]}
    previous={[]}
    complete={() => onClose()}
    submitDecisions={submitDecisions}
    subtitle="Resolvé la Cuenta pendiente de esta Identidad para continuar sus accesos."
    allowDeferred={false}
    confirmLabel={submitting ? 'Guardando…' : 'Guardar'}
    submitting={submitting}
  />;
}
