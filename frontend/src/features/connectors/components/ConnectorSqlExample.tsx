import { CircleHelp } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';

export function ConnectorSqlExample({ label, query, description }: { label: string; query: string; description?: string }) {
  return <UiTooltip variant="themed" side="bottom" align="end" triggerClassName="absolute right-0 top-0 size-6" text={
    <div aria-label={`Ejemplo: ${label}`} className="w-[min(48rem,90vw)] max-h-[65vh] overflow-auto sataxis-custom-scrollbar p-3 text-primary-color">
      <div className="flex items-start justify-between gap-3 mb-3">
        <p className="font-semibold">{label}</p>
        <CopyButton text={query} className="shrink-0" />
      </div>
      {description && <p className="text-sm text-subtitle-color mb-3">{description}</p>}
      <pre className="whitespace-pre-wrap break-words text-xs select-text" style={{ minHeight: 0 }}>{query}</pre>
    </div>
  }>
    <Button type="button" variant="ghost" size="icon" className="size-6" aria-label={`Ayuda SQL: ${label}`}><CircleHelp /></Button>
  </UiTooltip>;
}
