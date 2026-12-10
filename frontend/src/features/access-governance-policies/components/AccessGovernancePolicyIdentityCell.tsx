import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';

export interface AccessGovernancePolicyIdentityCellProps {
  name: string;
  code: string;
  scope: string;
}

export function AccessGovernancePolicyIdentityCell({
  name,
  code,
  scope,
}: AccessGovernancePolicyIdentityCellProps) {
  return (
    <CellTextStack
      primary={(
        <>
          <span className="min-w-0 truncate" title={name}>{name}</span>
          <span className="inline-flex min-w-0 max-w-[45%] shrink-0">
            <Pill size="xs" title={scope} className="min-w-0 max-w-full">
              <span className="block truncate">{scope}</span>
            </Pill>
          </span>
        </>
      )}
      secondary={code}
      primaryClassName="flex min-w-0 items-center gap-2 text-sm font-bold text-primary-color"
    />
  );
}
