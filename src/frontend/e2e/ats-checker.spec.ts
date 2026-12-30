import { test, expect } from './fixtures';
import { AppPage } from './pages';

/**
 * ATS Checker (spec 001, fase 2): upload de PDF + relatório agrupado,
 * com API mockada (fixtures.ts). Locators semânticos, zero sleeps.
 */

const pdfFile = {
  name: 'curriculo.pdf',
  mimeType: 'application/pdf',
  buffer: Buffer.from('%PDF-1.4 fixture E2E\n%%EOF\n'),
};

test.describe('ats checker', () => {
  test('audita PDF com vaga e mostra score, grupos, heurística e keyword ausente', async ({
    page,
    api,
  }) => {
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Auditar PDF').click();

    await expect(
      page.getByRole('heading', { name: 'ATS Checker — auditoria de PDF' }),
    ).toBeVisible();
    // Nada é persistido: o aviso aparece antes do upload.
    await expect(page.getByText(/não é salvo em disco nem no banco/)).toBeVisible();

    await page.getByLabel('Arquivo PDF do currículo').setInputFiles(pdfFile);
    await expect(page.getByText(/Arquivo selecionado: curriculo\.pdf/)).toBeVisible();

    await page
      .getByLabel('Comparar keywords com uma vaga (opcional)')
      .selectOption('101');
    await page.getByRole('button', { name: 'Auditar currículo' }).click();

    await expect(page.getByText('82 de 100')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Precisa corrigir (1)' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Atenção (2)' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Aprovado (1)' })).toBeVisible();
    await expect(page.getByText('Telefone de contato')).toBeVisible();
    await expect(page.getByText('Heurística de layout')).toBeVisible();
    await expect(
      page.getByText('9 de 12 termos da vaga presentes no PDF'),
    ).toBeVisible();
    await expect(page.getByText('Kafka').first()).toBeVisible();

    const auditCalls = api.requests.filter(
      (r) => r.method === 'POST' && r.path === '/api/ats-checker',
    );
    expect(auditCalls).toHaveLength(1);
    expect(String(auditCalls[0].body)).toContain('name="jobId"');
  });

  test('sem vaga, o relatório não traz seção de keywords', async ({ page }) => {
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Auditar PDF').click();

    await page.getByLabel('Arquivo PDF do currículo').setInputFiles(pdfFile);
    await page.getByRole('button', { name: 'Auditar currículo' }).click();

    await expect(page.getByText('82 de 100')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Keywords da vaga' })).toHaveCount(0);
    await expect(page.getByRole('heading', { name: 'Atenção (1)' })).toBeVisible();
  });

  test('erro do backend é traduzido pelo code estável', async ({ page }) => {
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Auditar PDF').click();

    await page.getByLabel('Arquivo PDF do currículo').setInputFiles({
      name: 'invalido.pdf',
      mimeType: 'application/pdf',
      buffer: Buffer.from('isto não é um PDF'),
    });
    await page.getByRole('button', { name: 'Auditar currículo' }).click();

    await expect(page.getByRole('alert')).toHaveText('O arquivo não é um PDF válido.');
    await expect(page.getByText(/de 100/)).toHaveCount(0);
  });

  test('interface em inglês traduz aba, checks e status', async ({ page }) => {
    const app = new AppPage(page);
    await app.goto();
    await page.getByRole('button', { name: 'EN-us' }).click();
    await page
      .getByRole('navigation', { name: 'Main navigation' })
      .getByRole('button', { name: 'Audit PDF', exact: true })
      .click();

    await expect(
      page.getByRole('heading', { name: 'ATS Checker — PDF audit' }),
    ).toBeVisible();
    await page.getByLabel('Résumé PDF file').setInputFiles(pdfFile);
    await page.getByRole('button', { name: 'Audit résumé' }).click();

    await expect(page.getByText('82 out of 100')).toBeVisible();
    await expect(page.getByText('Contact phone')).toBeVisible();
    await expect(page.getByText('Layout heuristic')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Needs fixing (1)' })).toBeVisible();
  });
});
