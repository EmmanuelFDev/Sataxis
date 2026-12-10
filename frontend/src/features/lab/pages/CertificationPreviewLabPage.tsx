import Button from '@/components/ui/AxisButton/Button';
import { cn } from '@/lib/utils';
import { CodeBlock } from '@/shared/ui/CodeBlock';
import { KpiStatCard } from '@/shared/ui/Dashboard';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { GridColDef } from '@mui/x-data-grid';
import { ArrowLeft, ShieldCheck } from 'lucide-react';
import { useMemo } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';

export interface MockPersonRow {
  id: number;
  name: string;
  employeeNumber: string;
  email: string;
  unit: string;
  position: string;
  status: string;
}

export interface MockAccountRow {
  id: number;
  username: string;
  person: string;
  accountType: string;
  platform: string;
  status: string;
}

export interface MockAccessRow {
  id: number;
  type: string;
  code: string;
  name: string;
  criticality: 'Alta' | 'Media' | 'Baja';
  status: string;
  compliance: string;
}

export interface MockConnectorRow {
  id: number;
  code: string;
  name: string;
  type: string;
  lastSync: string;
  status: string;
}

export const MOCK_PREVIEW_PERSONS: MockPersonRow[] = [
  { id: 1, name: 'García, Juan', employeeNumber: 'LEG-10492', email: 'juan.garcia@novasys.com', unit: 'Banca Corporativa', position: 'Analista Sr. de Crédito', status: 'Activo' },
  { id: 2, name: 'Pérez, Gonzalo', employeeNumber: 'LEG-10495', email: 'gonzalo.perez@novasys.com', unit: 'Riesgos & Compliance', position: 'Auditor de Seguridad', status: 'Activo' },
  { id: 3, name: 'Martínez, Lucía', employeeNumber: 'LEG-10512', email: 'lucia.martinez@novasys.com', unit: 'Operaciones Comerciales', position: 'Líder Operativo', status: 'Activo' },
  { id: 4, name: 'Fernández, Carlos', employeeNumber: 'LEG-10640', email: 'carlos.fernandez@novasys.com', unit: 'Sucursal Centro', position: 'Oficial de Cuentas', status: 'Activo' },
  { id: 5, name: 'Rodríguez, Sofia', employeeNumber: 'LEG-10701', email: 'sofia.rodriguez@novasys.com', unit: 'Tesorería', position: 'Operador de Mesa', status: 'Activo' },
];

export const MOCK_PREVIEW_ACCOUNTS: MockAccountRow[] = [
  { id: 1, username: 'jgarcia', person: 'García, Juan', accountType: 'Nominal', platform: 'Active Directory Core', status: 'Activa' },
  { id: 2, username: 'gperez_adm', person: 'Pérez, Gonzalo', accountType: 'Privilegiada', platform: 'SAP ERP Finanzas', status: 'Activa' },
  { id: 3, username: 'lmartinez', person: 'Martínez, Lucía', accountType: 'Nominal', platform: 'Salesforce CRM', status: 'Activa' },
  { id: 4, username: 'cfernandez_ops', person: 'Fernández, Carlos', accountType: 'Genérica', platform: 'Core Bancario Bantotal', status: 'Activa' },
  { id: 5, username: 'srodriguez', person: 'Rodríguez, Sofia', accountType: 'Nominal', platform: 'SWIFT Gateway', status: 'Activa' },
];

