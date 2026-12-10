import { useResourcePermission } from '@/features/auth/AuthContext';
import type { Dispatch, SetStateAction } from 'react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { AgileStructureRoleConfigurationsTab } from '../../../role-configurations/components/AgileStructureRoleConfigurationsTab';
import type { AgileRoleConfigurationStructureReference } from '../../../role-configurations/domain/agileRoleConfiguration.types';
import { OwnedAgileStructureGeneralTab } from '../../shared/components/OwnedAgileStructureGeneralTab';
import { OwnedAgileStructureResponsiblesTab } from '../../shared/components/OwnedAgileStructureResponsiblesTab';
import type { ChapterFormValues } from '../domain/chapter.types';
import { ChapterAssignedPeopleTab } from './tabs/ChapterAssignedPeopleTab';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { Network } from 'lucide-react';

type ChapterFormTab = 'general' | 'responsibles' | 'configurations' | 'assigned-people';

export function ChapterForm({
  configurationContext,
  canManageConfigurations = false,
  governedOperations = [],
  pendingOperations,
  ...props
}: {
  values: ChapterFormValues;
  setValues: Dispatch<SetStateAction<ChapterFormValues>>;
  isEditing: boolean;
  errors: Record<string, string>;
  configurationContext?: AgileRoleConfigurationStructureReference;
  canManageConfigurations?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}) {
  const canReadAgileRoles = useResourcePermission('AgileRole.Read');
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col h-full">
      <FullscreenFormHeader title={props.values.name || 'Chapter'} description="Comunidad de especialidad y sus responsables." icon={<Network size={20} />} />
      <Tabs<ChapterFormTab>
        defaultValue="general"
        validationErrors={props.errors}
        errorFieldsByTab={{
          general: ['code', 'name', 'status', 'description'],
          responsibles: ['owner'],
          configurations: [],
          'assigned-people': [],
        }}
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="general" label="Datos generales">
          <div className="flex flex-col gap-4">
            <OwnedAgileStructureGeneralTab {...props} />
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </div>
        </Tab>
        <Tab name="responsibles" label="Responsables">
          <OwnedAgileStructureResponsiblesTab {...props} ownerLabel="Responsable del Chapter" />
        </Tab>
        {configurationContext && canReadAgileRoles && (
          <Tab name="configurations" label="Roles Agile">
            <AgileStructureRoleConfigurationsTab
              structure={configurationContext}
              canManage={canManageConfigurations}
            />
          </Tab>
        )}
        {configurationContext && (
          <Tab name="assigned-people" label="Asignaciones">
            <ChapterAssignedPeopleTab
              structure={configurationContext}
              canManage={props.isEditing}
            />
          </Tab>
        )}
      </Tabs>
    </div>
  );
}
