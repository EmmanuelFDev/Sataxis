import { FloatingContainer } from "../FloatingContainer";
import { ApprovalCard } from "./ApprovalCard";
import type { FloatingApprovalCardProps } from "./ApprovalCard.types";

export function FloatingApprovalCard({
  position = "bottom-right",
  offset = 24,
  zIndex = 9999,
  open = true,
  ...cardProps
}: FloatingApprovalCardProps) {
  return (
    <FloatingContainer
      position={position}
      offset={offset}
      zIndex={zIndex}
      open={open}
    >
      <ApprovalCard {...cardProps} />
    </FloatingContainer>
  );
}

export default FloatingApprovalCard;
