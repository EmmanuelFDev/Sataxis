import { Fragment, type ReactNode } from 'react';
import {
  Activity,
  FileText,
  KeyRound,
  ScrollText,
  ShieldAlert,
  ShieldCheck,
  SlidersHorizontal,
  UserCheck,
  Users,
} from 'lucide-react';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill';
import { DrawerListItem } from '@/shared/ui/DrawerListItem';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { cn } from '@/lib/utils';

export interface ReportTypeListItem {
  id: string;
  name: string;
  description: string;
  category: string;
  governedOperation?: GovernedOperationSummary;
  pendingOperations?: GovernedOperationSummary[];
}

interface ReportTypeListProps {
  items: ReportTypeListItem[];
  selectedId?: string;
  onSelect: (item: ReportTypeListItem) => void;
  onDoubleSelect?: (item: ReportTypeListItem) => void;
  layout?: 'list' | 'grid';
  className?: string;
}

interface ReportTypeItemProps {
  item: ReportTypeListItem;
  selected: boolean;
  layout: 'list' | 'grid';
  onSelect: (item: ReportTypeListItem) => void;
  onDoubleSelect?: (item: ReportTypeListItem) => void;
}

function resolveReportCategoryIcon(category: string): ReactNode {
  const normalized = category.toLocaleLowerCase('es-AR');
  const iconClass = 'size-4 text-zinc-600';

  if (normalized.includes('certific')) return <ShieldCheck className={iconClass} />;
  if (normalized.includes('auditor')) return <ScrollText className={iconClass} />;
  if (normalized.includes('desv') || normalized.includes('riesgo') || normalized.includes('sod')) {
    return <ShieldAlert className={iconClass} />;
  }
  if (normalized.includes('gobierno') || normalized.includes('aprobac')) {
    return <UserCheck className={iconClass} />;
  }
  if (normalized.includes('acceso') || normalized.includes('permiso') || normalized.includes('rol')) {
    return <KeyRound className={iconClass} />;
  }
  if (normalized.includes('identidad') || normalized.includes('persona') || normalized.includes('organ')) {
    return <Users className={iconClass} />;
  }
  if (normalized.includes('operac') || normalized.includes('worker') || normalized.includes('conector')) {
    return <Activity className={iconClass} />;
  }
  if (normalized.includes('personalizado')) return <SlidersHorizontal className={iconClass} />;
  return <FileText className={iconClass} />;
}

function ReportCategoryIconBadge({ category }: { category: string }) {
  return (
    <span
      aria-hidden="true"
      className="flex size-8 shrink-0 items-center justify-center rounded-lg border border-zinc-200/70 bg-[#f4f4f6]"
    >
      {resolveReportCategoryIcon(category)}
    </span>
  );
}

export function ReportTypeItem({ item, selected, layout, onSelect, onDoubleSelect }: ReportTypeItemProps) {
  return (
    <DrawerListItem
      role="listitem"
      tabIndex={0}
      aria-label={item.name}
      aria-selected={selected}
      selected={selected}
      title={item.name}
      icon={<ReportCategoryIconBadge category={item.category} />}
      footer={<span className="text-xs text-secondary-color">{item.category}</span>}
      className={cn(
        'group/report rounded-xl border transition-colors duration-150 hover:!bg-[#f7f7f8]',
        selected && '!bg-[color-mix(in_srgb,var(--background-muted)_55%,var(--background-color))] !shadow-[inset_0_0_0_1px_var(--border-soft)]',
        layout === 'grid'
          ? 'h-full min-h-36 border-soft p-4 hover:border-zinc-300/80'
          : 'border-transparent px-3.5 py-3',
      )}
      onClick={() => onSelect(item)}
      onDoubleClick={() => onDoubleSelect?.(item)}
      onKeyDown={event => {
        if (event.key !== 'Enter' && event.key !== ' ') return;
        event.preventDefault();
        onSelect(item);
      }}
    >
      <p className="mb-0 mt-1.5 line-clamp-2 break-words text-sm font-normal leading-relaxed text-secondary-color">
        {item.description}
      </p>
      {(item.pendingOperations?.length || item.governedOperation) && (
        <span className="mt-1.5 block"><GovernedOperationStatusCell operations={item.pendingOperations ?? (item.governedOperation ? [item.governedOperation] : [])} /></span>
      )}
    </DrawerListItem>
  );
}

export function ReportTypeList({ items, selectedId, onSelect, onDoubleSelect, layout = 'list', className }: ReportTypeListProps) {
  return (
    <div
      role="list"
      aria-label="Tipos de reporte"
      className={cn(
        layout === 'grid'
          ? 'grid grid-cols-1 gap-3 pb-2 md:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4'
          : 'flex flex-col gap-2 py-2',
        className,
      )}
    >
      {items.map((item, index) => {
        const selected = item.id === selectedId;

        return (
          <Fragment key={item.id}>
            <ReportTypeItem
              item={item}
              selected={selected}
              layout={layout}
              onSelect={onSelect}
              onDoubleSelect={onDoubleSelect}
            />
            {layout === 'list' && index < items.length - 1 && <div className="mx-2 h-px bg-[var(--border-soft)]" />}
          </Fragment>
        );
      })}
    </div>
  );
}
