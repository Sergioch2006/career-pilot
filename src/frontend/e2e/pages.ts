import type { Locator, Page } from '@playwright/test';

/**
 * Page Objects leves (CaseFlow QA Lab): só o que se repete entre specs —
 * navegação principal e o card da vaga fixture. Asserções ficam nos
 * testes; locators são sempre semânticos (role/label/texto).
 */
export class AppPage {
  constructor(private readonly page: Page) {}

  async goto() {
    await this.page.goto('/');
  }

  navButton(name: string): Locator {
    return this.page
      .getByRole('navigation', { name: 'Navegação principal' })
      .getByRole('button', { name, exact: true });
  }

  activeProfileBadge(): Locator {
    return this.page.getByText('Perfil ativo: Perfil de Teste', { exact: true });
  }

  jobHeading(): Locator {
    return this.page.getByRole('heading', { name: 'Senior .NET Developer (E2E)' });
  }
}
