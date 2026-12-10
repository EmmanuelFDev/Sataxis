import { useResourcePermission } from '@/features/auth/AuthContext';
import { useCallback } from 'react';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditableForm, type FormSubmissionConfirmationHandler } from '@/shared/hooks/useEditableForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { replaceRowInPagedQueries } from '@/shared/query/patchPagedQueryRows';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { loadPersonLifecycleImpact, updatePersonIdentity, type PersonLinkedUserAction } from '../../api/peopleRepository';
import { choosePersonLinkedUserAction, linkedUserPermissionMessage, personLifecycleWarning } from '../domain/personLifecycleConfirmation';
import { personUpdateFormSchema } from '../domain/personFormSchema';
import { canonicalPersonStatus, formatPersonFullName } from '../domain/personPresentation';
import { formatUtcInSystemTimeZone, systemTimeZoneQueryKey, type SystemTimeZoneDescriptor } from '@/services/systemTimeZone';
import {
  EMPTY_PERSON_FORM,
  mapFormValuesToUpdateRequest,
  mapPersonToFormValues,
} from '../domain/personFormMappers';
import type { PersonFormValues, UpdatePersonRequest } from '../domain/personFormTypes';
import type { Person } from '../../domain/types/personTypes';
import type { EntityId } from '@/shared/entityId';
import { isGovernedUpdateReceipt } from '@/shared/api/governedUpdate';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { personPartialUpdate } from '../../api/personUpdateContract';

export interface UsePersonUpdateFormOptions {
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onUpdated?: (item: Person) => void;
  preserveEditingModeOnClose?: boolean;
}