export const MOCK_PREVIEW_EXPECTED_ROWS: MockAccessRow[] = [
  { id: 1, type: 'Rol Técnico', code: 'SAP_FIN_ADMIN', name: 'Administrador Financiero SAP', criticality: 'Alta', status: 'Vigente', compliance: 'Conforme' },
  { id: 2, type: 'Permiso Técnico', code: 'CRM_OP_EDIT', name: 'Modificación de Cuentas Comerciales', criticality: 'Media', status: 'Vigente', compliance: 'Conforme' },
  { id: 3, type: 'Rol Técnico', code: 'CORE_CREDIT_APPROVER', name: 'Aprobador de Líneas Crediticias', criticality: 'Alta', status: 'Desvío', compliance: 'SoD Alerta' },
  { id: 4, type: 'Permiso Técnico', code: 'AD_CORP_VPN', name: 'Acceso VPN Corporativo', criticality: 'Baja', status: 'Vigente', compliance: 'Conforme' },
  { id: 5, type: 'Rol Técnico', code: 'SWIFT_MESA_OPERATOR', name: 'Operador de Transferencias SWIFT', criticality: 'Alta', status: 'Vigente', compliance: 'Conforme' },
];

export const MOCK_PREVIEW_CONNECTORS: MockConnectorRow[] = [
  { id: 1, code: 'CON-AD-01', name: 'Directorio Activo Corporativo', type: 'Active Directory / LDAP', status: 'Conectado', lastSync: 'Hoy 09:30' },
  { id: 2, code: 'CON-SAP-PRD', name: 'SAP ERP Producción', type: 'SAP NetWeaver RFC', status: 'Conectado', lastSync: 'Hoy 10:00' },
  { id: 3, code: 'CON-SF-CRM', name: 'Salesforce Cloud Financial', type: 'REST API OAuth2', status: 'Conectado', lastSync: 'Hoy 08:45' },
  { id: 4, code: 'CON-BT-CORE', name: 'Bantotal Core Bancario', type: 'Database Direct Connector', status: 'Conectado', lastSync: 'Hoy 09:15' },
];

