import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { KpiStatCard } from '@/shared/ui/Dashboard';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { GridColDef } from '@mui/x-data-grid';
import { ArrowLeft } from 'lucide-react';
import type {
  PreviewAccount,
  PreviewConnector,
  PreviewExpectedAccess,
  PreviewPerson,
  PreviewResponse,
} from '../../certificationProcessModel';
import { formStateToPayload, type CertificationFormState } from '../../domain/certificationDraftMapper';
import { CertificationPreviewGrid } from './CertificationPreviewGrid';

export interface CertificationProcessPreviewViewProps {
  campaignName: string;
  scopeSummary?: string;
  includeAllOrg: boolean;
  previewData: PreviewResponse;
  formState: CertificationFormState;
  className?: string;
  onLaunch?: () => void;
  onBack?: () => void;
  isLaunching?: boolean;
}


const personColumns: GridColDef<PreviewPerson>[] = [
  {
    field: 'name',
    headerName: 'Identidad',
    flex: 1,
    minWidth: 140,
    renderCell: (params) => (
      <span className="text-xs font-medium text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'employeeNumber',
    headerName: 'Legajo',
    width: 120,
    renderCell: (params) => (
      <span className="text-xs text-secondary-color font-mono">{params.value}</span>
    ),
  },
  {
    field: 'email',
    headerName: 'Correo Electrónico',
    flex: 1,
    minWidth: 160,
    renderCell: (params) => (
      <span className="text-xs text-secondary-color">{params.value}</span>
    ),
  },
  {
    field: 'primaryPositionName',
    headerName: 'Posición principal',
    flex: 1,
    minWidth: 180,
    renderCell: (params) => (
      <Pill variant="slate" type="muted" size="sm">
        {params.row.primaryPositionName ?? 'Sin posición principal'}
      </Pill>
    ),
  },
  {
    field: 'status',
    headerName: 'Estado',
    width: 120,
    renderCell: (params) => <Pill size="sm" variant="slate">{params.value}</Pill>,
  },
];

const accountColumns: GridColDef<PreviewAccount>[] = [
  {
    field: 'username',
    headerName: 'Cuenta / Login',
    flex: 1,
    minWidth: 130,
    renderCell: (params) => (
      <span className="text-xs font-bold font-mono text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'person',
    headerName: 'Identidad Propietaria',
    flex: 1,
    minWidth: 140,
    renderCell: (params) => (
      <span className="text-xs text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'accountType',
    headerName: 'Tipo de Cuenta',
    width: 130,
    renderCell: (params) => (
      <Pill size="sm" variant={params.row.isPrivileged ? 'amber' : 'default'}>
        {params.value}
      </Pill>
    ),
  },
  {
    field: 'status',
    headerName: 'Estado',
    width: 110,
    renderCell: (params) => <Pill size="sm" variant="slate">{params.value}</Pill>,
  },
];

const accessColumns: GridColDef<PreviewExpectedAccess>[] = [
  {
    field: 'type',
    headerName: 'Tipo',
    width: 130,
    renderCell: (params) => (
      <span className="text-xs text-secondary-color">{params.value}</span>
    ),
  },
  {
    field: 'code',
    headerName: 'Código',
    width: 160,
    renderCell: (params) => (
      <span className="text-xs font-mono font-medium text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'name',
    headerName: 'Nombre de Acceso',
    flex: 1,
    minWidth: 180,
    renderCell: (params) => (
      <span className="text-xs font-medium text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'criticality',
    headerName: 'Criticidad',
    width: 120,
    renderCell: (params) => <Pill size="sm" variant="default">{params.value}</Pill>,
  },
];

const connectorColumns: GridColDef<PreviewConnector>[] = [
  {
    field: 'code',
    headerName: 'Código',
    width: 130,
    renderCell: (params) => (
      <span className="text-xs font-mono font-medium text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'name',
    headerName: 'Nombre del Conector',
    flex: 1,
    minWidth: 180,
    renderCell: (params) => (
      <span className="text-xs font-semibold text-primary-color">{params.value}</span>
    ),
  },
  {
    field: 'type',
    headerName: 'Tipo de Integración',
    flex: 1,
    minWidth: 160,
    renderCell: (params) => (
      <span className="text-xs text-secondary-color">{params.value}</span>
    ),
  },
  {
    field: 'status',
    headerName: 'Estado',
    width: 110,
    renderCell: (params) => <Pill size="sm" variant="slate">{params.value}</Pill>,
  },
];

export function CertificationProcessPreviewView({
  includeAllOrg,
  previewData: preview,
  formState,
  className = '',
  onBack,
  onLaunch,
  isLaunching = false,
}: CertificationProcessPreviewViewProps) {
  const personsRows = preview.persons;
  const accountsRows = preview.accounts;
  const accessRows = preview.expectedRows;
  const connectorsRows = preview.connectors;
  const samplePayload = JSON.stringify(formStateToPayload(formState), null, 2);

  return (
    <div className={`flex flex-col gap-6 p-6 max-w-7xl mx-auto w-full animate-in fade-in duration-150 ${className}`}>
      {/* Cabecera idéntica al Wizard */}
      <PageHeader
        BorderBottom={false}
        eyebrow={
          <div className="flex items-center gap-2">
            <span className="text-xs font-bold uppercase tracking-wider text-secondary-color">
              Certificación de Accesos
            </span>
          </div>
        }
        title={
          <div className="flex items-center gap-2">
            <h1 className="text-lg">
              {formState.campaignName || 'Nueva campaña de certificación'}
            </h1>
          </div>
        }
        description={
          <p className="text-xs text-secondary-color max-w-2xl">
            Proceso de <strong>auditoría de cumplimiento</strong> que
            intersecciona <strong>la población de identidades</strong> con el alcance de la <strong>frontera técnica</strong>, generando órdenes de revisión únicamente sobre los
            privilegios efectivos que coinciden en ambos criterios.
          </p>
        }
      />

      {/* 4 KPIs de Población Resuelta */}
      <div className="grid grid-cols-2 lg:grid-cols-4 gap-2.5">
        <KpiStatCard
          className='bg-white'
          title="Identidades"
          value={String(personsRows.length)}
          description={<span>{includeAllOrg ? 'Población activa total' : 'Población acotada por alcance'}</span>}
        />
        <KpiStatCard
          className='bg-white'

          title="Cuentas"
          value={String(accountsRows.length)}
          description={<span className="text-secondary-color">Asociadas a identidades</span>}
        />
        <KpiStatCard
          className='bg-white'

          title="Accesos"
          value={String(preview.expectedRowsTotal || accessRows.length)}
          description={<span>Permisos y roles auditables</span>}
        />
        <KpiStatCard
          className='bg-white'

          title="Conectores"
          value={String(connectorsRows.length)}
          description={
            <span className="text-secondary-color  font-medium text-[11px]">
              Conectores encontrados
            </span>
          }
        />
      </div>

      {/* Pestañas de Detalle con DataGrids */}
      <div className="flex flex-col gap-4 w-full p-5 rounded-xl border border-soft bg-white  shadow-sm">
        <span className="text-xs font-bold text-primary-color">Detalle de Registros Resueltos</span>

        <Tabs defaultValue="persons">
          <Tab name="persons" label={`Identidades (${personsRows.length})`}>
            <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
              <CertificationPreviewGrid<PreviewPerson>
                rows={personsRows}
                columns={personColumns}
                getRowId={(row) => row.id}
                itemLabel="identidades"
                height={350}
              />
            </div>
          </Tab>

          <Tab name="accounts" label={`Cuentas (${accountsRows.length})`}>
            <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
              <CertificationPreviewGrid<PreviewAccount>
                rows={accountsRows}
                columns={accountColumns}
                getRowId={(row) => row.id}
                itemLabel="cuentas"
                height={350}
              />
            </div>
          </Tab>

          <Tab name="access" label={`Accesos (${accessRows.length})`}>
            <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
              <CertificationPreviewGrid<PreviewExpectedAccess>
                rows={accessRows}
                columns={accessColumns}
                getRowId={(row) => `${row.type}:${row.id ?? row.code}`}
                itemLabel="accesos"
                height={350}
              />
            </div>
          </Tab>

          <Tab name="connectors" label={`Conectores (${connectorsRows.length})`}>
            <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
              <CertificationPreviewGrid<PreviewConnector>
                rows={connectorsRows}
                columns={connectorColumns}
                getRowId={(row) => row.id}
                itemLabel="conectores"
                height={350}
              />
            </div>
          </Tab>

          <Tab name="payload" label="Payload Auditable (JSON)">
            <div className="mt-2">
              <CodeBlock
                code={samplePayload}
                language="json"
                filename="scope_evaluation_payload.json"
                showLineNumbers
                copyable
                maxHeight="max-h-64"
              />
            </div>
          </Tab>
        </Tabs>
        <div className="flex items-center justify-between pt-4 border-t border-soft">
          <button
            type="button"
            onClick={onBack}
            className="flex items-center gap-1.5 px-3 py-1.5 text-xs font-semibold rounded-lg border border-soft hover:bg-[var(--background-muted)] disabled:opacity-40 disabled:cursor-not-allowed transition-colors cursor-pointer"
          >
            <ArrowLeft className="size-3.5" />
            Atrás
          </button>
          {onLaunch && (
            <button
              type="button"
              onClick={onLaunch}
              className="flex items-center gap-1.5 px-4 py-1.5 text-xs font-semibold rounded-lg bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 hover:opacity-90 transition-opacity cursor-pointer shadow-sm disabled:cursor-not-allowed disabled:opacity-50"
            >
              {isLaunching ? 'Cargando...' : formState.executionMode === 'RunNow' ? 'Guardar y ejecutar' : 'Guardar y programar'}
            </button>
          )}
        </div>
      </div>
    </div>
  );
}
