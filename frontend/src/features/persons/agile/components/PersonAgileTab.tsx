import { ShieldMinus } from 'lucide-react';
import { ExclusionEditor } from '../../access-exclusions/ExclusionEditor';
import { useGrantedResourcePermissions } from '@/features/auth/AuthContext';
import { listKey, useAssignmentExclusions } from '../../access-exclusions/exclusions';
import type { EditorContext } from '../../access-exclusions/exclusions';
import { useState, useCallback, useMemo } from 'react';
import {
  CalendarX,
  CircleStop,
  ExternalLink,
  MoreHorizontal,
  Plus,
  RefreshCw,
  Trash2,
  XCircle,
} from 'lucide-react';
import { Button } from '@/components/ui/button';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import type { EntityId } from '@/shared/entityId';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { notifyError, useToastNotification } from '@/shared/hooks/useToastNotification';
import { getAccessApprovalPolicy } from '@/features/access-approval-policy/api/accessApprovalPolicyRepository';
import { agileActionPolicyDecision } from '@/features/agile-governance/shared/domain/agileActionPolicy';
import { agileOperationReasonPolicy } from '@/features/agile-governance/shared/domain/agileActionPolicy';
import { agileAssignmentClosedRemovalLabel, agileAssignmentDisplayStatus, canEditAgileAssignmentValidity } from '@/features/agile-governance/assignments/domain/agileAssignmentDisplayStatus';
import { agileAssignmentEffectiveDetails } from '@/features/agile-governance/assignments/domain/agileAssignmentPresentation';
import { requestAgileActionReason } from '@/features/agile-governance/shared/dialogs/requestAgileActionReason';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useQuery } from '@tanstack/react-query';
import type { PersonFormValues } from '@/features/persons/form/domain/personFormTypes';
import { PersonAssignmentRow } from '@/features/persons/shared/PersonAssignmentRow';
import { PersonAssignmentList } from '@/features/persons/shared/PersonAssignmentList';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import {
  classifyAgileAssignmentBucket,
  partitionTemporalRelations,
  type TemporalRelationBucket,
} from '@/shared/domain/temporalRelationBucket';
import { PersonAgileAssignmentModal } from './PersonAgileAssignmentModal';
import { useFormalLogicalAccountReview } from '../../organization/hooks/useFormalLogicalAccountReview';
import { LogicalAccountReviewButton, useFormalLogicalAccountStepView } from '../../organization/components/FormalLogicalAccountReview';
import { previewAgileAssignmentAccounts } from '../api/personAgileAssignmentsRepository';
import { PersonAgilePlanModal, type AgilePlanAction } from './PersonAgilePlanModal';

import { inputToCreatePayload, inputToDraft, toDraft } from '../domain/personAgileAssignment.mappers';
import { filterPersonAgileAssignments } from '../domain/personAgileAssignment.filters';
import type {
  PersonAgileAssignmentInput,
  PersonAgileRoleAssignmentDraft,
  PersonAgileRoleAssignmentItem,
} from '../domain/personAgileAssignment.types';
import { useCreatePersonAgileAssignmentMutation } from '../hooks/useCreatePersonAgileAssignmentMutation';
import { usePersonAgileAssignmentsQuery } from '../hooks/usePersonAgileAssignmentsQuery';
import { useRemovePersonAgileAssignmentMutation } from '../hooks/useRemovePersonAgileAssignmentMutation';
import { useRetryPersonAgileAssignmentMutation } from '../hooks/useRetryPersonAgileAssignmentMutation';
import { personAgileAssignmentCreatedMessage } from '@/features/persons/domain/personAgileRoleAssignmentMessages';
import {
  entityListNavigation,
  entityNavigationTarget,
  type EntityListNavigationKind,
} from '@/shared/navigation/entityListNavigation';
import { useNavigate } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { waitForQueryProjection } from '@/shared/query/waitForQueryProjection';

export interface PersonAgileTabProps {
  personId?: EntityId | null;
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  disabled?: boolean;
  canCancelPlans?: boolean;
  enabled?: boolean;
}

function formatDateTime(raw: unknown, ianaTimeZone?: string) {
  if (!raw) return 'Sin vencimiento';
  return formatUtcInSystemTimeZone(String(raw), ianaTimeZone ?? 'UTC');
}

