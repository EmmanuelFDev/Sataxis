using System.Globalization;

namespace SATAxis.Infrastructure.Services;

internal static class ReportRowOrdering
{
    private static readonly IReadOnlyDictionary<string, string> ColumnsByReport = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["APPROVAL_HISTORY"] = "solicitud ciclo fecha_solicitud fecha_resolucion solicitante nombre_solicitante email_solicitante origen accion tipo_recurso recurso codigo_recurso recurso_id politica codigo_politica resultado_solicitud niveles_requeridos niveles_resueltos nivel designado tipo_designado decisor nombre_decisor fecha_decision decision decisiones_requeridas decisiones_aprobadas",
        ["AUD_LOGIN"] = "fecha usuario accion resultado ip codigo correlacion_tecnica",
        ["AUD_ACTIVITY"] = "fecha accion usuario solicitado_por categoria entidad registro campos_modificados antes despues motivo resultado cambio modulo severidad mensaje detalle_error error_code metodo ruta fuente tipo_evento codigo autor_motivo tarea_origen correlacion_tecnica",
        ["LOAD_EVENTS"] = "fecha usuario accion resultado codigo correlacion_tecnica",
        ["CERT_CAMPAIGN_RESULTS"] = "campaña inicio_ejecucion fin_ejecucion tipo_fila plataforma_tecnica aplicacion persona legajo cuenta rol_permiso origen_acceso resultado hallazgo severidad decision accion_recomendada evidencia justificacion",
        ["CERT_DEVIATIONS"] = "deteccion detectado evidencia_fecha origen resultado_comparacion desvio creado modificado vencimiento tipo severidad estado persona legajo cuenta plataforma_tecnica aplicacion rol_permiso descripcion recomendacion evidencia",
        ["ORG_PERSONNEL_BY_POSITION"] = "legajo persona email empresa sucursal unidad_organizativa tipo_unidad_organizativa centro_costo posicion_principal responsable_posicion_principal cuentas estado_laboral alta baja relaciones_completas",
        ["ORG_STRUCTURE"] = "tipo codigo nombre padre estado creado modificado",
        ["ACCESS_BY_PERSON"] = "persona legajo cuenta plataforma_tecnica privilegiada tecnica huerfana ultimo_login vence esperado_calculado_al evidencia_desde evidencia_fecha estado_evidencia",
        ["ACCESS_BY_TECHNICAL_PLATFORM"] = "plataforma_tecnica cuenta persona privilegiada tecnica huerfana ultimo_login vence esperado_calculado_al evidencia_desde evidencia_fecha estado_evidencia",
        ["PLATFORM_CHANGE_EVIDENCE"] = "fecha finalizado tarea cola correlacion_tecnica persona legajo cuenta cuenta_resuelta id_externo_cuenta codigo_conector conector plataforma operacion codigo_permiso permiso recurso referencia_recurso identidad_recurso destino estado resultado verificacion error huella_operacion fuente",
        ["EXPECTED_MODEL"] = "puesto plataforma_tecnica aplicacion tipo acceso_esperado mecanismo_asignacion objeto_tecnico conector modo_aplicacion requerido criticidad estado",
        ["SOD_CONFLICTS"] = "regla persona cuenta plataforma_tecnica severidad estado detalle detectado",
        ["REMEDIATION"] = "remediacion certificacion campaña persona legajo cuenta plataforma_tecnica aplicacion rol_permiso estado accion_recomendada resultado evidencia responsable vence creado",
        ["LIST_PERSONS"] = "nombre notas posicion_principal legajo email tareas_pendientes estado",
        ["LIST_APPLICATIONS"] = "nombre codigo procesos_negocio criticidad tareas_pendientes estado",
        ["LIST_AGILE_TRIBES"] = "nombre codigo responsable identidades_vigentes tareas_pendientes estado",
        ["LIST_AGILE_SQUADS"] = "nombre codigo tribe dueno_producto lider_tecnico responsable_funcional identidades_vigentes tareas_pendientes estado",
        ["LIST_AGILE_CHAPTERS"] = "nombre codigo responsable identidades_vigentes tareas_pendientes estado",
        ["LIST_AGILE_GUILDS"] = "nombre codigo responsable identidades_vigentes tareas_pendientes estado",
        ["LIST_AGILE_ROLES"] = "nombre codigo configuraciones identidades_vigentes tareas_pendientes estado",
        ["LIST_AGILE_ROLE_CONFIGURATIONS"] = "rol_agile codigo_rol_agile tipo_estructura estructura acceso_tecnico identidades_vigentes tareas_pendientes estado",
        ["LIST_AGILE_OVERVIEW"] = "nombre codigo tipo tareas_pendientes estado",
        ["LIST_ORGANIZATION_UNITS"] = "nombre codigo tipo responsable tareas_pendientes estado",
        ["LIST_ORGANIZATION_UNIT_TYPES"] = "nombre codigo tareas_pendientes estado",
        ["LIST_BUSINESS_PROCESSES"] = "nombre codigo tareas_pendientes estado",
        ["LIST_COST_CENTERS"] = "nombre codigo tareas_pendientes estado",
        ["LIST_POSITIONS"] = "nombre codigo criticidad responsable tareas_pendientes estado",
        ["LIST_LABOR_ROLES"] = "nombre codigo criticidad modificado tareas_pendientes estado",
        ["LIST_TECHNICAL_PLATFORMS"] = "nombre codigo tipo responsable_tecnico responsable_funcional responsable_seguridad criticidad tareas_pendientes estado",
        ["LIST_TECHNICAL_ROLES"] = "nombre codigo plataforma_tecnica aplicacion conector criticidad tareas_pendientes estado",
        ["LIST_TECHNICAL_PERMISSIONS"] = "nombre codigo plataforma_tecnica aplicacion conector criticidad tareas_pendientes estado",
        ["LIST_ACCOUNTS"] = "cuenta legajo plataforma_tecnica tipo dominio persona clasificacion tareas_pendientes estado",
        ["LIST_TECHNICAL_CONNECTIONS"] = "nombre codigo tipo plataforma_tecnica cantidad_conectores tareas_pendientes estado",
        ["LIST_CONNECTORS"] = "nombre codigo tipo plataforma_tecnica conexion ambiente tareas_pendientes estado",
        ["LIST_SYS_USERS"] = "nombre usuario email roles_asignados tipo tareas_pendientes estado",
        ["LIST_SYS_GROUPS"] = "nombre codigo origen creado modificado tareas_pendientes estado",
        ["LIST_SYS_ROLES"] = "nombre codigo tipo asignaciones tareas_pendientes estado",
        ["LIST_ACCESS_CHANGE_TASKS"] = "operacion id_publico accion entidad progreso creado inicio estado",
        ["LIST_ACCESS_REMEDIATION_TASKS"] = "operacion numero_tarea persona cuenta aplicacion acceso creado vencimiento ejecutada verificada tareas_pendientes estado",
        ["LIST_ACTION_GOVERNANCE_POLICIES"] = "nombre codigo entidad operacion modo_ejecucion requisitos tareas_pendientes estado",
        ["LIST_ACCESS_GOVERNANCE_POLICIES"] = "nombre codigo alcance requisitos otorgamiento revocacion creado modificado criticidad tareas_pendientes estado",
        ["LIST_CERTIFICATION_CAMPAIGNS"] = "nombre codigo tipo modo_ejecucion creado modificado tareas_pendientes estado",
        ["LIST_CERTIFICATION_RUNS"] = "campaña codigo_campaña run_id modo_ejecucion inicio_ejecucion fin_ejecucion items_evaluados desvios_detectados estado",
        ["LIST_ACCESS_DEVIATIONS"] = "deteccion tipo persona cuenta plataforma_tecnica aplicacion acceso criticidad detectado estado",
        ["LIST_ACCESS_POLICY_EXCEPTIONS"] = "persona cuenta justificacion vencimiento creado estado"
    };
    private static readonly HashSet<string> Numbers = new("item cuentas configuraciones identidades_vigentes cantidad_conectores items_evaluados desvios_detectados filas_totales filas_validas filas_error advertencias cantidad_cuentas_evaluadas cantidad_capacidades_efectivas nivel niveles_requeridos niveles_resueltos decisiones_requeridas decisiones_aprobadas".Split(' '), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Instants = new("fecha finalizado inicio inicio_ejecucion fin_ejecucion creado modificado vencimiento ejecutada verificada ultimo_login vence detectado evidencia_fecha evidencia_desde esperado_calculado_al fecha_solicitud inicio_ciclo fecha_resolucion fecha_decision fecha_verificacion".Split(' '), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> CalendarDates = new(new[] { "alta", "baja" }, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> EmptyLabels = new(new[] { "—", "-", "Sin persona vinculada", "Cuenta sin persona", "Sin identidad vinculada", "Cuenta sin identidad", "Identidad pendiente de vinculación", "Sin cuenta vinculada", "Sin conector vinculado", "Sin conector configurado", "Sin resultado registrado", "No informada · Sin estado", "No informada", "No informado", "Sin Recurso Técnico vinculado", "Sin Permiso Técnico vinculado" }, StringComparer.OrdinalIgnoreCase);
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-AR").CompareInfo;

    internal static IReadOnlyCollection<string> MissingValues => EmptyLabels;
    internal static void EnsureSortable(string reportCode, string column)
    {
        if (!ColumnsByReport.TryGetValue(reportCode, out var allowed) || !allowed.Split(' ').Contains(column, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("La columna seleccionada no admite ordenamiento en este reporte.");
    }

    public static List<Dictionary<string, string>> Apply(IEnumerable<Dictionary<string, string>> source, IReadOnlyDictionary<string, string> filters, int limit, string reportCode)
    {
        var rows = source.Select((row, index) => (Row: row, Index: index)).ToList();
        if (!filters.TryGetValue("sortBy", out var column) || string.IsNullOrWhiteSpace(column))
            return rows.Take(limit).Select(x => x.Row).ToList();
        column = column.Trim().ToLowerInvariant();
        EnsureSortable(reportCode, column);
        var descending = filters.TryGetValue("sortDir", out var direction) && direction.Equals("desc", StringComparison.OrdinalIgnoreCase);
        rows.Sort((left, right) =>
        {
            var comparison = Compare(Value(left.Row, column), Value(right.Row, column), column, descending);
            if (comparison != 0) return comparison;
            comparison = StringComparer.Ordinal.Compare(Value(left.Row, "__sort_id"), Value(right.Row, "__sort_id"));
            return comparison != 0 ? comparison : left.Index.CompareTo(right.Index);
        });
        return rows.Take(limit).Select(x => x.Row).ToList();
    }

    public static bool IsNumber(string column) => Numbers.Contains(column);
    public static bool IsCalendarDate(string column) => CalendarDates.Contains(column);
    public static bool IsInstant(string column) => Instants.Contains(column);

    private static string Value(Dictionary<string, string> row, string key) => row.GetValueOrDefault(key, string.Empty)?.Trim().Replace("\u001F", " · ", StringComparison.Ordinal) ?? string.Empty;

    private static int Compare(string left, string right, string column, bool descending)
    {
        var leftMissing = string.IsNullOrWhiteSpace(left) || EmptyLabels.Contains(left);
        var rightMissing = string.IsNullOrWhiteSpace(right) || EmptyLabels.Contains(right);
        int comparison;
        if (Numbers.Contains(column))
        {
            leftMissing |= !decimal.TryParse(left, NumberStyles.Number, CultureInfo.InvariantCulture, out var leftNumber);
            rightMissing |= !decimal.TryParse(right, NumberStyles.Number, CultureInfo.InvariantCulture, out var rightNumber);
            comparison = leftNumber.CompareTo(rightNumber);
        }
        else if (Instants.Contains(column))
        {
            leftMissing |= !DateTimeOffset.TryParseExact(left, "yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var leftInstant);
            rightMissing |= !DateTimeOffset.TryParseExact(right, "yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rightInstant);
            comparison = leftInstant.CompareTo(rightInstant);
        }
        else if (CalendarDates.Contains(column))
        {
            leftMissing |= !DateOnly.TryParseExact(left, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var leftDate);
            rightMissing |= !DateOnly.TryParseExact(right, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rightDate);
            comparison = leftDate.CompareTo(rightDate);
        }
        else comparison = Spanish.Compare(left, right, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        if (leftMissing != rightMissing) return leftMissing ? 1 : -1;
        if (leftMissing) return 0;
        return descending ? -comparison : comparison;
    }
}
