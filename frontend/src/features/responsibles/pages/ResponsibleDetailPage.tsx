import { useLocation, useNavigate } from "react-router-dom";
import { PageContainer } from "../../../shared/ui/PageContainer/PageContainer";
import { useEscapeKey } from "@/shared/hooks/useEscapeKey";
import { useResponsibleRowQuery } from "../hooks/useResponsibleQuery";
import { ResponsibleEdit } from "../components/ResponsibleEdit";
import { useCanReadResponsibles, useResponsibleEditPermissions } from "../hooks/useResponsiblePermissions";

/**
 * Página de detalle de un ítem de responsable.
 * Se monta en /responsibles/detail (recibe id a través de location.state)
 */
export function ResponsibleDetailPage() {
  if (!useCanReadResponsibles())
    return <PageContainer><p role="status">No tenés permiso para consultar el listado de responsables.</p></PageContainer>;

  return <ResponsibleDetail />;
}

function ResponsibleDetail() {
  const canEdit = useResponsibleEditPermissions();
  const navigate = useNavigate();
  const location = useLocation();

  const id = (location.state as { id?: string } | null)?.id;
  const { row, isLoading } = useResponsibleRowQuery(id);

  const handleBack = () => {
    if (window.history.length > 1) {
      navigate(-1);
    } else {
      navigate("/responsibles");
    }
  };

  useEscapeKey(handleBack);

  if (isLoading) {
    return (
      <PageContainer>
        <div className="flex items-center justify-center p-12 text-sm text-slate-500">
          Cargando detalle...
        </div>
      </PageContainer>
    );
  }

  if (!row) {
    return (
      <PageContainer>
        <div className="flex flex-col items-center justify-center p-12 text-sm text-slate-500">
          No se encontró la responsabilidad solicitada.
        </div>
      </PageContainer>
    );
  }

  return (
    <PageContainer>
      <div className="w-full max-w-4xl mt-6 mx-auto px-4">
        <ResponsibleEdit
          item={row}
          canEdit={canEdit[row.scope]}
          isEditing={false}
          onSuccess={() => navigate("/responsibles")}
        />
      </div>
    </PageContainer>
  );
}

export default ResponsibleDetailPage;