export function usePersonUpdateForm(
  item: Person | null | undefined,
  options: UsePersonUpdateFormOptions = {},
) {
  const canReadUser = useResourcePermission('SysUser.Read');
  const canActivateUser = useResourcePermission('SysUser.Activate');
  const canDeactivateUser = useResourcePermission('SysUser.Deactivate');
  const canDeleteUser = useResourcePermission('SysUser.Delete');
  const { notifyError } = useToastNotification();
  const queryClient = useQueryClient();
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const editBaseline = useEditBaseline(item, {
    isEditing: options.isEditing,
    onIsEditingChange: options.onIsEditingChange,
  });
  const original = editBaseline.baseline;
  const active = (status?: string | null) => !status?.trim() || /^(active|activo)$/i.test(status);
  const resolvePolicies = useModelReasonPolicies('Person');
  const resolveUserPolicies = useModelReasonPolicies('SysUser');
  const reasonPolicy = (data: PersonFormValues) => {
    if (!original) return null;
    const changed = Object.keys(personPartialUpdate(original, mapFormValuesToUpdateRequest(data))?.changes ?? {});
    const stateChanged = canonicalPersonStatus(original.employmentStatus) !== canonicalPersonStatus(data.employmentStatus);
    const operations: ModelReasonOperation[] = [];
    if (stateChanged) operations.push(active(data.employmentStatus) ? 'Activate' : 'Deactivate');
    if (changed.some(field => !stateChanged || field !== 'employmentStatus')) operations.push('UpdateAttributes');
    const personPolicy = resolvePolicies(operations);
    if (!data.linkedUserPolicyOperation) return personPolicy;
    const userPolicy = resolveUserPolicies([data.linkedUserPolicyOperation]);
    if (!personPolicy || !userPolicy) return null;
    return {
      mode: personPolicy.mode === 'Required' || userPolicy.mode === 'Required' ? 'Required' as const
        : personPolicy.mode === 'Optional' || userPolicy.mode === 'Optional' ? 'Optional' as const : 'Hidden' as const,
      requiredByApproval: personPolicy.requiredByApproval || userPolicy.requiredByApproval,
    };
  };

  const mutation = useMutation({
    mutationFn: ({ id, original, payload, linkedUserAction }: { id: EntityId; original: Person; payload: UpdatePersonRequest;
      linkedUserAction?: PersonLinkedUserAction }) => linkedUserAction
        ? updatePersonIdentity(id, original, payload, payload.operationReason, linkedUserAction)
        : updatePersonIdentity(id, original, payload, payload.operationReason),
  });

  const onSubmit = useCallback(
    async (data: PersonFormValues) => {
      if (!item || !original) {
        throw new Error('No se pudo identificar la identidad a editar.');
      }
      if (item.deletionPending || hasActiveGovernedEntityWork(item)) {
        throw new Error('La identidad tiene otro cambio pendiente y no puede modificarse.');
      }

      const payload = mapFormValuesToUpdateRequest(data);
      const itemLabel = formatPersonFullName({
        firstName: data.firstName,
        lastName: data.lastName,
        fullName: original.fullName,
      });

      const updated = await runTrackedOperation(
        mutation.mutateAsync({ id: item.id, original, payload, linkedUserAction: data.linkedUserAction }),
        {
          kind: 'person',
          action: 'update',
          itemLabel,
          errorTitle: 'Error al actualizar los datos de la identidad',
        },
      );

      if (updated === false) throw new Error('No se pudieron guardar los cambios.');
      const pending = isGovernedUpdateReceipt(updated);
      const effective = pending ? original : updated;
      if (!pending) editBaseline.acceptSaved(effective);
      if (!pending) {
        await invalidateDomain('persons', { refreshPrimary: false });
        queryClient.setQueryData(DOMAIN_QUERIES.persons.keys.item(item.id), effective);
        replaceRowInPagedQueries(queryClient, DOMAIN_QUERIES.persons.keys.table, effective);
      }
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.sysUsers.keys.domain,
        refetchType: 'none',
      });
      options.onUpdated?.(effective);
    },
    [editBaseline.acceptSaved, invalidateDomain, item, mutation, options, original, queryClient, runTrackedOperation],
  );

  const confirmChange = operationReasonConfirmation(reasonPolicy, data => data.operationReason,
      (data, operationReason) => ({ ...data, operationReason }));
  const terminationConfirmation = (data: PersonFormValues) => {
        if (!original || canonicalPersonStatus(original.employmentStatus) === 'Terminated'
          || canonicalPersonStatus(data.employmentStatus) !== 'Terminated') return undefined;
        const timeZone = queryClient.getQueryData<SystemTimeZoneDescriptor>(systemTimeZoneQueryKey);
        const date = formatUtcInSystemTimeZone(data.terminationDate, timeZone?.ianaId ?? 'UTC', {
          day: '2-digit', month: '2-digit', year: 'numeric',
        });
        const wasActive = active(original.employmentStatus);
        const timing = 'Se aplicará cuando el Worker ejecute el cambio, tras las aprobaciones que correspondan.';
        const impact = wasActive ? ' SATAxis recalculará los accesos y tramitará las revocaciones que correspondan.' : '';
        return {
          title: 'Baja de Identidad',
          message: `¿Dar de baja a ${formatPersonFullName(original)} con fecha ${date}? ${timing} Se finalizarán los puestos y Roles Laborales adicionales vigentes y se retirarán las asignaciones Agile. Las asignaciones futuras se cancelarán; se conservará la historia.${impact}`,
        };
      };
  const confirmSubmission: FormSubmissionConfirmationHandler<PersonFormValues> = async (data, mode, confirmation, updateDraft) => {
    const newStatus = canonicalPersonStatus(data.employmentStatus);
    if (!original || newStatus === canonicalPersonStatus(original.employmentStatus))
      return confirmChange(data, mode, confirmation, updateDraft);

    const impact = await loadPersonLifecycleImpact(original.id);
    const terminating = newStatus === 'Terminated';
    if (terminating && impact.user?.isActive && !(canReadUser && (canDeactivateUser || canDeleteUser))) {
      notifyError(linkedUserPermissionMessage);
      return null;
    }
    const action = impact.user && terminating
      ? await choosePersonLinkedUserAction(impact.user, canReadUser && canDeactivateUser, canReadUser && canDeleteUser)
      : undefined;
    if (action === null) return null;
    const activating = active(data.employmentStatus);
    const userOperation = activating ? (impact.user?.restoresOnReturn ? 'Activate' as const : undefined)
      : action === 'Delete' || impact.user?.isActive ? action ?? 'Deactivate' : undefined;
    if (userOperation === 'Activate' && !(canReadUser && canActivateUser)
      || userOperation === 'Deactivate' && !(canReadUser && canDeactivateUser)) {
      notifyError(linkedUserPermissionMessage);
      return null;
    }
    const warning = activating ? (userOperation ? `El Worker también reactivará el Usuario del Sistema ${impact.user?.username}.` : '')
      : personLifecycleWarning(impact, action);
    const termination = terminationConfirmation(data);
    return confirmChange({ ...data, linkedUserAction: action, linkedUserPolicyOperation: userOperation }, mode, {
      ...confirmation, ...termination,
      message: [termination?.message ?? confirmation?.message ?? 'El Worker aplicará el cambio de estado de la Identidad.',
        warning].filter(Boolean).join('\n\n'),
    }, updateDraft);
  };
  confirmSubmission.validateConfirmedData = confirmChange.validateConfirmedData;

  const form = useEditableForm<PersonFormValues>({
    initialValues: original ? mapPersonToFormValues(original) : EMPTY_PERSON_FORM,
    onSubmit,
    confirmSubmission,
    schema: personUpdateFormSchema(original),
    defaultIsEditing: options.isEditing ?? false,
    isEditing: editBaseline.isEditing,
    onIsEditingChange: editBaseline.onIsEditingChange,
    preserveEditingModeOnClose: options.preserveEditingModeOnClose,
    mode: 'edit',
  });
  return { ...form, item: original, prepareEditing: editBaseline.prepareEditing };
}
