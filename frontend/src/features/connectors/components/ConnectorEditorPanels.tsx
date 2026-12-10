import type { ReactNode } from 'react';
import { AnyRecord, lookupLabel, t } from '../../../utils/display';
import type { CatalogItem, Connector } from '../connectorTypes';
import { connectorCode, connectorName, connectorStatus, connectorTechnicalConnectionName, connectorTechnicalPlatformId, iconFor, inferConnectorType, typeLabel } from '../connectorModel';

export function ConnectorLanding({ selected, catalog, technicalPlatformMap, onOpen, onCreate }: { selected?: Connector; catalog: CatalogItem[]; technicalPlatformMap: Map<string, AnyRecord>; onOpen: () => void; onCreate: () => void }) {
  if (!selected) return <section className="connectorIdlePanel premiumConnectorLanding connectorLandingClean"><div className="connectorIdleHero"><span className="connectorEyebrow">Catálogo</span><h2>Seleccioná un conector</h2><p>Cada Conector define sus operaciones y reutiliza una Conexión Técnica.</p></div><button type="button" className="primaryButton" onClick={onCreate}>Nuevo conector</button></section>;
  const kind = inferConnectorType(selected);
  return <section className="connectorIdlePanel premiumConnectorLanding connectorLandingClean"><div className="connectorIdleHero"><span className="connectorEyebrow">Conector seleccionado</span><h2>{connectorName(selected)}</h2><p>{connectorCode(selected)} · {typeLabel(kind, catalog)} · {lookupLabel(technicalPlatformMap, connectorTechnicalPlatformId(selected))}</p><p>Conexión Técnica: {connectorTechnicalConnectionName(selected)}</p></div><div className="connectorSelectedPreview"><div><span className="connectorAvatar large">{iconFor(kind)}</span><strong>{typeLabel(kind, catalog)}</strong><small>{t(connectorStatus(selected))}</small></div><button type="button" className="primaryButton" onClick={onOpen}>Abrir configuración</button></div><button type="button" className="secondaryButton" onClick={onCreate}>Nuevo conector</button></section>;
}

export function Field({ label, children, wide = false }: { label: string; children: ReactNode; wide?: boolean }) { return <label className={`field ${wide ? 'wideField' : ''}`}><span>{label}</span>{children}</label>; }
