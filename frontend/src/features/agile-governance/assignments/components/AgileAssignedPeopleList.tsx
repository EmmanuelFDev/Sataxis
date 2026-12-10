import { StatusIndicatorPill } from '@/components/PriorityPill';
import { Button } from '@/components/ui/button';
import { useGrantedResourcePermissions } from '@/features/auth/AuthContext';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import type { EntityId } from '@/shared/entityId';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { ItemListOrEmpty } from '@/shared/ui/ItemListOrEmpty';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector/SelectorItemRow';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { AppWindow, CalendarDays, ExternalLink, MoreHorizontal, Plus, Trash2 } from 'lucide-react';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { useNavigate } from 'react-router-dom';
import { agileAssignmentClosedRemovalLabel, agileAssignmentDisplayStatus, canEditAgileAssignmentValidity } from '../domain/agileAssignmentDisplayStatus';
import { agileAssignmentDetails, agileAssignmentEffectiveDetails } from '../domain/agileAssignmentPresentation';

export interface AgileAssignedPeopleNavigation {
  pageSize: number;
  total: number;
  bucket: TemporalRelationBucket;
  changeBucket: (bucket: TemporalRelationBucket) => void;
  hasNextPage: boolean;
  isFetchingNextPage: boolean;
  fetchNextPage: () => Promise<void>;
  refresh: () => void;
}

export interface AgileAssignedPeopleListProps {
  items: PersonAgileRoleAssignmentItem[];
  navigation: AgileAssignedPeopleNavigation;
  isLoading?: boolean;
  refreshing?: boolean;
  error?: string | null;
  showStructure?: boolean;
  emptyMessage?: string;
  search: string;
  onSearchChange: (value: string) => void;
  title?: string;
  subtitle?: string;
  canAssign?: boolean;
  onAssign?: () => void;
  isBusy?: boolean;
  canManage?: boolean;
  pendingAssignmentId?: EntityId | null;
  onOpen?: (item: PersonAgileRoleAssignmentItem) => void;
  onEditValidity?: (item: PersonAgileRoleAssignmentItem) => void;
  onRemove?: (item: PersonAgileRoleAssignmentItem) => void;
}

