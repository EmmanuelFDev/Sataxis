import React, { useState, useCallback, useMemo } from 'react';
import { ExternalLink, Plus, Trash2, MoreHorizontal } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { usePersonPermissions } from '../../domain/usePersonPermissions';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import type { LaborRoleOptionItem } from '@/features/labor-roles';
import type { EntityId } from '@/shared/entityId';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { usePersonLaborRoles } from '@/features/persons/hooks/person-organization/usePersonLaborRoles';
import { useAssignPersonLaborRole } from '@/features/persons/hooks/person-organization/useAssignPersonLaborRole';
import { useRemovePersonLaborRole } from '@/features/persons/hooks/person-organization/useRemovePersonLaborRole';
import type { PersonFormValues, PersonLaborRoleDraft } from '@/features/persons/form/domain/personFormTypes';
import { PersonAssignmentRow } from '@/features/persons/shared/PersonAssignmentRow';
import { PersonAssignmentList } from '@/features/persons/shared/PersonAssignmentList';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import {
  classifyAdditionalLaborRoleBucket,
  partitionTemporalRelations,
  type TemporalRelationBucket,
} from '@/shared/domain/temporalRelationBucket';
import { PersonAssignLaborRoleModal } from './PersonAssignLaborRoleModal';
import { useFormalLogicalAccountReview } from '../../organization/hooks/useFormalLogicalAccountReview';
import { LogicalAccountReviewButton, useFormalLogicalAccountStepView } from '../../organization/components/FormalLogicalAccountReview';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { useNavigate } from 'react-router-dom';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface PersonAdditionalLaborRolesSectionProps {
  personId?: EntityId | null;
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isCreate?: boolean;
  disabled?: boolean;
  enabled?: boolean;
}

function formatDateTime(raw: unknown, ianaTimeZone: string) {
  if (!raw) return 'Sin vencimiento';
  return formatUtcInSystemTimeZone(String(raw), ianaTimeZone);
}

