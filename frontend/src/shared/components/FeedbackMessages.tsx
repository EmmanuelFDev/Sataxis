import { isValidElement, type ReactNode } from "react";

export type FeedbackMessage = {
  key: string;
  variant: "success" | "error" | "warning";
  value: ReactNode | Error;
  fallback?: string;
  className?: string;
};

interface FeedbackMessagesProps {
  messages: readonly FeedbackMessage[];
}

function resolveMessageContent(message: FeedbackMessage): ReactNode {
  if (message.value instanceof Error) {
    return message.value.message;
  }

  if (
    typeof message.value === "string"
    || typeof message.value === "number"
    || isValidElement(message.value)
  ) {
    return message.value;
  }

  return message.fallback ?? null;
}

export function FeedbackMessages({ messages }: FeedbackMessagesProps) {
  return (
    <>
      {messages.map((message) => {
        if (!message.value) return null;

        return (
          <div
            key={message.key}
            className={message.className ?? `alert ${message.variant}`}
          >
            {resolveMessageContent(message)}
          </div>
        );
      })}
    </>
  );
}
