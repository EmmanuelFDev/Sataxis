import type { CSSProperties } from "react";
import type { FloatingPosition } from "../FloatingContainer/FloatingContainer.types";

export type QuestionType = "radio" | "check";

export interface ApprovalQuestionOption<TValue = string | number | boolean> {
  label: string;
  value: TValue;
}

export interface ApprovalQuestion<TValue = string | number | boolean> {
  id: string;
  q: string;
  type: QuestionType;
  options: ApprovalQuestionOption<TValue>[];
  allowCustomInput?: boolean;
  customInputPlaceholder?: string;
}

export interface QuestionAnswer<TValue = string | number | boolean> {
  questionIndex: number;
  questionId: string;
  questionText: string;
  selectedIndexes: number[];
  selectedValues: TValue[];
  selectedLabels: string[];
  customText?: string;
}

export type ApprovalValuesMap = Record<
  string,
  string | number | boolean | (string | number | boolean)[]
>;

export interface ApprovalSubmissionPayload<TValue = string | number | boolean> {
  /** Clean structured internal values mapped by question ID (e.g. { exception_decision: "approve_15d" }) */
  values: ApprovalValuesMap;
  /** Backwards compatible alias for values */
  rawValues: ApprovalValuesMap;
  /** Detailed metadata per question with labels, indexes, and custom inputs */
  answers: QuestionAnswer<TValue>[];
  answersByQuestionIndex: Record<number, number[]>;
  customByQuestionIndex: Record<number, string>;
}

export interface ApprovalCardProps {
  /** Questions list to display */
  questions: ApprovalQuestion[];
  /** Optional title or badge text (default: 'Approval required') */
  title?: string;
  /** Subtitle or helper description */
  description?: string;
  /** Controlled open state */
  open?: boolean;
  /** Default open state */
  defaultOpen?: boolean;
  /** Callback when card is opened/closed */
  onOpenChange?: (open: boolean) => void;
  /** Callback fired when user submits answers across all questions */
  onAnswersSubmit?: (payload: ApprovalSubmissionPayload) => void;
  /** Callback fired when card is dismissed/closed */
  onDismiss?: () => void;
  /** Success message shown after submission */
  successMessage?: string;
  /** Reset key to restart the flow */
  resetKey?: string | number;
  /** Additional container className */
  className?: string;
  /** Custom container style */
  style?: CSSProperties;
}

export interface FloatingApprovalCardProps extends ApprovalCardProps {
  /** Corner/edge position in the viewport (default: 'bottom-right') */
  position?: FloatingPosition;
  /** Distance from viewport edges in px (default: 24) */
  offset?: number | { x: number; y: number };
  /** Maximum z-index (default: 9999) */
  zIndex?: number;
}

export interface ApprovalRequestOptions {
  id?: string;
  title?: string;
  description?: string;
  questions: ApprovalQuestion[];
  position?: FloatingPosition;
  successMessage?: string;
  onSubmit?: (payload: ApprovalSubmissionPayload) => void | Promise<void>;
  onDismiss?: () => void;
}
