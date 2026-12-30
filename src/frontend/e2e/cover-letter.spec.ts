import { readFile } from 'node:fs/promises';
import { test, expect } from './fixtures';
import { AppPage } from './pages';

/**
 * Carta de apresentação (spec 002, fase 2) na aba da resposta ao
 * recrutador, com API mockada: carta persistida ao abrir, geração com
 * badge de idioma e termos removidos, edição, cópia e download .txt.
 * Nada é enviado — a suíte inteira roda contra o mock.
 */
test.describe('carta de apresentação', () => {
  test('mostra a carta persistida, regera, edita, copia e baixa .txt', async ({
    page,
    api,
    context,
  }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Resposta').click();

    await expect(
      page.getByRole('heading', { name: 'Carta de apresentação', exact: true }),
    ).toBeVisible();
    const letter = page.getByLabel('Carta de apresentação (editável)');
    // Carta já persistida aparece sem nenhuma chamada de geração.
    await expect(letter).toHaveValue(/Carta persistida da fixture E2E/);
    expect(
      api.requests.filter((r) => r.path.endsWith('/cover-letter')),
    ).toHaveLength(0);
    await expect(page.getByText(/Nada é enviado automaticamente/)).toBeVisible();

    await page
      .getByRole('button', { name: 'Regerar carta de apresentação' })
      .click();

    await expect(letter).toHaveValue(/Generated cover letter from the E2E fixture/);
    await expect(page.getByText('Idioma da carta: Inglês')).toBeVisible();
    await expect(page.getByText(/Termos sem evidência removidos/)).toBeVisible();
    await expect(page.getByText('AKS', { exact: true })).toBeVisible();
    expect(
      api.requests.filter(
        (r) => r.method === 'POST' && r.path === '/api/jobs/101/cover-letter',
      ),
    ).toHaveLength(1);

    // Editável: o texto do usuário é o que copia e baixa.
    await letter.fill('Carta final editada pelo usuário.');

    await page.getByRole('button', { name: 'Copiar carta' }).click();
    await expect(page.getByText('Carta copiada!')).toBeVisible();
    const clipboard = await page.evaluate(() => navigator.clipboard.readText());
    expect(clipboard).toBe('Carta final editada pelo usuário.');

    const downloadPromise = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Baixar .txt' }).click();
    const download = await downloadPromise;
    expect(download.suggestedFilename()).toBe('carta-apresentacao-vaga-101.txt');
    const path = await download.path();
    expect(path).toBeTruthy();
    expect(await readFile(path as string, 'utf-8')).toBe(
      'Carta final editada pelo usuário.',
    );
  });

  test('carta gerada persiste no estado e reaparece ao voltar à aba', async ({
    page,
    api,
  }) => {
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Resposta').click();

    await page
      .getByRole('button', { name: 'Regerar carta de apresentação' })
      .click();
    const letter = page.getByLabel('Carta de apresentação (editável)');
    await expect(letter).toHaveValue(/Generated cover letter/);

    await app.navButton('Vagas & ATS').click();
    await expect(app.jobHeading()).toBeVisible();
    await app.navButton('Resposta').click();

    await expect(page.getByLabel('Carta de apresentação (editável)')).toHaveValue(
      /Generated cover letter/,
    );
    // Uma geração só: reabrir lê o persistido, não paga nova chamada.
    expect(
      api.requests.filter(
        (r) => r.method === 'POST' && r.path === '/api/jobs/101/cover-letter',
      ),
    ).toHaveLength(1);
  });
});
