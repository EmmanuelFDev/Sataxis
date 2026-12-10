export type OperationsLink = {
  title: string;
  detail: string;
  to: string;
};

export type OperationsModule = OperationsLink & {
  icon: string;
};

export const enterpriseFlow: readonly OperationsLink[] = [
  { title: "1. Cargar estructura organizativa", detail: "Empresas, tipos configurables, unidades jerárquicas, posiciones y responsables.", to: "/org-tree" },
  { title: "2. Integrar identidades desde la fuente de origen", detail: "La fuente de origen alimenta legajo, estado, manager, unidad organizativa, posición y cuentas base.", to: "/connectors" },
  { title: "3. Definir Plataformas Técnicas y Aplicaciones", detail: "Cada Aplicación pertenece a una Plataforma Técnica y tiene responsables funcionales y técnicos.", to: "/technicalplatforms" },
  { title: "4. Definir el modelo de acceso", detail: "Posiciones, Roles Laborales, Roles Técnicos, Permisos Técnicos y Roles Agile.", to: "/laborroles" },
  { title: "5. Leer plataformas reales", detail: "AD, SQL, Oracle, SAP, AS400 y Bantotal: cuentas, grupos, roles y permisos detectados.", to: "/connectors" },
  { title: "6. Ejecutar certificación", detail: "Seleccionar alcance, objeto a certificar, conectores resueltos y fecha límite.", to: "/certification-process" },
  { title: "7. Revisar resultados", detail: "Ver avance, desvíos, ítems pendientes, decisiones y evidencia.", to: "/certification-campaigns" },
  { title: "8. Revisar y auditar", detail: "Analizar desvíos, evidencias y trazabilidad de certificación.", to: "/accessdeviations" },
];

export const enterpriseModules: readonly OperationsModule[] = [
  { title: "Conectores", detail: "Definición de lectura hacia plataformas reales.", to: "/connectors", icon: "🔌" },
  { title: "Desvíos", detail: "Diferencias entre acceso esperado y acceso real.", to: "/accessdeviations", icon: "🚨" },
  { title: "Campañas", detail: "Revisión de accesos por certificadores.", to: "/certification-campaigns", icon: "✅" },
  { title: "Modelo de acceso", detail: "Posiciones, roles laborales, roles técnicos y permisos.", to: "/laborroles", icon: "🧩" },
  { title: "Reportes", detail: "Evidencia para auditoría y cumplimiento.", to: "/reports", icon: "📊" },
  { title: "Auditoría", detail: "Trazabilidad de cada acción sensible.", to: "/audit", icon: "🧾" },
];
