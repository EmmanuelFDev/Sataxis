import type { EntityId } from '@/shared/entityId';
import { ChapterEdit } from '../../structures/chapters/components/ChapterEdit';
import { GuildEdit } from '../../structures/guilds/components/GuildEdit';
import { SquadEdit } from '../../structures/squads/components/SquadEdit';
import { TribeEdit } from '../../structures/tribes/components/TribeEdit';
import type { AgileOverviewNode } from '../domain/agileOverview.types';

export interface AgileOverviewEntityModalProps {
  node: AgileOverviewNode;
  isEditing: boolean;
  onIsEditingChange: (value: boolean) => void;
}

interface AgileStructureEditorProps {
  id: EntityId;
  isEditing: boolean;
  onIsEditingChange: (value: boolean) => void;
}

function editorProps({
  node,
  isEditing,
  onIsEditingChange,
}: AgileOverviewEntityModalProps): AgileStructureEditorProps {
  return {
    id: node.id,
    isEditing,
    onIsEditingChange,
  };
}

export function AgileOverviewEntityModal(props: AgileOverviewEntityModalProps) {
  const sharedProps = editorProps(props);

  switch (props.node.kind) {
    case 'Tribe':
      return <TribeEdit {...sharedProps} />;
    case 'Squad':
      return <SquadEdit {...sharedProps} />;
    case 'Chapter':
      return <ChapterEdit {...sharedProps} />;
    case 'Guild':
      return <GuildEdit {...sharedProps} />;
  }
}
