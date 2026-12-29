import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../i18n';
import { JobOffersPage } from './JobOffersPage';
import * as api from '../services/api';
import type { JobOfferResponse } from '../types/api';

vi.mock('../services/api', () => ({
  analyzeJobOffer: vi.fn(),
  createMilestone: vi.fn(),
  downloadCustomAtsResume: vi.fn(),
  downloadJobInterviewPdf: vi.fn(),
  generateCustomAtsPreview: vi.fn(),
  generatePrepQuestionsFromJob: vi.fn(),
  updatePipelineStatus: vi.fn(),
  getJobs: vi.fn(),
  getLatestProfile: vi.fn(),
  getMilestones: vi.fn(),
  getTelemetryLogs: vi.fn(),
}));

function job(overrides: Partial<JobOfferResponse>): JobOfferResponse {
  return {
    id: 1,
    title: 'Senior .NET Developer',
    company: 'Acme',
    url: 'https://example.com/jobs/1',
    description: 'Descrição completa',
    fitScore: 87,
    analysisStatus: 'UpToDate',
    userProfileId: 5,
    userProfileName: 'Alex Example',
    fitAnalysis: null,
    createdAt: '2026-12-27T12:00:00Z',
    pipelineStatus: 'Nova',
    ...overrides,
  };
}

afterEach(() => cleanup());

beforeEach(() => {
  vi.mocked(api.getJobs).mockResolvedValue([
    job({ id: 1, title: 'Vaga Nova', pipelineStatus: 'Nova' }),
    job({ id: 2, title: 'Vaga Candidatada', pipelineStatus: 'Candidatado', url: 'javascript:alert(1)' }),
  ]);
  vi.mocked(api.getMilestones).mockResolvedValue([]);
  vi.mocked(api.getTelemetryLogs).mockResolvedValue({ logs: [], totalCostUsd: 0 } as never);
  vi.mocked(api.getLatestProfile).mockResolvedValue({
    id: 5,
    fullName: 'Alex Example',
  } as never);
});

describe('JobOffersPage', () => {
  it('lista vagas, filtra pelo funil e só linka URL pública segura', async () => {
    const user = userEvent.setup();
    render(<JobOffersPage />);

    // Asserção positiva primeiro: as duas vagas aparecem.
    expect(await screen.findByRole('heading', { name: 'Vaga Nova' })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Vaga Candidatada' })).toBeTruthy();

    // Só a vaga com https ganha link para o anúncio; javascript: não vira link.
    const postingLinks = screen.getAllByRole('link', { name: 'Abrir anúncio público' });
    expect(postingLinks).toHaveLength(1);
    expect(postingLinks[0].getAttribute('href')).toBe('https://example.com/jobs/1');
    expect(postingLinks[0].getAttribute('rel')).toContain('noopener');

    // Filtrar por Candidatado esconde a Nova e mantém a candidatada.
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Filtrar por funil' }),
      'Candidatado',
    );
    expect(screen.getByRole('heading', { name: 'Vaga Candidatada' })).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Vaga Nova' })).toBeNull();
  });

  it('status sem vagas mostra estado vazio do filtro', async () => {
    const user = userEvent.setup();
    render(<JobOffersPage />);

    expect(await screen.findByRole('heading', { name: 'Vaga Nova' })).toBeTruthy();
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Filtrar por funil' }),
      'Oferta',
    );
    expect(screen.getByText('Nenhuma vaga neste status do funil.')).toBeTruthy();
  });
});
