import { cn } from '@/lib/utils';

export interface KpiCountCopy {
  zero: string;
  singular: string;
  plural: string;
  unavailable?: string;
}

export interface KpiCountPresentation {
  main: string;
  context: string;
  phrase: string;
  emphasizeMain: boolean;
}

export function presentKpiCount(
  count: number | null | undefined,
  copy: KpiCountCopy,
): KpiCountPresentation {
  if (count === null || count === undefined || !Number.isFinite(count)) {
    const context = copy.unavailable ?? 'sin información';
    return { main: '—', context, phrase: context, emphasizeMain: false };
  }

  if (count === 0) {
    return { main: 'Sin', context: copy.zero, phrase: `Sin ${copy.zero}`, emphasizeMain: false };
  }

  const main = count.toLocaleString('es-AR');
  const context = count === 1 ? copy.singular : copy.plural;
  return { main, context, phrase: `${main} ${context}`, emphasizeMain: true };
}

export function KpiCountValue({
  count,
  copy,
  positiveClassName,
  contextClassName,
}: {
  count: number | null | undefined;
  copy: KpiCountCopy;
  positiveClassName?: string;
  contextClassName?: string;
}) {
  const presentation = presentKpiCount(count, copy);

  return <>
    <span className={cn(
      presentation.emphasizeMain
        ? 'text-sm font-semibold text-primary-color'
        : 'text-sm font-normal text-secondary-color',
      presentation.emphasizeMain && positiveClassName,
    )}>
      {presentation.main}
    </span>
    <span className={cn('text-xs font-normal text-secondary-color', contextClassName)}>
      {presentation.context}
    </span>
  </>;
}

export default KpiCountValue;
