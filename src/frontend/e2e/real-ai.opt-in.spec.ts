import { test, expect } from '@playwright/test';

/**
 * Opt-in manual contra o app real (backend 5050 + dados reais, só leitura).
 * Fora da suíte determinística: só roda com CAREERPILOT_E2E_REAL_AI=1 e o
 * Vite de desenvolvimento no ar em 5173. Não clica em nada que dispare IA
 * nem altere dado — é smoke de leitura. Qualquer eval de qualidade de
 * modelo continua fora daqui (ver TEST-PLAN.md).
 */
test.describe('real (opt-in)', () => {
  test.skip(
    process.env.CAREERPILOT_E2E_REAL_AI !== '1',
    'Defina CAREERPILOT_E2E_REAL_AI=1 para o smoke opt-in contra o app real.',
  );

  test('app real carrega e lista vagas sem disparar IA', async ({ page }) => {
    await page.goto('http://127.0.0.1:5173/');
    await expect(page.getByText(/Perfil ativo:/)).toBeVisible();
    await expect(
      page.getByRole('heading', { name: 'Vagas Analisadas' }),
    ).toBeVisible();
  });
});
