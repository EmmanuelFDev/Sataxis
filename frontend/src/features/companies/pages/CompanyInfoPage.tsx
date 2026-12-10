import { Link } from "react-router-dom";
import { PageContainer } from "@/shared/ui/PageContainer/PageContainer";
import { BreadcrumbActions } from "@/shared/ui/Breadcrumbs/Breadcrumbs";
import { PageHeader } from "@/shared/ui/PageHeader/PageHeader";
import { AlertCircle, Building2, LoaderCircle } from "lucide-react";
import { UserCardIconBadge } from "@/components/svgIcon/svgIcon";
import { CompanyInfoForm } from "../components/CompanyInfoForm";
import { useCompanyInfoPage } from "../hooks/useCompanyInfoPage";
import { DetailPanelFooter } from "@/shared/ui/SplitLayout/DetailPanelFooter";
import { useResourcePermission } from '@/features/auth/AuthContext';

export function CompanyInfoPage() {
  const canRead = useResourcePermission('Company.Read');
  if (!canRead) return <PageContainer><p role="status">No tenés permiso para consultar la Empresa.</p></PageContainer>;
  return <CompanyInfoCatalog />;
}

function CompanyInfoCatalog() {
  const canUpdate = useResourcePermission('Company.UpdateAttributes');
  const companyInfo = useCompanyInfoPage();
  const blocker = companyInfo.blocker;
  const phase = blocker && ({
    PendingApproval: "pendiente de aprobación", Accepted: "aceptada", Running: "en ejecución",
    VerificationPending: "pendiente de verificación", Continuation: "con trabajo derivado pendiente",
    Queued: "en cola", Paused: "en pausa", Failed: "con error", Scheduled: "programada", Retry: "en reintento",
  } as Record<string, string>)[blocker.phase];

  return (
    <PageContainer>
      <BreadcrumbActions title="Empresa" />

      <PageHeader
        BorderBottom={false}
        className="w-full"
        padding="pt-2 pb-0"
        icon={
          <UserCardIconBadge
            icon={<Building2 size={20} />}
            textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
            bgColor="bg-[#e4eafd]"
          />
        }
        title="Empresa"
        description="Definición general e información fiscal de la empresa."
      />

      <div className="layoutPadding-x flex min-h-0 flex-1 flex-col overflow-hidden">
        {companyInfo.isLoading ? (
          <div className="flex min-h-[180px] flex-1 items-center justify-center" role="status" aria-label="Cargando Empresa" aria-busy="true">
            <LoaderCircle className="size-5 animate-spin text-secondary-color" aria-hidden="true" />
          </div>
        ) : companyInfo.isError ? (
          <div className="flex min-h-[180px] flex-1 flex-col items-center justify-center gap-3 text-center text-secondary-color">
            <AlertCircle className="size-8 text-amber-500/80" aria-hidden="true" />
            <p className="text-xs">No se pudo cargar la información de la empresa.</p>
          </div>
        ) : !companyInfo.company ? (
          <div className="flex min-h-[180px] flex-1 flex-col items-center justify-center gap-3 text-center text-secondary-color">
            <AlertCircle className="size-8 text-amber-500/80" aria-hidden="true" />
            <p className="text-xs">No existe la Empresa predeterminada de la instalación. No se puede crear una Empresa desde esta pantalla.</p>
          </div>
        ) : (
          <form
            className="flex min-h-0 flex-1 flex-col"
            onSubmit={(event) => { if (canUpdate) void companyInfo.submit(event); else event.preventDefault(); }}
          >
            {blocker && (
              <div role="alert" className="mx-auto w-full max-w-7xl py-2 text-sm">
                Una operación {phase ?? "pendiente"} afecta a la Empresa.{" "}
                <Link className="underline" target="_blank" rel="noopener noreferrer"
                  to={{ pathname: "/access-change-tasks", search: new URLSearchParams({
                    blockingTask: blocker.id, kind: blocker.kind,
                  }).toString() }}>
                  Ver ficha en otra pestaña
                </Link>
              </div>
            )}
            <div className="flex min-h-0 w-full flex-1 flex-col">
              <fieldset className="contents" disabled={!canUpdate}>
              <CompanyInfoForm
                form={companyInfo.form}
                errors={companyInfo.fieldErrors}
                onChange={companyInfo.updateForm}
                reason={companyInfo.reason}
                reasonError={companyInfo.reasonError}
                reasonPolicy={companyInfo.reasonPolicy}
                showReasonPolicyWarning={companyInfo.changed}
                onReasonChange={companyInfo.setReason}
              />
              </fieldset>
              {companyInfo.changed && (
                <DetailPanelFooter
                  className="mx-auto mt-auto w-full max-w-7xl px-0"
                  onCancel={() => void companyInfo.cancelChanges()}
                  cancelLabel="Cancelar"
                  saveLabel="Guardar"
                  isSaving={companyInfo.isSaving}
                  saveDisabled={!canUpdate}
                />
              )}
            </div>
          </form>
        )}
      </div>
    </PageContainer>
  );
}

export default CompanyInfoPage;
