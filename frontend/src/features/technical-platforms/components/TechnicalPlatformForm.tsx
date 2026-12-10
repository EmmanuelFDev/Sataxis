import { useState } from 'react';
import { Server } from 'lucide-react';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { FormGrid, FormItem, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { Tabs, Tab } from '@/shared/ui/Tabs/Tabs';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { TechnicalRelationsTab } from '@/features/technical-relations';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';
import {
  PLATFORM_TYPE_LABELS, criticalityLabel, environmentLabel, platformOwnerLabel,
  type PlatformOwner, type TechnicalPlatformDraft
} from '../domain/technicalPlatformModel';

interface Props {
  draft: TechnicalPlatformDraft;
  onChange: (draft: TechnicalPlatformDraft) => void;
  platform?: TechnicalPlatform | null;
  editable: boolean;
  canChangeStatus?: boolean;
  beforeTaskNavigate?: () => boolean | Promise<boolean>;
  errors: Partial<Record<keyof TechnicalPlatformDraft, string>>;
}
export function TechnicalPlatformForm({ draft, onChange, platform, editable, canChangeStatus = true, errors, beforeTaskNavigate }: Props) {
  const canReadConnections = useResourcePermission('TechnicalConnection.Read');
  const canReadConnectors = useResourcePermission('Connector.Read');
  const canReadApplications = useResourcePermission('BusinessApplication.Read');
  const canReadAccounts = useResourcePermission('Account.Read');
  const [tab, setTab] = useState('general');
  const [ownerLabels, setOwnerLabels] = useState<Partial<Record<PlatformOwner, { id: string; label: string }>>>({});
  const layout = useSplitLayout();
  const isFullscreen = layout.isMaximized || layout.isNavigatedView;
  const fullHeightTab = ['connections', 'connectors', 'applications', 'accounts'].includes(tab);
  const update = <K extends keyof TechnicalPlatformDraft>(key: K, value: TechnicalPlatformDraft[K]) => onChange({ ...draft, [key]: value });
  const select = <K extends 'type' | 'criticality' | 'environment' | 'status'>(key: K, label: string, items: [string, string][]) =>
    <FormItem label={label} htmlFor={`platform-${key}`} required={key === 'type'} error={errors[key]}>
      <CustomSelect id={`platform-${key}`} name={key} ariaLabel={label} value={draft[key]}
        disabled={!editable || key === 'status' && !canChangeStatus} error={errors[key]} className="h-9"
        options={items.filter(([value]) => value).map(([value, text]) => ({ value, label: text }))}
        onChange={event => update(key, event.target.value as TechnicalPlatformDraft[K])} />
    </FormItem>;
  const types = Object.entries(PLATFORM_TYPE_LABELS);
  if (!PLATFORM_TYPE_LABELS[draft.type]) types.unshift([draft.type, draft.type]);
  const owner = (kind: PlatformOwner, label: string) => {
    const field = `${kind}OwnerPersonId` as const;
    const value = draft[field];
    const chosen = ownerLabels[kind];
    const currentLabel = chosen?.id === value ? chosen.label : (platform && platform[field] === value ? platformOwnerLabel(platform, kind) : '');
    return <FormItem label={label} htmlFor={`platform-${kind}-owner`}>
      <PersonSelect id={`platform-${kind}-owner`} value={value} selectedLabel={currentLabel} placeholder="Sin responsable" disabled={!editable}
        onChange={(id, person) => {
          update(field, String(id ?? ''));
          setOwnerLabels(labels => ({
            ...labels, [kind]: {
              id: String(id ?? ''), label: person
                ? [`${person.firstName ?? ''} ${person.lastName ?? ''}`.trim(), person.employeeNumber].filter(Boolean).join(' · ') : ''
            }
          }));
        }} />
    </FormItem>;
  };
  return <div className="flex h-full min-h-0 flex-1 flex-col gap-3 w-full">
    {isFullscreen && <PageHeader BorderBottom={false} className="px-4" title={draft.name || 'Plataforma técnica'}
      description="Definición y responsables de la plataforma." icon={<IconBadge icon={<Server size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />} />}
    <Tabs value={tab} onValueChange={setTab}
      className="flex-1 min-h-0"
      contentClassName={fullHeightTab ? 'flex min-h-0 flex-1 flex-col overflow-hidden' : 'flex-1 min-h-0 overflow-y-auto'}
      tabClassName={fullHeightTab
        ? '!min-h-0 h-full w-full overflow-hidden'
        : isFullscreen ? 'gap-5 w-full' : 'gap-5 w-full max-w-4xl mx-auto'}
      validationErrors={errors} errorFieldsByTab={{ general: ['code', 'name', 'type'], responsibles: [] }}>
      <Tab name="general" label="General">
        <FormSection>
          <FormGrid cols={2}>
            <FormItem label="Código" htmlFor="platform-code" required error={errors.code}>
              <Input id="platform-code" disabled={!editable} aria-invalid={Boolean(errors.code)} value={draft.code} onChange={event => update('code', event.target.value)} />
            </FormItem>
            <FormItem label="Nombre" htmlFor="platform-name" required error={errors.name}>
              <Input id="platform-name" disabled={!editable} aria-invalid={Boolean(errors.name)} value={draft.name} onChange={event => update('name', event.target.value)} />
            </FormItem>
            {select('type', 'Tipo', types)}
            {select('criticality', 'Criticidad', (['Low', 'Medium', 'High', 'Critical'] as const).map(value => [value, criticalityLabel(value)]))}
            {select('environment', 'Ambiente', (['Production', 'PreProduction', 'Validacion', 'Development'] as const).map(value => [value, environmentLabel(value)]))}
            {select('status', 'Estado', [['Active', 'Activo'], ['Inactive', 'Inactivo']])}
          </FormGrid>
          <FormItem label="Descripción" htmlFor="platform-description" className="mt-3">
            <Textarea id="platform-description" disabled={!editable} rows={3} value={draft.description} onChange={event => update('description', event.target.value)} />
          </FormItem>
          <OperationalAlerts
            governedOperations={platform?.governedOperations ?? []}
            pendingOperations={platform?.pendingOperations}
            beforeNavigate={beforeTaskNavigate}
          />
        </FormSection>
      </Tab>
      <Tab name="responsibles" label="Responsables">
        <FormSection description="Identidades a cargo de la definición técnica, funcional y de seguridad.">
          <FormGrid cols={2}>{owner('technical', 'Responsable técnico')}{owner('functional', 'Responsable funcional')}</FormGrid>
          <FormGrid cols={2}>{owner('security', 'Responsable de seguridad')}</FormGrid>
        </FormSection>
      </Tab>
      <Tab name="connections" label="Conexiones técnicas" hidden={!platform?.id || !canReadConnections}>
        {platform?.id && <TechnicalRelationsTab parentId={platform.id} kind="platform-connections" />}
      </Tab>
      <Tab name="connectors" label="Conectores" hidden={!platform?.id || !canReadConnectors}>
        {platform?.id && <TechnicalRelationsTab parentId={platform.id} kind="platform-connectors" />}
      </Tab>
      <Tab name="applications" label="Aplicaciones" hidden={!platform?.id || !canReadApplications}>
        {platform?.id && <TechnicalRelationsTab parentId={platform.id} kind="platform-applications" />}
      </Tab>
      <Tab name="accounts" label="Cuentas" hidden={!platform?.id || !canReadAccounts}>
        {platform?.id && <TechnicalRelationsTab parentId={platform.id} kind="platform-accounts" />}
      </Tab>
    </Tabs>
  </div>;
}
