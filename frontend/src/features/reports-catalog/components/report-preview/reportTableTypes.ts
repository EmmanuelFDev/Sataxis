import type { ReportColumn } from '../../reportsCatalogTypes';
import type { DataTableHorizontalNavigation } from '@/shared/ui/DataTable/DataTable.types';

export type ReportCode =
  | 'APPROVAL_HISTORY'
  | 'AUD_LOGIN'
  | 'AUD_ACTIVITY'
  | 'LOAD_EVENTS'
  | 'CERT_CAMPAIGN_RESULTS'
  | 'CERT_DEVIATIONS'
  | 'LIST_PERSONS'
  | 'ORG_PERSONNEL_BY_POSITION'
  | 'ORG_STRUCTURE'
  | 'ACCESS_BY_PERSON'
  | 'ACCESS_BY_TECHNICAL_PLATFORM'
  | 'PLATFORM_CHANGE_EVIDENCE'
  | 'EXPECTED_MODEL'
  | 'SOD_CONFLICTS';

export type ReportTableRow = Readonly<Record<string, string>> & { _rowId: string };

export type ReportCellPresenter =
  | 'text'
  | 'primaryText'
  | 'longText'
  | 'technicalText'
  | 'publicId'
  | 'date'
  | 'user'
  | 'criticality'
  | 'boolean'
  | 'status'
  | 'accessList'
  | 'accessComparison'
  | 'accessScope'
  | 'accessOwner'
  | 'expectedAccess'
  | 'observedAccess'
  | 'auditAction'
  | 'auditChangeFields'
  | 'auditChangeValues';

export interface ReportColumnLayout {
  minWidth: number;
  width?: number;
  flex?: number;
  align?: 'left' | 'center' | 'right';
}

export interface ReportColumnPresentation {
  presenter: ReportCellPresenter;
  secondaryKeys?: readonly string[];
  accessKind?: 'roles' | 'permisos';
  emphasizePrimary?: boolean;
}

export type ReportDisplayColumn = ReportColumn & ReportColumnLayout & ReportColumnPresentation & {
  sourceKeys: readonly string[];
  pinned?: 'left' | 'right';
};

export interface ReportTableProfile {
  horizontalNavigation?: DataTableHorizontalNavigation;
  pinVisibleEdges?: boolean;
  emptyValue?: string;
  compose?: 'accessComparison';
  accessOwnerFirst?: boolean;
  emphasizedColumns?: readonly string[];
  columnLayouts?: Readonly<Record<string, ReportColumnLayout>>;
  columnPresenters?: Readonly<Record<string, Partial<ReportColumnPresentation>>>;
  pinnedColumns?: {
    left?: readonly string[];
    right?: readonly string[];
  };
}
