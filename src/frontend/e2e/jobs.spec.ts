import { test, expect } from './fixtures';
import { AppPage } from './pages';

test.describe('vaga e telemetria', () => {
  test('card mostra match, origem, pontos fortes e gaps', async ({ page }) => {
    const app = new AppPage(page);
    await app.goto();

    await expect(app.jobHeading()).toBeVisible();
    await expect(page.getByText('87%')).toBeVisible();
    await expect(page.getByText('MATCH', { exact: true })).toBeVisible();
    await expect(page.getByText(/Origem: Gmail · LinkedIn/)).toBeVisible();
    await expect(page.getByText('Match forte em .NET e React (fixture E2E).')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Pontos Fortes' })).toBeVisible();
    await expect(page.getByText('ASP.NET Core em produção')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Gaps & Plano de Estudos' })).toBeVisible();
    await expect(page.getByText('Estudar Container Apps e AKS (fixture E2E).')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Abrir anúncio público' })).toHaveAttribute(
      'href',
      'https://example.com/jobs/101',
    );
  });

  test('trocar o funil persiste após reload (estado mockado, sem dado real)', async ({
    page,
    api,
  }) => {
    const app = new AppPage(page);
    await app.goto();
    await expect(app.jobHeading()).toBeVisible();

    const funnel = page.getByRole('combobox', { name: 'Funil', exact: true });
    await expect(funnel).toHaveValue('Nova');
    await funnel.selectOption('Candidatado');

    await expect(page.getByRole('status')).toContainText(
      'Funil atualizado para Candidatado.',
    );
    expect(
      api.requests.filter((r) => r.method === 'PATCH').map((r) => [r.path, r.body]),
    ).toEqual([['/api/jobs/101/pipeline-status', { status: 'Candidatado' }]]);

    await page.reload();
    await expect(app.jobHeading()).toBeVisible();
    await expect(page.getByRole('combobox', { name: 'Funil', exact: true })).toHaveValue(
      'Candidatado',
    );
  });

  test('painel de telemetria mostra operação, provedor, modelo e custo', async ({
    page,
  }) => {
    const app = new AppPage(page);
    await app.goto();

    await expect(
      page.getByRole('heading', { name: 'Observabilidade & Custos (AiExecutionLogs)' }),
    ).toBeVisible();

    const primaryRow = page.getByRole('row', { name: /QwenAts/ });
    await expect(primaryRow).toContainText('AtsResume');
    await expect(primaryRow).toContainText('qwen4-35b-a3b');
    await expect(primaryRow).toContainText('$0.001250');

    const fallbackRow = page.getByRole('row', { name: /GoogleHelium/ });
    await expect(fallbackRow).toContainText('gemini-helium');
    await expect(fallbackRow).toContainText('fallback');
    await expect(fallbackRow).toContainText('$0.026000');
  });
});
