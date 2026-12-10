import { Accordion } from '@/shared/ui/Accordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { DerivedAccessGroup } from '../../domain/accountEditorTypes';
import { AccountDerivedAccessList } from './AccountDerivedAccessList';

export function AccountDerivedAccessAccordion({
  groups,
  title,
}: {
  groups: DerivedAccessGroup[];
  title: string;
}) {
  const applicationCount = new Set(groups.flatMap(group => group.targets.map(target => target.id))).size;
  if (groups.length === 0) return null;

  return (
    <Accordion
      title={title}
      badge={(
        <Pill variant="slate" size="xs">
          {applicationCount} {applicationCount === 1 ? 'aplicación' : 'aplicaciones'}
        </Pill>
      )}
      hideNumber
      defaultOpen={false}
      className="border border-soft sharedPill-muted sharedPill-slate rounded-lg text-xs"
    >
      <div className="max-h-[160px] overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar pr-1.5 flex flex-col gap-3 text-xs">
        {groups.map((group) => (
          <div
            key={group.connectorId}
            className="flex flex-col gap-1.5 border-b border-soft pb-3 last:border-b-0 last:pb-0"
          >
            {groups.length > 1 && (
              <span className="text-[11px] font-semibold text-primary-color">
                {group.connectorName}
              </span>
            )}
            <AccountDerivedAccessList
              targets={group.targets}
              className="pl-2"
            />
          </div>
        ))}
      </div>
    </Accordion>
  );
}
