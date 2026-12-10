import { AgileStructureCreatePanel } from '../../shared/components/AgileStructureCreatePanel';
import { useSquadCreate } from '../hooks/useSquadForm';
import type { SquadDetail } from '../domain/squad.types';
import { SquadForm } from './SquadForm';

export function SquadCreate({ onCreated, onCancel }: { onCreated: (item: SquadDetail) => void; onCancel: () => void }) {
  const form = useSquadCreate(onCreated);
  return <AgileStructureCreatePanel form={form} Form={CreateSquadForm} onCancel={onCancel} />;
}

function CreateSquadForm(props: React.ComponentProps<typeof SquadForm>) {
  return <SquadForm {...props} isCreate />;
}
