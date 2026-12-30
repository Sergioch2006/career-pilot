import { test, expect } from './fixtures';
import { AppPage } from './pages';

test.describe('smoke', () => {
  test('carrega, mostra perfil ativo e navega pelas abas principais', async ({ page }) => {
    const app = new AppPage(page);
    await app.goto();

    // Asserção positiva primeiro: selo do perfil ativo e vaga fixture.
    await expect(app.activeProfileBadge()).toBeVisible();
    await expect(app.jobHeading()).toBeVisible();
    await expect(
      page.getByText('Comparando com o perfil ativo: Perfil de Teste'),
    ).toBeVisible();

    await app.navButton('Meu Perfil').click();
    await expect(page.getByRole('heading', { name: /Currículo Base/ })).toBeVisible();

    await app.navButton('Entrevista').click();
    await expect(
      page.getByRole('heading', { name: 'Entrevista de Perfil' }),
    ).toBeVisible();

    await app.navButton('Auditar PDF').click();
    await expect(
      page.getByRole('heading', { name: 'ATS Checker — auditoria de PDF' }),
    ).toBeVisible();

    await app.navButton('Preparação').click();
    await expect(
      page.getByRole('heading', { name: 'Preparação para entrevista' }),
    ).toBeVisible();

    await app.navButton('Resposta').click();
    await expect(
      page.getByRole('heading', { name: 'Resposta ao Recrutador' }),
    ).toBeVisible();

    await app.navButton('Vagas & ATS').click();
    await expect(app.jobHeading()).toBeVisible();
    await expect(app.activeProfileBadge()).toBeVisible();
  });
});