export function PersonAgileTab({
  personId,
  formData,
  setFormData,
  isEditing,
  isCreate,
  disabled = false,
  enabled = true,
  canCancelPlans = false,
}: PersonAgileTabProps) {
  const navigate = useNavigate();
  const resourcePermissions = useGrantedResourcePermissions();
  const canAssignAgile = resourcePermissions?.some(key => key.startsWith('Person.AssignAgileRoleIn')) === true;
  const canManageExclusions = resourcePermissions?.includes('Person.ManageAccessExclusions') === true;
  const queryClient = useQueryClient();
  const { data: systemTimeZone } = useSystemTimeZone();
  const displayTimeZone = systemTimeZone?.ianaId;
  const { notifyPromise } = useToastNotification();
  const [editor, setEditor] = useState<EditorContext>();
  const { summary: exclusionSummary, operations: exclusionOperations } = useAssignmentExclusions(personId, !isCreate && enabled);
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  const [plan, setPlan] = useState<{ assignment: PersonAgileRoleAssignmentItem; action: AgilePlanAction; taskId?: string } | null>(null);
  const [retryDraft, setRetryDraft] = useState<{ taskId: string; reason: string } | null>(null);
  const isSearching = Boolean(searchQuery.trim());

  const assignmentsQuery = usePersonAgileAssignmentsQuery(personId, {
    enabled: !isCreate && enabled,
  });

  const createAssignment = useCreatePersonAgileAssignmentMutation(personId);
  const accountReview = useFormalLogicalAccountReview();
  const accountStepView = useFormalLogicalAccountStepView({
    rows: accountReview.rows,
    previous: accountReview.previous,
    complete: accountReview.complete,
    step1Label: 'Asignación Agile',
  });
  const removeAssignment = useRemovePersonAgileAssignmentMutation(personId);
  const retryRemoval = useRetryPersonAgileAssignmentMutation(personId);
  const generalReasonMode = useGeneralOperationReasonMode();
  const actionPolicy = useQuery({
    queryKey: ['access-change-approval-policy'],
    queryFn: ({ signal }) => getAccessApprovalPolicy(signal),
    staleTime: 60_000,
    enabled: !isCreate,
  });

  const isBusy = createAssignment.isPending || removeAssignment.isPending || retryRemoval.isPending;

  const createNavigationActions = useCallback((assignment: {
    id: EntityId | string;
    agileRoleId: EntityId;
    structureId: EntityId;
    structureType: string;
  }): SelectionActionOption[] => {
    const structureKind: EntityListNavigationKind = assignment.structureType === 'Tribe'
      ? 'tribe'
      : assignment.structureType === 'Squad'
        ? 'squad'
        : assignment.structureType === 'Chapter'
          ? 'chapter'
          : 'guild';
    const structureReadPermission = {
      tribe: 'AgileTribe.Read',
      squad: 'AgileSquad.Read',
      chapter: 'AgileChapter.Read',
      guild: 'AgileGuild.Read',
    } as const;
    const navigateTo = (kind: EntityListNavigationKind, id: EntityId) => {
      const destination = entityListNavigation(entityNavigationTarget(kind, id));
      navigate(destination.to, { state: destination.state });
    };

    return [
      ...(resourcePermissions?.includes('AgileRole.Read') ? [{
        id: `navigate-agile-role-${assignment.id}`,
        label: 'Ver Rol Agile',
        icon: <ExternalLink className="size-4" />,
        minSelections: 0,
        onClick: () => navigateTo('agileRole', assignment.agileRoleId),
      }] : []),
      ...(resourcePermissions?.includes(structureReadPermission[structureKind]) ? [{
        id: `navigate-structure-${assignment.id}`,
        label: `Ver ${assignment.structureType}`,
        icon: <ExternalLink className="size-4" />,
        minSelections: 0,
        onClick: () => navigateTo(structureKind, assignment.structureId),
      }] : []),
    ];
  }, [navigate, resourcePermissions]);

  const persistedItems = assignmentsQuery.assignments;
  const filteredDraftItems = useMemo(
    () => filterPersonAgileAssignments(formData.agileRoleAssignments, searchQuery),
    [formData.agileRoleAssignments, searchQuery],
  );
  const filteredPersistedItems = useMemo(
    () => filterPersonAgileAssignments(persistedItems, searchQuery),
    [persistedItems, searchQuery],
  );

  const existingDrafts = useMemo(() => {
    if (isCreate) {
      return formData.agileRoleAssignments;
    }
    return persistedItems.map(toDraft);
  }, [isCreate, formData.agileRoleAssignments, persistedItems]);

  const handleAddDraft = useCallback(
    (assignment: PersonAgileRoleAssignmentDraft) => {
      setFormData((prev) => ({
        ...prev,
        agileRoleAssignments: [...prev.agileRoleAssignments, assignment],
      }));
    },
    [setFormData],
  );

  const handleRemoveDraft = useCallback(
    (clientId: string) => {
      setFormData((prev) => ({
        ...prev,
        agileRoleAssignments: prev.agileRoleAssignments.filter(
          (item) => item.clientId !== clientId,
        ),
      }));
    },
    [setFormData],
  );

  const handleModalSubmit = useCallback(
    async (input: PersonAgileAssignmentInput): Promise<boolean> => {
      if (isCreate) {
        const draft = inputToDraft(input);
        handleAddDraft(draft);
        return true;
      }
      const existingAssignmentIds = new Set(persistedItems.map(item => String(item.id)));
      const operation = async () => {
        const created = await createAssignment.mutateAsync(input);
        const projected = await waitForQueryProjection<{ items: PersonAgileRoleAssignmentItem[] }>({
          queryClient,
          queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.byPerson(String(personId ?? '')),
          predicate: data => Boolean(data?.items.some(item =>
            !existingAssignmentIds.has(String(item.id))
            && String(item.structureId) === String(input.structure.id)
            && String(item.agileRoleId) === String(input.role.id))),
        });
        if (personId) void queryClient.invalidateQueries({ queryKey: listKey(String(personId)) });
        return { created, projected };
      };
      const result = await notifyPromise(operation(), {
        loading: 'Registrando la asignación Agile…',
        success: ({ created, projected }) => projected
          ? 'La asignación Agile se creó correctamente.'
          : personAgileAssignmentCreatedMessage(created),
        errorMessage: 'No se pudo registrar la asignación Agile',
      }, { duration: 7000 });
      return result !== false;
    },
    [isCreate, handleAddDraft, createAssignment, notifyPromise, persistedItems, personId, queryClient],
  );

  const handleRemovePersisted = useCallback(
    async (assignment: PersonAgileRoleAssignmentItem) => {
      if ((assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork)) {
        notifyError('La asignación tiene una operación gobernada en curso. Espere su finalización antes de retirarla.', 'Cambio en curso');
        return;
      }
      const operation = `RemoveAgileAssignmentIn${assignment.structureType}`;
      const reasonPolicy = agileOperationReasonPolicy(actionPolicy.data, 'Person', operation);
      if (!reasonPolicy) {
        notifyError('No se pudo consultar la política de Motivo. Intentá nuevamente.', 'Política no disponible');
        return;
      }
      const deleteDecision = agileActionPolicyDecision(actionPolicy.data, 'Person', operation);
      const removalMessage = deleteDecision.requiresApproval
        ? `Se solicitará retirar ${assignment.agileRoleName} de ${assignment.structureName}. Requiere ${deleteDecision.requiredApprovalCount} aprobación(es) y los accesos seguirán efectivos hasta que el Worker aplique la tarea.`
        : `Se solicitará retirar ${assignment.agileRoleName} de ${assignment.structureName}. Los accesos seguirán efectivos hasta que el Worker aplique la tarea.`;
      const reason = await requestAgileActionReason(
        removalMessage,
        'Retirar asignación Agile', 'Retirar', reasonPolicy, 'danger',
      );
      if (reason === null) return;

      try {
        await notifyPromise(removeAssignment.mutateAsync({ assignment, reason }), {
          loading: 'Registrando el retiro de la asignación Agile…',
          success: deleteDecision.requiresApproval
            ? 'Se solicitó la aprobación para retirar la asignación. La asignación y sus accesos siguen efectivos.'
            : 'La solicitud de retiro fue enviada al Worker. La asignación y sus accesos siguen efectivos hasta que termine la tarea.',
          errorMessage: 'No se pudo retirar la asignación Agile',
        }, { duration: 7000 });
      } catch {
        // notifyPromise ya presentó el error autoritativo.
      }
    },
    [actionPolicy.data, notifyPromise, removeAssignment],
  );

  const handleRetryRemoval = useCallback(async (assignment: PersonAgileRoleAssignmentItem) => {
    if (!assignment.executionQueueItemId) return;
    if (!generalReasonMode) return;
    const taskId = String(assignment.executionQueueItemId);
    const operationReason = await confirmOperationReason('edit', {
      mode: generalReasonMode, requiredByApproval: false,
    }, retryDraft?.taskId === taskId ? retryDraft.reason : '',
    value => setRetryDraft({ taskId, reason: value }), {
      title: 'Reintentar retiro', confirmLabel: 'Reintentar',
      cancelLabel: 'Volver',
      message:
      `Se reintentará la tarea de retiro de ${assignment.agileRoleName} en ${assignment.structureName}.`,
    });
    if (operationReason === null) return;
    try {
      const result = await notifyPromise(
        retryRemoval.mutateAsync({ taskId: assignment.executionQueueItemId, operationReason }),
        {
          loading: 'Preparando el reintento del retiro…',
          success: 'La tarea de retiro quedó preparada para un nuevo intento del Worker.',
          errorMessage: 'No se pudo reintentar el retiro',
        },
      );
      if (result !== false) setRetryDraft(null);
    } catch {
      // notifyPromise ya presentó el error autoritativo.
    }
  }, [generalReasonMode, notifyPromise, retryDraft, retryRemoval]);

  const isAddDisabled = disabled || (!isEditing && !isCreate) || isBusy;

  return (
    <>
      <AssignmentSectionLayout
        title="Administración Ágil"
        subtitle={`Participación en estructuras transversales ágiles y roles gobernados de la Identidad.`}
        className="h-full min-h-0 flex-1 overflow-hidden"
        isBusy={!isCreate && (assignmentsQuery.isLoading || isBusy)}
        headerRight={canAssignAgile && (
          <Button
            type="button"
            variant="ghost"
            size="xs"
            onClick={() => setIsModalOpen(true)}
            disabled={isAddDisabled}
            className="shrink-0 px-3 gap-1.5 pr-4 pl-3"
            title="Crear asignación gobernada"
            aria-label="Crear asignación gobernada"
          >
            <Plus size={15} />
            <span>Asignar estructura Ágil</span>
          </Button>
        )}
        controls={
          <SelectorSearchInput
            value={searchQuery}
            onChange={setSearchQuery}
            onClear={() => setSearchQuery('')}
            placeholder="Filtrar por estructura, rol o código..."
          />
        }
      >
        {isCreate ? (
          <PersonAssignmentList
            label="Vigentes"
            items={filteredDraftItems}
            getItemKey={(item) => item.clientId}
            estimateSize={50}
            minHeight="auto"
            maxHeight="auto"
            emptyMessage={
              isSearching
                ? 'Sin asignaciones ágiles coincidentes con la búsqueda.'
                : 'Sin asignaciones ágiles iniciales.'
            }
            renderItem={(assignment) => {
              const dateSubtitle = [
                assignment.validFrom ? `Desde: ${formatDateTime(assignment.validFrom, displayTimeZone)}` : null,
                assignment.validTo ? `Hasta: ${formatDateTime(assignment.validTo, displayTimeZone)}` : null,
              ]
                .filter(Boolean)
                .join(' · ') || 'Sin vencimiento';

              const title = [
                assignment.structureType,
                assignment.structureName,
              ].filter(Boolean).join(' · ') || 'Estructura ágil';

              const subtitle = [
                assignment.agileRoleName,
                assignment.assignmentMode,
                dateSubtitle,
              ].filter(Boolean).join(' · ');

              const rowActions: SelectionActionOption[] = [
                ...createNavigationActions({ ...assignment, id: assignment.clientId }),
                ...(!disabled ? [
                  {
                    id: `remove-${assignment.clientId}`,
                    label: 'Remover',
                    icon: <Trash2 className="size-4 text-rose-500" />,
                    variant: 'danger' as const,
                    minSelections: 0,
                    onClick: () => {
                      handleRemoveDraft(assignment.clientId);
                    },
                  },
                ] : []),
              ];

              const action = rowActions.length > 0 ? (
                <ActionContextMenu
                  actions={rowActions}
                  selectedCount={1}
                  align="end"
                  side="bottom"
                  icon={<MoreHorizontal className="size-4 shrink-0" />}
                />
              ) : null;

              return (
                <PersonAssignmentRow
                  key={assignment.clientId}
                  id={assignment.clientId}
                  title={title}
                  subtitle={subtitle}
                  status="Activo"
                  source="Manual"
                  disabled={disabled}
                  allowActionWhenDisabled
                  action={action}
                />
              );
            }}
          />
        ) : (() => {
          const partitioned = partitionTemporalRelations(
            filteredPersistedItems,
            item => classifyAgileAssignmentBucket(item),
          );
          const renderPersistedItem = (assignment: PersonAgileRoleAssignmentItem) => {
            const deletionPending = Boolean(
              assignment.removalRequestedAt && !assignment.removalCompletedAt,
            );
            const closedRemovalLabel = agileAssignmentClosedRemovalLabel(assignment);
            const governedWorkActive = (assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork);
            const canRetryRemoval = deletionPending && Boolean(assignment.executionQueueItemId)
              && assignment.executionQueueItemStatus === 'Failed'
              && !(assignment.governedOperations ?? []).some(operation =>
                operation.taskId !== assignment.executionQueueItemId && hasActiveGovernedOperationWork(operation));
            const historical = classifyAgileAssignmentBucket(assignment) === 'history';
            const dateSubtitle = `${formatDateTime(assignment.validFrom, displayTimeZone)} → ${formatDateTime(assignment.validTo, displayTimeZone)}`;

            const title = [
              assignment.structureType,
              assignment.structureName,
            ].filter(Boolean).join(' · ') || 'Estructura ágil';

            const subtitle = [
              assignment.agileRoleName,
              assignment.assignmentMode,
              dateSubtitle,
              agileAssignmentEffectiveDetails(assignment, displayTimeZone),
              !historical && exclusionSummary(String(assignment.id)),
            ].filter(Boolean).join(' · ');

            const isClosed =
              assignment.status?.toLowerCase() === 'removido' ||
              assignment.status?.toLowerCase() === 'removed' ||
              assignment.status?.toLowerCase() === 'cancelled' ||
              assignment.status?.toLowerCase() === 'cancelado' ||
              assignment.status?.toLowerCase() === 'inactivo' ||
              assignment.status?.toLowerCase() === 'inactive';

            const future = Boolean(assignment.validFrom && Date.parse(assignment.validFrom) > Date.now());
            const expired = Boolean(assignment.validTo && Date.parse(assignment.validTo) <= Date.now());
            const statusText = isClosed ? 'Inactivo' : agileAssignmentDisplayStatus(assignment);

            const isInactive = disabled || !isEditing;
            const canRemove = resourcePermissions?.includes(`Person.RemoveAgileAssignmentIn${assignment.structureType}`) === true;
            const canExtend = resourcePermissions?.includes(`Person.ExtendAgileAssignmentIn${assignment.structureType}`) === true;
            const isThisItemRemoving = removeAssignment.removingAssignmentId === assignment.id;
            const navigationActions = createNavigationActions(assignment);
            const rowActions: SelectionActionOption[] = [
              ...navigationActions,
              ...(historical && personId ? [{
                id: 'exclusion-history', label: 'Historial de exclusiones', icon: <ShieldMinus className="size-4" />, minSelections: 0,
                onClick: () => setEditor({ history: true, title: [title, subtitle].join(' / '), context: {
                  personId, assignmentId: String(assignment.id), origin: assignment.structureType } }),
              }] : canManageExclusions && !isClosed && !expired && personId && ['Active', 'Activo', 'Temporal'].includes(assignment.status) ? [{
                id: 'exclusions', label: 'Exclusiones', icon: <ShieldMinus className="size-4" />, minSelections: 0,
                disabled: deletionPending || isBusy || assignment.governedOperations?.some(x => x.status === 'Running' || !x.applied && x.isPending),
                onClick: () => setEditor({ readOnly: isInactive, title: [title, subtitle].join(' / '), context: {
                  personId, assignmentId: String(assignment.id), origin: assignment.structureType } }),
              }] : []),
              ...(canRemove && !isClosed && !isInactive ? [
                {
                  id: `remove-${assignment.id}`,
                  label: 'Remover',
                  icon: <Trash2 className="size-4 text-rose-500" />,
                  variant: 'danger' as const,
                  disabled: isBusy || deletionPending || governedWorkActive || isThisItemRemoving,
                  minSelections: 0,
                  onClick: () => {
                    void handleRemovePersisted(assignment);
                  },
                },
              ] : []),
            ];

            if (!isInactive) {
              const proposal = assignment.governedOperations?.find(x => !x.applied && x.isPending && x.status !== 'Running');
              if (proposal && canRemove) rowActions.unshift({
                id: `cancel-proposal-${assignment.id}`, label: 'Cancelar cambio planificado',
                icon: <XCircle className="size-4" />,
                minSelections: 0, disabled: isBusy,
                onClick: () => setPlan({ assignment, action: 'cancelproposal', taskId: proposal.taskId })
              });
              if (!isClosed && !expired && !governedWorkActive && !deletionPending && ['Activo', 'Active'].includes(assignment.status)) {
                const actions: { action: AgilePlanAction; label: string }[] = [];
                if (canRemove) actions.push({ action: 'close', label: 'Finalizar en fecha y hora' });
                if (canExtend && assignment.validTo) actions.push({ action: 'cancelclosure', label: 'Cancelar finalización' });
                rowActions.unshift(...actions.map(({ action, label }) => ({
                  id: `${action}-${assignment.id}`, label,
                  icon: action === 'close'
                    ? <CircleStop className="size-4" />
                    : <CalendarX className="size-4" />,
                  minSelections: 0, disabled: isBusy || !assignment.rowVersion,
                  onClick: () => setPlan({ assignment, action })
                })));
              }

              if ((canExtend || canRemove) && canEditAgileAssignmentValidity(assignment)) rowActions.unshift({
                id: `edit-validity-${assignment.id}`, label: 'Editar vigencia',
                icon: <CalendarX className="size-4" />, minSelections: 0, disabled: isBusy,
                onClick: () => setPlan({ assignment, action: 'editvalidity' }),
              });

              if (canRetryRemoval && canRemove) {
                rowActions.push({
                  id: `retry-${assignment.id}`,
                  label: 'Reintentar retiro',
                  icon: <RefreshCw className="size-4" />,
                  minSelections: 0,
                  disabled: isBusy,
                  onClick: () => { void handleRetryRemoval(assignment); },
                });
              }
            }

            if (canRemove && (!isInactive || canCancelPlans) && future && !isClosed && !expired
              && !governedWorkActive && !deletionPending && ['Activo', 'Active'].includes(assignment.status)) {
              rowActions.unshift({
                id: `cancel-${assignment.id}`, label: 'Cancelar asignación futura',
                icon: <CalendarX className="size-4" />, minSelections: 0,
                disabled: isBusy || !assignment.rowVersion,
                onClick: () => setPlan({ assignment, action: 'cancel' }),
              });
            }

            const action =
              rowActions.length > 0 ? (
                <ActionContextMenu
                  actions={rowActions}
                  selectedCount={1}
                  align="end"
                  side="bottom"
                  icon={<MoreHorizontal className="size-4 shrink-0" />}
                />
              ) : null;
            const pendingRowActions = rowActions.filter(option =>
              navigationActions.some(navigation => navigation.id === option.id)
              || option.id === 'exclusions'
              || option.id === 'exclusion-history'
              || option.id.startsWith('retry-')
              || option.id.startsWith('cancel-proposal-'));
            const pendingAction = pendingRowActions.length > 0 ? (
              <ActionContextMenu
                actions={pendingRowActions}
                selectedCount={1}
                align="end"
                side="bottom"
                icon={<MoreHorizontal className="size-4 shrink-0" />}
              />
            ) : null;

            return (
              <PersonAssignmentRow
                key={String(assignment.id)}
                id={String(assignment.id)}
                title={title}
                subtitle={subtitle}
                status={closedRemovalLabel ?? statusText}
                source="Manual"
                deletionPending={(deletionPending && !closedRemovalLabel) || isThisItemRemoving}
                governedOperation={assignment.governedOperations?.[0]}
                relatedOperations={historical ? undefined : exclusionOperations(String(assignment.id))}
                disabled={(disabled || !isEditing) && !(canCancelPlans && future) || isThisItemRemoving}
                allowActionWhenDisabled
                action={action}
                pendingAction={pendingAction}
              />
            );
          };

          return (
            <Tabs<TemporalRelationBucket>
              defaultValue="current"
              ariaLabel="Asignaciones ágiles por vigencia"
              className="flex min-h-0 flex-1 flex-col"
              headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
              contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
              tabClassName="px-0"
            >
              <Tab name="current" label="Vigentes">
                <PersonAssignmentList
                  label="Vigentes"
                  items={partitioned.current}
                  isLoading={assignmentsQuery.isLoading}
                  loadingMessage="Cargando asignaciones ágiles..."
                  getItemKey={(item) => String(item.id)}
                  estimateSize={50}
                  minHeight="auto"
                  maxHeight="auto"
                  emptyMessage={isSearching ? 'Sin asignaciones ágiles vigentes coincidentes con la búsqueda.' : 'No hay asignaciones ágiles vigentes.'}
                  renderItem={renderPersistedItem}
                />
              </Tab>
              <Tab name="scheduled" label="Programados">
                <PersonAssignmentList
                  label="Programados"
                  items={partitioned.scheduled}
                  isLoading={assignmentsQuery.isLoading}
                  loadingMessage="Cargando asignaciones ágiles..."
                  getItemKey={(item) => String(item.id)}
                  estimateSize={50}
                  minHeight="auto"
                  maxHeight="auto"
                  emptyMessage={isSearching ? 'Sin asignaciones ágiles programadas coincidentes con la búsqueda.' : 'No hay asignaciones ágiles programadas.'}
                  renderItem={renderPersistedItem}
                />
              </Tab>
              <Tab name="history" label="Historial">
                <PersonAssignmentList
                  label="Historial"
                  items={partitioned.history}
                  isLoading={assignmentsQuery.isLoading}
                  loadingMessage="Cargando asignaciones ágiles..."
                  getItemKey={(item) => String(item.id)}
                  estimateSize={50}
                  minHeight="auto"
                  maxHeight="auto"
                  emptyMessage={isSearching ? 'Sin asignaciones ágiles históricas coincidentes con la búsqueda.' : 'No hay asignaciones ágiles históricas.'}
                  renderItem={renderPersistedItem}
                />
              </Tab>
            </Tabs>
          );
        })()}
      </AssignmentSectionLayout>

      {editor && <ExclusionEditor editor={editor} canManage={canManageExclusions} onClose={() => setEditor(undefined)} />}
      <PersonAgileAssignmentModal
        personId={personId}
        open={isModalOpen}
        onClose={() => { accountReview.clear(); setIsModalOpen(false); }}
        onReviewAccounts={personId ? async input =>
          accountReview.review(await previewAgileAssignmentAccounts(inputToCreatePayload(String(personId), input))) : undefined}
        accountResolutionSummary={accountReview.describe}
        accountResolutionDirty={accountReview.hasChanges}
        accountStepView={accountStepView}
        accountReviewControl={<LogicalAccountReviewButton visible={accountReview.hasReviewedAccounts} disabled={createAssignment.isPending} onReview={accountReview.reconsider} />}
        existingAssignments={existingDrafts}
        isSubmitting={createAssignment.isPending}
        persisted={!isCreate}
        onSubmit={handleModalSubmit}
      />
      {plan && <PersonAgilePlanModal {...plan} exclusions={exclusionSummary(String(plan.assignment.id))} onClose={() => {
        if (personId) void queryClient.invalidateQueries({ queryKey: listKey(String(personId)) });
        setPlan(null);
      }} />}
    </>
  );
}

export default PersonAgileTab;
