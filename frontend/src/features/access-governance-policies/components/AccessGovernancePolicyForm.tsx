import { useContext, useEffect, useState, type Dispatch, type SetStateAction } from 'react';
import { ShieldCheck } from 'lucide-react';
import { ApprovalPolicyFlowsEditor } from '@/features/approvals/ApprovalPolicyFlowsEditor';
import { useApprovalStructureLocks } from '@/features/approvals/useApprovalStructureLocks';
import { accessPolicyOperations } from '../domain/accessGovernancePolicyModel';
import { Input } from '@/components/ui/input';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Switch } from '@/shared/ui/Switch';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { AccessGovernancePolicyCatalogs } from '../hooks/useAccessGovernancePolicyCatalogs';
import type { AccessGovernancePolicyDraft } from '../domain/accessGovernancePolicyModel';
import { AccessGovernancePolicyScopeTab, scopeErrorFields } from './AccessGovernancePolicyScopeTab';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

interface AccessGovernancePolicyFormProps {
  draft: AccessGovernancePolicyDraft;
  setDraft: Dispatch<SetStateAction<AccessGovernancePolicyDraft>>;
  fieldErrors: Record<string, string>;
  catalogs: AccessGovernancePolicyCatalogs;
  disabled?: boolean;
  isCreate: boolean;
  policyId?: string;
  validationAttempt?: number;
  governedOperations?: readonly GovernedOperationSummary[];
  pendingOperations?: readonly GovernedOperationSummary[];
}

type AccessGovernancePolicyFormTab = 'general' | 'scope' | 'governance' | 'approval';

const ERROR_FIELDS_BY_TAB = {
  general: ['code', 'name', 'status'],
  scope: scopeErrorFields,
  governance: ['requiresEvidence'],
  approval: ['approvalLevels', 'requiredApprovalCount'],
} as const;