export function AgileAssignedPeopleList({
  items,
  navigation,
  isLoading = false,
  refreshing = false,
  error,
  showStructure = false,
  emptyMessage = 'Esta estructura todavía no tiene asignaciones registradas.',
  search,
  onSearchChange,
  title = 'Asignaciones',
  subtitle = 'Consulta asignaciones vigentes, programadas y finalizadas.',
  canAssign = false,
  onAssign,
  isBusy = false,
  canManage = false,
  pendingAssignmentId = null,
  onOpen,
  onEditValidity,
  onRemove,
}: AgileAssignedPeopleListProps) {
  const navigate = useNavigate();
  const resourcePermissions = useGrantedResourcePermissions();
  const { data: systemTimeZone } = useSystemTimeZone();
  const displayTimeZone = systemTimeZone?.ianaId;
  const assignmentDetails = (item: PersonAgileRoleAssignmentItem) => agileAssignmentDetails(item, displayTimeZone);
  const isSearching = Boolean(search.trim());

  const renderAssignmentItem = (item: PersonAgileRoleAssignmentItem) => {
    const activeWork = (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
    const deletionPending = Boolean(item.removalRequestedAt && !item.removalCompletedAt);
    const pending = pendingAssignmentId === item.id;
    const normalizedStatus = item.status.trim().toLowerCase();
    const closed = ['removido', 'removed', 'cancelado', 'cancelled', 'inactive', 'inactivo']
      .includes(normalizedStatus);
    const actions: SelectionActionOption[] = [{
      id: `navigate-person-${item.personId}`,
      label: 'Ver Identidad',
      icon: <ExternalLink className="size-4" />,
      minSelections: 0,
      onClick: () => {
        const destination = entityListNavigation(entityNavigationTarget('person', item.personId));
        navigate(destination.to, { state: destination.state });
      },
    }];

    if (onOpen) {
      actions.push({
        id: `open-${item.id}`,
        label: 'Abrir',
        icon: <AppWindow className="size-4" />,
        minSelections: 0,
        onClick: () => onOpen(item),
      });
    }

    if (canManage && onEditValidity
      && (resourcePermissions?.includes(`Person.ExtendAgileAssignmentIn${item.structureType}`)
        || resourcePermissions?.includes(`Person.RemoveAgileAssignmentIn${item.structureType}`))
      && canEditAgileAssignmentValidity(item)) {
      actions.push({
        id: `edit-validity-${item.id}`, label: 'Editar vigencia', icon: <CalendarDays className="size-4" />,
        minSelections: 0, disabled: isBusy || pending, onClick: () => onEditValidity(item),
      });
    }

    if (canManage && onRemove && !closed && resourcePermissions?.includes(`Person.RemoveAgileAssignmentIn${item.structureType}`)) {
      actions.push({
        id: `remove-${item.id}`,
        label: 'Retirar',
        icon: <Trash2 className="size-4 text-rose-500" />,
        variant: 'danger' as const,
        minSelections: 0,
        disabled: isBusy || activeWork || deletionPending || pending,
        disabledTooltip: activeWork
          ? 'La asignación tiene una operación gobernada pendiente.'
          : undefined,
        onClick: () => onRemove(item),
      });
    }

    const operation = item.governedOperations?.[0];
    return (
      <SelectorItemRow
        item={{
          id: String(item.id),
          name: item.personName,
          secondaryText: [showStructure
            ? `${item.structureType} · ${item.structureName}`
            : item.agileRoleName,
          assignmentDetails(item), agileAssignmentEffectiveDetails(item, displayTimeZone)]
            .filter(Boolean)
            .join(' · '),
          statusIndicator: operation ? (
            <GovernedOperationStatusCell operations={item.governedOperations} />
          ) : item.status ? (
            <StatusIndicatorPill value={agileAssignmentDisplayStatus(item)} minimal={false} hideWhenActive />
          ) : undefined,
          rowTone: activeWork || deletionPending && !agileAssignmentClosedRemovalLabel(item) ? 'pending' : undefined,
        }}
        readOnly
        className={pending ? 'opacity-60' : undefined}
        action={actions.length > 0 ? (
          <ActionContextMenu
            actions={actions}
            selectedCount={1}
            align="end"
            side="bottom"
            title="Acciones de la asignación"
            icon={<MoreHorizontal className="size-4 shrink-0" />}
          />
        ) : undefined}
      />
    );
  };

  return (
    <AssignmentSectionLayout
      className="h-full min-h-0 flex-1 overflow-hidden"
      title={title}
      subtitle={`${subtitle}`}
      isBusy={isBusy}
      headerRight={onAssign ? (
        <Button
          type="button"
          variant="ghost"
          size="xs"
          className="shrink-0 gap-1.5 px-3"
          disabled={!canAssign || isBusy}
          title={canAssign ? 'Asignar identidad' : 'Active la edición para asignar una identidad'}
          onClick={onAssign}
        >
          <Plus size={15} />
          <span>Asignar identidad</span>
        </Button>
      ) : undefined}
      controls={<>
        <SelectorSearchInput
          value={search}
          onChange={onSearchChange}
          onClear={() => onSearchChange('')}
          placeholder="Buscar identidad asignada..."
          maxLength={400}
        />
        <RefreshButton onRefresh={navigation.refresh} loading={isLoading || refreshing} disabled={isBusy} />
      </>}
    >
      {error && <p role="alert" className="text-sm text-secondary-color">{error}</p>}
      <Tabs<TemporalRelationBucket>
        value={navigation.bucket}
        onValueChange={navigation.changeBucket}
        ariaLabel="Asignaciones por vigencia"
        className="flex min-h-0 flex-1 flex-col"
        headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
        contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
        tabClassName="px-0"
      >
        <Tab name="current" label="Vigentes">
          <ItemListOrEmpty
            label="Vigentes"
            items={navigation.bucket === 'current' ? items : []}
            isLoading={isLoading}
            loadingMessage="Cargando asignaciones..."
            emptyMessage={isSearching ? 'Sin asignaciones vigentes coincidentes con la búsqueda.' : emptyMessage}
            getItemKey={(item) => String(item.id)}
            minHeight="auto"
            maxHeight="auto"
            total={navigation.total}
            hasNextPage={navigation.hasNextPage}
            isFetchingNextPage={navigation.isFetchingNextPage}
            fetchNextPage={navigation.fetchNextPage}
            scrollResetKey={`${navigation.bucket}:${search}`}
            renderItem={renderAssignmentItem}
          />
        </Tab>
        <Tab name="scheduled" label="Programados">
          <ItemListOrEmpty
            label="Programados"
            items={navigation.bucket === 'scheduled' ? items : []}
            isLoading={isLoading}
            loadingMessage="Cargando asignaciones..."
            emptyMessage={isSearching ? 'Sin asignaciones programadas coincidentes con la búsqueda.' : 'No hay asignaciones programadas.'}
            getItemKey={(item) => String(item.id)}
            minHeight="auto"
            maxHeight="auto"
            total={navigation.total}
            hasNextPage={navigation.hasNextPage}
            isFetchingNextPage={navigation.isFetchingNextPage}
            fetchNextPage={navigation.fetchNextPage}
            scrollResetKey={`${navigation.bucket}:${search}`}
            renderItem={renderAssignmentItem}
          />
        </Tab>
        <Tab name="history" label="Historial">
          <ItemListOrEmpty
            label="Historial"
            items={navigation.bucket === 'history' ? items : []}
            isLoading={isLoading}
            loadingMessage="Cargando asignaciones..."
            emptyMessage={isSearching ? 'Sin asignaciones históricas coincidentes con la búsqueda.' : 'No hay asignaciones históricas.'}
            getItemKey={(item) => String(item.id)}
            minHeight="auto"
            maxHeight="auto"
            total={navigation.total}
            hasNextPage={navigation.hasNextPage}
            isFetchingNextPage={navigation.isFetchingNextPage}
            fetchNextPage={navigation.fetchNextPage}
            scrollResetKey={`${navigation.bucket}:${search}`}
            renderItem={renderAssignmentItem}
          />
        </Tab>
      </Tabs>
    </AssignmentSectionLayout>
  );
}
