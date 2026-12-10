import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { useState, type ReactNode } from 'react';
import { ApplicationConnectorConfigurationDialog } from './ApplicationConnectorConfigurationDialog';
import type { ApplicationConnectorCatalogItem, ApplicationConnectorConfigurationDraft, ApplicationConnectorLink, ApplicationIdentifierConfiguration } from '../domain/applicationConnectorConfiguration';
import { TechnicalPlatformSelect } from '@/features/technical-platforms/components/TechnicalPlatformSelect';
import { Settings } from 'lucide-react';
import { ListDualSelector, type ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { FormItem, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { entityLabel, t } from '@/utils/display';
import { governedOperationsOf, governedWorkActiveOf, valueOf } from '../domain/businessApplicationModel';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';

export function ApplicationConnectorsSelector({ selectedIds, connectorLinks = [], connectors, connectorMap, onSelectionChange,
  readOnly, loading, saving, configurations = [], onConfigurationChange, onEditorDirtyChange, registerEditorBeforeClose, draftAccessConnectorIds = [],
  canChangeSelection = true, canChangeIdentifier = true,
  subtitle = 'Conectores y plataformas técnicas que integran esta Aplicación.' }: {
  selectedIds: string[]; connectorLinks?: ApplicationConnectorLink[]; connectors: ApplicationConnectorCatalogItem[]; connectorMap: Map<string, ApplicationConnectorCatalogItem>;
  configurations?: ApplicationConnectorConfigurationDraft[];
  subtitle?: ReactNode;
  onConfigurationChange: (value: ApplicationConnectorConfigurationDraft[]) => void;
  onEditorDirtyChange: (dirty: boolean) => void;
  registerEditorBeforeClose: (guard: (() => Promise<boolean>) | null, markDiscarded?: () => void) => void;
  draftAccessConnectorIds?: string[];
  onSelectionChange: (ids: string[]) => void | Promise<void>;
  readOnly: boolean; loading: boolean; saving: boolean;
  canChangeSelection?: boolean;
  canChangeIdentifier?: boolean;
}) {
  const [platformId, setPlatformId] = useState('');
  const canConfigureIdentifier = !readOnly && canChangeIdentifier;
  const [editing, setEditing] = useState<{ connectorId: string; name: string; configuration: ApplicationIdentifierConfiguration;
    initialValue: string; originalIdentifier: string; rowVersion: string | null; hasTechnicalAccesses: boolean } | null>(null);
  function configure(id: string) {
    const connector = connectors.find(item => item.id === id);
    if (!connector?.applicationIdentifierConfiguration) return;
    const pending = configurations.find(item => item.connectorId === id);
    const link = connectorLinks.find(item => item.connectorId === id);
    setEditing({ connectorId: id, name: connector.name, configuration: connector.applicationIdentifierConfiguration,
      initialValue: pending?.externalApplicationIdentifier ?? link?.externalApplicationIdentifier ?? '',
      originalIdentifier: pending?.originalIdentifier ?? link?.externalApplicationIdentifier ?? '',
      rowVersion: pending?.rowVersion ?? link?.configurationRowVersion ?? null,
      hasTechnicalAccesses: Boolean(link?.hasTechnicalAccesses || draftAccessConnectorIds.includes(id)) });
  }
  const links = new Map(connectorLinks.map(link => [link.connectorId, link]));
  const asItem = (connector: Pick<ApplicationConnectorCatalogItem, 'id' | 'name' | 'code' | 'type'>): ListSelectorItem => {
    const id = String(connector.id);
    const pending = governedWorkActiveOf(links.get(id));
    const identifier = configurations.find(item => item.connectorId === id)?.externalApplicationIdentifier ?? links.get(id)?.externalApplicationIdentifier;
    return { id, name: connector.name || connector.code,
      secondaryText: [connector.code, t(connector.type), identifier ? `ID externo: ${identifier}` : ''].filter(Boolean).join(' · '),
      navigationTargets: [entityNavigationTarget('connector', id)],
      disabled: pending, disabledReason: pending ? 'Tiene un cambio gobernado en curso.' : undefined };
  };
  const items = connectors.filter(connector => !platformId || valueOf(connector, 'technicalPlatformId') === platformId).map(asItem);
  const selectedItems = selectedIds.map(id => asItem(connectorMap.get(id) ?? { id, name: 'Conector no disponible', code: '', type: '' }));
  return <div className="flex h-full min-h-0 flex-1 flex-col gap-3">
    <ListDualSelector label="Conectores" subtitle={subtitle} items={items} selectedItems={selectedItems}
    selectedIds={selectedIds} onSelectionChange={ids => void onSelectionChange(ids)}
    availableLabel="Disponibles" addedLabel="Asociados" searchPlaceholder="Buscar Conector..."
    searchTrailing={<TechnicalPlatformSelect name="Filtrar por Plataforma" value={platformId} onChange={setPlatformId} disabled={saving}
      className="h-9 w-full text-xs" emptyLabel="Todas las Plataformas" placeholder="Todas las Plataformas" />}
    emptyAvailableText="Sin Conectores disponibles"
    emptyCreateAction="connector"
    emptyAddedText="Sin Conectores asociados" isLoading={loading} disabled={saving} readOnly={readOnly || !canChangeSelection}
    minHeight={0} maxHeight="h-full" className="flex-1 min-h-0"
    renderSelectedItemAction={item => {
      const operations = governedOperationsOf(links.get(item.id));
      return operations?.[0] ? <GovernedOperationStatusCell operations={operations} /> : null;
    }}
    renderSelectedItemMenuActions={item => {
      const isPending = governedWorkActiveOf(links.get(item.id));
      const hasConfig = Boolean(connectors.find(connector => connector.id === item.id)?.applicationIdentifierConfiguration);
      return hasConfig ? [
        <DropdownListItem
          key="config"
          icon={<Settings className="size-4" />}
          label={canConfigureIdentifier ? 'Configurar identificador' : 'Consultar identificador'}
          isDisabled={canConfigureIdentifier && (saving || isPending)}
          onClick={() => configure(item.id)}
        />,
      ] : [];
    }}
    renderItemTooltip={item => {
      const connector = connectorMap.get(item.id);
      if (!connector) return null;
      return <div className="w-[340px] max-w-[85vw] max-h-[420px] overflow-y-auto sataxis-custom-scrollbar p-3 flex flex-col gap-2.5 bg-white text-primary-color">
        <div className="flex items-start justify-between gap-2">
          <div className="min-w-0"><div className="text-[10px] uppercase text-secondary-color">Conector</div><div className="text-xs font-semibold break-words">{entityLabel(connector)}</div></div>
          <StatusIndicatorPill value={t(valueOf(connector, 'status'))} minimal={false} />
        </div>
        <FormSection cols={1}>
          <FormItem label="Código">{valueOf(connector, 'code')}</FormItem>
          <FormItem label="Tipo">{t(valueOf(connector, 'type'))}</FormItem>
          {valueOf(connector, 'technicalConnectionName') && <FormItem label="Conexión">{valueOf(connector, 'technicalConnectionName')}</FormItem>}
          {valueOf(connector, 'description') && <FormItem label="Descripción">{valueOf(connector, 'description')}</FormItem>}
        </FormSection>
      </div>;
    }} />
    {editing && <ApplicationConnectorConfigurationDialog key={editing.connectorId} connectorName={editing.name}
      configuration={editing.configuration} initialValue={editing.initialValue}
      readOnly={!canConfigureIdentifier || saving || governedWorkActiveOf(links.get(editing.connectorId))}
      hasTechnicalAccesses={editing.hasTechnicalAccesses} onDirtyChange={onEditorDirtyChange} registerBeforeClose={registerEditorBeforeClose}
      onClose={() => setEditing(null)} onApply={externalApplicationIdentifier => {
        const others = configurations.filter(item => item.connectorId !== editing.connectorId);
        onConfigurationChange(externalApplicationIdentifier === editing.originalIdentifier ? others : [...others, {
          connectorId: editing.connectorId, externalApplicationIdentifier, rowVersion: editing.rowVersion,
          originalIdentifier: editing.originalIdentifier,
        }]);
      }} />}
  </div>;
}
