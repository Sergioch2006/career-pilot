import { test, expect } from './fixtures';
import { AppPage } from './pages';

test.describe('preparação', () => {
  test('responder e avaliar não escreve no perfil', async ({ page, api }) => {
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Preparação').click();

    const question = page.getByRole('heading', {
      name: 'Conte um caso em que você otimizou uma consulta lenta em produção.',
    });
    await expect(question).toBeVisible();
    await expect(page.getByText('Pendente', { exact: true })).toBeVisible();

    await page
      .getByLabel('Sua resposta', { exact: true })
      .fill('Contexto: consulta de 2 minutos. Ação: índice e reescrita. Resultado: 1 segundo.');
    await page.getByRole('button', { name: 'Salvar tentativa' }).click();

    await expect(
      page.getByText(/Contexto: consulta de 2 minutos/),
    ).toBeVisible();
    await expect(page.getByText('Respondida', { exact: true })).toBeVisible();

    await page.getByRole('button', { name: 'Avaliar tentativa' }).click();

    await expect(page.getByText('Fundamentação')).toBeVisible();
    await expect(page.getByText('Resultado quantificado')).toBeVisible();
    await expect(page.getByText('Citar o índice criado')).toBeVisible();
    await expect(
      page.getByText('Avaliado por Magnitude · modelo-local-teste'),
    ).toBeVisible();

    // A ponte para o perfil é só a promoção explícita: responder/avaliar
    // não pode gerar nenhuma escrita em /api/profiles ou /api/profile.
    expect(api.profileMutations()).toEqual([]);
    await expect(app.activeProfileBadge()).toBeVisible();
  });

  test('plano de estudos mostra links, progresso e persiste status sem escrever no perfil', async ({
    page,
    api,
  }) => {
    const app = new AppPage(page);
    await app.goto();
    await app.navButton('Prepara\u00e7\u00e3o').click();

    await expect(
      page.getByRole('heading', { name: 'Plano de Estudos' }),
    ).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Kubernetes' })).toBeVisible();

    const link = page.getByRole('link', { name: /Iniciando com Kubernetes/ });
    await expect(link).toBeVisible();
    await expect(link).toHaveAttribute(
      'href',
      'https://www.youtube.com/watch?v=IeB9_PSGp6k',
    );
    await expect(link).toHaveAttribute('target', '_blank');

    await expect(
      page.getByText(/2 de 4 pergunta\(s\) respondida\(s\).*50%/),
    ).toBeVisible();

    const statusSelect = page.getByLabel('Status de Kubernetes');
    await expect(statusSelect).toHaveValue('NaoIniciado');
    await statusSelect.selectOption('Estudando');
    await expect(statusSelect).toHaveValue('Estudando');

    // O status persiste no (mock do) backend entre reloads.
    await page.reload();
    await app.navButton('Prepara\u00e7\u00e3o').click();
    await expect(page.getByLabel('Status de Kubernetes')).toHaveValue('Estudando');

    expect(api.profileMutations()).toEqual([]);
  });
});
