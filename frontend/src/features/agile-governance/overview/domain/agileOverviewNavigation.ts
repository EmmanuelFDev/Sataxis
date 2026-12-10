import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { AgileOverviewNode } from './agileOverview.types';

const AGILE_CATALOG_DESTINATIONS: Record<AgileStructureKind, {
  pathname: string;
  stateKey: 'tribeId' | 'squadId' | 'chapterId' | 'guildId';
}> = {
  Tribe: { pathname: '/agile-governance/tribes', stateKey: 'tribeId' },
  Squad: { pathname: '/agile-governance/squads', stateKey: 'squadId' },
  Chapter: { pathname: '/agile-governance/chapters', stateKey: 'chapterId' },
  Guild: { pathname: '/agile-governance/guilds', stateKey: 'guildId' },
};

export function agileOverviewCatalogNavigation(node: AgileOverviewNode) {
  const destination = AGILE_CATALOG_DESTINATIONS[node.kind];
  return {
    pathname: destination.pathname,
    state: {
      [destination.stateKey]: String(node.id),
      mode: 'view' as const,
    },
  };
}
