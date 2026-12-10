import { AgileStructureCreatePanel } from '../../shared/components/AgileStructureCreatePanel';
import { useTribeCreate } from '../hooks/useTribeForm';
import type { TribeDetail } from '../domain/tribe.types';
import { TribeForm } from './TribeForm';

export function TribeCreate({
  onCreated,
  onCancel,
}: {
  onCreated: (item: TribeDetail) => void;
  onCancel: () => void;
}) {
  const form = useTribeCreate(onCreated);
  return <AgileStructureCreatePanel form={form} Form={CreateTribeForm} onCancel={onCancel} />;
}

function CreateTribeForm(props: React.ComponentProps<typeof TribeForm>) {
  return <TribeForm {...props} isCreate />;
}
