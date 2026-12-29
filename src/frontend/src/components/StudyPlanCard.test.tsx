import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../i18n';
import { StudyPlanCard } from './StudyPlanCard';
import * as api from '../services/api';
import type { StudyTopic } from '../types/api';

vi.mock('../services/api', () => ({
  getStudyPlan: vi.fn(),
  updateStudyTopicStatus: vi.fn(),
}));

const kubernetes: StudyTopic = {
  id: 1,
  slug: 'kubernetes',
  title: 'Kubernetes',
  gapDescription: 'Deployments, services, probes e Helm basico.',
  prepTopic: 'kubernetes',
  status: 'NaoIniciado',
  sortOrder: 0,
  resources: [
    {
      id: 11,
      title: 'FullCycle - Iniciando com Kubernetes',
      url: 'https://www.youtube.com/watch?v=IeB9_PSGp6k',
      sortOrder: 0,
    },
  ],
  questionsTotal: 4,
  questionsAnswered: 2,
  questionsEvaluated: 1,
  progressPercent: 50,
};

afterEach(() => cleanup());

beforeEach(() => {
  vi.mocked(api.getStudyPlan).mockResolvedValue([kubernetes]);
});

describe('StudyPlanCard', () => {
  it('mostra topico, link externo, progresso e salva mudanca de status', async () => {
    const user = userEvent.setup();
    vi.mocked(api.updateStudyTopicStatus).mockResolvedValue({
      ...kubernetes,
      status: 'Estudando',
    });

    render(<StudyPlanCard />);

    expect(await screen.findByRole('heading', { name: 'Plano de Estudos' })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Kubernetes' })).toBeTruthy();

    const link = screen.getByRole('link', { name: /Iniciando com Kubernetes/ });
    expect(link.getAttribute('href')).toBe('https://www.youtube.com/watch?v=IeB9_PSGp6k');
    expect(link.getAttribute('target')).toBe('_blank');

    expect(screen.getByText(/2 de 4 pergunta\(s\) respondida\(s\)/)).toBeTruthy();
    const bar = screen.getByRole('progressbar', { name: 'Progresso de Kubernetes' });
    expect(bar.getAttribute('aria-valuenow')).toBe('50');

    const select = screen.getByLabelText('Status de Kubernetes') as HTMLSelectElement;
    expect(select.value).toBe('NaoIniciado');
    await user.selectOptions(select, 'Estudando');

    expect(api.updateStudyTopicStatus).toHaveBeenCalledWith(1, 'Estudando');
    expect(
      (screen.getByLabelText('Status de Kubernetes') as HTMLSelectElement).value,
    ).toBe('Estudando');
  });
});
