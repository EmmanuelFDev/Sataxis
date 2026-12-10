import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { Pill } from '@/shared/ui/Pill/Pill';
import { ReportUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { OperationalPublicId } from '@/shared/ui/OperationalPublicId/OperationalPublicId';
import { ReportAccessListCell } from '../ReportAccessListCell';
import { ReportAccessSummaryCell } from '../ReportAccessSummaryCell';
import { reportDateDisplayParts } from '../reportDateDisplay';
import { AuditChangeMultilineCell } from '@/shared/ui/AuditChangeMultilineCell/AuditChangeMultilineCell';
import type { ReportCellPresenter, ReportDisplayColumn, ReportTableRow } from './reportTableTypes';

function cellValue(row: ReportTableRow, key: string, emptyValue = '—') {
  const value = row[key];
  if (value == null || value === '') return emptyValue;
  const display = String(value).replace(/\u001F/g, ' · ').trim();
  if (display === '—') return emptyValue;
  return display || emptyValue;
}

function isEmptyValue(value: string, column: ReportDisplayColumn) {
  return value === (column.emptyValue ?? '—') || value === '—';
}

function TextCell({ value, wrap = false }: { value: string; wrap?: boolean }) {
  return <CellTextStack
    primary={value}
    wrap={wrap}
    className="select-text cursor-text"
    primaryClassName="text-sm font-normal text-primary-color"
  />;
}

function renderPresenter(
  presenter: ReportCellPresenter,
  column: ReportDisplayColumn,
  row: ReportTableRow,
): React.ReactNode {
  const value = cellValue(row, column.key, column.emptyValue);

  switch (presenter) {
    case 'user':
      return isEmptyValue(value, column)
        ? <span className="text-sm font-normal text-secondary-color">{value}</span>
        : <ReportUserCell value={value} />;
    case 'date': {
      if (isEmptyValue(value, column)) return <span className="text-sm font-normal text-secondary-color">{value}</span>;
      const { datePart, timePart } = reportDateDisplayParts(value);
      return <CellTextStack
        primary={datePart}
        secondary={timePart}
        className="py-0.5"
        primaryClassName="whitespace-nowrap text-sm font-medium text-primary-color"
        secondaryClassName="whitespace-nowrap font-mono text-[10.5px] text-secondary-color"
      />;
    }
    case 'criticality':
      return isEmptyValue(value, column)
        ? <span className="text-sm font-normal text-secondary-color">{value}</span>
        : <CriticidadIndicator value={value} size="sm" />;
    case 'accessList':
      return <ReportAccessListCell value={row[column.key]} kind={column.accessKind ?? 'permisos'} />;
    case 'status':
      return !isEmptyValue(value, column) && value.length <= 48
        ? <Pill variant="slate" size="sm" title={value}>{value}</Pill>
        : <TextCell value={value} />;
    case 'boolean':
      return <Pill variant="slate" size="sm">{value}</Pill>;
    case 'primaryText': {
      if (isEmptyValue(value, column)) return <span className="text-sm font-normal text-secondary-color">{value}</span>;
      const secondary = (column.secondaryKeys ?? [])
        .map(key => cellValue(row, key, column.emptyValue))
        .filter(candidate => !isEmptyValue(candidate, column) && candidate !== value)
        .filter((candidate, index, values) => values.indexOf(candidate) === index)
        .join(' · ') || undefined;
      return <CellTextStack
        primary={value}
        secondary={secondary}
        className="select-text cursor-text"
        primaryClassName={column.emphasizePrimary
          ? 'text-sm font-bold text-primary-color'
          : 'text-sm font-normal text-primary-color'}
      />;
    }
    case 'auditAction': {
      if (isEmptyValue(value, column)) return <span className="text-sm font-normal text-secondary-color">{value}</span>;
      const category = cellValue(row, 'categoria', column.emptyValue);
      return <CellTextStack
        primary={value}
        secondary={isEmptyValue(category, column) ? undefined : category}
        className="select-text cursor-text"
        primaryClassName="text-sm font-bold text-primary-color"
      />;
    }
    case 'longText':
    case 'technicalText':
    case 'text':
      return <TextCell value={value} />;
    case 'publicId':
      return isEmptyValue(value, column)
        ? <span className="text-sm font-normal text-secondary-color">{value}</span>
        : <OperationalPublicId id={value} label={column.label} />;
    case 'accessComparison':
      return <TextCell value={value} wrap />;
    case 'accessScope': {
      const platform = cellValue(row, 'plataforma_tecnica', column.emptyValue);
      const application = cellValue(row, 'aplicacion', column.emptyValue);
      return <CellTextStack
        primary={platform}
        secondary={!isEmptyValue(application, column) && application !== platform ? application : undefined}
        className="select-text cursor-text"
        primaryClassName="text-sm font-bold text-primary-color"
      />;
    }
    case 'accessOwner': {
      const account = cellValue(row, 'cuenta', column.emptyValue);
      const identity = cellValue(row, 'persona', column.emptyValue);
      return <CellTextStack
        primary={account}
        secondary={!isEmptyValue(identity, column) && identity !== account ? identity : undefined}
        className="select-text cursor-text"
        primaryClassName="text-sm font-bold text-primary-color"
      />;
    }
    case 'expectedAccess':
      return <ReportAccessSummaryCell
        rolesValue={row.roles_esperados}
        permissionsValue={row.permisos_esperados}
        state="esperados"
      />;
    case 'observedAccess':
      return <ReportAccessSummaryCell
        rolesValue={row.roles_observados}
        permissionsValue={row.permisos_observados}
        state="observados"
      />;
    case 'auditChangeFields':
      return <AuditChangeMultilineCell
        value={row[column.key]}
        mode="fields"
        columnLabel={column.label}
        emptyValue={column.emptyValue}
      />;
    case 'auditChangeValues':
      return <AuditChangeMultilineCell
        value={row[column.key]}
        mode="values"
        columnLabel={column.label}
        emptyValue={column.emptyValue}
        beforeValue={row.antes}
        afterValue={row.despues}
      />;
    default: {
      const exhaustive: never = presenter;
      return exhaustive;
    }
  }
}

export function renderReportCell(column: ReportDisplayColumn, row: ReportTableRow) {
  return renderPresenter(column.presenter, column, row);
}
