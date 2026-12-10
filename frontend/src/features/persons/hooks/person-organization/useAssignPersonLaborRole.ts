import { logicalAccountResolutionSummary } from '@/shared/governed-operations/logicalAccountRequirement';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { assignGovernedLaborRole, previewLaborRoleAccounts } from '../../api/identityGovernanceRepository';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { ReviewFormalLogicalAccounts } from '../../organization/hooks/useFormalLogicalAccountReview';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { waitForQueryProjection } from '@/shared/query/waitForQueryProjection';
import type { PersonLaborRoleAssignment } from '../../api/personOrganizationRepository';

/**
 * Hook autónomo para la asignación gobernada de un rol laboral a una Persona (CQS / SRP).
 * Gestiona la mutación, el feedback con notificación adecuada y la invalidación quirúrgica de caché.
 */
export function useAssignPersonLaborRole(personId: EntityId | null | undefined) {
  const queryClient = useQueryClient();
  const { notifyPromise } = useToastNotification();
  const policy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'AddAdditionalLaborRole' });

  const mutation = useMutation({
    mutationFn: ({ laborRoleId, reason, logicalAccountDecisions }: {
      laborRoleId: string; reason: string; logicalAccountDecisions?: LogicalAccountRequirementDecision[];
    }) =>
      assignGovernedLaborRole(personId!, laborRoleId, {
        execute: true,
        dryRun: false,
        reason,
        logicalAccountDecisions,
      }),
  });

  const assignLaborRole = async (laborRoleId: string, reviewAccounts?: ReviewFormalLogicalAccounts) => {
    const targetPersonId = personId;
    if (!targetPersonId || !laborRoleId) return false;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    const requirements = reviewAccounts ? await previewLaborRoleAccounts(targetPersonId, laborRoleId) : [];
    const decisions = reviewAccounts ? await reviewAccounts(requirements) : undefined;
    if (decisions === null) return false;
    const reason = await confirmOperationReason('create', {
      mode: policy.operationReasonMode,
      requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, { title: 'Confirmar asignación',
      message: ['¿Asignar este Rol Laboral a la Identidad?', logicalAccountResolutionSummary(requirements, decisions)].filter(Boolean).join('\n\n'), confirmLabel: 'Asignar' });
    if (reason === null) return false;

    const queryKey = DOMAIN_QUERIES.persons.keys.laborRoles(targetPersonId);
    const existingAssignmentIds = new Set(
      (queryClient.getQueryData<PersonLaborRoleAssignment[]>(queryKey) ?? [])
        .map(assignment => String(assignment.id)),
    );
    const operation = async () => {
      const response = await mutation.mutateAsync({ laborRoleId, reason, logicalAccountDecisions: decisions });
      void queryClient.invalidateQueries({ queryKey });
      const projected = await waitForQueryProjection<PersonLaborRoleAssignment[]>({
        queryClient,
        queryKey,
        predicate: assignments => Boolean(assignments?.some(assignment =>
          !existingAssignmentIds.has(String(assignment.id))
          && String(assignment.laborRoleId) === String(laborRoleId))),
      });
      return { response, projected };
    };
    const result = await notifyPromise(operation(), {
      loading: 'Asignando rol laboral…',
      success: ({ response: res, projected }: { response: any; projected: boolean }) => {
        if (projected) return 'El rol laboral se asignó correctamente.';
        if (res.modelChangeTask) return governedModelTaskFeedback(res.modelChangeTask);
        const msg = res?.message ? String(res.message) : '';
        const ops = Array.isArray(res?.operations)
          ? res.operations.length
          : (typeof res?.operationsCount === 'number' ? res.operationsCount : 0);
        const tasks = res?.reconciliation?.generatedTasks ?? res?.details?.generatedTasks ?? 0;

        if (
          res?.reconciliation?.outcome === 'NeedsAttention' ||
          msg.toLowerCase().includes('necesita atención') ||
          (res?.reconciliation?.missingRecipients ?? 0) > 0 ||
          (res?.reconciliation?.issues?.length ?? 0) > 0
        ) {
          return msg || 'Rol laboral asignado. La evaluación necesita atención.';
        }

        if (msg.toLowerCase().includes('ya estaba vigente')) {
          return msg;
        }

        if (tasks > 0) {
          return `Rol laboral asignado. Se generaron ${tasks} tarea${tasks > 1 ? 's técnicas' : ' técnica'}.`;
        }

        if (ops > 0) {
          return `${msg || 'Rol laboral asignado.'} Operaciones técnicas: ${ops}.`;
        }

        return msg || 'Rol laboral asignado correctamente.';
      },
      errorMessage: 'Error al asignar el rol laboral',
    },
    {
      duration: 7000,
      isInformational: ({ response: res }: { response: any }) => {
        const msg = String(res?.message ?? '').toLowerCase();
        return (
          res?.reconciliation?.outcome === 'NeedsAttention' ||
          (res?.reconciliation?.missingRecipients ?? 0) > 0 ||
          (res?.reconciliation?.issues?.length ?? 0) > 0 ||
          msg.includes('necesita atención') ||
          msg.includes('ya estaba vigente')
        );
      },
    });

    if (result !== false) {
      // Invalidar estrictamente los roles laborales, cuentas, accesos y tareas pendientes
      void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accounts(targetPersonId) });
      void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessSummary(targetPersonId) });
      void queryClient.invalidateQueries({ queryKey: ['person-access', targetPersonId] });
      void queryClient.invalidateQueries({ queryKey: ['person-effective-access', targetPersonId] });
      void queryClient.invalidateQueries({ queryKey: ['access-change-tasks'] });
      void queryClient.invalidateQueries({ queryKey: ['worker-tasks'] });
      await invalidateOrganizationCatalogs(queryClient, ['persons', 'laborRoles', 'technicalRoles', 'technicalPermissions']);
      return result;
    }

    return false;
  };

  return {
    assignLaborRole,
    isAssigning: mutation.isPending,
  };
}

export default useAssignPersonLaborRole;
