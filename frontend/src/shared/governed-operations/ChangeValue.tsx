import { useMemo } from 'react';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import { ExpandableContent, ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import type { ChangeReviewField, ChangeValueItem, ChangeValuePresentation } from './changeReview';

export function ChangeDateValue({ value }: { value: string }) {
  const { data: timeZone } = useSystemTimeZone();
  return <span className="whitespace-pre-wrap break-words">{formatUtcInSystemTimeZone(value, timeZone?.ianaId ?? 'UTC')}</span>;
}

function comparable(items: ChangeValueItem[]): boolean {
  return items.every(item => Boolean(item.key)) && new Set(items.map(item => item.key)).size === items.length;
}

export function changeValueItems(value: ChangeValuePresentation, opposite?: ChangeValuePresentation | null) {
  if (!opposite || opposite.kind !== value.kind || !comparable(value.items) || !comparable(opposite.items))
    return value.items.map(item => ({ item, state: '' }));
  const other = new Map(opposite.items.map(item => [item.key, item]));
  return value.items.map(item => {
    const previous = other.get(item.key);
    return { item, state: !previous ? 'OnlyHere' : JSON.stringify(previous.properties) !== JSON.stringify(item.properties)
      || previous.text !== item.text || previous.hasProtectedContent !== item.hasProtectedContent ? 'Modified' : 'Unchanged' };
  }).sort((left, right) => Number(left.state === 'Unchanged') - Number(right.state === 'Unchanged'));
}

export function ChangeValue({ value, valueType, presentation, opposite, side = 'after', label }: {
  value: string;
  valueType?: ChangeReviewField['valueType'];
  presentation?: ChangeValuePresentation | null;
  opposite?: ChangeValuePresentation | null;
  side?: 'before' | 'after';
  label?: string;
}) {
  const items = useMemo(() => presentation ? changeValueItems(presentation, opposite) : [], [presentation, opposite]);
  if (valueType === 'DateTime') return <ChangeDateValue value={value} />;
  if (!presentation || presentation.items.length === 0)
    return <ExpandableText text={value} maxLines={3} label={label} />;
  const changed = items.filter(item => item.state && item.state !== 'Unchanged').length;
  const unchanged = items.filter(item => item.state === 'Unchanged').length;
  const allProtected = items.every(({ item }) => item.hasProtectedContent);
  const references = presentation.kind === 'References';
  const itemLabel = references ? items.length === 1 ? 'referencia' : 'referencias'
    : items.length === 1 ? 'registro' : 'registros';
  return <ExpandableContent maxLines={3} resetKey={JSON.stringify(presentation)} label={label}>
    <div className={`min-w-0 ${references ? 'space-y-0' : 'space-y-2'}`}>
      <p className={`m-0 text-sm text-secondary-color ${references ? 'leading-5' : ''}`}>
        {items.length} {itemLabel}
        {changed > 0 && ` · ${changed} con cambios`}{unchanged > 0 && ` · ${unchanged} sin cambios`}
      </p>
      <ul className={`m-0 flex min-w-0 list-none flex-col p-0 ${references ? 'gap-1' : 'gap-3'}`}>
        {items.map(({ item, state }, index) => <li key={item.key ?? index}
          className={`min-w-0 ${references ? '' : 'border-t border-soft pt-2 first:border-0 first:pt-0'}`}>
          {item.properties.length === 0 ? <span>{item.text}</span> : <>
            {item.heading && <div className="flex min-w-0 flex-wrap items-baseline justify-between gap-x-2">
              <p className="m-0 font-medium text-primary-color">{item.heading}</p>
              <ValueChangeState state={state} side={side} />
            </div>}
            <dl className="m-0 flex min-w-0 flex-col gap-1">
              {item.properties.map((property, propertyIndex) => <div key={`${property.label}:${propertyIndex}`} className="min-w-0">
                <dt className="flex flex-wrap items-baseline justify-between gap-x-2 text-xs text-secondary-color">
                  <span>{property.label}</span>{!item.heading && propertyIndex === 0 && <ValueChangeState state={state} side={side} />}
                </dt>
                <dd className="m-0 text-sm text-primary-color">{property.valueType === 'DateTime'
                  ? <ChangeDateValue value={property.value} /> : property.value}</dd>
              </div>)}
            </dl>
          </>}
          {item.properties.length === 0 && <ValueChangeState state={state} side={side} />}
          {item.hasProtectedContent && !allProtected && <p className="m-0 text-xs text-secondary-color">Detalle técnico protegido</p>}
        </li>)}
      </ul>
      {allProtected && <p className="m-0 text-xs text-secondary-color">Los registros conservan contenido técnico protegido.</p>}
    </div>
  </ExpandableContent>;
}

function ValueChangeState({ state, side }: { state: string; side: 'before' | 'after' }) {
  return state && state !== 'Unchanged' ? <span className="text-xs font-medium text-secondary-color">
    {state === 'Modified' ? 'Modificado' : side === 'before' ? 'Retirado' : 'Agregado'}
  </span> : null;
}
