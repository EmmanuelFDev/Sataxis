using System.Collections.Frozen;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

internal static class ReportColumnSchemaCatalog
{
    private static readonly FrozenDictionary<string, string> PersonListLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["nombre"] = "Nombre",
        ["notas"] = "Notas",
        ["posicion_principal"] = "Posición laboral principal",
        ["legajo"] = "Legajo",
        ["email"] = "Correo electrónico",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["estado"] = "Estado"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> AuditActivityLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["usuario"] = "Ejecutado por",
        ["solicitado_por"] = "Solicitado por",
        ["autor_motivo"] = "Motivo registrado por",
        ["tarea_origen"] = "Tarea de origen"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> ApplicationListLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["nombre"] = "Nombre",
        ["codigo"] = "Código",
        ["procesos_negocio"] = "Procesos de negocio",
        ["criticidad"] = "Criticidad",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["estado"] = "Estado"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> AgileListLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["nombre"] = "Nombre",
        ["codigo"] = "Código",
        ["tipo"] = "Tipo",
        ["responsable"] = "Responsable",
        ["tribe"] = "Tribe",
        ["dueno_producto"] = "Dueño del Producto",
        ["lider_tecnico"] = "Líder técnico",
        ["responsable_funcional"] = "Responsable funcional",
        ["configuraciones"] = "Configuraciones",
        ["identidades_vigentes"] = "Identidades vigentes",
        ["rol_agile"] = "Rol Agile",
        ["codigo_rol_agile"] = "Código de Rol Agile",
        ["tipo_estructura"] = "Tipo de estructura",
        ["estructura"] = "Estructura",
        ["acceso_tecnico"] = "Acceso técnico",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["estado"] = "Estado"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> FormalOrgListLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["nombre"] = "Nombre",
        ["codigo"] = "Código",
        ["tipo"] = "Tipo",
        ["responsable"] = "Responsable",
        ["criticidad"] = "Criticidad",
        ["modificado"] = "Última modificación",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["estado"] = "Estado"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> FormalOrgListReportCodes = new[]
    {
        "LIST_ORGANIZATION_UNITS",
        "LIST_ORGANIZATION_UNIT_TYPES",
        "LIST_BUSINESS_PROCESSES",
        "LIST_COST_CENTERS",
        "LIST_POSITIONS",
        "LIST_LABOR_ROLES"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> TechnicalAccessListLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["nombre"] = "Nombre",
        ["codigo"] = "Código",
        ["cuenta"] = "Nombre",
        ["legajo"] = "Legajo",
        ["tipo"] = "Tipo",
        ["dominio"] = "Dominio",
        ["persona"] = "Persona",
        ["clasificacion"] = "Clasificación",
        ["plataforma_tecnica"] = "Plataforma Técnica",
        ["aplicacion"] = "Aplicación",
        ["conector"] = "Conector",
        ["conexion"] = "Conexión",
        ["ambiente"] = "Ambiente",
        ["cantidad_conectores"] = "Cant. Conectores",
        ["responsable_tecnico"] = "Responsable técnico",
        ["responsable_funcional"] = "Responsable funcional",
        ["responsable_seguridad"] = "Responsable de seguridad",
        ["criticidad"] = "Criticidad",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["estado"] = "Estado"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> TechnicalAccessListReportCodes = new[]
    {
        "LIST_TECHNICAL_PLATFORMS",
        "LIST_TECHNICAL_ROLES",
        "LIST_TECHNICAL_PERMISSIONS",
        "LIST_ACCOUNTS",
        "LIST_TECHNICAL_CONNECTIONS",
        "LIST_CONNECTORS"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> GovernanceAndSecurityListLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["nombre"] = "Nombre",
        ["codigo"] = "Código",
        ["usuario"] = "Nombre de usuario",
        ["email"] = "Correo",
        ["roles_asignados"] = "Roles asignados",
        ["tipo"] = "Tipo",
        ["origen"] = "Origen",
        ["creado"] = "Creación",
        ["modificado"] = "Modificación",
        ["asignaciones"] = "Asignaciones",
        ["operacion"] = "Tipo de operación",
        ["id_publico"] = "ID público",
        ["numero_tarea"] = "Número de tarea",
        ["accion"] = "Acción",
        ["entidad"] = "Entidad",
        ["progreso"] = "Progreso",
        ["inicio"] = "Inicio",
        ["persona"] = "Identidad",
        ["cuenta"] = "Cuenta",
        ["aplicacion"] = "Aplicación",
        ["acceso"] = "Acceso",
        ["vencimiento"] = "Vencimiento",
        ["ejecutada"] = "Ejecutada",
        ["verificada"] = "Verificada",
        ["modo_ejecucion"] = "Modo de ejecución",
        ["requisitos"] = "Requisitos",
        ["alcance"] = "Alcance",
        ["otorgamiento"] = "Otorgamiento",
        ["revocacion"] = "Revocación",
        ["criticidad"] = "Criticidad",
        ["campaña"] = "Campaña",
        ["codigo_campaña"] = "Código de campaña",
        ["run_id"] = "Ejecución",
        ["inicio_ejecucion"] = "Inicio",
        ["fin_ejecucion"] = "Fin",
        ["items_evaluados"] = "Ítems evaluados",
        ["desvios_detectados"] = "Desvíos detectados",
        ["deteccion"] = "Desvío",
        ["plataforma_tecnica"] = "Plataforma Técnica",
        ["detectado"] = "Detectado",
        ["justificacion"] = "Justificación",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["estado"] = "Estado"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> GovernanceAndSecurityListReportCodes = new[]
    {
        "LIST_SYS_USERS",
        "LIST_SYS_GROUPS",
        "LIST_SYS_ROLES",
        "LIST_ACCESS_CHANGE_TASKS",
        "LIST_ACCESS_REMEDIATION_TASKS",
        "LIST_ACTION_GOVERNANCE_POLICIES",
        "LIST_ACCESS_GOVERNANCE_POLICIES",
        "LIST_CERTIFICATION_CAMPAIGNS",
        "LIST_CERTIFICATION_RUNS",
        "LIST_ACCESS_DEVIATIONS",
        "LIST_ACCESS_POLICY_EXCEPTIONS"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["acceso"] = "Acceso", ["acceso_esperado"] = "Acceso esperado", ["accion"] = "Acción", ["accion_recomendada"] = "Acción recomendada",
        ["alcance"] = "Alcance", ["alcance_consulta"] = "Alcance de consulta", ["alta"] = "Fecha de ingreso", ["aplicacion"] = "Aplicación",
        ["advertencias"] = "Advertencias", ["archivo"] = "Archivo", ["baja"] = "Fecha de baja", ["campaign_id"] = "ID de campaña", ["campaña"] = "Campaña",
        ["cantidad_capacidades_efectivas"] = "Capacidades efectivas", ["cantidad_cuentas_evaluadas"] = "Cuentas evaluadas", ["capacidades_efectivas"] = "Detalle de capacidades efectivas",
        ["categoria"] = "Categoría", ["centro_costo"] = "Centro de costo", ["certificacion"] = "Certificación", ["codigo"] = "Código",
        ["codigo_campaña"] = "Código de campaña", ["codigo_conector"] = "Código del Conector", ["codigo_objetivo"] = "Código del objetivo",
        ["codigo_politica"] = "Código de Política", ["codigo_recurso"] = "Código del Recurso",
        ["codigo_permiso"] = "Código del Permiso Técnico", ["cola"] = "Elemento de cola", ["comando_alta"] = "Comando / acción de alta",
        ["comando_baja"] = "Comando / acción de baja", ["comando_consulta"] = "Consulta del estado real", ["comando_reversion"] = "Reversión configurada",
        ["comando_validacion"] = "Verificación posterior", ["comparacion_accesos"] = "Comparación", ["conector"] = "Conector", ["conflicto"] = "Conflicto",
        ["contexto_afectado"] = "Contexto afectado", ["correlacion_tecnica"] = "Correlación técnica", ["creado"] = "Fecha de creación", ["criticidad"] = "Criticidad", ["cuenta"] = "Cuenta",
        ["cuenta_resuelta"] = "Cuenta resuelta", ["cuentas"] = "Cuentas asociadas", ["decision"] = "Decisión", ["descripcion"] = "Descripción",
        ["destino"] = "Objeto destino", ["desvio"] = "Desvío", ["detalle"] = "Detalle", ["detalle_error"] = "Detalle del error",
        ["cambio"] = "Resumen del cambio", ["campos_modificados"] = "Campos modificados", ["antes"] = "Antes", ["despues"] = "Después",
        ["motivo"] = "Motivo", ["registro"] = "Registro",
        ["detalle_excepcion"] = "Detalle de la excepción", ["detalle_resultado"] = "Detalle técnico del resultado", ["detalle_tecnico"] = "Detalle técnico",
        ["detalle_verificacion"] = "Detalle técnico de la verificación", ["deteccion"] = "ID de detección", ["detectado"] = "Fecha de detección",
        ["dominio"] = "Dominio", ["dry_run"] = "Prueba en seco", ["email"] = "Email", ["empresa"] = "Empresa", ["entidad"] = "Entidad",
        ["error"] = "Error", ["error_code"] = "Código de error", ["estado"] = "Estado", ["estado_evidencia"] = "Estado de evidencia",
        ["estado_laboral"] = "Estado laboral", ["estado_remediacion"] = "Estado de remediación", ["estado_tecnico"] = "Estado técnico",
        ["evidencia"] = "Evidencia", ["evidencia_fecha"] = "Fecha de evidencia", ["evidencia_desde"] = "Evidencia más antigua",
        ["esperado_calculado_al"] = "Esperado calculado al", ["fecha"] = "Fecha y hora", ["filas_error"] = "Filas con error",
        ["filas_totales"] = "Filas totales", ["filas_validas"] = "Filas válidas", ["fin_ejecucion"] = "Fin de ejecución", ["finalizacion_tecnica"] = "Finalización técnica",
        ["finalizado"] = "Finalización", ["fuente"] = "Fuente", ["fuentes_ejecucion"] = "Fuentes consultadas", ["hallazgo"] = "Desvío",
        ["huella_operacion"] = "Huella de la operación efectiva", ["huerfana"] = "Huérfana", ["id_externo_cuenta"] = "Identidad externa de Cuenta",
        ["identidad_recurso"] = "Identidad resuelta del Recurso", ["inicio_ejecucion"] = "Inicio de ejecución", ["ip"] = "IP", ["item"] = "Ítem",
        ["jerarquias_organizativas"] = "Jerarquías organizativas", ["justificacion"] = "Justificación", ["legajo"] = "Legajo",
        ["mecanismo_asignacion"] = "Cómo se asigna", ["mensaje"] = "Mensaje funcional", ["metodo"] = "Método", ["modificado"] = "Fecha de modificación",
        ["modo_aplicacion"] = "Modo de aplicación", ["modo_materializacion"] = "Modo de materialización", ["modulo"] = "Módulo",
        ["accion_politica"] = "Acción de la política", ["autoaprobacion"] = "Autoaprobación", ["autoaprobacion_permitida"] = "Autoaprobación permitida",
        ["ciclo"] = "Ciclo de aprobación", ["comentario"] = "Comentario de decisión", ["decisiones"] = "Decisiones del ciclo",
        ["decisor"] = "Usuario que decidió", ["designado"] = "Designado", ["efecto_solicitado"] = "Efecto solicitado",
        ["email_decisor"] = "Email del decisor", ["email_solicitante"] = "Email del solicitante", ["estado_ejecucion"] = "Estado de ejecución",
        ["estado_flujo"] = "Estado del flujo", ["fecha_decision"] = "Fecha de decisión", ["fecha_resolucion"] = "Fecha de resolución",
        ["fecha_solicitud"] = "Fecha de solicitud", ["fecha_verificacion"] = "Fecha de verificación", ["flujo"] = "ID del flujo",
        ["inicio_ciclo"] = "Inicio del ciclo", ["nivel"] = "Nivel", ["niveles_requeridos"] = "Niveles requeridos",
        ["niveles_resueltos"] = "Niveles resueltos", ["nombre_decisor"] = "Nombre del decisor", ["nombre_solicitante"] = "Nombre del solicitante",
        ["observaciones"] = "Observaciones", ["permiso_tecnico"] = "Permiso Técnico afectado", ["politica"] = "Política",
        ["propuesta"] = "Huella de la propuesta", ["resultado_solicitud"] = "Resultado de la solicitud", ["rol_tecnico"] = "Rol Técnico afectado",
        ["solicitante"] = "Solicitante", ["solicitud"] = "Solicitud", ["solicitud_padre"] = "Solicitud padre",
        ["tipo_designado"] = "Tipo de designado", ["tipo_recurso"] = "Tipo de recurso", ["tipo_solicitud"] = "Tipo de solicitud",
        ["vigencia_flujo"] = "Vigencia del flujo",
        ["aplicacion_id"] = "ID de la Aplicación", ["conector_id"] = "ID del Conector", ["cuenta_id"] = "ID de la Cuenta",
        ["decisor_id"] = "ID del decisor", ["designado_id"] = "ID del designado", ["permiso_tecnico_id"] = "ID del Permiso Técnico",
        ["persona_id"] = "ID de la Identidad", ["plataforma_tecnica_id"] = "ID de la Plataforma Técnica", ["recurso_id"] = "ID del recurso",
        ["rol_tecnico_id"] = "ID del Rol Técnico", ["solicitante_id"] = "ID del solicitante",
        ["motivo_cobertura"] = "Motivo de cobertura", ["nombre"] = "Nombre", ["notas"] = "Notas", ["objetivo_certificable"] = "Objetivo certificable",
        ["objeto_tecnico"] = "Objeto técnico", ["operacion"] = "Operación", ["origen"] = "Origen", ["origen_acceso"] = "Origen del acceso",
        ["padre"] = "Depende de", ["permiso"] = "Permiso Técnico", ["permisos_esperados"] = "Permisos esperados", ["permisos_observados"] = "Permisos observados",
        ["permitido"] = "Permitido", ["persona"] = "Identidad", ["plataforma"] = "Plataforma", ["plataforma_tecnica"] = "Plataforma Técnica",
        ["responsable_posicion_principal"] = "Responsable de la Posición principal",
        ["responsables_posiciones_laborales"] = "Responsables de Posiciones laborales",
        ["posicion_principal"] = "Posición principal", ["posiciones_laborales"] = "Posiciones laborales", ["privilegiada"] = "Privilegiada",
        ["prohibido"] = "Prohibido", ["puesto"] = "Rol / posición laboral", ["puesto_laboral"] = "Puesto laboral",
        ["puesto_rol_laboral"] = "Puesto / rol laboral", ["recomendacion"] = "Recomendación", ["recurso"] = "ID del Recurso Técnico",
        ["referencia_recurso"] = "Referencia del Recurso", ["regla"] = "Regla", ["relaciones_completas"] = "Relaciones completas",
        ["remediacion"] = "Remediación", ["requerido"] = "Requerido",
        ["requiere_aprobacion"] = "Requiere aprobación", ["responsable"] = "Responsable", ["resultado"] = "Resultado",
        ["resultado_codigo"] = "Código de resultado", ["resultado_comparacion"] = "Resultado de comparación", ["rol"] = "Rol",
        ["rol_laboral"] = "Rol laboral", ["rol_permiso"] = "Rol / permiso", ["rol_solicitado"] = "Rol solicitado",
        ["roles_esperados"] = "Roles esperados", ["roles_laborales"] = "Roles laborales", ["roles_observados"] = "Roles observados",
        ["roles"] = "Roles Técnicos", ["permisos"] = "Permisos Técnicos",
        ["run_id"] = "Ejecución", ["ruta"] = "Ruta", ["severidad"] = "Criticidad", ["sucursal"] = "Sucursal", ["tarea"] = "Tarea de remediación",
        ["tareas_pendientes"] = "Tareas pendientes",
        ["tecnica"] = "Técnica", ["tipo"] = "Tipo", ["tipo_acceso"] = "Tipo de acceso", ["tipo_carga"] = "Tipo de carga",
        ["tipo_conector"] = "Tipo de conector", ["tipo_conflicto"] = "Tipo de conflicto", ["tipo_evento"] = "Tipo de evento",
        ["tipo_fila"] = "Tipo de detalle", ["tipo_objetivo"] = "Tipo de objetivo", ["tipo_unidad_organizativa"] = "Tipo de unidad",
        ["tribe_squad"] = "Tribe / Squad", ["ultimo_login"] = "Último acceso", ["unidad_organizativa"] = "Unidad organizativa",
        ["usuario"] = "Usuario", ["vence"] = "Vencimiento de Cuenta", ["vencimiento"] = "Fecha límite", ["verificacion"] = "Verificación en plataforma",
        ["version_evaluacion"] = "Versión de evaluación"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> DateTimeColumns = new[]
    {
        "creado", "detectado", "ejecutada", "evidencia_fecha", "evidencia_desde", "esperado_calculado_al", "fecha", "fecha_decision", "fecha_resolucion", "fecha_solicitud", "fecha_verificacion",
        "fin_ejecucion", "finalizacion_tecnica", "finalizado", "inicio", "inicio_ciclo", "inicio_ejecucion", "modificado", "ultimo_login", "vence", "vencimiento", "verificada"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> DateColumns = new[] { "alta", "baja" }
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> NumberColumns = new[]
    {
        "advertencias", "cantidad_capacidades_efectivas", "cantidad_conectores", "cantidad_cuentas_evaluadas", "configuraciones", "desvios_detectados", "filas_error", "filas_totales", "filas_validas", "identidades_vigentes", "items_evaluados", "nivel",
        "niveles_requeridos", "niveles_resueltos", "decisiones_requeridas", "decisiones_aprobadas"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> ListColumns = new[]
    {
        "capacidades_efectivas", "cuentas", "fuentes_ejecucion", "jerarquias_organizativas", "permisos_esperados", "permisos_observados",
        "permisos", "posiciones_laborales", "roles", "roles_esperados", "roles_laborales", "roles_observados", "tareas_pendientes"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> BooleanColumns = new[]
    {
        "dry_run", "huerfana", "permitido", "privilegiada", "prohibido", "relaciones_completas", "requerido", "requiere_aprobacion", "tecnica"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> TechnicalColumns = new[]
    {
        "campaign_id", "codigo", "codigo_campaña", "codigo_conector", "codigo_objetivo", "codigo_permiso", "codigo_politica", "codigo_recurso", "codigo_rol_agile", "cola", "comando_alta", "comando_baja",
        "comando_consulta", "comando_reversion", "comando_validacion", "correlacion_tecnica", "detalle_tecnico", "deteccion", "error_code", "huella_operacion",
        "id_externo_cuenta", "identidad_recurso", "ip", "metodo", "recurso", "referencia_recurso", "resultado_codigo", "run_id", "ruta", "version_evaluacion",
        "aplicacion_id", "conector_id", "cuenta_id", "decisor_id", "designado_id", "permiso_tecnico_id", "persona_id", "plataforma_tecnica_id",
        "recurso_id", "rol_tecnico_id", "solicitante_id"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, ReportValueDomain> SemanticDomains = new Dictionary<string, ReportValueDomain>(StringComparer.OrdinalIgnoreCase)
    {
        ["accion"] = ReportValueDomain.AuditAction,
        ["alcance_consulta"] = ReportValueDomain.QueryScope,
        ["comparacion_accesos"] = ReportValueDomain.AccessComparison,
        ["criticidad"] = ReportValueDomain.Criticality,
        ["decision"] = ReportValueDomain.Status,
        ["entidad"] = ReportValueDomain.AuditEntity,
        ["categoria"] = ReportValueDomain.AuditCategory,
        ["tipo_evento"] = ReportValueDomain.AuditEventType,
        ["estado"] = ReportValueDomain.Status,
        ["estado_evidencia"] = ReportValueDomain.EvidenceStatus,
        ["estado_laboral"] = ReportValueDomain.Status,
        ["estado_remediacion"] = ReportValueDomain.Status,
        ["estado_tecnico"] = ReportValueDomain.Status,
        ["modo_aplicacion"] = ReportValueDomain.ApplicationMode,
        ["modo_materializacion"] = ReportValueDomain.MaterializationMode,
        ["modulo"] = ReportValueDomain.AuditModule,
        ["resultado"] = ReportValueDomain.Result,
        ["resultado_comparacion"] = ReportValueDomain.AccessComparison,
        ["severidad"] = ReportValueDomain.Severity,
        ["tipo_carga"] = ReportValueDomain.LoadType,
        ["tipo_objetivo"] = ReportValueDomain.CertificationTarget,
        ["verificacion"] = ReportValueDomain.Status
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> EmptyValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["alta"] = "Sin fecha", ["baja"] = "Sin fecha", ["creado"] = "Sin fecha", ["detectado"] = "Sin fecha", ["evidencia_fecha"] = "Sin fecha",
        ["fecha"] = "Sin fecha", ["fin_ejecucion"] = "Sin fecha", ["finalizado"] = "Sin fecha", ["inicio_ejecucion"] = "Sin fecha", ["modificado"] = "Sin fecha",
        ["ultimo_login"] = "Sin fecha", ["vence"] = "Sin fecha", ["vencimiento"] = "Sin fecha", ["padre"] = "Sin asignar",
        ["responsable"] = "Sin asignar", ["error"] = "Sin error", ["evidencia"] = "Sin evidencia"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> Keys => Labels.Keys;

    public static ReportColumnSchema Resolve(string reportCode, string key)
    {
        if (!TryResolve(reportCode, key, out var schema))
        {
            throw new InvalidOperationException($"La columna '{key}' del reporte '{reportCode}' no tiene metadata de presentación canónica.");
        }

        return schema;
    }

    public static bool TryResolve(string reportCode, string key, out ReportColumnSchema schema)
    {
        var approvalLabel = reportCode.Equals("APPROVAL_HISTORY", StringComparison.OrdinalIgnoreCase)
            ? ReportService.ApprovalColumnLabels.GetValueOrDefault(key)
            : null;
        var auditActivityLabel = reportCode.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
            ? AuditActivityLabels.GetValueOrDefault(key)
            : null;
        var reportLabel = reportCode.Equals("LIST_PERSONS", StringComparison.OrdinalIgnoreCase)
            ? PersonListLabels.GetValueOrDefault(key)
            : null;
        var appLabel = reportCode.Equals("LIST_APPLICATIONS", StringComparison.OrdinalIgnoreCase)
            ? ApplicationListLabels.GetValueOrDefault(key)
            : null;
        var agileLabel = reportCode.StartsWith("LIST_AGILE_", StringComparison.OrdinalIgnoreCase)
            ? AgileListLabels.GetValueOrDefault(key)
            : null;
        var formalOrgLabel = FormalOrgListReportCodes.Contains(reportCode)
            ? FormalOrgListLabels.GetValueOrDefault(key)
            : null;
        var technicalAccessLabel = TechnicalAccessListReportCodes.Contains(reportCode)
            ? TechnicalAccessListLabels.GetValueOrDefault(key)
            : null;
        var governanceSecurityLabel = GovernanceAndSecurityListReportCodes.Contains(reportCode)
            ? GovernanceAndSecurityListLabels.GetValueOrDefault(key)
            : null;
        var hasDefaultLabel = Labels.TryGetValue(key, out var defaultLabel);
        if (approvalLabel is null && auditActivityLabel is null && reportLabel is null && appLabel is null && agileLabel is null && formalOrgLabel is null && technicalAccessLabel is null && governanceSecurityLabel is null && !hasDefaultLabel)
        {
            schema = null!;
            return false;
        }
        var label = approvalLabel ?? auditActivityLabel ?? reportLabel ?? appLabel ?? agileLabel ?? formalOrgLabel ?? technicalAccessLabel ?? governanceSecurityLabel ?? defaultLabel!;

        var emptyValue = EmptyValues.GetValueOrDefault(key, "—");
        if (TryResolveSemanticDomain(reportCode, key, out var domain))
        {
            schema = new ReportColumnSchema(key, label, ReportValueKind.Semantic, domain, emptyValue);
            return true;
        }
        if (DateColumns.Contains(key)) schema = new ReportColumnSchema(key, label, ReportValueKind.Date, null, emptyValue);
        else if (DateTimeColumns.Contains(key)) schema = new ReportColumnSchema(key, label, ReportValueKind.DateTime, null, emptyValue);
        else if (NumberColumns.Contains(key)) schema = new ReportColumnSchema(key, label, ReportValueKind.Number, null, emptyValue);
        else if (ListColumns.Contains(key)) schema = new ReportColumnSchema(key, label, ReportValueKind.List, null, emptyValue);
        else if (BooleanColumns.Contains(key)) schema = new ReportColumnSchema(key, label, ReportValueKind.Boolean, null, "No informado");
        else if (TechnicalColumns.Contains(key)) schema = new ReportColumnSchema(key, label, ReportValueKind.Technical, null, emptyValue, true);
        else schema = new ReportColumnSchema(key, label, ReportValueKind.Text, null, emptyValue);
        return true;
    }

    private static bool TryResolveSemanticDomain(string reportCode, string key, out ReportValueDomain domain)
    {
        var normalizedCode = (reportCode ?? string.Empty).Trim().ToUpperInvariant();
        if (GovernanceAndSecurityListReportCodes.Contains(normalizedCode)
            && (key.Equals("accion", StringComparison.OrdinalIgnoreCase)
                || key.Equals("entidad", StringComparison.OrdinalIgnoreCase)
                || key.Equals("estado", StringComparison.OrdinalIgnoreCase)))
        {
            domain = default;
            return false;
        }
        if (normalizedCode == "APPROVAL_HISTORY"
            && (key.Equals("accion", StringComparison.OrdinalIgnoreCase)
                || key.Equals("decision", StringComparison.OrdinalIgnoreCase)
                || key.Equals("resultado", StringComparison.OrdinalIgnoreCase)))
        {
            domain = default;
            return false;
        }
        if (normalizedCode == "PLATFORM_CHANGE_EVIDENCE")
        {
            if (key.Equals("plataforma", StringComparison.OrdinalIgnoreCase))
            {
                domain = ReportValueDomain.PlatformProvider;
                return true;
            }
            if (key.Equals("operacion", StringComparison.OrdinalIgnoreCase))
            {
                domain = ReportValueDomain.PlatformChangeOperation;
                return true;
            }
            if (key.Equals("estado", StringComparison.OrdinalIgnoreCase))
            {
                domain = ReportValueDomain.PlatformEvidenceStatus;
                return true;
            }
            if (key.Equals("resultado", StringComparison.OrdinalIgnoreCase)
                || key.Equals("verificacion", StringComparison.OrdinalIgnoreCase))
            {
                domain = default;
                return false;
            }
        }
        if (key.Equals("resultado", StringComparison.OrdinalIgnoreCase)
            && normalizedCode is not ("AUD_LOGIN" or "AUD_ACTIVITY" or "LOAD_EVENTS"))
        {
            domain = default;
            return false;
        }
        if (key.Equals("verificacion", StringComparison.OrdinalIgnoreCase)
            || key.Equals("estado_tecnico", StringComparison.OrdinalIgnoreCase))
        {
            domain = default;
            return false;
        }
        return SemanticDomains.TryGetValue(key, out domain);
    }
}
