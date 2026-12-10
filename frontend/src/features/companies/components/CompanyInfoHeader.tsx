import { PageHeader } from "../../../shared/ui/PageHeader/PageHeader";
import { IconBadge } from "@/components/svgIcon/svgIcon";
import { Building2 } from "lucide-react";

interface CompanyInfoHeaderProps {
  isEditing?: boolean;
}

export function CompanyInfoHeader({
  isEditing = false,
}: CompanyInfoHeaderProps) {
  return (
    <PageHeader
      icon={
        <IconBadge
          icon={<Building2 />}
          textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
          bgColor="bg-[#e4eafd]"
        />
      }
      title="Información de la empresa"
      description={
        isEditing
          ? "Editando datos generales de la organización."
          : "Datos generales de la organización."
      }
    />
  );
}