export function PersonAdditionalLaborRolesSection({
  personId,
  formData,
  setFormData,
  isCreate = false,
  disabled = false,
  enabled = true,
}: PersonAdditionalLaborRolesSectionProps) {
  const navigate = useNavigate();
  const permissions = usePersonPermissions();
  const canReadLaborRole = useResourcePermission('LaborRole.Read');
  // Separación de responsabilidades:
  // 1. Hook de consulta (SRP: Read / Query)
  const laborRolesQuery = usePersonLaborRoles(personId, { enabled: !isCreate && enabled });
  // 2. Hook de asignación (SRP: Command / Mutation)
  const { assignLaborRole, isAssigning } = useAssignPersonLaborRole(personId);
  const accountReview = useFormalLogicalAccountReview();
  const accountStepView = useFormalLogicalAccountStepView({
    rows: accountReview.rows,
    previous: accountReview.previous,
    complete: accountReview.complete,
    step1Label: 'Rol laboral',
  });
  // 3. Hook de remoción (SRP: Command / Mutation)
  const { removeLaborRole, isRemoving } = useRemovePersonLaborRole(personId);

  const displayTimeZone = useDisplayTimeZone();

  // Control del modal de asignación y búsqueda
  const [isAssignModalOpen, setIsAssignModalOpen] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  const isSearching = Boolean(searchQuery.trim());

  // Handlers para modo creación inicial (en memoria)
  const handleAddLaborRoleDraft = useCallback(
    (role: LaborRoleOptionItem) => {
      const roleId = String(role.id);
      if (formData.laborRoleIds.includes(roleId)) return false;

      const draftItem: PersonLaborRoleDraft = {
        id: roleId,
        name: role.name,
        code: role.code,
      };

      setFormData((prev) => ({
        ...prev,
        laborRoleIds: [...prev.laborRoleIds, roleId],
        laborRoleDrafts: [
          ...(prev.laborRoleDrafts ?? []).filter((d) => d.id !== roleId),
          draftItem,
        ],
      }));
      return true;
    },
    [formData.laborRoleIds, setFormData],
  );

  const handleRemoveLaborRoleDraft = useCallback(
    (id: string) => {
      setFormData((prev) => ({
        ...prev,
        laborRoleIds: prev.laborRoleIds.filter((item) => item !== id),
        laborRoleDrafts: (prev.laborRoleDrafts ?? []).filter((item) => item.id !== id),
      }));
    },
    [setFormData],
  );

  // Handlers para modo detalle / edición (backend)
  const handleAssignLaborRolePersisted = useCallback(
    async (role: LaborRoleOptionItem) => {
      const success = await assignLaborRole(String(role.id), accountReview.review);
      if (success) accountReview.clear();
      return Boolean(success);
    },
    [assignLaborRole, accountReview],
  );

  const handleRemoveLaborRole = useCallback(
    async (assignmentId: EntityId) => {
      await removeLaborRole(assignmentId);
    },
    [removeLaborRole],
  );

  // Handler unificado para el modal según el modo de operación
  const handleModalSubmit = useCallback(
    async (role: LaborRoleOptionItem) => {
      if (isCreate) {
        return handleAddLaborRoleDraft(role);
      }
      return handleAssignLaborRolePersisted(role);
    },
    [isCreate, handleAddLaborRoleDraft, handleAssignLaborRolePersisted],
  );

  // Identificadores de roles laborales ya asignados (para excluir del selector del modal)
  const assignedLaborRoleIds = useMemo(() => {
    if (isCreate) {
      return formData.laborRoleIds;
    }
    return laborRolesQuery.assignments
      .filter((a) => a.normalizedStatus === 'Current')
      .map((a) => String(a.laborRoleId));
  }, [isCreate, formData.laborRoleIds, laborRolesQuery.assignments]);

  const draftRolesById = useMemo(
    () => new Map((formData.laborRoleDrafts ?? []).map((draft) => [draft.id, draft])),
    [formData.laborRoleDrafts],
  );

  // Filtrado de borradores según búsqueda
  const filteredDraftRoleIds = useMemo(() => {
    if (!searchQuery.trim()) return formData.laborRoleIds;
    const q = normalizeSearchText(searchQuery);
    return formData.laborRoleIds.filter((roleId) => {
      const opt = draftRolesById.get(roleId);
      if (!opt) return normalizeSearchText(roleId).includes(q);
      return (
        (opt.name && normalizeSearchText(opt.name).includes(q)) ||
        (opt.code && normalizeSearchText(opt.code).includes(q)) ||
        normalizeSearchText(roleId).includes(q)
      );
    });
  }, [formData.laborRoleIds, draftRolesById, searchQuery]);

  // Filtrado de asignaciones persistidas según búsqueda
  const filteredPersistedAssignments = useMemo(() => {
    if (!searchQuery.trim()) return laborRolesQuery.assignments;
    const q = normalizeSearchText(searchQuery);
    return laborRolesQuery.assignments.filter((assignment) => {
      const name = normalizeSearchText(assignment.laborRoleName);
      const code = normalizeSearchText(assignment.laborRoleCode);
      const id = normalizeSearchText(assignment.laborRoleId);
      return name.includes(q) || code.includes(q) || id.includes(q);
    });
  }, [laborRolesQuery.assignments, searchQuery]);

  const isBusy = !isCreate && (isAssigning || isRemoving || laborRolesQuery.isLoading);

  return (
    <>
      <AssignmentSectionLayout
        title="Administración de Roles laborales adicionales"
        subtitle="Asignaciones directas que complementan a los puestos."
        className="h-full min-h-0 flex-1 overflow-hidden"
        isBusy={isBusy}
        headerRight={permissions.addRole && !disabled && (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={() => setIsAssignModalOpen(true)}
            disabled={disabled || isBusy}
            title="Asignar rol laboral"
            aria-label="Asignar rol laboral"
            data-testid="open-assign-labor-role-modal-btn"
          >
            <Plus size={15} />
            <span>Asignar Rol Laboral</span>
          </Button>
        )}
        controls={
          <SelectorSearchInput
            value={searchQuery}
            onChange={setSearchQuery}
            onClear={() => setSearchQuery('')}
            placeholder="Filtrar roles laborales adicionales por código o nombre..."
          />
        }
      /* Controles anteriores inline conservados como referencia histórica
      controls={
        <>
          <div className="flex-1 min-w-0">
            <LaborRoleSelect
              value={selectedLaborRole?.id}
              selectedOption={selectedLaborRole}
              excludeIds={assignedLaborRoleIds}
              disabled={disabled || (!isCreate && isAssigning)}
              onChange={(_, opt) => setSelectedLaborRole(opt ?? null)}
            />
          </div>
          <Button
            type="button"
            variant="default"
            size="sm"
            onClick={handleAddClick}
            disabled={isAddDisabled}
            className="shrink-0 h-9 px-3 gap-1.5"
            title="Asignar rol laboral"
          >
            <Plus size={15} />
            <span>Agregar</span>
          </Button>
        </>
      }
      */
      >
        {/* Lista virtualizada de roles con cabecera "Asignados" */}
        {isCreate ? (
          <PersonAssignmentList
            label="Vigentes"
            items={filteredDraftRoleIds}
            getItemKey={(id) => id}
            estimateSize={50}
            minHeight="auto"
            maxHeight="auto"
            emptyMessage={
              isSearching
                ? 'Sin roles laborales adicionales coincidentes con la búsqueda.'
                : 'Sin roles laborales adicionales seleccionados.'
            }
            renderItem={(roleId) => {
              const rowActions: SelectionActionOption[] = [
                ...(canReadLaborRole ? [{
                  id: `navigate-${roleId}`,
                  label: 'Ver Rol laboral',
                  icon: <ExternalLink className="size-4" />,
                  minSelections: 0,
                  onClick: () => {
                    const destination = entityListNavigation(entityNavigationTarget('laborRole', roleId));
                    navigate(destination.to, { state: destination.state });
                  },
                }] : []),
                ...(!disabled ? [
                  {
                    id: `remove-${roleId}`,
                    label: 'Remover',
                    confirmationMode: 'dialog' as const,
                    icon: <Trash2 className="size-4 text-rose-500" />,
                    variant: 'danger' as const,
                    minSelections: 0,
                    onClick: () => {
                      handleRemoveLaborRoleDraft(roleId);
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

              const role = draftRolesById.get(roleId);
              const title = role?.name || `Rol laboral ${roleId}`;

              return (
                <PersonAssignmentRow
                  key={roleId}
                  id={roleId}
                  title={title}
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
            filteredPersistedAssignments,
            item => classifyAdditionalLaborRoleBucket(item),
          );
          const renderPersistedRole = (assignment: (typeof filteredPersistedAssignments)[number]) => {
            const deletionPending = Boolean(
              assignment.deletionPending || assignment.deletionTaskId,
            );
            const governedWorkActive = (assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork);
            const dateSubtitle = `${formatDateTime(assignment.validFrom, displayTimeZone)} → ${formatDateTime(assignment.validTo, displayTimeZone)}`;

            const title =
              assignment.laborRoleName || `Rol laboral ${assignment.laborRoleId}`;

            const isClosed = assignment.normalizedStatus === 'Closed';
            const statusText = isClosed ? 'Inactivo' : 'Activo';
            const isManual = Boolean(
              assignment.isDirect ||
              assignment.assignmentSource?.toLowerCase().includes('manual'),
            );
            const sourceText = isManual ? 'Manual' : assignment.assignmentSource;

            const rowActions: SelectionActionOption[] = [
              ...(canReadLaborRole ? [{
                id: `navigate-${assignment.laborRoleId}`,
                label: 'Ver Rol laboral',
                icon: <ExternalLink className="size-4" />,
                minSelections: 0,
                onClick: () => {
                  const destination = entityListNavigation(entityNavigationTarget('laborRole', assignment.laborRoleId));
                  navigate(destination.to, { state: destination.state });
                },
              }] : []),
              ...(!isClosed && !disabled && permissions.removeRole ? [
                {
                  id: 'remove-labor-role',
                  label: 'Remover',
                  icon: <Trash2 className="size-4 text-rose-500" />,
                  variant: 'danger' as const,
                  disabled: disabled || isRemoving || deletionPending || governedWorkActive,
                  disabledTooltip: governedWorkActive || deletionPending
                    ? 'El Rol laboral tiene una operación gobernada pendiente; todavía podés consultarlo.'
                    : undefined,
                  minSelections: 0,
                  onClick: () => {
                    void handleRemoveLaborRole(assignment.id);
                  },
                },
              ] : []),
            ];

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

            return (
              <PersonAssignmentRow
                key={String(assignment.id)}
                id={String(assignment.id)}
                title={title}
                subtitle={dateSubtitle}
                status={statusText}
                source={sourceText}
                deletionPending={deletionPending}
                governedOperation={assignment.governedOperations?.[0]}
                disabled={disabled || governedWorkActive}
                allowActionWhenDisabled
                validFrom={assignment.validFrom}
                validTo={assignment.validTo}
                action={action}
              />
            );
          };

          return (
            <Tabs<TemporalRelationBucket>
              defaultValue="current"
              ariaLabel="Roles laborales adicionales por vigencia"
              className="flex min-h-0 flex-1 flex-col"
              headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
              contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
              tabClassName="px-0"
            >
              <Tab name="current" label="Vigentes">
                <PersonAssignmentList
                  label="Vigentes"
                  items={partitioned.current}
                  isLoading={laborRolesQuery.isLoading}
                  loadingMessage="Cargando roles laborales adicionales..."
                  getItemKey={(item) => String(item.id)}
                  estimateSize={50}
                  minHeight="auto"
                  maxHeight="auto"
                  emptyMessage={isSearching ? 'Sin roles laborales vigentes coincidentes con la búsqueda.' : 'No hay roles laborales adicionales vigentes.'}
                  renderItem={renderPersistedRole}
                />
              </Tab>
              <Tab name="scheduled" label="Programados">
                <PersonAssignmentList
                  label="Programados"
                  items={partitioned.scheduled}
                  isLoading={laborRolesQuery.isLoading}
                  loadingMessage="Cargando roles laborales adicionales..."
                  getItemKey={(item) => String(item.id)}
                  estimateSize={50}
                  minHeight="auto"
                  maxHeight="auto"
                  emptyMessage={isSearching ? 'Sin roles laborales programados coincidentes con la búsqueda.' : 'No hay roles laborales adicionales programados.'}
                  renderItem={renderPersistedRole}
                />
              </Tab>
              <Tab name="history" label="Historial">
                <PersonAssignmentList
                  label="Historial"
                  items={partitioned.history}
                  isLoading={laborRolesQuery.isLoading}
                  loadingMessage="Cargando roles laborales adicionales..."
                  getItemKey={(item) => String(item.id)}
                  estimateSize={50}
                  minHeight="auto"
                  maxHeight="auto"
                  emptyMessage={isSearching ? 'Sin roles laborales históricos coincidentes con la búsqueda.' : 'No hay roles laborales adicionales históricos.'}
                  renderItem={renderPersistedRole}
                />
              </Tab>
            </Tabs>
          );
        })()}
      </AssignmentSectionLayout>

      {/* Modal autónomo de asignación de rol laboral */}
      <PersonAssignLaborRoleModal
        accountReviewControl={<LogicalAccountReviewButton visible={accountReview.hasReviewedAccounts} disabled={isAssigning} onReview={accountReview.reconsider} />}
        accountResolutionDirty={accountReview.hasChanges}
        accountStepView={accountStepView}
        open={isAssignModalOpen}
        onClose={() => { accountReview.clear(); setIsAssignModalOpen(false); }}
        disabled={disabled || isBusy}
        assignedLaborRoleIds={assignedLaborRoleIds}
        isSubmitting={isAssigning}
        onSubmit={handleModalSubmit}
      />
    </>
  );
}

export default PersonAdditionalLaborRolesSection;
