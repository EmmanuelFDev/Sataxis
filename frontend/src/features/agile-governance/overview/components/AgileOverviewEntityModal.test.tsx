// @vitest-environment jsdom
import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { AgileOverviewNode } from '../domain/agileOverview.types';
import { AgileOverviewEntityModal } from './AgileOverviewEntityModal';

interface EditorProbeProps {
  id: string | number;
  isEditing: boolean;
}

vi.mock('../../structures/tribes/components/TribeEdit', () => ({
  TribeEdit: ({ id, isEditing }: EditorProbeProps) => (
    <div data-testid="Tribe" data-id={id} data-editing={isEditing} />
  ),
}));
vi.mock('../../structures/squads/components/SquadEdit', () => ({
  SquadEdit: ({ id, isEditing }: EditorProbeProps) => (
    <div data-testid="Squad" data-id={id} data-editing={isEditing} />
  ),
}));
vi.mock('../../structures/chapters/components/ChapterEdit', () => ({
  ChapterEdit: ({ id, isEditing }: EditorProbeProps) => (
    <div data-testid="Chapter" data-id={id} data-editing={isEditing} />
  ),
}));
vi.mock('../../structures/guilds/components/GuildEdit', () => ({
  GuildEdit: ({ id, isEditing }: EditorProbeProps) => (
    <div data-testid="Guild" data-id={id} data-editing={isEditing} />
  ),
}));

function node(kind: AgileStructureKind): AgileOverviewNode {
  return {
    key: `${kind}:entity-id`,
    id: 'entity-id',
    kind,
    code: 'CODE',
    name: 'Estructura',
    parentKey: '',
    ownerName: '',
    status: 'Activo',
    members: 0,
    structureRoleConfigurationCount: 0,
    pendingChanges: 0,
    governedOperations: [],
  };
}

describe('AgileOverviewEntityModal', () => {
  it.each<AgileStructureKind>(['Tribe', 'Squad', 'Chapter', 'Guild'])(
    'reutiliza el editor canónico de %s',
    kind => {
      render(
        <AgileOverviewEntityModal
          node={node(kind)}
          isEditing
          onIsEditingChange={() => undefined}
        />,
      );

      const editor = screen.getByTestId(kind);
      expect(editor.getAttribute('data-id')).toBe('entity-id');
      expect(editor.getAttribute('data-editing')).toBe('true');
    },
  );
});
