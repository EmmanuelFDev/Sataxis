import { InlineCallout } from '@/shared/ui/InlineCallout';
import type { ReportRunDto } from '../../reportsCatalogTypes';

export function ReportExecutionDiagnostic({ reportRun }: { reportRun: ReportRunDto | null }) {
  if (!reportRun?.error) return null;
  return (
    <InlineCallout tone="danger" size="sm">
      <details open={reportRun.status.toLowerCase() === 'failed'}>
        <summary className="cursor-pointer font-medium">
          Ver diagnóstico de la ejecución
        </summary>
        <p className="mt-1 text-secondary-color">{reportRun.error}</p>
      </details>
    </InlineCallout>
  );
}
