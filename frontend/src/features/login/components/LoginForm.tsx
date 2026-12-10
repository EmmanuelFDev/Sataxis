import { Input } from "@/components/ui/input";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/features/auth/AuthContext";
import { LoadingButton } from "@/shared/ui/Buttons/LoadingButton";
import { Eye, EyeOff } from "lucide-react";
import { useState } from "react";
import { useLoginForm } from "../hooks/useLoginForm";
import { resolvePublicAsset, SATAXIS_BRAND_MARK } from "../domain/loginPresentation";

export function LoginForm() {
  const form = useLoginForm();
  const { sessionExpired, logout } = useAuth();
  const [showPassword, setShowPassword] = useState(false);
  const emailErrorId = "login-email-error";
  const passwordErrorId = "login-password-error";

  return (
    <div className="w-full flex flex-col items-center">
      {/* Marca de la aplicación */}
      <div className="flex items-center justify-center mb-1">
        <div className="p-3 pb-2 border border-soft rounded-2xl ">
          <img
            src={resolvePublicAsset(SATAXIS_BRAND_MARK)}
            alt="SATAxis"
            className="size-14 object-contain"
            onError={(e) => {
              (e.currentTarget as HTMLElement).style.display = "none";
            }}
          />
        </div>
      </div>

      {/* Title & Subtitle */}
      <div className="text-center flex flex-col items-center mb-6">
        <h1 className="text-[32px] pt-0 font-bold tracking-tight m-0 text-primary-color leading-tight">
          SATAxis
        </h1>
        <p className="text-sm text-subtitle-color mt-1.5 m-0">
          Ingrese sus credenciales para comenzar
        </p>
      </div>

      {/* Form Fields */}
      <form onSubmit={form.submit} className="flex flex-col w-full gap-4" autoComplete="off">
        <div>
          <Input
            type="text"
            placeholder="Usuario, correo o dominio"
            value={form.email}
            onChange={(event) => form.setEmail(event.target.value)}
            error={form.fieldErrors.email}
            aria-describedby={form.fieldErrors.email ? emailErrorId : undefined}
            autoComplete="username"
            disabled={form.isLoading}
            className="!h-11 text-sm !rounded-xl"
          />
          {form.fieldErrors.email && (
            <p id={emailErrorId} role="alert" className="mt-1.5 mb-0 text-xs text-red-600">
              {form.fieldErrors.email}
            </p>
          )}
        </div>

        <div>
          <div className="relative flex items-center w-full">
            <Input
              type={showPassword ? "text" : "password"}
              placeholder="Contraseña"
              value={form.password}
              onChange={(event) => form.setPassword(event.target.value)}
              error={form.fieldErrors.password}
              aria-describedby={form.fieldErrors.password ? passwordErrorId : undefined}
              autoComplete="current-password"
              disabled={form.isLoading}
              className="!h-11 text-sm !rounded-xl pr-10 w-full"
            />
            <button
              type="button"
              onClick={() => setShowPassword((prev) => !prev)}
              disabled={form.isLoading}
              tabIndex={-1}
              className="absolute right-3 p-1 text-placeholder-color hover:text-primary-color transition-colors cursor-pointer flex items-center justify-center rounded-md outline-none"
              title={showPassword ? "Ocultar contraseña" : "Ver contraseña"}
              aria-label={showPassword ? "Ocultar contraseña" : "Ver contraseña"}
            >
              {showPassword ? (
                <EyeOff className="w-4 h-4" />
              ) : (
                <Eye className="w-4 h-4" />
              )}
            </button>
          </div>
          {form.fieldErrors.password && (
            <p id={passwordErrorId} role="alert" className="mt-1.5 mb-0 text-xs text-red-600">
              {form.fieldErrors.password}
            </p>
          )}
        </div>

        <LoadingButton
          type="submit"
          loading={form.isLoading}
          className="w-full !h-11 !rounded-xl bg-gray-900 hover:bg-black text-white font-medium text-sm transition-all shadow-2xs hover:shadow-sm active:scale-[0.99] mt-1"
        >
          Ingresar
        </LoadingButton>
        {sessionExpired && <Button type="button" variant="ghost" disabled={form.isLoading} onClick={logout}>
          Cerrar sesión
        </Button>}
      </form>
    </div>
  );
}
