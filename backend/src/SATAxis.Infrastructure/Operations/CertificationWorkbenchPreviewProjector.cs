namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchPreviewProjector
{
    internal static object Project(
        ScopeResult scope,
        string scopeType,
        string originType,
        IReadOnlyDictionary<Guid, string> primaryPositionNames
    )
    {
        var plan = BuildCertificationPlan(scopeType);
        return new
        {
            scope = scope.Name,
            scopeType,
            originType,
            purpose = plan.Purpose,
            resolver = plan.Resolver,
            persons = scope.Persons.Select(person => new Dictionary<string, object?>(person)
            {
                ["primaryPositionName"] = primaryPositionNames.GetValueOrDefault((Guid)person["id"]!)
            }).ToList(),
            accounts = scope.Accounts,
            expectedRows = scope.ExpectedRows,
            expectedRowsTotal = scope.ExpectedRows.Count,
            actualReadPlan = BuildActualReadPlan(scopeType),
            expectedReadPlan = BuildExpectedReadPlan(scopeType),
            auditChecklist = BuildAuditChecklist(scopeType),
            connectorRequirements = BuildConnectorRequirements(
                scopeType,
                scope.Connectors
            ),
            connectors = scope.Connectors,
            applications = scope.BusinessApplications,
            roles = scope.Roles,
            permissions = scope.Permissions,
            accountBreakdown = new[]
            {
                new
                {
                    label = "Cuentas",
                    value = scope.Accounts.Count
                },
                new
                {
                    label = "Privilegiadas",
                    value = scope.Accounts.Count(
                        x => GetBool(
                            x,
                            "isPrivileged"
                        )
                    )
                }
            },
            criticalityBreakdown = new[]
            {
                new
                {
                    label = "Alta/Crítica",
                    value = scope.Permissions.Count(
                        x => StringValue(
                            x,
                            "criticality"
                        ) is "High" or "Critical"
                    )
                },
                new
                {
                    label = "Media/Baja",
                    value = scope.Permissions.Count
                }
            },
            certificationModes = new[]
            {
                new
                {
                    mode = "Revisión por certificador",
                    items = scope.Accounts.Count
                },
                new
                {
                    mode = "Evidencia automática",
                    items = Math.Min(
                        5,
                        scope.Accounts.Count
                    )
                }
            },
            warnings = scope.Warnings
        };
    }

    private static CertificationWorkbenchPreviewPlan BuildCertificationPlan(
        string scopeType
    )
    {
        var normalized = (scopeType ?? "Application").Trim();
        return normalized.ToLowerInvariant() switch
        {
            "application" => new CertificationWorkbenchPreviewPlan(
                "Certifica roles, permisos y cuentas efectivos de una aplicación.",
                "ApplicationScopeResolver"
            ),
            "technicalplatform" => new CertificationWorkbenchPreviewPlan(
                "Certifica todos los accesos efectivos de una Plataforma Técnica.",
                "TechnicalPlatformScopeResolver"
            ),
            "organizationunit" => new CertificationWorkbenchPreviewPlan(
                "Certifica un nodo del organigrama y, opcionalmente, toda su rama descendiente.",
                "OrganizationTreeScopeResolver"
            ),
            "branch" => new CertificationWorkbenchPreviewPlan(
                "Certifica una sucursal completa con identidades, puestos, cuentas y accesos.",
                "BranchScopeResolver"
            ),
            "tribe" => new CertificationWorkbenchPreviewPlan(
                "Certifica una Tribe y su alcance operativo.",
                "TribeScopeResolver"
            ),
            "squad" => new CertificationWorkbenchPreviewPlan(
                "Certifica un Squad y las identidades que operan dentro del alcance ágil.",
                "SquadScopeResolver"
            ),
            "chapter" => new CertificationWorkbenchPreviewPlan(
                "Certifica un Chapter y sus integrantes dentro de una Tribe.",
                "ChapterScopeResolver"
            ),
            "guild" => new CertificationWorkbenchPreviewPlan(
                "Certifica una Guild y sus integrantes.",
                "GuildScopeResolver"
            ),
            "laborrole" => new CertificationWorkbenchPreviewPlan(
                "Certifica a las identidades que tienen un rol laboral directo o derivado de su posición.",
                "LaborRoleScopeResolver"
            ),
            "person" or "byperson" => new CertificationWorkbenchPreviewPlan(
                "Certifica todos los accesos asociados a una identidad.",
                "PersonScopeResolver"
            ),
            "personapplication" => new CertificationWorkbenchPreviewPlan(
                "Certifica una identidad dentro de una aplicación.",
                "PersonApplicationScopeResolver"
            ),
            "persontechnicalplatform" => new CertificationWorkbenchPreviewPlan(
                "Certifica las cuentas de una identidad dentro de una Plataforma Técnica.",
                "PersonTechnicalPlatformScopeResolver"
            ),
            "role" or "profile" => new CertificationWorkbenchPreviewPlan(
                "Certifica quién tiene un rol/perfil y si corresponde al modelo esperado.",
                "RoleScopeResolver"
            ),
            "permission" => new CertificationWorkbenchPreviewPlan(
                "Certifica grants, transacciones o permisos técnicos específicos.",
                "PermissionScopeResolver"
            ),
            "critical" or "criticalpermissions" => new CertificationWorkbenchPreviewPlan(
                "Prioriza accesos críticos, privilegiados y conflictos de segregación de funciones.",
                "CriticalAccessScopeResolver"
            ),
            "account" => new CertificationWorkbenchPreviewPlan(
                "Certifica una cuenta nominativa, de servicio o compartida.",
                "AccountScopeResolver"
            ),
            "area" or "department" => new CertificationWorkbenchPreviewPlan(
                "Certifica una unidad organizativa y, opcionalmente, sus descendientes.",
                "OrganizationTreeScopeResolver"
            ),
            "position" or "functionalposition" => new CertificationWorkbenchPreviewPlan(
                "Valida accesos esperados por puesto funcional.",
                "PositionScopeResolver"
            ),
            _ => new CertificationWorkbenchPreviewPlan(
                "Certificación de alcance definido por el usuario.",
                "GenericScopeResolver"
            )
        };
    }

    private static object[] BuildExpectedReadPlan(
        string scopeType
    )
    {
        return new object[]
        {
            new
            {
                step = "Modelo esperado SATAxis",
                detail = "Identidades, cuentas, posiciones laborales, Roles Laborales, Roles Técnicos, Permisos Técnicos, excepciones e incompatibilidades del alcance."
            },
            new
            {
                step = "Relaciones de aplicación",
                detail = "Aplicación, conectores asociados, Roles Técnicos, Permisos Técnicos y comandos de consulta o aplicación definidos en cada permiso."
            },
            new
            {
                step = "Justificación",
                detail = "El motor determina si el acceso corresponde por puesto, rol laboral, asignación manual, excepción aprobada o vigencia temporal."
            }
        };
    }

    private static object[] BuildActualReadPlan(
        string scopeType
    )
    {
        var normalized = (scopeType ?? "Application").ToLowerInvariant();
        if (normalized.Contains("person"))
        {
            return new object[]
            {
                new
                {
                    connector = "Active Directory",
                    read = "Usuario seleccionado y grupos reales de la cuenta."
                },
                new
                {
                    connector = "SQL Server",
                    read = "Usuario seleccionado y roles/perfiles reales en tablas de aplicación."
                },
                new
                {
                    connector = "SAP / AS400",
                    read = "Cuenta/perfil real y roles, autorizaciones u objetos asociados según conector."
                }
            };
        }

        if (normalized.Contains("application")
            || normalized.Contains("role")
            || normalized.Contains("permission"))
        {
            return new object[]
            {
                new
                {
                    connector = "Active Directory",
                    read = "Grupos de la aplicación y usuarios miembros."
                },
                new
                {
                    connector = "SQL Server",
                    read = "Roles/perfiles de la aplicación y usuarios asignados."
                },
                new
                {
                    connector = "SAP / AS400",
                    read = "Roles, perfiles, autorizaciones u objetos de la aplicación y usuarios relacionados."
                }
            };
        }

        return new object[]
        {
            new
            {
                connector = "Todos los conectores del alcance",
                read = "Cuentas, grupos, roles, permisos y membresías reales requeridos por el alcance."
            }
        };
    }

    private static object[] BuildAuditChecklist(
        string scopeType
    )
    {
        return new object[]
        {
            new
            {
                item = "Qué se certificó",
                visible = true
            },
            new
            {
                item = "Quién creó y ejecutó la campaña",
                visible = true
            },
            new
            {
                item = "Alcance resuelto con identidades/cuentas/roles/permisos",
                visible = true
            },
            new
            {
                item = "Origen técnico y alcance organizativo resueltos por SATAxis",
                visible = true
            },
            new
            {
                item = "Conectores y plataformas reales consultadas",
                visible = true
            },
            new
            {
                item = "Accesos conformes, faltantes, adicionales, no encontrados y críticos",
                visible = true
            },
            new
            {
                item = "Desvíos detectados y evidencia",
                visible = true
            },
            new
            {
                item = "Detalle técnico colapsado para auditoría avanzada",
                visible = true
            }
        };
    }

    private static object[] BuildConnectorRequirements(
        string scopeType,
        IReadOnlyList<Dictionary<string, object?>> connectors
    )
    {
        return connectors
            .Select(x => new
            {
                connector = x.TryGetValue(
                    "name",
                    out var name
                )
                    ? name
                    : x.TryGetValue(
                        "code",
                        out var code
                    )
                        ? code
                        : "Conector",
                type = x.TryGetValue(
                    "type",
                    out var type
                )
                    ? type
                    : "Plataforma",
                requiredReads = BuildActualReadPlan(scopeType)
            })
            .Cast<object>()
            .ToArray();
    }

    private static bool GetBool(
        IReadOnlyDictionary<string, object?> row,
        string key
    )
    {
        return row.TryGetValue(
                key,
                out var value
            )
            && bool.TryParse(
                value?.ToString(),
                out var result
            )
            && result;
    }

    private static string StringValue(
        IReadOnlyDictionary<string, object?> row,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (row.TryGetValue(
                key,
                out var value
            ))
            {
                return value?.ToString() ?? string.Empty;
            }
        }

        return string.Empty;
    }
}
