import { FileText } from 'lucide-react';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { ReportTypeList } from './ReportTypeList';

interface TemplateItem {
  code: string;
  name: string;
  description: string;
  governedOperation?: GovernedOperationSummary;
}

interface TemplateGroup {
  category: string;
  items: TemplateItem[];
}

interface CustomReportItem {
  id: string;
  name: string;
  description: string;
}

type ReportViewMode = 'catalog' | 'custom';

interface ReportCatalogSidebarProps<T extends CustomReportItem> {
  mode: ReportViewMode;
  selectedTemplateCode: string;
  selectedCustomReportId: string;
  groupedTemplates: TemplateGroup[];
  customReports: T[];
  onModeChange: (mode: ReportViewMode) => void;
  onSelectTemplate: (code: string) => void;
  onSelectCustomReport: (report: T) => void;
  onAcceptSelection?: (selection: { mode: 'catalog'; code: string } | { mode: 'custom'; report: T }) => void;
}

export function ReportCatalogSidebar<T extends CustomReportItem>({
  mode,
  selectedTemplateCode,
  selectedCustomReportId,
  groupedTemplates,
  customReports,
  onModeChange,
  onSelectTemplate,
  onSelectCustomReport,
  onAcceptSelection,
}: ReportCatalogSidebarProps<T>) {
  const catalogItems = groupedTemplates.flatMap(group => group.items.map(item => ({
    ...item,
    id: `catalog:${item.code}`,
    category: group.category,
  })));
  const customItems = customReports.map(item => ({
    id: `custom:${item.id}`,
    name: item.name,
    description: item.description,
    category: 'Personalizado',
  }));
  const items = [...catalogItems, ...customItems];
  const selectedId = mode === 'catalog'
    ? `catalog:${selectedTemplateCode}`
    : `custom:${selectedCustomReportId}`;

  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-background">
      <div className="min-h-0 flex-1 overflow-y-auto sataxis-custom-scrollbar">
        {items.length > 0 && (
          <ReportTypeList
            className="p-3"
            items={items}
            selectedId={selectedId}
            onSelect={item => {
              if (item.id.startsWith('catalog:')) {
                const code = item.id.slice('catalog:'.length);
                onModeChange('catalog');
                onSelectTemplate(code);
                onAcceptSelection?.({ mode: 'catalog', code });
                return;
              }
              const customId = item.id.slice('custom:'.length);
              const report = customReports.find(candidate => candidate.id === customId);
              if (report) {
                onModeChange('custom');
                onSelectCustomReport(report);
                onAcceptSelection?.({ mode: 'custom', report });
              }
            }}
          />
        )}

        {items.length === 0 && (
          <div className="flex min-h-48 flex-col items-center justify-center text-center text-xs text-secondary-color">
            <FileText className="mb-2 size-7 opacity-40" />
            <strong className="font-semibold text-primary-color">No encontramos reportes</strong>
            <span className="mt-1">Todavía no hay tipos de reporte disponibles.</span>
          </div>
        )}
      </div>
    </div>
  );
}
