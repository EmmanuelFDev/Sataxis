using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class NotificationEventTitles194Tests
{
    public static TheoryData<string, string, bool> Catalogs => new()
    {
        { nameof(OrganizationUnit), "Unidad Organizativa", true }, { nameof(Position), "Posición Laboral", true },
        { nameof(LaborRole), "Rol Laboral", false }, { nameof(Person), "Identidad", true },
        { nameof(Account), "Cuenta", true }, { nameof(TechnicalRole), "Rol Técnico", false },
        { nameof(TechnicalPermission), "Permiso Técnico", false }, { nameof(BusinessApplication), "Aplicación", true },
        { nameof(TechnicalPlatform), "Plataforma Técnica", true }, { nameof(TechnicalConnection), "Conexión Técnica", true },
        { nameof(Connector), "Conector", false }, { nameof(AgileTribe), "Tribe", true },
        { nameof(AgileSquad), "Squad", false }, { nameof(AgileChapter), "Chapter", false },
        { nameof(AgileGuild), "Guild", true }, { nameof(AgileRole), "Rol Agile", false },
        { nameof(AccessGovernancePolicy), "Política de Acceso", true }, { nameof(SoDRule), "Regla SoD", true },
        { nameof(CertificationCampaign), "Campaña de Certificación", true }, { nameof(SecurityMatrix), "Matriz de Seguridad", true },
        { nameof(MatrixGroup), "Grupo de Matrices", false }, { nameof(MatrixTemplate), "Plantilla de Matriz", true },
        { nameof(ReportDefinition), "Definición de Reporte", true }, { nameof(ScheduledJob), "Proceso Programado", false },
        { nameof(OrganizationUnitType), "Tipo de Unidad Organizativa", false }, { nameof(CostCenter), "Centro de Costo", false },
        { nameof(BusinessProcess), "Proceso de Negocio", false }, { nameof(SysGroup), "Grupo del Sistema", false },
        { nameof(SysRole), "Rol del Sistema", false }, { nameof(SysUser), "Usuario del Sistema", false },
        { nameof(ActionGovernancePolicy), "Política de Cambio", true }, { nameof(Company), "Empresa", true }
    };

    [Theory, MemberData(nameof(Catalogs))]
    public void CatalogFactsNameTheAppliedEntityAndPreserveGender(string type, string label, bool feminine)
    {
        foreach (var (operation, ending) in new[] { ("Create", "cread"), ("UpdateAttributes", "actualizad"),
            ("Activate", "activad"), ("Deactivate", "desactivad"), ("Delete", "eliminad") })
            Assert.Equal($"{label} Ventas {ending}{(feminine ? "a" : "o")}",
                NotificationEventTitles.ModelFact(type, label, "Ventas", [operation]));
    }

    [Theory]
    [InlineData("Completed", false, "finalizada")]
    [InlineData("Completed", true, "finalizada con advertencias")]
    [InlineData("Failed", false, "finalizada con errores")]
    [InlineData("Rejected", false, "finalizada con rechazos")]
    [InlineData("Cancelled", false, "finalizada con cancelaciones")]
    public void AppliedChangesKeepTheFactWhenTheirConsequencesHaveAnotherResult(string outcome, bool warnings, string ending)
    {
        const string fact = "Cuenta «ana» desactivada";
        Assert.Equal(fact + ": revisión de accesos pendiente de completar", NotificationEventTitles.Change(fact, true, true, outcome, warnings));
        Assert.Equal(fact + ": revisión de accesos " + ending, NotificationEventTitles.Change(fact, false, true, outcome, warnings));
        Assert.Equal(fact, NotificationEventTitles.Change(fact, false, false, "Completed", false));
        if (outcome != "Completed" || warnings)
        {
            Assert.Equal(fact + ": operación " + ending, NotificationEventTitles.Change(fact, false, false, outcome, warnings));
            Assert.Equal("Inicio efectivo de vigencia: operación " + ending,
                NotificationEventTitles.Temporal("Inicio efectivo de vigencia", false, false, outcome, warnings));
        }
        Assert.Equal("Inicio efectivo de vigencia de Squad «Ventas» registrado",
            NotificationEventTitles.Temporal("Inicio efectivo de vigencia de Squad «Ventas»", false, false, "Completed", false));
    }

    [Theory]
    [InlineData(true, 1, "Cuenta creada")]
    [InlineData(true, 2, "Cuentas creadas")]
    [InlineData(false, 1, "Cuenta vinculada")]
    [InlineData(false, 2, "Cuentas vinculadas")]
    public void AccountPlansDistinguishFinalOnlyChecksFromAccessReviews(bool created, int count, string fact)
    {
        Assert.Equal(fact, NotificationEventTitles.AccountPlan(created, count, true, false, false, "Completed", false));
        Assert.Equal(fact + ": comprobación finalizada con errores", NotificationEventTitles.AccountPlan(created, count, true, false, false, "Failed", false));
        Assert.Equal(fact + ": revisión de accesos pendiente de completar", NotificationEventTitles.AccountPlan(created, count, false, true, true, "Completed", false));
        Assert.Equal(fact + ": revisión de accesos finalizada", NotificationEventTitles.AccountPlan(created, count, false, false, true, "Completed", false));
    }

    [Theory]
    [InlineData("Evaluación de Certificación", true, "iniciada", "cancelada", "pausada")]
    [InlineData("Reintento de fuentes de Certificación", false, "iniciado", "cancelado", "pausado")]
    [InlineData("Publicación de Matriz", true, "iniciada", "cancelada", "pausada")]
    [InlineData("Otorgamiento de acceso", false, "iniciado", "cancelado", "pausado")]
    public void ProcessTitlesDistinguishCancellationOfTheRootAndConsequences(string label, bool feminine, string start, string cancelled, string paused)
    {
        Assert.Equal($"{label}: {start} - REF-1", NotificationEventTitles.Process(label, "REF-1", true, feminine: feminine));
        Assert.Equal($"{label}: {cancelled} - REF-1", NotificationEventTitles.Process(label, "REF-1", false, "Cancelled", feminine: feminine));
        Assert.Equal($"{label}: {(feminine ? "finalizada" : "finalizado")} con cancelaciones - REF-1",
            NotificationEventTitles.Process(label, "REF-1", false, "Cancelled", feminine: feminine, partialCancellation: true));
        Assert.Equal($"{label}: {paused} - REF-1", NotificationEventTitles.Control(label, "REF-1", false, feminine));
        Assert.Equal($"{label}: pausa retirada - REF-1", NotificationEventTitles.Control(label, "REF-1", true, feminine));
        Assert.Equal($"Trabajo de {label}: pausado - REF-1", NotificationEventTitles.Control(label, "REF-1", false, feminine, true));
    }

    [Theory]
    [InlineData("AccessPolicyException", "Excepción de Acceso", "Grant", "Excepción de Acceso concedida")]
    [InlineData("AccessPolicyException", "Excepción de Acceso", "Revoke", "Excepción de Acceso revocada")]
    [InlineData("AccessPolicyException", "Excepción de Acceso", "ExtendValidity", "Vigencia de Excepción de Acceso ampliada")]
    [InlineData("LaborRole", "Rol Laboral", "ChangeTechnicalComposition", "Composición técnica del Rol Laboral Ventas actualizada")]
    [InlineData("TechnicalRole", "Rol Técnico", "ChangeTechnicalComposition", "Composición del Rol Técnico Ventas actualizada")]
    [InlineData("TechnicalConnection", "Conexión Técnica", "RotateCredentials", "Credenciales de la Conexión Técnica Ventas actualizadas")]
    [InlineData("Account", "Cuenta", "UpdateOwnership", "Titular de la Cuenta Ventas cambiado")]
    [InlineData("BusinessApplication", "Aplicación", "UpdateConnectors", "Destinos de la Aplicación Ventas actualizados")]
    [InlineData("BusinessApplication", "Aplicación", "UpdateExternalIdentifier", "Identificador externo de la Aplicación Ventas modificado")]
    public void SpecificFactsDescribeTheAppliedOperation(string type, string label, string operation, string expected)
        => Assert.Equal(expected, NotificationEventTitles.ModelFact(type, label, "Ventas", [operation]));

    [Theory]
    [InlineData("Schedule", "Create", "Ejecución de la Campaña Ventas programada")]
    [InlineData("Schedule", "UpdateAttributes", "Ejecución de la Campaña Ventas programada")]
    [InlineData("PauseSchedule", "UpdateAttributes", "Programación de la Campaña Ventas pausada")]
    [InlineData("ResumeSchedule", "UpdateAttributes", "Programación de la Campaña Ventas reanudada")]
    [InlineData("CancelSchedule", "UpdateAttributes", "Programación de la Campaña Ventas cancelada")]
    public void SchedulingKeepsItsIntentWhenTheCampaignAlsoChanges(string operation, string otherOperation, string expected)
    {
        Assert.Equal(expected, NotificationEventTitles.ModelFact(nameof(CertificationCampaign), "Campaña de Certificación", "Ventas", [operation, otherOperation]));
        Assert.Equal(expected, NotificationEventTitles.ModelFact(nameof(CertificationCampaign), "Campaña de Certificación", "Ventas", [otherOperation, operation]));
        Assert.Equal("Campaña de Certificación Ventas creada", NotificationEventTitles.ModelFact(nameof(CertificationCampaign), "Campaña de Certificación", "Ventas", ["Create"]));
    }

    [Fact]
    public void TitlesUseKnownFactsInsteadOfFreeDiagnosticTextAndPreserveTheEndingWithinTheStorageLimit()
    {
        Assert.Equal("Cambio de acceso", NotificationEventTitles.AccessOperation("Detalle privado del adaptador"));
        Assert.Equal("Otorgamiento de acceso", NotificationEventTitles.AccessOperation("governedpermissiongrant"));
        Assert.Equal("Revisión de acceso", NotificationEventTitles.AccessOperation("ManualReview"));
        Assert.Equal("Cuenta ana desmarcada como principal", NotificationEventTitles.ModelFact(nameof(Account), "Cuenta", "ana", ["UpdateMainAccount"]));
        Assert.Equal("Cuenta ana marcada como principal", NotificationEventTitles.ModelFact(nameof(Account), "Cuenta", "ana", ["UpdateMainAccount"], true));
        Assert.Equal("Cuenta ana desactivada", NotificationEventTitles.ModelFact(nameof(Account), "Cuenta", "ana", ["UpdateAttributes", "Deactivate"]));
        Assert.Equal("Cuenta ana actualizada", NotificationEventTitles.ModelFact(nameof(Account), "Cuenta", "ana", ["UpdateOwnership", "UpdateConnectors"]));
        Assert.Equal("Excepción de Acceso actualizada", NotificationEventTitles.ModelFact(nameof(AccessPolicyException), "Excepción de Acceso",
            Guid.NewGuid().ToString(), ["ExtendValidity", "UpdateAttributes"]));
        var title = NotificationEventTitles.Change(new string('a', 700) + "\r\n", false, true, "Failed", false);
        Assert.Equal(512, title.Length); Assert.DoesNotContain("\n", title); Assert.EndsWith(": revisión de accesos finalizada con errores", title);
        Assert.True(NotificationEventTitles.IsCancelled("Evaluación de Certificación: cancelada — CERT-1"));
        Assert.False(NotificationEventTitles.IsCancelled("Evaluación de Certificación: finalizada con cancelaciones — CERT-1"));
    }

    [Theory]
    [InlineData("Information", "registrada")]
    [InlineData("Success", "completada")]
    [InlineData("Warning", "con advertencias")]
    [InlineData("Error", "con errores")]
    public void AccessVerificationNamesUseTheirOwnResultAndAccountDestination(string severity, string result)
    {
        Assert.Equal($"Verificación de acceso {result}: ana / AD Nova",
            NotificationEventTitles.AccessResult(true, severity, "Verificar Cobranza", "ana / AD Nova"));
        Assert.Equal("Ejecución de acceso registrada con errores: Revocar Cobranza - ana / AD Nova",
            NotificationEventTitles.AccessResult(false, "Error", "Revocar Cobranza", "ana / AD Nova"));
    }
}
