import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../i18n';
import { RecruiterReplyPage } from './RecruiterReplyPage';
import * as api from '../services/api';
import type { JobOfferResponse } from '../types/api';

vi.mock('../services/api', () => ({
  generateCoverLetter: vi.fn(),
  generateRecruiterReply: vi.fn(),
  getJobs: vi.fn(),
}));

function jobWithLetter(): JobOfferResponse {
  return {
    id: 42,
    title: 'Senior .NET Developer',
    company: 'Acme',
    url: null,
    description: 'Vaga fictícia',
    fitScore: 87,
    analysisStatus: 'UpToDate',
    userProfileId: 5,
    fitAnalysis: {
      resposta_recrutador: 'Olá, obrigado pelo contato.',
      carta_apresentacao: 'Prezada equipe,\n\nCarta já persistida.',
    },
    createdAt: '2026-12-30T12:00:00Z',
    pipelineStatus: 'Nova',
  };
}

afterEach(() => cleanup());

beforeEach(() => {
  vi.clearAllMocks();
  vi.mocked(api.getJobs).mockResolvedValue([jobWithLetter()]);
  vi.mocked(api.generateCoverLetter).mockResolvedValue({
    jobId: 42,
    language: 'en',
    coverLetter: 'Dear Hiring Team,\n\nGenerated letter.',
    removedUnevidencedTerms: ['AKS'],
    generatedAt: '2026-12-30T15:00:00Z',
  });
});

describe('RecruiterReplyPage — carta de apresentação', () => {
  it('mostra a carta persistida ao abrir, sem gerar de novo', async () => {
    render(<RecruiterReplyPage />);

    const letter = await screen.findByLabelText('Carta de apresentação (editável)');
    expect((letter as HTMLTextAreaElement).value).toContain('Carta já persistida.');
    expect(api.generateCoverLetter).not.toHaveBeenCalled();
    expect(screen.getByText(/Nada é enviado automaticamente/)).toBeTruthy();
  });

  it('gera, mostra badge de idioma e termos removidos, e o texto é editável', async () => {
    const user = userEvent.setup();
    render(<RecruiterReplyPage />);

    await screen.findByLabelText('Carta de apresentação (editável)');
    await user.click(
      screen.getByRole('button', { name: 'Regerar carta de apresentação' }),
    );

    expect(api.generateCoverLetter).toHaveBeenCalledWith(42);
    const letter = (await screen.findByLabelText(
      'Carta de apresentação (editável)',
    )) as HTMLTextAreaElement;
    expect(letter.value).toContain('Generated letter.');
    expect(screen.getByText('Idioma da carta: Inglês')).toBeTruthy();
    expect(screen.getByText(/Termos sem evidência removidos/)).toBeTruthy();
    expect(screen.getByText('AKS')).toBeTruthy();

    await user.clear(letter);
    await user.type(letter, 'Texto editado pelo usuário.');
    expect(letter.value).toBe('Texto editado pelo usuário.');
  });

  it('copia a carta e baixa .txt com o texto editado', async () => {
    // setup() instala o próprio stub de clipboard; o nosso entra depois.
    const user = userEvent.setup();
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText },
      configurable: true,
    });
    const createObjectURL = vi.fn((_blob: Blob) => 'blob:teste');
    const revokeObjectURL = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', {
      value: createObjectURL,
      configurable: true,
    });
    Object.defineProperty(URL, 'revokeObjectURL', {
      value: revokeObjectURL,
      configurable: true,
    });
    const clickSpy = vi
      .spyOn(HTMLAnchorElement.prototype, 'click')
      .mockImplementation(() => undefined);

    render(<RecruiterReplyPage />);

    const letter = (await screen.findByLabelText(
      'Carta de apresentação (editável)',
    )) as HTMLTextAreaElement;
    await user.clear(letter);
    await user.type(letter, 'Carta final editada.');

    await user.click(screen.getByRole('button', { name: 'Copiar carta' }));
    expect(writeText).toHaveBeenCalledWith('Carta final editada.');
    expect(await screen.findByText('Carta copiada!')).toBeTruthy();

    await user.click(screen.getByRole('button', { name: 'Baixar .txt' }));
    expect(createObjectURL).toHaveBeenCalledTimes(1);
    const blob = createObjectURL.mock.calls[0][0] as Blob;
    expect(blob.type).toContain('text/plain');
    // jsdom Blob não tem .text(); o conteúdo baixado é provado no E2E.
    expect(blob.size).toBe(new Blob(['Carta final editada.']).size);
    expect(clickSpy).toHaveBeenCalledTimes(1);
    clickSpy.mockRestore();
  });
});
