import type { AnyRecord } from '@/utils/display';
import type { CatalogItem, Connector } from '../connectorTypes';
import { ConnectorCatalogGrid } from './ConnectorCatalogGrid';

interface ConnectorsTableProps {
  connectors: Connector[];
  selectedId: string;
  catalog: CatalogItem[];
  technicalPlatformMap: Map<string, AnyRecord>;
  onSelect: (connector: Connector) => void;
  onOpen: (connector: Connector) => void;
}

export function ConnectorsTable(props: ConnectorsTableProps) {
  return <ConnectorCatalogGrid items={props.connectors} kind="connectors" selectedId={props.selectedId} catalog={props.catalog}
    platformMap={props.technicalPlatformMap} onSelect={props.onSelect} onOpen={props.onOpen} />;
}