export function CertificationPreviewLabPage() {
  const navigate = useNavigate();
  const location = useLocation();
  const state = (location.state as {
    campaignName?: string;
    scopeSummary?: string;
    includeAllOrg?: boolean;
    includeAllTech?: boolean;
  }) || {};

  const campaignName = state.campaignName || 'Campaña de certificación';
  const scopeSummary = state.scopeSummary || 'Origen organizativo → alcance técnico · 53 identidades · 1 plataformas · 15 aplicaciones · 43 permisos';
  const includeAllOrg = Boolean(state.includeAllOrg);
  const includeAllTech = Boolean(state.includeAllTech);

  // Columnas DataGrid para Personas
  const personColumns = useMemo<GridColDef<MockPersonRow>[]>(() => [
    {
      field: 'name',
      headerName: 'Identidad',
      flex: 1,
      minWidth: 160,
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
      minWidth: 180,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color">{params.value}</span>
      ),
    },
    {
      field: 'unit',
      headerName: 'Unidad Organizativa',
      flex: 1,
      minWidth: 160,
      renderCell: (params) => (
        <span className="text-xs text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'position',
      headerName: 'Puesto',
      flex: 1,
      minWidth: 160,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color">{params.value}</span>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 100,
      renderCell: (params) => (
        <Pill size="xs" variant="slate">{params.value}</Pill>
      ),
    },
  ], []);

  // Columnas DataGrid para Cuentas
  const accountColumns = useMemo<GridColDef<MockAccountRow>[]>(() => [
    {
      field: 'username',
      headerName: 'Cuenta / Login',
      flex: 1,
      minWidth: 140,
      renderCell: (params) => (
        <span className="text-xs font-bold font-mono text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'person',
      headerName: 'Identidad Propietaria',
      flex: 1,
      minWidth: 160,
      renderCell: (params) => (
        <span className="text-xs text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'accountType',
      headerName: 'Tipo de Cuenta',
      width: 130,
      renderCell: (params) => (
        <Pill size="xs" variant={params.value === 'Privilegiada' ? 'amber' : 'default'}>
          {params.value}
        </Pill>
      ),
    },
    {
      field: 'platform',
      headerName: 'Plataforma',
      flex: 1,
      minWidth: 170,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color">{params.value}</span>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 100,
      renderCell: (params) => (
        <Pill size="xs" variant="emerald">{params.value}</Pill>
      ),
    },
  ], []);

  // Columnas DataGrid para Accesos
  const accessColumns = useMemo<GridColDef<MockAccessRow>[]>(() => [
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
      width: 180,
      renderCell: (params) => (
        <span className="text-xs font-mono font-medium text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'name',
      headerName: 'Nombre de Acceso',
      flex: 1,
      minWidth: 200,
      renderCell: (params) => (
        <span className="text-xs font-medium text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'criticality',
      headerName: 'Criticidad',
      width: 110,
      renderCell: (params) => (
        <Pill
          size="xs"
          variant={params.value === 'Alta' ? 'rose' : params.value === 'Media' ? 'amber' : 'default'}
        >
          {params.value}
        </Pill>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 100,
      renderCell: (params) => (
        <Pill size="xs" variant={params.value === 'Vigente' ? 'emerald' : 'amber'}>
          {params.value}
        </Pill>
      ),
    },
    {
      field: 'compliance',
      headerName: 'Cumplimiento',
      width: 130,
      renderCell: (params) => (
        <span
          className={cn(
            'font-semibold text-[11px]',
            params.value.includes('Alerta')
              ? 'text-rose-600 '
              : 'text-emerald-600 '
          )}
        >
          {params.value}
        </span>
      ),
    },
  ], []);

  // Columnas DataGrid para Conectores
  const connectorColumns = useMemo<GridColDef<MockConnectorRow>[]>(() => [
    {
      field: 'code',
      headerName: 'Código',
      width: 140,
      renderCell: (params) => (
        <span className="text-xs font-mono font-medium text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'name',
      headerName: 'Conector',
      flex: 1,
      minWidth: 180,
      renderCell: (params) => (
        <span className="text-xs font-medium text-primary-color">{params.value}</span>
      ),
    },
    {
      field: 'type',
      headerName: 'Tipo de Conexión',
      flex: 1,
      minWidth: 170,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color">{params.value}</span>
      ),
    },
    {
      field: 'lastSync',
      headerName: 'Última Sincronización',
      width: 160,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color">{params.value}</span>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 110,
      renderCell: (params) => (
        <Pill size="xs" variant="emerald">{params.value}</Pill>
      ),
    },
  ], []);

  const samplePayload = JSON.stringify(
    {
      scope: scopeSummary,
      resolvedAt: new Date().toISOString(),
      evaluationVersion: 'certification-evaluation-v2',
      metrics: {
        totalPersons: includeAllOrg ? 3250 : 53,
        totalAccounts: includeAllTech ? 9600 : 53,
        totalPermissions: 51,
        activeConnectors: 4,
      },
      personsSample: MOCK_PREVIEW_PERSONS.map((p) => ({ name: p.name, legajo: p.employeeNumber })),
      accountsSample: MOCK_PREVIEW_ACCOUNTS.map((a) => ({ username: a.username, platform: a.platform })),
    },
    null,
    2
  );

  return (
    <PageContainer>
      <div className="flex flex-col gap-4 p-5 max-w-7xl mx-auto w-full">
        {/* Cabecera del Panel de Vista Previa */}
        <header className="flex flex-col md:flex-row md:items-center justify-between gap-3 p-4 rounded-xl border border-soft bg-white  shadow-2xs">
          <div className="flex flex-col gap-0.5">
            <div className="flex items-center gap-2">
              <span className="text-xs font-bold uppercase tracking-wider text-secondary-color">
                Vista Previa
              </span>
            </div>
            <h1 className="text-base font-bold text-primary-color tracking-tight">
              {campaignName}
            </h1>
            <p className="text-xs text-secondary-color max-w-2xl">
              {scopeSummary}
            </p>
          </div>

          <div className="flex items-center gap-2 shrink-0">
            <Button
              variant="outline"
              size="sm"
              onClick={() => navigate(-1)}
            >
              <ArrowLeft className="size-3.5 mr-1" />
              Volver a la edición
            </Button>
            <Button
              variant="primary"
              size="sm"
              onClick={() => navigate('/lab/dimensions')}
            >
              <ShieldCheck className="size-3.5 mr-1" />
              Lanzar campaña
            </Button>
          </div>
        </header>

        {/* 4 KPIs de Universo Resuelto */}
        <div className="grid grid-cols-2 lg:grid-cols-4 gap-2.5">
          <KpiStatCard
            title="Identidades"
            value={includeAllOrg ? "3,250" : "53"}
            description={
              <span>
                {includeAllOrg ? "Población activa total" : "Universo acotado por alcance"}
              </span>
            }
          />
          <KpiStatCard
            title="Cuentas"
            value={includeAllTech ? "9,600" : "53"}
            trend={{ value: "1:1", direction: "up" }}
            description={
              <span className="text-secondary-color">
                Asociadas a identidades activas
              </span>
            }
          />
          <KpiStatCard
            title="Accesos"
            value="51"
            description={
              <span>
                Permisos y roles auditables
              </span>
            }
          />
          <KpiStatCard
            title="Conectores"
            value="4"
            description={
              <span className="text-emerald-600  font-medium text-[11px]">
                Fuentes de evidencia en línea
              </span>
            }
          />
        </div>


        {/* Pestañas de Detalle con 4 DataGrids Compactos */}
        <div className="flex flex-col gap-2.5 rounded-xl border border-soft bg-white  p-4 shadow-2xs">
          <span className="text-xs font-bold text-primary-color">Detalle de Registros Resueltos</span>

          <Tabs defaultValue="persons">
            <Tab name="persons" label={`Identidades (${MOCK_PREVIEW_PERSONS.length})`}>
              <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
                <DataGrid<MockPersonRow>
                  rows={MOCK_PREVIEW_PERSONS}
                  columns={personColumns}
                  getRowId={(r) => r.id}
                  paginationMode="client"
                  autoHeight
                  hideFooter
                  rowHeight={34}
                  columnHeaderHeight={30}
                  size="sm"
                />
              </div>
            </Tab>

            <Tab name="accounts" label={`Cuentas (${MOCK_PREVIEW_ACCOUNTS.length})`}>
              <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
                <DataGrid<MockAccountRow>
                  rows={MOCK_PREVIEW_ACCOUNTS}
                  columns={accountColumns}
                  getRowId={(r) => r.id}
                  paginationMode="client"
                  autoHeight
                  hideFooter
                  rowHeight={34}
                  columnHeaderHeight={30}
                  size="sm"
                />
              </div>
            </Tab>

            <Tab name="access" label={`Accesos (${MOCK_PREVIEW_EXPECTED_ROWS.length})`}>
              <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
                <DataGrid<MockAccessRow>
                  rows={MOCK_PREVIEW_EXPECTED_ROWS}
                  columns={accessColumns}
                  getRowId={(r) => r.id}
                  paginationMode="client"
                  autoHeight
                  hideFooter
                  rowHeight={34}
                  columnHeaderHeight={30}
                  size="sm"
                />
              </div>
            </Tab>

            <Tab name="connectors" label={`Conectores (${MOCK_PREVIEW_CONNECTORS.length})`}>
              <div className="w-full mt-2 border border-soft rounded-lg overflow-hidden">
                <DataGrid<MockConnectorRow>
                  rows={MOCK_PREVIEW_CONNECTORS}
                  columns={connectorColumns}
                  getRowId={(r) => r.id}
                  paginationMode="client"
                  autoHeight
                  hideFooter
                  rowHeight={34}
                  columnHeaderHeight={30}
                  size="sm"
                />
              </div>
            </Tab>

            <Tab name="payload" label="Payload Auditable (JSON)">
              <div className="mt-2">
                <CodeBlock
                  code={samplePayload}
                  language="json"
                  filename="scope_evaluation_payload.json"
                  showLineNumbers={true}
                  copyable={true}
                  maxHeight="max-h-64"
                />
              </div>
            </Tab>
          </Tabs>
        </div>
      </div>
    </PageContainer>
  );
}

export default CertificationPreviewLabPage;
