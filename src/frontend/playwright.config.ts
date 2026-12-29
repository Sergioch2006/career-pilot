import { defineConfig, devices } from '@playwright/test';

// Suíte E2E determinística do CareerPilot (ver TEST-PLAN.md na raiz e
// e2e/README.md). Regras do CaseFlow QA Lab: locators semânticos,
// asserções web-first com auto-wait, zero sleeps, API mockada por
// interceptação de rota — custo US$ 0, sem flakiness de modelo e sem
// tocar nos dados reais. Porta dedicada (5199) para nunca reutilizar o
// Vite de desenvolvimento do usuário (5173, com proxy para o backend real).
export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: 'http://127.0.0.1:5199',
    locale: 'pt-BR',
    timezoneId: 'America/Sao_Paulo',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
    },
  ],
  webServer: {
    command: 'npm run dev -- --port 5199 --strictPort',
    url: 'http://127.0.0.1:5199',
    reuseExistingServer: false,
    timeout: 60_000,
  },
});
