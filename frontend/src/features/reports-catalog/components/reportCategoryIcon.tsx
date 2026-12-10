import type { ReactNode } from 'react';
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
import { cn } from '@/lib/utils';

export function resolveReportCategoryIcon(
  category?: string,
  className = 'size-4 text-zinc-600',
): ReactNode {
  const normalized = (category ?? '').toLocaleLowerCase('es-AR');

  if (normalized.includes('certific')) return <ShieldCheck className={className} />;
  if (normalized.includes('auditor')) return <ScrollText className={className} />;
  if (normalized.includes('desv') || normalized.includes('riesgo') || normalized.includes('sod')) {
    return <ShieldAlert className={className} />;
  }
  if (normalized.includes('gobierno') || normalized.includes('aprobac')) {
    return <UserCheck className={className} />;
  }
  if (normalized.includes('acceso') || normalized.includes('permiso') || normalized.includes('rol')) {
    return <KeyRound className={className} />;
  }
  if (normalized.includes('identidad') || normalized.includes('persona') || normalized.includes('organ')) {
    return <Users className={className} />;
  }
  if (normalized.includes('operac') || normalized.includes('worker') || normalized.includes('conector')) {
    return <Activity className={className} />;
  }
  if (normalized.includes('personalizado')) return <SlidersHorizontal className={className} />;
  return <FileText className={className} />;
}

export function ReportCategoryIconBadge({
  category,
  className,
}: {
  category?: string;
  className?: string;
}) {
  return (
    <span
      aria-hidden="true"
      className={cn(
        'flex size-8 shrink-0 items-center justify-center rounded-lg border border-zinc-200/70 bg-[#f4f4f6]',
        className,
      )}
    >
      {resolveReportCategoryIcon(category)}
    </span>
  );
}