export function AccessGovernancePolicyForm({
  draft,
  setDraft,
  fieldErrors,
  catalogs,
  disabled = false,
  isCreate,
  policyId,
  validationAttempt,
  governedOperations = [],
  pendingOperations,
}: AccessGovernancePolicyFormProps) {
  const structureLocks = useApprovalStructureLocks('Access', policyId).data ?? [];
  const [activeTab, setActiveTab] = useState<AccessGovernancePolicyFormTab>('general');
  const [approvalValidationAttempt, setApprovalValidationAttempt] = useState(0);
  useEffect(() => {
    if (fieldErrors.approvalLevels) setApprovalValidationAttempt(current => current + 1);
  }, [fieldErrors.approvalLevels, validationAttempt]);
  const splitLayout = useContext(SplitLayoutContext);
  const isFullscreen = Boolean(splitLayout?.isNavigatedView || splitLayout?.isMaximized);
  const title = isCreate
    ? 'Alta de política de gobierno de acceso'
    : draft.name.trim() || 'Política de gobierno de acceso';
  const update = <K extends keyof AccessGovernancePolicyDraft>(key: K, value: AccessGovernancePolicyDraft[K]) => {
    setDraft(current => ({ ...current, [key]: value }));
  };

  return (
    <div className="flex flex-1 min-h-0 flex-col gap-3 w-full pt-0">
      {isFullscreen && (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={title}
            description="Define los requisitos de aprobación, justificación y evidencia para otorgar o revocar accesos."
            icon={<IconBadge icon={<ShieldCheck size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
          />
        </div>
      )}

      <Tabs
        value={activeTab}
        onValueChange={value => setActiveTab(value as AccessGovernancePolicyFormTab)}
        validationErrors={fieldErrors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        ariaLabel="Secciones de la política"
        className="min-h-0"
        contentClassName="overflow-hidden"
      >
        <Tab name="general" label="Datos generales">
          <FormLayout className="flex-1 min-h-0 overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar">
            <FormLayout.Section cols={2}>
              <FormLayout.Item label="Código" required htmlFor="access-policy-code" error={fieldErrors.code}>
                <Input
                  id="access-policy-code"
                  maxLength={128}
                  value={draft.code}
                  error={fieldErrors.code}
                  disabled={disabled}
                  onChange={event => update('code', event.target.value)}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Nombre" required htmlFor="access-policy-name" error={fieldErrors.name}>
                <Input
                  id="access-policy-name"
                  maxLength={256}
                  value={draft.name}
                  error={fieldErrors.name}
                  disabled={disabled}
                  onChange={event => update('name', event.target.value)}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Estado" htmlFor="access-policy-status" error={fieldErrors.status}>
                <CustomSelect
                  name="access-policy-status"
                  size="full"
                  value={draft.status}
                  disabled={disabled}
                  options={[
                    { value: 'Active', label: 'Activa' },
                    { value: 'Inactive', label: 'Inactiva' },
                  ]}
                  onChange={event => update('status', event.target.value as AccessGovernancePolicyDraft['status'])}
                />
              </FormLayout.Item>
            </FormLayout.Section>
            <OperationalAlerts
              governedOperations={governedOperations}
              pendingOperations={pendingOperations}
            />
          </FormLayout>
        </Tab>

        <Tab name="scope" label="Alcance">
          <AccessGovernancePolicyScopeTab
            draft={draft}
            setDraft={setDraft}
            fieldErrors={fieldErrors}
            catalogs={catalogs}
            disabled={disabled}
          />
        </Tab>

        <Tab name="governance" label="Gobierno">
          <FormLayout className="flex-1 min-h-0 overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar">
            <FormLayout.Section title="Requisitos de gobierno">
              <FormLayout.Item>
                <Switch
                  label="Requiere aprobación"
                  description="La solicitud deberá ser aprobada por los niveles configurados antes de ejecutarse."
                  checked={draft.requiredApprovalCount > 0}
                  disabled={disabled || structureLocks.length > 0}
                  onCheckedChange={checked => setDraft(current => ({
                    ...current,
                    requiredApprovalCount: checked ? 1 : 0,
                    approvalLevels: checked ? [{ userId: null, groupId: null, label: '' }] : [],
                    flows: undefined,
                  }))}
                />
              </FormLayout.Item>
              <FormLayout.Item error={fieldErrors.requiresEvidence}>
                <Switch
                  label="Requiere evidencia"
                  description="La ejecución deberá adjuntar evidencia del resultado."
                  checked={draft.requiresEvidence}
                  disabled={disabled}
                  onCheckedChange={checked => update('requiresEvidence', checked)}
                />
              </FormLayout.Item>
            </FormLayout.Section>
            <p className="text-sm text-secondary-color">Las operaciones que requieren aprobación deben contar con un Motivo antes de iniciarla.</p>
          </FormLayout>
        </Tab>
        <Tab name="approval" label="Aprobación" hidden={draft.requiredApprovalCount === 0}>
          <FormLayout className="flex-1 min-h-0 overflow-hidden"><FormLayout.Item className="flex-1 min-h-0 overflow-hidden" error={fieldErrors.approvalLevels}>
            <ApprovalPolicyFlowsEditor
              entityType="Access"
              operations={accessPolicyOperations(draft).map(value => ({ value, label: value === 'Grant' ? 'Otorgar' : 'Revocar' }))}
              flows={draft.flows}
              levels={draft.approvalLevels ?? []}
              disabled={disabled}
              error={fieldErrors.approvalLevels}
              validationAttempt={approvalValidationAttempt}
              structureLocks={structureLocks}
              onChange={(approvalLevels, flows) => setDraft(current => ({ ...current, approvalLevels, flows, requiredApprovalCount: Math.max(1, approvalLevels.length, ...(flows ?? []).map(flow => flow.levels.length)) }))} />
          </FormLayout.Item></FormLayout>
        </Tab>
      </Tabs>
    </div>
  );
}
