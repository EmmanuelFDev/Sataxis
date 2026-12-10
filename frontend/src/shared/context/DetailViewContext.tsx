import { createContext, useContext, useState, type ReactNode } from "react";
import { useNavigate } from "react-router-dom";

export interface DetailViewOptions {
  title: string;
  eyebrow?: string;
  description?: string;
  /** Título que aparece como último item del breadcrumb. Defaults to title. */
  breadcrumbTitle?: string;
  /** Label del breadcrumb anterior (e.g. "Responsables") */
  backLabel: string;
  /** URL a la que vuelve el breadcrumb anterior */
  backUrl: string;
  content: ReactNode;
}

interface DetailViewContextValue {
  detail: DetailViewOptions | null;
  openDetailView: (options: DetailViewOptions) => void;
  closeDetailView: () => void;
}

const DetailViewContext = createContext<DetailViewContextValue | undefined>(undefined);

export function DetailViewProvider({ children }: { children: ReactNode }) {
  const [detail, setDetail] = useState<DetailViewOptions | null>(null);
  const navigate = useNavigate();

  const openDetailView = (options: DetailViewOptions) => {
    setDetail(options);
    navigate("/item-view", {
      state: {
        breadcrumbTitle: options.breadcrumbTitle || options.title,
        backLabel: options.backLabel,
        backUrl: options.backUrl,
      },
    });
  };

  const closeDetailView = () => {
    setDetail(null);
    navigate(-1);
  };

  return (
    <DetailViewContext.Provider value={{ detail, openDetailView, closeDetailView }}>
      {children}
    </DetailViewContext.Provider>
  );
}

export function useDetailView() {
  const context = useContext(DetailViewContext);
  if (!context) {
    throw new Error("useDetailView must be used within DetailViewProvider");
  }
  return context;
}
