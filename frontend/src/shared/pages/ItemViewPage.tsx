import { useDetailView } from "../context/DetailViewContext";
import { PageContainer } from "../ui/PageContainer/PageContainer";
import { PageHeader } from "../ui/PageHeader/PageHeader";

export function ItemViewPage() {
  const { detail, closeDetailView } = useDetailView();

  if (!detail) {
    return (
      <PageContainer>
        <PageHeader eyebrow="Detalle" title="Sin contenido" description="" />
        <div className="p-6 text-center">
          <button type="button" className="ghostButton" onClick={closeDetailView}>
            Volver
          </button>
        </div>
      </PageContainer>
    );
  }

  return (
    <PageContainer>
      <div className="itemViewContainer max-w-4xl w-full">
        {detail.content}
      </div>
    </PageContainer>
  );
}

export default ItemViewPage;
