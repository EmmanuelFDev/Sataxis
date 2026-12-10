import { Navigate, useLocation } from "react-router-dom";
import { loginReturnPath, type LoginRouteState } from '@/features/auth/loginReturnPath';
import { useAuth } from "../../auth/AuthContext";
import { LoginForm } from "../components/LoginForm";
import { PRODUCT_COPYRIGHT } from "../domain/loginPresentation";
import { useEffect, useState } from 'react';
import { getProductVersion, getProductBuildInfo, type ProductBuildInfo } from '@/services/api';
import { formatProductVersion } from '@/shared/productVersionPresentation';

export function LoginPage({ recoverSession = false }: { recoverSession?: boolean }) {
  const { currentSysUser } = useAuth();
  const location = useLocation();
  const routeState: LoginRouteState | null = location.state;
  const [productVersion, setProductVersion] = useState<string | null>(null);
  const [productBuild, setProductBuild] = useState<ProductBuildInfo | null>(null);
  useEffect(() => {
    let active = true;
    void Promise.all([getProductVersion(), getProductBuildInfo()]).then(([value, build]) => {
      if (active) { setProductVersion(value); setProductBuild(build); }
    });
    return () => { active = false; };
  }, []);

  if (currentSysUser && !recoverSession) return <Navigate to={loginReturnPath(routeState)} replace />;

  return (
    <div className="enterpriseLogin min-h-screen w-full flex items-center justify-center p-4 bg-[var(--background-muted,#f4f4f5)] select-none">
      <div className="w-full max-w-[440px] bg-white border border-soft rounded-2xl shadow-sm overflow-hidden animate-in fade-in zoom-in-95 duration-200">
        <div className="p-8 sm:p-9 flex flex-col items-center">
          <LoginForm />
        </div>

        <div className="border-t border-soft px-8 py-4 bg-slate-50/50 flex flex-wrap items-center justify-center gap-2 text-xs text-placeholder-color">
          <span>{PRODUCT_COPYRIGHT}</span>
          {productVersion && <><span>·</span><span>SATAxis {formatProductVersion(productVersion, productBuild)}</span></>}
          {productBuild && <div className="w-full break-all text-center">
            {productBuild.channel === 'development' ? 'Desarrollo · ' : ''}Compilación {productBuild.buildId}
          </div>}
        </div>
      </div>
    </div>
  );
}
