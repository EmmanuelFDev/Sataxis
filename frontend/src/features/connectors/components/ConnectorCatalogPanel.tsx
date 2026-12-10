import { AnyRecord } from '../../../utils/display';
import type { CatalogItem, Connector, ConnectorMode } from '../connectorTypes';
import { ConnectorEnvironmentFilter } from './ConnectorEnvironmentFilter';
import { ConnectorsTable } from './ConnectorsTable';

interface ConnectorCatalogPanelProps {
  connectors: Connector[];
  total: number;
  selectedId: string;
  catalog: CatalogItem[];
  technicalPlatformMap: Map<string, AnyRecord>;
  environmentFilter: ConnectorMode | 'All';
  onEnvironmentFilterChange: (value: ConnectorMode | 'All') => void;
  onSelect: (connector: Connector) => void;
  onOpen: (connector: Connector) => void;
}

export function ConnectorCatalogPanel(props: ConnectorCatalogPanelProps) {
  return (
    <aside className="connectorListPanel premiumConnectorListPanel">
      <div className="connectorPanelTitle">
        <span>Conectores configurados</span>
        <small>{props.connectors.length} de {props.total}</small>
      </div>
      <ConnectorEnvironmentFilter value={props.environmentFilter} onChange={props.onEnvironmentFilterChange} />
      <ConnectorsTable
        connectors={props.connectors}
        selectedId={props.selectedId}
        catalog={props.catalog}
        technicalPlatformMap={props.technicalPlatformMap}
        onSelect={props.onSelect}
        onOpen={props.onOpen}
      />
    </aside>
  );
}
