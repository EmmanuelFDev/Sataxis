import { AgileStructureCreatePanel } from '../../shared/components/AgileStructureCreatePanel';
import { useGuildCreate } from '../hooks/useGuildForm';
import type { GuildDetail } from '../domain/guild.types';
import { GuildForm } from './GuildForm';

interface GuildCreateProps {
  onCreated: (item: GuildDetail) => void;
  onCancel: () => void;
}

export function GuildCreate({ onCreated, onCancel }: GuildCreateProps) {
  const form = useGuildCreate(onCreated);

  return (
    <AgileStructureCreatePanel
      form={form}
      Form={GuildForm}
      onCancel={onCancel}
    />
  );
}
