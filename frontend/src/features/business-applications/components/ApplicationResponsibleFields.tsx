import { FormLayout } from '@/shared/ui/FormLayout';
import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { responsiblePersonLabel } from '@/features/responsibles/domain/responsiblePresentation';
import type { AnyRecord } from '@/utils/display';
import type { AppDraft } from '../domain/businessApplicationModel';

export function ApplicationResponsibleFields({ draft, onChange, personMap, disabled }: {
  draft: AppDraft; onChange: (draft: AppDraft) => void; personMap: Map<string, AnyRecord>; disabled: boolean;
}) {
  return <FormLayout><FormLayout.Grid cols={2}>
    {(['functional', 'technical'] as const).map(kind => {
      const field = `${kind}OwnerPersonId` as const;
      const labelField = `${kind}OwnerLabel` as const;
      const person = personMap.get(draft[field]);
      const label = kind === 'functional' ? 'Responsable funcional' : 'Responsable técnico';
      return <FormLayout.Item key={kind} label={label}>
        <PersonSelect value={draft[field]} disabled={disabled} placeholder={`Seleccionar ${label.toLowerCase()}`}
          selectedLabel={draft[labelField] || (person ? responsiblePersonLabel(person) : undefined)}
          onChange={(personId, selected) => onChange({ ...draft, [field]: personId,
            [labelField]: selected ? responsiblePersonLabel(selected) : '' })} />
      </FormLayout.Item>;
    })}
  </FormLayout.Grid></FormLayout>;
}
