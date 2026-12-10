import type { Company } from "../domain/types/companyTypes";

interface CompanyInfoCardProps {
  company: Company | null;
  loading: boolean;
}

interface CompanyInfoFieldProps {
  label: string;
  value?: string;
  wide?: boolean;
}

function CompanyInfoField({ label, value, wide }: CompanyInfoFieldProps) {
  return (
    <div className={wide ? "wideCompanyInfo" : ""}>
      <span>{label}</span><strong>{value || "-"}</strong>
    </div>
  );
}

export function CompanyInfoCard({ company, loading }: CompanyInfoCardProps) {
  const hasCompany = Boolean(company?.id);

  return (
    <section className="p-4 flex flex-col gap-4">
      {loading ? <p>Cargando información...</p> : (
        <>
          <div className="singleCompanyHero">
            <div className="companyAvatar">
              {hasCompany ? (company?.name || "?").slice(0, 1).toUpperCase() : "–"}
            </div>
            <div>
              <span className="eyebrow subtleEyebrow">
                {hasCompany ? "Empresa configurada" : "Sin datos cargados"}
              </span>
              <h2>
                {hasCompany
                  ? company?.name || "Empresa sin nombre"
                  : "Sin información cargada"}
              </h2>
              <p>
                {hasCompany
                  ? company?.legalName || "Razón social pendiente"
                  : "Cargá los datos reales de la organización para comenzar."}
              </p>
            </div>
          </div>
          <div className="companyInfoGrid">
            <CompanyInfoField label="Nombre de la empresa" value={company?.name} />
            <CompanyInfoField label="Razón social" value={company?.legalName} />
            <CompanyInfoField
              label="CUIT / Identificación fiscal"
              value={company?.taxId}
            />
            <CompanyInfoField
              label="Notas / descripción"
              value={company?.description}
              wide
            />
          </div>
        </>
      )}
    </section>
  );
}
