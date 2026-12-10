import { resolvePublicAsset, SATAXIS_APP_ICON } from "../domain/loginPresentation";

interface LoginBrandProps {
  showicon?: boolean;
  className?: string;
  iconClassName?: string;
}

export function LoginBrand(props?: LoginBrandProps) {
  const { showicon = true, className = "", iconClassName = "size-8" } = props ?? {};
  return (
    <div className={`flex justify-center items-center gap-1.5 ${className}`}>
      {showicon && (
        <img
          src={resolvePublicAsset(SATAXIS_APP_ICON)}
          alt="SATAxis"
          className={`${iconClassName} shrink-0 object-contain w-4 h-4`}
          onError={(e) => {
            // Fallback if image not found
            (e.currentTarget as HTMLElement).style.display = "none";
          }}
        />
      )}
      <div className="flex items-center text-md font-semibold tracking-tight gap-1">
        <span className="text-primary-color ">SatAxis</span>
      </div>
    </div>
  );
}
