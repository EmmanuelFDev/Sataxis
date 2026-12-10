import { Checkbox } from '@/components/ui/checkbox';
import { ScrollMask } from '@/shared/ui/ScrollMask';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector/SelectorItemRow';
import type { ExpectedApplicationConnectorTarget } from '../../domain/personAccountRecipientTypes';

export function AccountPreparationApplications({ targets, selected, disabled, onChange }: {
  targets: Pick<ExpectedApplicationConnectorTarget, 'businessApplicationId' | 'applicationName'>[];
  selected: string[];
  disabled: boolean;
  onChange: (ids: string[]) => void;
}) {
  const toggle = (id: string) => onChange(selected.includes(id)
    ? selected.filter(applicationId => applicationId !== id)
    : [...selected, id]);

  return (
    <fieldset className="flex min-h-0 flex-col gap-2">
      <legend className="text-sm font-medium text-secondary-color">Aplicaciones</legend>
      <ScrollMask
        direction="vertical"
        fadeEdges="both"
        fadeSize="2.5rem"
        maxHeight="15rem"
        hideScrollbar={false}
        className="rounded-xl border border-soft bg-background-muted/20 p-1"
        contentClassName="flex flex-col gap-1"
      >
        {targets.map(target => {
          const id = String(target.businessApplicationId);
          const checked = selected.includes(id);
          return (
            <SelectorItemRow
              key={id}
              item={{ id, name: target.applicationName }}
              isSelected={checked}
              disabled={disabled}
              onClick={() => toggle(id)}
              leadingControl={
                <Checkbox
                  aria-label={target.applicationName}
                  checked={checked}
                  disabled={disabled}
                  onCheckedChange={next => onChange(next === true
                    ? Array.from(new Set([...selected, id]))
                    : selected.filter(applicationId => applicationId !== id))}
                />
              }
              className="min-h-10"
            />
          );
        })}
      </ScrollMask>
    </fieldset>
  );
}
