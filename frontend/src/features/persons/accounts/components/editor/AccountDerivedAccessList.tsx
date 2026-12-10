import { Pill } from '@/shared/ui/Pill/Pill';

export interface DerivedAccessTarget {
  id?: string;
  applicationName: string;
  accessNames: string[];
}

export function AccountDerivedAccessList({
  targets,
  emptyText = 'Sin Aplicaciones ni accesos derivados para este Conector.',
  className = '',
}: {
  targets: DerivedAccessTarget[];
  emptyText?: string;
  className?: string;
}) {
  if (targets.length === 0) {
    return (
      <p className="text-secondary-color italic text-xs">
        {emptyText}
      </p>
    );
  }

  return (
    <div className={`flex flex-col gap-4 ${className}`}>
      {targets.map((target, idx) => (
        <div key={target.id ?? idx} className="flex flex-col gap-1">
          <span className="font-semibold text-xs text-primary-color">
            {target.applicationName}
          </span>
          {target.accessNames.length > 0 ? (
            <div className="flex flex-wrap gap-1">
              {target.accessNames.map((access, aIdx) => (
                <Pill key={aIdx} variant="slate" type="item" size="xs">
                  {access}
                </Pill>
              ))}
            </div>
          ) : (
            <span className="text-[11px] text-secondary-color italic">
              sin objetivos físicos ejecutables
            </span>
          )}
        </div>
      ))}
    </div>
  );
}

export default AccountDerivedAccessList;
