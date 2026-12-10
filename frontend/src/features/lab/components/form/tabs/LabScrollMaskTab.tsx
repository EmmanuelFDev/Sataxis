import { ScrollMask } from '@/shared/ui/ScrollMask';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { LabCard } from '../../ui/LabCard';
import { LabSection } from '../../ui/LabSection';

const SYSTEM_COMPONENTS = [
  { title: 'Thinking', tag: 'AI Trace', desc: 'Trazabilidad de razonamiento con estados y acordeón' },
  { title: 'Streaming Text', tag: 'Generativo', desc: 'Desenfoque progresivo, citas y preguntas de follow-up' },
  { title: 'Approval Card', tag: 'HITL', desc: 'Aprobación humana en esquina flotante con Z-Index máximo' },
  { title: 'Tool Chips', tag: 'Agent', desc: 'Filas compactas de llamadas a herramientas y file diffs' },
  { title: 'Task Rows', tag: 'Status', desc: 'Capsules y List con spinner ring y progreso' },
  { title: 'Chat Interface', tag: 'Copilot', desc: 'Panel conversacional interactivo' },
  { title: 'Prompt Bar', tag: 'Input', desc: 'Barra de comandos con sugerencias contextuales' },
  { title: 'Recommendation Card', tag: 'AI Rule', desc: 'Sugerencias de optimización de accesos' },
  { title: 'Context Cards', tag: 'Layout', desc: 'Tarjetas de contexto modular' },
  { title: 'Diff Table', tag: 'Audit', desc: 'Comparador de matrices real vs esperada' },
  { title: 'Records Table', tag: 'Data', desc: 'Tabla densa con virtualización' },
  { title: 'Filter Table', tag: 'Search', desc: 'Barra de filtros avanzados multidimensionales' },
  { title: 'Sidebar Nav', tag: 'Nav', desc: 'Navegación lateral con soporte responsive' },
  { title: 'Search Overlay', tag: 'Command', desc: 'Buscador global omnibox estilo Spotlight' },
  { title: 'Insight Cards', tag: 'Analytics', desc: SHOW_ORPHAN_REFERENCES ? 'Métricas de desvíos y cuentas huérfanas' : 'Métricas de desvíos' },
  { title: 'Code Block', tag: 'Viewer', desc: 'Visor de sentencias SQL y scripts PowerShell' },
  { title: 'Selection Actions', tag: 'Batch', desc: 'Barra de acciones masivas sobre selecciones' },
  { title: 'Breadcrumb Hierarchy', tag: 'Nav', desc: 'Migas de pan con dropdown organizacional' },
  { title: 'Editable Detail Panel', tag: 'Form', desc: 'Panel de split view con modo vista y edición' },
  { title: 'Custom Select', tag: 'Input', desc: 'Select con búsqueda integrada y portal' },
];

const PLATFORM_CHIPS = [
  { name: 'Active Directory', count: '1,420 cuentas', icon: '🏢' },
  { name: 'SQL Server DB', count: '38 roles', icon: '🗄️' },
  { name: 'Bantotal Core', count: '12 módulos', icon: '🏦' },
  { name: 'SAP RFC', count: '4 perfiles', icon: '📦' },
  { name: 'Azure Entra ID', count: '980 grupos', icon: '☁️' },
  { name: 'AS/400 iSeries', count: '15 librerías', icon: '🖥️' },
  { name: 'Oracle Security', count: '8 esquemas', icon: '🔐' },
  { name: 'Worker Sync', count: 'En línea', icon: '⚡' },
  { name: 'SoD Engine', count: '14 reglas', icon: '🛡️' },
  { name: 'Auditoría Q3', count: '45 evidencias', icon: '📋' },
];

export function LabScrollMaskTab() {
  return (
    <LabSection
      title="Test Harness de ScrollMask (Alpha Mask-Image Gradient)"
      description="Desvanecimiento suave en bordes de overflow con CSS mask-image sobre fondo blanco puro (sin depender de fondos oscuros), con soporte vertical y horizontal."
    >
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        <LabCard
          title="1. Lista Vertical con Overflow (Fondo Blanco)"
          subtitle="Desvanece hacia transparente abajo (o arriba si hay scroll)"
          badge="height='340px' · fadeSize='5rem'"
        >
          <ScrollMask
            height="340px"
            fadeSize="5rem"
            fadeEdges="both"
            dynamic={true}
            hideScrollbar={true}
            className="p-1"
          >
            <nav aria-label="Componentes del sistema">
              <p className="mb-2 text-xs font-semibold uppercase tracking-wider text-placeholder-color px-2">
                Catálogo de Componentes UI (30 ítems)
              </p>
              <ul className="flex flex-col gap-0.5">
                {SYSTEM_COMPONENTS.map((item, idx) => (
                  <li key={item.title}>
                    <button
                      type="button"
                      className="group flex w-full items-center justify-between gap-3 rounded-lg px-2.5 py-2 text-left transition-colors duration-150 hover:bg-muted/80 cursor-pointer"
                    >
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2">
                          <span className="text-[13px] font-medium text-slate-800 group-hover:text-blue-600 transition-colors">
                            {idx + 1}. {item.title}
                          </span>
                          <span className="rounded-md bg-muted border border-slate-200/60 px-1.5 py-0.2 text-[10.5px] font-mono text-slate-600">
                            {item.tag}
                          </span>
                        </div>
                        <p className="text-[11.5px] text-slate-500 truncate mt-0.5">
                          {item.desc}
                        </p>
                      </div>
                      <svg
                        width="14"
                        height="14"
                        viewBox="0 0 24 24"
                        fill="none"
                        stroke="currentColor"
                        strokeWidth="2.2"
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        className="text-slate-300 group-hover:text-slate-600 group-hover:translate-x-0.5 transition-all shrink-0"
                      >
                        <path d="M9 18l6-6-6-6" />
                      </svg>
                    </button>
                  </li>
                ))}
              </ul>
            </nav>
          </ScrollMask>
        </LabCard>

        <div className="flex flex-col gap-6">
          <LabCard
            title="2. Strip Horizontal con Overflow (Fondo Blanco)"
            subtitle="Desvanece a izquierda/derecha con scroll dinámico"
            badge="direction='horizontal'"
          >
            <ScrollMask
              direction="horizontal"
              fadeSize="4rem"
              fadeEdges="both"
              dynamic={true}
              hideScrollbar={true}
              className="py-1"
            >
              <div className="flex items-center gap-2.5 min-w-max px-1">
                {PLATFORM_CHIPS.map((chip) => (
                  <div
                    key={chip.name}
                    className="flex items-center gap-2 rounded-xl border border-slate-200/80 bg-slate-50/80 px-3.5 py-2.5 shadow-2xs hover:bg-muted hover:border-slate-300 transition-all cursor-pointer shrink-0"
                  >
                    <span className="text-base">{chip.icon}</span>
                    <div>
                      <span className="text-[12.5px] font-semibold text-slate-800 block leading-tight">
                        {chip.name}
                      </span>
                      <span className="text-xs text-slate-500 font-mono">
                        {chip.count}
                      </span>
                    </div>
                  </div>
                ))}
              </div>
            </ScrollMask>
          </LabCard>
        </div>
      </div>
    </LabSection>
  );
}
