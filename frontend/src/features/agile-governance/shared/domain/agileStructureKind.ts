export const AGILE_STRUCTURE_KINDS = ['Tribe', 'Squad', 'Chapter', 'Guild'] as const;

export type AgileStructureKind = (typeof AGILE_STRUCTURE_KINDS)[number];

const AGILE_STRUCTURE_LABELS: Record<AgileStructureKind, readonly [string, string]> = {
  Tribe: ['Tribe', 'Tribes'],
  Squad: ['Squad', 'Squads'],
  Chapter: ['Chapter', 'Chapters'],
  Guild: ['Guild', 'Guilds'],
};

export function agileStructureLabel(kind: AgileStructureKind, plural = false): string {
  return AGILE_STRUCTURE_LABELS[kind][plural ? 1 : 0];
}

export const AGILE_STRUCTURE_ROUTES: Record<AgileStructureKind, string> = {
  Tribe: 'tribes',
  Squad: 'squads',
  Chapter: 'chapters',
  Guild: 'guilds',
};
