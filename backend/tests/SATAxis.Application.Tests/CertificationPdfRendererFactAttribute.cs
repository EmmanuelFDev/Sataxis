using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfRendererFactAttribute : FactAttribute
{
    public CertificationPdfRendererFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SATAXIS_TEST_PDF_RENDER") != "1")
            Skip = "Requiere la plantilla PDF y Chromium de prueba preparados; activar SATAXIS_TEST_PDF_RENDER=1.";
    }
}
