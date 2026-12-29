import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../i18n';
import { PrepPage } from './PrepPage';
import * as api from '../services/api';

vi.mock('../services/api', () => ({
  getPrepQuestions: vi.fn(),
  createPrepQuestion: vi.fn(),
  updatePrepQuestionStatus: vi.fn(),
  createPrepAttempt: vi.fn(),
  importProfileQaToPrep: vi.fn(),
  evaluatePrepAttempt: vi.fn(),
  proposePrepPromotion: vi.fn(),
  getPrepPromotions: vi.fn(),
  approvePrepPromotion: vi.fn(),
  rejectPrepPromotion: vi.fn(),
  generatePrepQuestionsFromJob: vi.fn(),
  getJobs: vi.fn(),
  getStudyPlan: vi.fn(),
  updateStudyTopicStatus: vi.fn(),
}));

afterEach(() => cleanup());

beforeEach(() => {
  vi.mocked(api.getPrepPromotions).mockResolvedValue([]);
  vi.mocked(api.getJobs).mockResolvedValue([]);
  vi.mocked(api.getStudyPlan).mockResolvedValue([]);
  vi.mocked(api.getPrepQuestions).mockResolvedValue([
    {
      id: 1,
      question: 'Conte um caso de otimização em produção.',
      topic: 'performance',
      source: 'profile-qa-import',
      jobOfferId: null,
      jobTitle: null,
      gapTopic: null,
      language: 'pt-BR',
      status: 'Pendente',
      createdAt: '2026-12-27T12:00:00Z',
      attempts: [],
    },
  ]);
});

describe('PrepPage', () => {
  it('lista a pergunta e salva uma tentativa', async () => {
    const user = userEvent.setup();
    vi.mocked(api.createPrepAttempt).mockResolvedValue({
      id: 1,
      question: 'Conte um caso de otimização em produção.',
      topic: 'performance',
      source: 'profile-qa-import',
      jobOfferId: null,
      jobTitle: null,
      gapTopic: null,
      language: 'pt-BR',
      status: 'Respondida',
      createdAt: '2026-12-27T12:00:00Z',
      attempts: [
        {
          id: 10,
          answer: 'Num sistema corporativo, reduzi uma consulta de 2 minutos para 1 segundo.',
          submittedAt: '2026-12-27T18:00:00Z',
          evaluationJson: null,
          evaluatedAt: null,
          evaluationProvider: null,
          evaluationModel: null,
        },
      ],
    });

    render(<PrepPage />);

    expect(
      await screen.findByRole('heading', { name: 'Conte um caso de otimização em produção.' }),
    ).toBeTruthy();

    await user.type(
      screen.getByLabelText('Sua resposta'),
      'Num sistema corporativo, reduzi uma consulta de 2 minutos para 1 segundo.',
    );
    await user.click(screen.getByRole('button', { name: 'Salvar tentativa' }));

    expect(api.createPrepAttempt).toHaveBeenCalledWith(
      1,
      'Num sistema corporativo, reduzi uma consulta de 2 minutos para 1 segundo.',
    );
    expect(await screen.findByText(/Tentativa 1/)).toBeTruthy();
  });
});
