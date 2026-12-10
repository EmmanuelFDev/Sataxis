using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Default;

public sealed partial class DefaultTestDataSet
{
    private async Task SeedBusinessProcessTestDataAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var definitions = new[]
        {
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-IDENTIDAD",
                "Gestión de identidades y accesos",
                "Administra identidades, autenticación, autorizaciones y accesos internos.",
                ["452-Intranet", "811-Workplace"],
                [TestDataPrefix + "TRIBE-01"]),
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-PAGOS",
                "Pagos y transferencias",
                "Gestiona transferencias, débitos y otros movimientos de fondos.",
                ["570-TM", "760-Débito Directo"],
                [TestDataPrefix + "TRIBE-02"]),
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-CREDITOS",
                "Créditos y financiamiento",
                "Gestiona productos de crédito, factoring y financiamiento comercial.",
                ["523-Factoring"],
                [TestDataPrefix + "TRIBE-02"]),
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-TARJETAS",
                "Gestión de tarjetas",
                "Administra la operación y los servicios digitales de tarjetas.",
                ["629-Tarjetas Web"],
                [TestDataPrefix + "TRIBE-04"]),
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-CANALES",
                "Atención y canales digitales",
                "Gestiona la experiencia del cliente y los canales digitales de atención.",
                ["639-Mundo Bancor", "812-I-Sol", "Internet"],
                [TestDataPrefix + "TRIBE-04"]),
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-SUCURSALES",
                "Operación de sucursales",
                "Gestiona la operación diaria, los puestos y los servicios de las sucursales.",
                ["516-Gestar", "754-MERCAP-Unitrade Web Sucursales", "AD_EMPRESARIAL"],
                [TestDataPrefix + "TRIBE-03"]),
            new BusinessProcessTestDefinition(
                TestDataPrefix + "BP-CONTROL",
                "Control de gestión",
                "Consolida información operativa y tableros para seguimiento y decisión.",
                ["723-Tablero de Control Cliente Unico", "452-Intranet"],
                [TestDataPrefix + "TRIBE-03"])
        };

        var applicationCodes = definitions
            .SelectMany(definition => definition.ApplicationCodes)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var applicationsByCode = await _db.BusinessApplications.AsNoTracking()
            .Where(application => applicationCodes.Contains(application.Code))
            .ToDictionaryAsync(application => application.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var missingApplicationCodes = applicationCodes
            .Where(code => !applicationsByCode.ContainsKey(code))
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (missingApplicationCodes.Length > 0)
        {
            throw new InvalidOperationException($"No se encontraron las Aplicaciones requeridas para relacionar los Procesos de Negocio: {string.Join(", ", missingApplicationCodes)}.");
        }

        var processes = definitions.Select(definition => new BusinessProcess
        {
            PublicId = TestDataPublicIds.For<BusinessProcess>(definition.Code),
            Code = definition.Code,
            Name = definition.Name,
            Description = definition.Description,
            Status = "Active"
        }).ToList();
        await AddAndTrackAsync(manifest, processes, cancellationToken);
        var processesByCode = processes.ToDictionary(process => process.Code, StringComparer.OrdinalIgnoreCase);

        var applicationLinks = definitions
            .SelectMany(definition => definition.ApplicationCodes.Select(applicationCode => new BusinessApplicationBusinessProcess
            {
                BusinessApplicationId = applicationsByCode[applicationCode].Id,
                BusinessProcessId = processesByCode[definition.Code].Id
            }))
            .ToList();
        await AddAndTrackAsync(manifest, applicationLinks, cancellationToken);

        var tribeCodes = definitions
            .SelectMany(definition => definition.TribeCodes)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var tribesByCode = await _db.AgileTribes.AsNoTracking()
            .Where(tribe => tribeCodes.Contains(tribe.Code))
            .ToDictionaryAsync(tribe => tribe.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        if (tribesByCode.Count == 0 && !_db.Database.IsRelational())
        {
            return;
        }

        var missingTribeCodes = tribeCodes
            .Where(code => !tribesByCode.ContainsKey(code))
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (missingTribeCodes.Length > 0)
        {
            throw new InvalidOperationException($"No se encontraron las Tribes requeridas para relacionar los Procesos de Negocio: {string.Join(", ", missingTribeCodes)}.");
        }

        var tribeLinks = definitions
            .SelectMany(definition => definition.TribeCodes.Select(tribeCode => new AgileTribeBusinessProcess
            {
                AgileTribeId = tribesByCode[tribeCode].Id,
                BusinessProcessId = processesByCode[definition.Code].Id
            }))
            .ToList();
        await AddAndTrackAsync(manifest, tribeLinks, cancellationToken);
    }

    private sealed record BusinessProcessTestDefinition(
        string Code,
        string Name,
        string Description,
        IReadOnlyList<string> ApplicationCodes,
        IReadOnlyList<string> TribeCodes
    );
}
