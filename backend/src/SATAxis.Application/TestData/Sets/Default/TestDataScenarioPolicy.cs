namespace SATAxis.Application.TestData.Sets.Default;

/// <summary>
/// Reglas del escenario empresarial para la demostración bancaria. La identidad
/// del escenario es estable. Mientras el producto siga en instalación inicial,
/// ScenarioRevision permanece en 1 aunque cambien su contenido o contrato funcional.
/// Sólo se incrementa después de una indicación expresa de que ya está en Producción.
/// </summary>
public static class TestDataScenarioPolicy
{
    public const string ScenarioId = "enterprise-access-certification";
    public const int ScenarioRevision = 1;
    public const string Prefix = "SATAXIS-TEST-";
    public const string AccountUsernameSuffix = "_pr1";
    public const string ActiveDirectoryPermissionPrefix = "AD - ";
    // Las secuencias conservan las identidades originales aunque se retire una Persona.
    public const int LastPersonSequence = 200;
    public const int GeneratedPersonCount = LastPersonSequence - 6;
    public const int ReusedDocumentedPersonCount = 13;
    public const int TerminatedPersonCount = 5;
    public const int PersonCount = GeneratedPersonCount;
    public const string CampaignOwnerUsername = "macosta";
    public const string AreaManagerUsername = "jgarcia";
    public const string IndependentAccessApproverRoleCode = "SATAXIS_TEST_ACCESS_APPROVER";
    // Credencial pública del escenario: portable y aplicada en cada carga.
    public const string AuthorizationUserPassword = "novasys123";
    public const int CompanyCount = 0;
    public const int GeneratedApplicationCount = 2;
    public const int DocumentedApplicationCount = 13;
    public const int CatalogOnlyApplicationCount = 12;
    public const int ApplicationCount = GeneratedApplicationCount + DocumentedApplicationCount + CatalogOnlyApplicationCount;
    public const int TechnicalPlatformCount = 3;
    public const int BusinessProcessCount = 7;
    public const int DocumentedApplicationBusinessProcessCount = 14;
    public const int AgileTribeBusinessProcessCount = 7;
    public const int BranchCount = 11;
    public const int BranchStaffPerBranch = 11;
    public const int BranchSequenceSlotCount = 12;
    public const int BranchPersonSequenceCount = BranchCount * BranchSequenceSlotCount;
    public const int BranchEmployeeCount = BranchPersonSequenceCount - 5;
    public const int HeadOfficeEmployeeCount = GeneratedPersonCount - BranchEmployeeCount;
    public const int CampaignCount = 0;
    public const int UnneededCashierCommercialAccountCount = 46;
    public const int MinimumAccountCount =
        (GeneratedPersonCount - ReusedDocumentedPersonCount) * GeneratedApplicationCount
        + ReusedDocumentedPersonCount - TerminatedPersonCount - UnneededCashierCommercialAccountCount;
    public const int SatControlStageAccountCount = 11;
    public const int SoftwareSecurityAccountCount = 178;
    public const int SapAccountCount = 4;
    public const int TotalAccountCount = MinimumAccountCount + SatControlStageAccountCount + SoftwareSecurityAccountCount + SapAccountCount;

    /// <summary>
    /// Contrato único de completitud del escenario. API, Worker y pruebas usan
    /// esta misma regla para impedir que las cantidades esperadas diverjan entre
    /// capas o entre versiones del paquete.
    /// </summary>
    public static bool IsComplete(
        int people,
        int technicalPlatforms,
        int applications,
        int campaigns
    )
    {
        return people == PersonCount && technicalPlatforms == TechnicalPlatformCount && applications == ApplicationCount && campaigns == CampaignCount;
    }

    public static string EmployeeNumber(
        int sequence
    )
    {
        ValidatePersonSequence(sequence);
        return $"{Prefix}{sequence:0000}";
    }

    public static bool IsIncludedPersonSequence(int sequence)
    {
        ValidatePersonSequence(sequence);
        return sequence is not (52 or 64 or 76 or 88 or 100 or 184);
    }

    /// <summary>
    /// Identificador humano de directorio: inicial del nombre + apellido, sin
    /// caracteres especiales. La unicidad global se resuelve en el importador o
    /// generador del escenario sin alterar nombres ya recibidos desde AD.
    /// </summary>
    public static string UsernameStem(
        string firstName,
        string lastName
    )
    {
        var first = Normalize(firstName);
        var last = Normalize(lastName);
        return $"{first[0]}{last}";
    }

    /// <summary>
    /// Conserva la firma histórica usada por integraciones y pruebas. El número
    /// de secuencia valida el rango, pero no forma parte del nombre base.
    /// </summary>
    public static string Username(
        string firstName,
        string lastName,
        int sequence
    )
    {
        ValidatePersonSequence(sequence);
        return UsernameStem(firstName, lastName);
    }

    public static string UniqueDirectoryUsername(
        string firstName,
        string lastName,
        int occurrence
    )
    {
        if (occurrence < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(occurrence), occurrence, "La ocurrencia debe ser mayor o igual a 1.");
        }
        var stem = UsernameStem(firstName, lastName);
        return occurrence == 1 ? stem : $"{stem}{occurrence:00}";
    }

    /// <summary>
    /// Genera cuentas de demostración legibles por plataforma. En conectores AD
    /// reales no se invoca esta función: se conserva exactamente sAMAccountName.
    /// </summary>
    public static string PlatformUsername(
        string directoryUsername,
        string applicationCode
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryUsername);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationCode);
        var suffix = Normalize(applicationCode) switch
        {
            "core" => string.Empty,
            "comm" => "sql",
            "data" => "sql",
            "sapfi" => "sap",
            "crm" => "crm",
            var value => value
        };
        return directoryUsername.Trim().ToLowerInvariant() + suffix + AccountUsernameSuffix;
    }

    public static bool IsTerminated(
        int personSequence
    )
    {
        ValidatePersonSequence(personSequence);
        return personSequence > LastPersonSequence - TerminatedPersonCount;
    }

    private static void ValidatePersonSequence(
        int sequence
    )
    {
        if (sequence is < 1 or > LastPersonSequence)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, $"La secuencia debe estar entre 1 y {LastPersonSequence}.");
        }
    }

    private static string Normalize(
        string value
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalized = value.Trim().ToLowerInvariant()
            .Replace('á', 'a').Replace('é', 'e').Replace('í', 'i')
            .Replace('ó', 'o').Replace('ú', 'u').Replace('ü', 'u')
            .Replace('ñ', 'n');
        var result = string.Concat(normalized.Where(char.IsLetterOrDigit));
        if (string.IsNullOrWhiteSpace(result))
        {
            throw new ArgumentException("El valor no contiene caracteres válidos.", nameof(value));
        }
        return result;
    }
}
