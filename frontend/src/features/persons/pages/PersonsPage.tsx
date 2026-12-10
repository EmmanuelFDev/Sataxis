import { useCanExportReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { Users } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { PersonCreate } from '../form/components/PersonCreate';
import { PersonEditDetail } from '../form/components/PersonEdit';
import { PersonsTable, type PersonsTableActions } from '../shared/PersonsTable';
import { formatPersonFullName } from '../form/domain/personPresentation';
import type { Person } from '../domain/types/personTypes';

import { usePersonDelete } from '../form/hooks/usePersonDelete';
import { useGovernedPersonQuery } from '../hooks/useGovernedPersonQuery';
import { usePersonRouteSelection } from '../hooks/usePersonRouteSelection';
import { usePersonsQuery } from '../hooks/usePersonsQuery';
import { PersonAccessSynchronizationModal } from '../technical-access/components/PersonAccessSynchronizationModal';
import { useApplyPersonAccessModel } from '../technical-access/hooks/useApplyPersonAccessModel';
import { ReportExportAction } from '@/features/reports-catalog/components/ReportExportAction';
import { useReportExportRequest } from '@/features/reports-catalog/hooks/useReportExportRequest';
import { personListColumns } from '@/features/reports-catalog/report-columns/personListColumns';
import { evaluateReportExportCapabilities } from '@/features/reports-catalog/reportExportCapacity';
import { usePersonPermissions } from '../domain/usePersonPermissions';

export interface PersonsPageProps {
  pageSize?: number;
}

export function PersonsPage({ pageSize = 10 }: PersonsPageProps = {}) {
  const permissions = usePersonPermissions();
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar identidades.</p></PageContainer>;
  }
  return <PersonsCatalog pageSize={pageSize} permissions={permissions} />;
}

function PersonsCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof usePersonPermissions>;
}) {
  const location = useLocation();
  const requestedPersonTab = (location.state as { personTab?: unknown } | null)?.personTab === 'accounts'
    ? 'accounts' as const
    : undefined;
  const modalManager = useModalManager<Person>();
  const {
    navigation,
    selectPerson: selectPersonRoute,
    replaceSelection,
    clearSelection,
  } = usePersonRouteSelection();
  const currentManagerRef = useRef(modalManager);
  currentManagerRef.current = modalManager;
  const currentNavigationRef = useRef({ navigation, selectPersonRoute, replaceSelection });
  currentNavigationRef.current = { navigation, selectPersonRoute, replaceSelection };
  const setPersonEditing = useCallback((id: Person['id'], editing: boolean) => {
    const current = currentManagerRef.current;
    if (!current.isOpen || current.isCreating || String(current.selectedId) !== String(id)) return;
    current.setIsEditing(editing);
    if (String(currentNavigationRef.current.navigation.id) !== String(id)) return;
    currentNavigationRef.current.replaceSelection(String(id), editing ? 'edit' : 'view');
  }, []);
  const personsQuery = usePersonsQuery({
    initialPageSize: pageSize,
  });
  const selectedPersonQuery = useGovernedPersonQuery(modalManager.selectedId);
  const accessModel = useApplyPersonAccessModel();
  const [accessModelPerson, setAccessModelPerson] = useState<Person | null>(null);
  const [exportFormat, setExportFormat] = useState('EXCEL');
  const reportExport = useReportExportRequest();
  const canExportReport = useCanExportReport('LIST_PERSONS');
  const exportColumns = useMemo(() => personListColumns.map(column => column.key), []);
  const exportCapabilities = useMemo(
    () => evaluateReportExportCapabilities(personsQuery.total, exportColumns.length),
    [exportColumns.length, personsQuery.total],
  );

  useModalSelection({
    manager: modalManager,
    id: navigation.id,
    mode: navigation.mode === 'edit' && !permissions.edit && !modalManager.isEditing ? 'view' : navigation.mode,
    closeWhenUnselected: true,
    onRejected: () => {
      if (modalManager.selectedId === null) {
        clearSelection();
        return;
      }
      replaceSelection(
        String(modalManager.selectedId),
        modalManager.isEditing ? 'edit' : 'view',
      );
    },
  });

  useEffect(() => {
    if (selectedPersonQuery.data) modalManager.setSelectedItem(selectedPersonQuery.data);
  }, [modalManager.setSelectedItem, selectedPersonQuery.data]);

  useEffect(() => {
    if (!navigation.id) return;
    if (modalManager.isEditing) return;
    const missingPerson = selectedPersonQuery.isSuccess && !selectedPersonQuery.data;
    if (!missingPerson && !selectedPersonQuery.isError) return;
    void modalManager.closeModal(true);
    clearSelection();
  }, [
    clearSelection,
    modalManager,
    navigation.id,
    selectedPersonQuery.data,
    selectedPersonQuery.isError,
    selectedPersonQuery.isSuccess,
  ]);

  const handleClosePerson = useCallback(
    async (force = false) => {
      const closed = await modalManager.closeModal(force);
      if (closed) clearSelection();
      return closed;
    },
    [clearSelection, modalManager],
  );

  const selectPerson = useCallback((
    id: Person['id'],
    mode: 'view' | 'edit' = 'view',
    replace = false,
  ) => {
    const current = currentManagerRef.current;
    const route = currentNavigationRef.current;
    const keepsClosedSelection = !current.isOpen
      && route.navigation.id !== null
      && String(route.navigation.id) === String(id)
      && route.navigation.mode === mode;

    if (keepsClosedSelection) {
      return mode === 'edit'
        ? current.openEditById(id)
        : current.openViewById(id);
    }

    route.selectPersonRoute(id, mode, replace);
    return Promise.resolve(true);
  }, []);

  const navigationManager = useMemo(
    () => ({
      ...modalManager,
      openView: async (person: Person) => {
        selectPerson(person.id, 'view');
        return true;
      },
      openEdit: async (person: Person) => {
        selectPerson(person.id, 'edit');
        return true;
      },
      handleEdit: async (person: Person) => {
        selectPerson(person.id, 'edit');
        return true;
      },
      closeModal: handleClosePerson,
    }),
    [handleClosePerson, modalManager, selectPerson],
  );
  const deletion = usePersonDelete({
    onDeleted: () => void handleClosePerson(true),
  });

  const tableActions = useMemo<PersonsTableActions>(
    () => ({
      onView: (person) => selectPerson(person.id, 'view'),
      onEdit: permissions.edit ? (person) => selectPerson(person.id, 'edit') : undefined,
      onDelete: permissions.delete ? (person) => void deletion.handleDelete(person) : undefined,
      onApplyAccessModel: permissions.synchronize ? setAccessModelPerson : undefined,
      isDeleteDisabled: (person) =>
        person.deletionPending ||
        deletion.pendingId === person.id,
    }),
    [deletion, permissions.edit, permissions.delete, permissions.synchronize, selectPerson],
  );

  return (
    <PageContainer>
      <PersonsTable
        listQuery={personsQuery}
        pageHeader={
          <PageHeader
            title="Identidades"
            description="Administración integral de identidades, legajos, puestos, responsables y asignación de accesos."
            icon={
              <UserCardIconBadge
                icon={<Users size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        actions={tableActions}
        breadcrumbActionsSlot={canExportReport ? (
          <ReportExportAction
            format={exportFormat}
            capabilities={exportCapabilities}
            disabled={personsQuery.loading || personsQuery.total === 0}
            pending={reportExport.exporting}
            onFormatChange={setExportFormat}
            onExport={() => reportExport.exportReport({
              reportCode: 'LIST_PERSONS',
              title: 'Listado de Identidades',
              format: exportFormat,
              selectedColumns: exportColumns,
              filters: personsQuery.reportContext,
            })}
          />
        ) : undefined}
        manager={navigationManager}
        onSelect={(person) => {
          if (person) selectPerson(person.id, 'view');
        }}
        onRowClick={(person) => {
          void selectPerson(person.id, 'view');
          return false;
        }}
        createAction={permissions.create ? {
          label: 'Crear',
          tooltip: 'Crear nueva identidad',
        } : undefined}
        createSlot={permissions.create ? (
          <PersonCreate
            onCancel={() => void handleClosePerson()}
            onCreated={() => void handleClosePerson(true)}
          />
        ) : undefined}
        editSlot={(item) => {
          const targetId = modalManager.selectedId ?? item?.id;
          if (!targetId) return null;
          return (
            <PersonEditDetail
              key={String(targetId)}
              id={targetId}
              initialTab={requestedPersonTab}
              query={selectedPersonQuery}
              isEditing={modalManager.isEditing}
              onIsEditingChange={(editing) => {
                setPersonEditing(targetId, editing);
              }}
              onSaved={async () => {
                await handleClosePerson(true);
              }}
              onDelete={permissions.delete
                ? () => void deletion.handleDelete(item ?? ({ id: targetId } as Person))
                : undefined}
            />
          );
        }}
      />
      <PersonAccessSynchronizationModal
        personId={accessModelPerson?.id ?? null}
        isOpen={Boolean(accessModelPerson)}
        onClose={() => setAccessModelPerson(null)}
        personName={accessModelPerson ? formatPersonFullName(accessModelPerson) : ''}
        isSubmitting={accessModel.isApplying}
        onConfirm={async (request) => accessModelPerson ? accessModel.applyAccessModel(accessModelPerson.id, request) : false}
      />
    </PageContainer>
  );
}


export default PersonsPage;
