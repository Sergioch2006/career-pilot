import { test, expect } from './fixtures';
import { AppPage } from './pages';

test.describe('ATS', () => {
  test('preview mostra cobertura, omissão do inventário e advisory do Kev', async ({
    page,
    api,
  }) => {
    const app = new AppPage(page);
    await app.goto();
    await expect(app.jobHeading()).toBeVisible();

    await page.getByRole('tab', { name: /Gerar Currículo ATS/ }).click();
    await page.getByRole('button', { name: 'Gerar Preview ATS' }).click();

    await expect(page.getByText(/Preview ATS \(PT\) — Curriculo_ATS_Teste\.pdf/)).toBeVisible();
    await expect(page.getByText('reaproveitado, sem nova chamada de IA')).toBeVisible();
    await expect(
      page.getByText('Cobertura da stack da vaga: 8 de 10 termos no currículo'),
    ).toBeVisible();
    await expect(page.getByText('Ausentes (gap real ou sinônimo): AKS')).toBeVisible();
    await expect(
      page.getByText(/ausentes do currículo mas presentes no inventário.*: Python/),
    ).toBeVisible();
    await expect(
      page.getByText('Evidência semântica no inventário (Kev, consultivo): Python (93%)'),
    ).toBeVisible();
    await expect(
      page.getByText(/Recorte: 28 skills · 9 experiências · 27 bullets/),
    ).toBeVisible();
    await expect(page.getByTitle('Preview ATS Vaga 101')).toBeVisible();

    const previewCalls = api.requests.filter(
      (r) => r.method === 'POST' && r.path === '/api/jobs/101/ats-resume',
    );
    expect(previewCalls.map((r) => (r.body as { format: string }).format)).toEqual([
      'preview',
    ]);
  });

  test('baixar PDF entrega o arquivo e confirma na tela', async ({ page, api }) => {
    const app = new AppPage(page);
    await app.goto();
    await expect(app.jobHeading()).toBeVisible();

    await page.getByRole('tab', { name: /Gerar Currículo ATS/ }).click();
    const downloadPromise = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Baixar PDF' }).click();
    const download = await downloadPromise;

    expect(download.suggestedFilename()).toBe('Curriculo_ATS_Teste.pdf');
    expect(await download.path()).toBeTruthy();
    await expect(page.getByRole('status')).toContainText(
      'Currículo ATS "Curriculo_ATS_Teste.pdf" gerado',
    );

    const pdfCalls = api.requests.filter(
      (r) => r.method === 'POST' && r.path === '/api/jobs/101/ats-resume',
    );
    expect(pdfCalls.map((r) => (r.body as { format: string }).format)).toEqual(['pdf']);
  });
});
