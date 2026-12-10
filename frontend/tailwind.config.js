/** @type {import('tailwindcss').Config} */
export default {
  important: true,
  content: [
    './index.html',
    './src/**/*.{js,ts,jsx,tsx}',
  ],
  corePlugins: {
    preflight: false,
  },
  theme: {
    extend: {
      colors: {
        border: "var(--border, #e4e4e7)",
        input: "var(--input, #e4e4e7)",
        ring: "var(--ring, #a1a1aa)",
        background: "var(--background, #ffffff)",
        foreground: "var(--foreground, #09090b)",
        primary: {
          DEFAULT: "var(--primary, #18181b)",
          foreground: "var(--primary-foreground, #fafafa)",
        },
        secondary: {
          DEFAULT: "var(--secondary, #f4f4f5)",
          foreground: "var(--secondary-foreground, #18181b)",
        },
        destructive: {
          DEFAULT: "var(--destructive, #ef4444)",
          foreground: "var(--destructive-foreground, #fafafa)",
        },
        muted: {
          DEFAULT: "var(--muted, #f4f4f5)",
          foreground: "var(--muted-foreground, #71717a)",
        },
        accent: {
          DEFAULT: "var(--accent, #f4f4f5)",
          foreground: "var(--accent-foreground, #18181b)",
        },
        popover: {
          DEFAULT: "var(--popover, #ffffff)",
          foreground: "var(--popover-foreground, #09090b)",
        },
        card: {
          DEFAULT: "var(--card, #ffffff)",
          foreground: "var(--card-foreground, #09090b)",
        },
        sidebar: {
          DEFAULT: "var(--sidebar, #ffffff)",
          foreground: "var(--sidebar-foreground, #09090b)",
          primary: "var(--sidebar-primary, #18181b)",
          "primary-foreground": "var(--sidebar-primary-foreground, #ffffff)",
          accent: "var(--sidebar-accent, #f4f4f5)",
          "accent-foreground": "var(--sidebar-accent-foreground, #18181b)",
          border: "var(--sidebar-border, #e4e4e7)",
          ring: "var(--sidebar-ring, #a1a1aa)",
        },
        "primary-color": "var(--text-primary-color)",
        "secondary-color": "var(--text-secondary-color)",
        "placeholder-color": "var(--text-placeholder-color)",
        border: {
          DEFAULT: "var(--border, #e4e4e7)",
          soft: "var(--border-soft, #e5ecf3)",
        },
        "border-soft": "var(--border-soft, #e5ecf3)",
        "input-border-soft": "var(--input-border-soft, rgb(206 203 203 / 63%))",
        "border-color": "var(--border-color)",
      },
    },
  },
  plugins: [],
};
