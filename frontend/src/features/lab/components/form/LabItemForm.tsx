import { CircleDot, Tag, Zap, User, Calendar } from 'lucide-react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { LabItemFormProps } from '../../types/labItem.types';
import { LabApprovalCardTab } from './tabs/LabApprovalCardTab';
import { LabConfigTab } from './tabs/LabConfigTab';
import { LabDetailsTab } from './tabs/LabDetailsTab';
import { LabDualTeamTab } from './tabs/LabDualTeamTab';
import { LabOrgUnitsTab } from './tabs/LabOrgUnitsTab';
import { LabOrgUnitTypesTab } from './tabs/LabOrgUnitTypesTab';
import { LabScrollMaskTab } from './tabs/LabScrollMaskTab';
import { LabSelectionActionsTab } from './tabs/LabSelectionActionsTab';
import { LabStreamingTextTab } from './tabs/LabStreamingTextTab';
import { LabTaskRowsTab } from './tabs/LabTaskRowsTab';
import { LabTeamTab } from './tabs/LabTeamTab';
import { LabThinkingTraceTab } from './tabs/LabThinkingTraceTab';
import { LabToolChipsTab } from './tabs/LabToolChipsTab';
import { LabDatePickersTab } from './tabs/LabDatePickersTab';
import { LabDashboardTab } from './tabs/LabDashboardTab';
import { LabEnterpriseComponentsTab } from './tabs/LabEnterpriseComponentsTab';
import { LabLinearIssuesTab } from './tabs/LabLinearIssuesTab';
import { LabTooltipsTab } from './tabs/LabTooltipsTab';
import { Pill } from '@/shared/ui/Pill/Pill';

