# Reporte Detallado de Pruebas ABM (result.md)

Generado: 2026-10-10T04:32:11.811Z

## Resumen de Ejecución ABM

- Total de pasos evaluados: 1.
- Pasos exitosos: 0.
- Pasos fallidos/con error: 1.
- Pasos omitidos: 0.
- Limpiezas pendientes/fallidas: 0.

## 🔴 Resumen de Pasos Fallidos o con Advertencia

| Recurso | Método / Endpoint | Estado | Diagnóstico / Causa del Fallo |
|---|---|---|---|
| **ACCESSGOVERNANCEPOLICIES** | `GET /api/accessgovernancepolicies?page=1&pageSize=1` | ❌ Error de autenticación (401) | window.dispatchEvent is not a function |

---

## 📋 Detalle Paso a Paso por Recurso (con Request & Response Bodies)

### Recurso: [ACCESSGOVERNANCEPOLICIES]

#### GET `/api/accessgovernancepolicies?page=1&pageSize=1`
- **Estado**: ❌ Error de autenticación (401) | **Tiempo**: 44.9 ms
- **Identificador Test**: `HTTP-ABM-LIST-accessgovernancepolicies`

**Respuesta de la API (Response Body):**
```json
""
```

**Motivo / Diagnóstico de la Operación:**
> ℹ️ window.dispatchEvent is not a function
> **Causa Probable**: JWT ausente, vencido o login rechazado.



---

## Limpieza de datos temporales

- No quedaron datos temporales pendientes de limpieza.
