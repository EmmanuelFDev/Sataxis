import { UiTooltip } from '@/components/tooltip/tooltip';
import { cn } from '@/lib/utils';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';

export interface ResponsibleEntry {
  roleCode: 'PO' | 'LT' | 'RF' | 'Resp';
  roleTitle: string;
  name: string;
  initials: string;
}

export interface AgileResponsiblesAvatarStackProps {
  productOwnerName?: string | null;
  technicalLeadName?: string | null;
  functionalOwnerName?: string | null;
  ownerName?: string | null;
  className?: string;
}

const ROLE_STYLES: Record<string, { bg: string; text: string; ring: string }> = {
  PO: {
    bg: 'bg-blue-100 dark:bg-blue-950/60',
    text: 'text-blue-700 dark:text-blue-300',
    ring: 'ring-white dark:ring-zinc-900',
  },
  LT: {
    bg: 'bg-purple-100 dark:bg-purple-950/60',
    text: 'text-purple-700 dark:text-purple-300',
    ring: 'ring-white dark:ring-zinc-900',
  },
  RF: {
    bg: 'bg-emerald-100 dark:bg-emerald-950/60',
    text: 'text-emerald-700 dark:text-emerald-300',
    ring: 'ring-white dark:ring-zinc-900',
  },
  Resp: {
    bg: 'bg-slate-100 dark:bg-slate-800',
    text: 'text-slate-700 dark:text-slate-300',
    ring: 'ring-white dark:ring-zinc-900',
  },
};

function getInitials(name?: string | null): string {
  if (!name) return '•';
  const parts = name.trim().split(/\s+/);
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

export function AgileResponsiblesAvatarStack({
  productOwnerName,
  technicalLeadName,
  functionalOwnerName,
  ownerName,
  className,
}: AgileResponsiblesAvatarStackProps) {
  const list: ResponsibleEntry[] = [];

  const po = productOwnerName?.trim();
  const lt = technicalLeadName?.trim();
  const rf = functionalOwnerName?.trim();
  const owner = ownerName?.trim();

  const hasAllSpecificResponsibles = Boolean(po && lt && rf);
  const hasAnySpecificResponsible = Boolean(po || lt || rf);

  if (!hasAllSpecificResponsibles && (hasAnySpecificResponsible || !owner)) {
    return <span className="text-sm text-secondary-color">Sin responsable</span>;
  }

  if (po) {
    list.push({
      roleCode: 'PO',
      roleTitle: 'Product Owner',
      name: po,
      initials: getInitials(po),
    });
  }
  if (lt) {
    list.push({
      roleCode: 'LT',
      roleTitle: 'Líder técnico',
      name: lt,
      initials: getInitials(lt),
    });
  }
  if (rf) {
    list.push({
      roleCode: 'RF',
      roleTitle: 'Responsable funcional',
      name: rf,
      initials: getInitials(rf),
    });
  }

  if (list.length === 0 && owner) {
    list.push({
      roleCode: 'Resp',
      roleTitle: 'Responsable',
      name: owner,
      initials: getInitials(owner),
    });
  }

  const primaryTitle = list[0].name;
  const secondarySubtitle = list.length === 1 ? list[0].roleTitle : `${list.length} responsables`;

  return (
    <div className={cn('flex items-center gap-2.5 py-1', className)}>
      {/* Pila de Avatares superpuestos con iniciales */}
      {list.length > 0 && <div className="flex items-center -space-x-2 shrink-0">
        {list.map((item, index) => {
          const style = ROLE_STYLES[item.roleCode] ?? ROLE_STYLES.Resp;
          const tooltipText = `${item.roleTitle}: ${item.name}`;

          return (
            <UiTooltip key={`${item.roleCode}-${item.name}`} text={tooltipText} side="top">
              <span
                tabIndex={0}
                role="img"
                aria-label={tooltipText}
                style={{ zIndex: list.length - index }}
                className={cn(
                  'inline-flex items-center justify-center size-7 rounded-full text-[11px] font-semibold tracking-tight shadow-xs transition-transform hover:!z-20 hover:scale-115 cursor-pointer select-none ring-2',
                  style.bg,
                  style.text,
                  style.ring,
                )}
              >
                {item.initials}
              </span>
            </UiTooltip>
          );
        })}
      </div>}

      {/* Título y subtítulo apilados */}
      <CellTextStack
        primary={primaryTitle}
        secondary={secondarySubtitle}
      />
    </div>
  );
}