export function LabItemForm({
  formData,
  setFormData,
  isEditing,
  itemId: _itemId,
  activeTab,
  onActiveTabChange,
}: LabItemFormProps) {

  const showProperties = false;

  return (
    <div className="flex flex-col flex-1 min-h-0 w-full h-full">
      {/* Header inputs estandarizados (fijos) */}
      <div className="flex flex-col gap-1.5 w-full shrink-0 mb-2" id="editableHeaderContainer">
        <input
          id="task-title-header"
          value={formData.title}
          disabled={!isEditing}
          onChange={(e) => setFormData((prev) => ({ ...prev, title: e.target.value }))}
          placeholder="Título de la tarea..."
          style={{
            fontSize: 'clamp(1.2rem, 2vw, 1.5rem)',
            fontWeight: 700,
            letterSpacing: '-0.03em',
            lineHeight: 1.1,
          }}
          className="w-full rounded-none text-primary-color bg-transparent border-none p-0 outline-none focus:outline-none focus:ring-0 disabled:opacity-100 disabled:cursor-default"
        />
        <textarea
          id="task-area-header"
          rows={1}
          value={formData.subtitle}
          disabled={!isEditing}
          onChange={(e) => setFormData((prev) => ({ ...prev, subtitle: e.target.value }))}
          placeholder="Subtítulo..."
          style={{
            fieldSizing: 'content',
            fontSize: '0.93rem',
            fontWeight: 400,
            lineHeight: 1.4,
          }}
          className="w-full resize-none min-h-[22px] max-h-[80px] rounded-none text-subtitle-color bg-transparent border-none p-0 outline-none focus:outline-none focus:ring-0 disabled:opacity-100 disabled:cursor-default"
        />
      </div>      {/* Metadata Properties Section (Status, Tag, Trigger, Owner, Created) */}
      {showProperties && (
        <div className="-mx-4 px-4 border-b border-t border-soft py-3.5 flex flex-col gap-4">
          {/* Status */}
          <div className="flex items-center text-sm">
            <div className="flex items-center gap-2.5 text-secondary-color w-32 shrink-0">
              <CircleDot className="w-4 h-4 text-primary-color" />
              <span>Status</span>
            </div>
            <div className="flex items-center">
              <Pill className="flex gap-1 px-2 bg-blue-50 text-blue-600 border border-blue-200/80">
                <span className="w-2 h-2 rounded-full bg-blue-500 animate-pulse" />
                Running
              </Pill>
            </div>
          </div>

          {/* Tag */}
          <div className="flex items-center text-sm">
            <div className="flex items-center gap-2.5 text-secondary-color w-32 shrink-0">
              <Tag className="w-4 h-4 text-primary-color" />
              <span>Tag</span>
            </div>
            <div className="flex items-center gap-1.5 flex-wrap">
              <Pill>
                Finance
              </Pill>
              <Pill>
                Contractor
              </Pill>
            </div>
          </div>

          {/* Trigger */}
          <div className="flex items-center text-sm">
            <div className="flex items-center gap-2.5 text-secondary-color w-32 shrink-0">
              <Zap className="w-4 h-4 text-primary-color" />
              <span>Trigger</span>
            </div>
            <div className="text-primary-color font-normal">
              On event
            </div>
          </div>

          {/* Owner */}
          <div className="flex items-center text-sm">
            <div className="flex items-center gap-2.5 text-secondary-color w-32 shrink-0">
              <User className="w-4 h-4 text-primary-color" />
              <span>Owner</span>
            </div>
            <div className="flex items-center gap-2">
              <div className="w-5 h-5 rounded-full bg-gradient-to-tr from-sky-500 to-indigo-600 text-white flex items-center justify-center text-[10px] font-semibold shadow-xs">
                SK
              </div>
              <span className="text-primary-color font-medium">Sharon Kim</span>
            </div>
          </div>

          {/* Created */}
          <div className="flex items-center text-sm">
            <div className="flex items-center gap-2.5 text-secondary-color w-32 shrink-0">
              <Calendar className="w-4 h-4 text-primary-color" />
              <span>Created</span>
            </div>
            <div className="text-primary-color font-normal">
              May 9, 2026
            </div>
          </div>
        </div>
      )}

      <Tabs value={activeTab} defaultValue="detalles" onValueChange={onActiveTabChange}>
        <Tab name="detalles" label="Detalles">
          <LabDetailsTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
          />
        </Tab>

        <Tab name="tooltips" label="Tooltips">
          <LabTooltipsTab />
        </Tab>

        <Tab name="equipo" label="Equipo">
          <LabTeamTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
          />
        </Tab>

        <Tab name="dual" label="Equipo - (Dual Selection)">
          <LabDualTeamTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
          />
        </Tab>

        <Tab name="org" label="Unidades Organizativas">
          <LabOrgUnitsTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
          />
        </Tab>

        <Tab name="org-types" label="Tipos de Unidad">
          <LabOrgUnitTypesTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
          />
        </Tab>

        <Tab name="thinking" label="Thinking Trace (AI)">
          <LabThinkingTraceTab />
        </Tab>

        <Tab name="toolchips" label="Tool Chips (Agent)">
          <LabToolChipsTab />
        </Tab>

        <Tab name="taskrows" label="Task Rows (Capsules/List)">
          <LabTaskRowsTab />
        </Tab>

        <Tab name="streaming" label="Streaming Text (AI)">
          <LabStreamingTextTab />
        </Tab>

        <Tab name="approval" label="Approval Card (HITL)">
          <LabApprovalCardTab />
        </Tab>

        <Tab name="scrollmask" label="Scroll Mask (Fade)">
          <LabScrollMaskTab />
        </Tab>

        <Tab name="selection" label="Selection Actions (Trigger Popover)">
          <LabSelectionActionsTab />
        </Tab>

        <Tab name="enterprise-ui" label="Nuevos Componentes (UI/UX)">
          <LabEnterpriseComponentsTab />
        </Tab>

        <Tab name="datepickers" label="DatePickers">
          <LabDatePickersTab />
        </Tab>

        <Tab name="dashboard" label="Dashboard (Widgets)">
          <LabDashboardTab />
        </Tab>

        <Tab name="linear-issues" label="Linear Issues (Demo)">
          <LabLinearIssuesTab />
        </Tab>

        <Tab name="config" label="Configuración">
          <LabConfigTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
          />
        </Tab>
      </Tabs>
    </div>
  );
}
